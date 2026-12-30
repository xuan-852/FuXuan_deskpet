using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Profiles are data, never script, assembly paths or permissions. Schema 3 is
// intentionally limited to two keys and plain, unquoted component identifiers.
// Keep the offline reader in scripts/test/component_runtime_report.py in sync.
public static class FxProfile
{
    const int MaxSize = 65536;
    const int MaxComponents = 256;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly Regex YamlId = new Regex(@"\A[A-Za-z_][A-Za-z0-9._-]{0,63}\z");
    static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "null", "yes", "no", "true", "false", "on", "off" };

    public static string Read(string directory, string name)
    {
        if (name == null || !Regex.IsMatch(name, @"\A[a-z][a-z0-9_-]{0,47}\z"))
            throw new InvalidDataException("Invalid profile name");
        string path = Path.Combine(directory, name);
        // A present but damaged or unreadable YAML file must never select
        // an older JSON machine. Only an absent file enables compatibility.
        try { return ReadFile(path + ".yaml", true); }
        catch (FileNotFoundException) { return ReadFile(path + ".json", false); }
    }

    static string ReadFile(string path, bool yaml)
    {
        using var file = File.OpenRead(path);
        if (file.Length == 0 || file.Length > MaxSize)
            throw new InvalidDataException("Invalid profile size");
        using var reader = new StreamReader(file, Utf8, false);
        string text = reader.ReadToEnd();
        if (IsJson(text) == yaml)
            throw new InvalidDataException("Unexpected profile format in " + Path.GetFileName(path));
        return text;
    }

    static bool IsJson(string text) => text.TrimStart('\uFEFF').TrimStart(' ', '\t', '\r', '\n').StartsWith("{", StringComparison.Ordinal);

    public static JObject Parse(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxSize || Utf8.GetByteCount(text) > MaxSize)
            throw new InvalidDataException("Invalid profile size");
        if (text[0] == '\uFEFF') text = text.Substring(1);
        if (!IsJson(text)) return ParseYaml(text);

        var obj = JObject.Parse(text, new JsonLoadSettings
            { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        if (obj.Count != 2 || obj["schema"]?.Type != JTokenType.Integer ||
            ((int)obj["schema"] != 1 && (int)obj["schema"] != 2) ||
            !(obj["components"] is JArray list) || list.Count == 0 || list.Count > MaxComponents)
            throw new InvalidDataException("Expected JSON schema 1 or 2 and a component list");
        foreach (var id in list)
            if (id.Type != JTokenType.String || !Regex.IsMatch((string)id, @"\A[A-Za-z0-9._-]{1,64}\z"))
                throw new InvalidDataException("Invalid component identifier");
        // The legacy graph reports duplicate component IDs at binding time.
        return obj;
    }

    static JObject ParseYaml(string text)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var components = new JArray();
        int header = 0, number = 0;
        using var lines = new StringReader(text);
        string line;
        while ((line = lines.ReadLine()) != null)
        {
            number++;
            if (Regex.IsMatch(line, @"[\x00-\x1f\x7f-\x9f\u2028\u2029\uFEFF]"))
                throw new InvalidDataException("Invalid YAML character on line " + number);
            int hash = line.IndexOf('#');
            if (hash >= 0 && (hash == 0 || line[hash - 1] == ' ')) line = line.Substring(0, hash);
            line = line.TrimEnd(' ');
            if (line.Length == 0) continue;
            if (header < 2)
            {
                string expected = header == 0 ? "schema: 3" : "components:";
                if (line != expected)
                    throw new InvalidDataException($"Expected '{expected}' on YAML line {number}");
                header++;
                continue;
            }
            if (!line.StartsWith("  - ", StringComparison.Ordinal))
                throw new InvalidDataException("Expected '  - component.id' on YAML line " + number);
            string id = line.Substring(4);
            if (!YamlId.IsMatch(id) || Reserved.Contains(id))
                throw new InvalidDataException("Invalid component identifier on YAML line " + number);
            if (!ids.Add(id))
                throw new InvalidDataException($"Duplicate component {id} on YAML line {number}");
            if (components.Count >= MaxComponents)
                throw new InvalidDataException("Too many components");
            components.Add(id);
        }
        if (components.Count == 0) throw new InvalidDataException("Missing YAML components");
        return new JObject { ["schema"] = 3, ["components"] = components };
    }
}

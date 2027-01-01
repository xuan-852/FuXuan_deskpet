using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Next.Runtime;

public sealed record NodeSpec(string Type, string Name, int Period)
{
    // Omission keeps the original stop-on-fault behavior and disables timing limits.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Domain { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int BudgetUs { get; init; }
}

public sealed record LinkSpec(string From, string To);

public sealed record Profile(int TickHz, IReadOnlyList<NodeSpec> Components, IReadOnlyList<LinkSpec> Connections)
{
    private const string Id = @"[A-Za-z_][A-Za-z0-9_-]*";
    private const string Port = Id + @"\." + Id;
    private static readonly Regex NamePattern = new(@"\A" + Id + @"\z");
    private static readonly Regex TypePattern = new(@"\A" + Id + @"(?:\." + Id + @")*\z");
    private static readonly Regex LinkPattern = new(@"\A  - \[ *(" + Port + @") *, *(" + Port + @") *\]\z");

    internal static bool IsName(string name) => NamePattern.IsMatch(name);
    internal static bool IsType(string type) => TypePattern.IsMatch(type);

    // Schema 1 accepts only flat scalar fields, a component list and pairs of ports.
    public static Profile Parse(string text)
    {
        if (text is null) throw Error(1, "Missing profile.");
        var rows = new Queue<(int Line, string Text)>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (i == 0 && line.StartsWith('\uFEFF')) line = line[1..];
            foreach (char c in line)
                if (char.IsControl(c)) throw Error(i + 1, "Unexpected control character. Use spaces for indentation.");
            int comment = line.IndexOf('#');
            if (comment > 0 && line[comment - 1] != ' ') throw Error(i + 1, "Expected a space before '#'.");
            line = (comment < 0 ? line : line[..comment]).TrimEnd(' ');
            if (line.Length != 0) rows.Enqueue((i + 1, line));
        }

        int tickHz = 0;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var nodes = new List<NodeSpec>();
        var links = new List<LinkSpec>();
        while (rows.TryDequeue(out var root))
        {
            var (key, value) = Field(root.Line, root.Text);
            if (!keys.Add(key)) throw Error(root.Line, "Duplicate root key.");
            switch (key)
            {
                case "schema":
                    if (value != "1") throw Error(root.Line, "Expected schema 1.");
                    break;
                case "tick_hz":
                    tickHz = Positive(root.Line, value);
                    break;
                case "components" when value.Length == 0:
                    while (rows.TryPeek(out var item) && item.Text.StartsWith(' '))
                        nodes.Add(ReadComponent(rows));
                    if (nodes.Count == 0) throw Error(root.Line, "Expected at least one component.");
                    break;
                case "connections" when value.Length == 0:
                    while (rows.TryPeek(out var pair) && pair.Text.StartsWith(' '))
                    {
                        var match = LinkPattern.Match(pair.Text);
                        if (!match.Success) throw Error(pair.Line, "Expected '  - [source.port, target.port]'.");
                        links.Add(new LinkSpec(match.Groups[1].Value, match.Groups[2].Value));
                        rows.Dequeue();
                    }
                    if (links.Count == 0) throw Error(root.Line, "Supply connections or omit the key.");
                    break;
                default:
                    throw Error(root.Line, "Unknown root field, invalid list header or wrong indentation.");
            }
        }
        foreach (string key in new[] { "schema", "tick_hz", "components" })
            if (!keys.Contains(key)) throw Error(lines.Length, $"Missing required field '{key}'.");
        return new Profile(tickHz, nodes.AsReadOnly(), links.AsReadOnly());
    }

    private static NodeSpec ReadComponent(Queue<(int Line, string Text)> rows)
    {
        var first = rows.Peek();
        if (!first.Text.StartsWith("  - ", StringComparison.Ordinal))
            throw Error(first.Line, "Expected a component starting with '  - '.");
        string? type = null, name = null, domain = null;
        int? period = null, budgetUs = null;
        do
        {
            var row = rows.Dequeue();
            var (key, value) = Field(row.Line, row.Text[4..]);
            switch (key)
            {
                case "type" when type is null && TypePattern.IsMatch(value): type = value; break;
                case "name" when name is null && NamePattern.IsMatch(value): name = value; break;
                case "period" when period is null: period = Positive(row.Line, value); break;
                case "domain" when domain is null && IsName(value): domain = value; break;
                case "budget_us" when budgetUs is null: budgetUs = Positive(row.Line, value); break;
                default: throw Error(row.Line, "Invalid, unknown or duplicate component field.");
            }
        }
        while (rows.TryPeek(out var next) && next.Text.StartsWith("    ", StringComparison.Ordinal));
        if (type is null || name is null) throw Error(first.Line, "A component requires both type and name.");
        return new NodeSpec(type, name, period ?? 1) { Domain = domain, BudgetUs = budgetUs ?? 0 };
    }

    private static (string Key, string Value) Field(int line, string text)
    {
        int colon = text.IndexOf(':');
        if (colon <= 0 || (colon + 1 < text.Length && text[colon + 1] != ' '))
            throw Error(line, "Expected 'key: value' or a list header.");
        return (text[..colon], text[(colon + 1)..].TrimStart(' '));
    }

    private static int Positive(int line, string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int result) || value[0] == '0')
            throw Error(line, "Expected a positive 32-bit decimal integer without leading zeroes.");
        return result;
    }

    private static FormatException Error(int line, string message) => new($"Line {line}: {message}");
}

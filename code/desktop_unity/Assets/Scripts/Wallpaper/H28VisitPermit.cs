using System;
using System.IO;
using Newtonsoft.Json.Linq;

// A one-visit binding, not an authority. No name, drawing or role is supplied
// by the launcher. The real Bridge must confirm the same grant on each read.
public sealed class H28VisitPermit
{
    readonly string instance;
    readonly int roleEpoch;
    readonly long control;
    H28VisitPermit(string id, int role, long epoch)
    { instance = id; roleEpoch = role; control = epoch; }

    public static bool TryParse(string text, out H28VisitPermit grant)
    {
        grant = null;
        if (string.IsNullOrEmpty(text) || text.Length > 80) return false;
        var parts = text.Split('/');
        if (parts.Length != 3 || !Guid.TryParseExact(parts[0], "D", out Guid id) ||
            id == Guid.Empty || !int.TryParse(parts[1], out int role) || role <= 0 ||
            !long.TryParse(parts[2], out long epoch) || epoch <= 0 ||
            FormattableString.Invariant($"{id:D}/{role}/{epoch}") != text) return false;
        grant = new H28VisitPermit(parts[0], role, epoch);
        return true;
    }

    public bool Current(JObject profile) =>
        profile != null &&
        JToken.DeepEquals(profile["instanceId"], new JValue(instance)) &&
        JToken.DeepEquals(profile["characterEpoch"], new JValue(roleEpoch)) &&
        JToken.DeepEquals(profile["activeCharacterId"], new JValue("fuxuan")) &&
        profile["control"] is JObject owner &&
        JToken.DeepEquals(owner["epoch"], new JValue(control)) &&
        JToken.DeepEquals(owner["priority"], new JValue(1)) &&
        JToken.DeepEquals(owner["reason"], new JValue("recall")) &&
        JToken.DeepEquals(owner["origin"], new JValue("unity"));

    internal static bool Interactive
    {
        get
        {
            string path = Environment.GetEnvironmentVariable("FU_XUAN_DATA");
            return Environment.GetEnvironmentVariable("FX_H29_INTERACTIVE") == "1" &&
                !string.IsNullOrEmpty(path) &&
                Path.GetFullPath(path).StartsWith(@"E:\FuXuanLab\scratch\20261228-H29-A\", StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static bool Active(out H28VisitPermit grant)
    {
        grant = null;
        var path = Environment.GetEnvironmentVariable("FU_XUAN_DATA");
        return !string.IsNullOrEmpty(path) &&
            (Interactive || Path.GetFullPath(path).StartsWith(@"E:\FuXuanLab\scratch\20261228-H28-A\", StringComparison.OrdinalIgnoreCase)) &&
            Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD") == "1" &&
            File.Exists(Path.Combine(path, ".test_mode")) &&
            File.Exists(Path.Combine(path, "MANIFEST.json")) &&
            TryParse(Environment.GetEnvironmentVariable("FX_H28_VISIT"), out grant);
    }
}

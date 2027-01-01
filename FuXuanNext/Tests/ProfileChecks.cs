#nullable enable

using System;
using System.Linq;
using System.Text.Json;
using Next.Runtime;

namespace Next.Tests;

public static class ProfileChecks
{
    private const string Header = "schema: 1\ntick_hz: 120\ncomponents:";
    private const string Node = "\n  - type: sensor.v1\n    name: sensor";
    private const string Minimal = Header + Node;
    private const string Links = Minimal + "\nconnections:";

    private static void Reject(string text, int line)
    {
        try { Profile.Parse(text); }
        catch (FormatException error)
        {
            if (error.Message.StartsWith($"Line {line}:", StringComparison.Ordinal)) return;
            throw new InvalidOperationException($"Expected error at line {line}, got {error.Message}", error);
        }
        throw new InvalidOperationException($"Expected FormatException at line {line}.");
    }

    public static void Run(Action<string, Action> test)
    {
        test("Profile defaults period to one and permits omitted connections", () =>
        {
            var profile = Profile.Parse(Minimal);
            if (profile.TickHz != 120 || profile.Components.Single() != new NodeSpec("sensor.v1", "sensor", 1)
                || profile.Connections.Count != 0)
                throw new InvalidOperationException("Incorrect profile defaults.");
        });

        test("Legacy node keeps its defaults, three-field deconstruction and JSON", () =>
        {
            var node = Profile.Parse(Minimal).Components.Single();
            var (type, name, period) = node;
            if (node.Domain is not null || node.BudgetUs != 0 || node != new NodeSpec(type, name, period)
                || JsonSerializer.Serialize(node) != """{"Type":"sensor.v1","Name":"sensor","Period":1}""")
                throw new InvalidOperationException("Unconfigured fault handling changed the legacy node contract.");
        });

        test("Profile permits domain and budget in any order, independently per component", () =>
        {
            var profile = Profile.Parse(Header +
                "\n  - budget_us: 750\n    name: eye\n    domain: _vision-2\n    type: sensor.v1\n    period: 4" +
                "\n  - domain: view\n    type: display\n    name: monitor" +
                "\n  - name: core\n    type: loop\n    budget_us: 1" + Node);
            NodeSpec[] expected =
            [
                new("sensor.v1", "eye", 4) { Domain = "_vision-2", BudgetUs = 750 },
                new("display", "monitor", 1) { Domain = "view" },
                new("loop", "core", 1) { BudgetUs = 1 },
                new("sensor.v1", "sensor", 1)
            ];
            if (!profile.Components.SequenceEqual(expected))
                throw new InvalidOperationException("Incorrect per-component fault settings.");
            var json = JsonSerializer.SerializeToElement(profile.Components[0]);
            if (json.GetProperty("Domain").GetString() != "_vision-2" || json.GetProperty("BudgetUs").GetInt32() != 750)
                throw new InvalidOperationException("Configured fault settings missing from node JSON.");
        });

        test("Profile preserves order and port direction across reordered fields, BOM, CRLF and comments", () =>
        {
            var profile = Profile.Parse(
                "\uFEFF# test\r\nconnections:\r\n  - [_s-1.out_1, control.input-a] # first\r\n" +
                "  - [ _s-1.out_2 , control.input-b ]\r\n\r\ncomponents:\r\n" +
                "  - period: 2\r\n    name: _s-1\r\n    # sensor type\r\n    type: device.sensor.v2\r\n" +
                "  - name: control\r\n    type: controller\r\ntick_hz: 60\r\nschema: 1\r\n");
            NodeSpec[] nodes = [new("device.sensor.v2", "_s-1", 2), new("controller", "control", 1)];
            LinkSpec[] links = [new("_s-1.out_1", "control.input-a"), new("_s-1.out_2", "control.input-b")];
            if (profile.TickHz != 60 || !profile.Components.SequenceEqual(nodes)
                || !profile.Connections.SequenceEqual(links))
                throw new InvalidOperationException("Incorrect component or connection mapping.");
        });

        test("Profile keeps duplicate instances and links visible to graph validation", () =>
        {
            const string link = "\n  - [sensor.out, control.in]";
            var profile = Profile.Parse(Minimal + Node + "\nconnections:" + link + link);
            if (profile.Components.Count != 2 || profile.Connections.Count != 2)
                throw new InvalidOperationException("Parser silently dropped declarations.");
        });

        void Invalid(string label, string text, int line) =>
            test("Profile rejects " + label, () => Reject(text, line));

        Invalid("empty input", "", 1);
        Invalid("missing schema", "tick_hz: 120\ncomponents:" + Node, 4);
        Invalid("unknown schema", "schema: 2\ntick_hz: 120\ncomponents:" + Node, 1);
        Invalid("missing tick rate", "schema: 1\ncomponents:" + Node, 4);
        Invalid("missing components", "schema: 1\ntick_hz: 120", 2);
        Invalid("empty components", Header, 3);
        Invalid("empty connections", Links, 6);
        Invalid("duplicate root key", Minimal + "\nschema: 1", 6);
        Invalid("unknown root field", Minimal + "\nother: true", 6);
        Invalid("unknown component field", Minimal + "\n    priorty: 2", 6);
        Invalid("duplicate component field", Minimal + "\n    name: other", 6);
        Invalid("duplicate domain", Minimal + "\n    domain: a\n    domain: b", 7);
        Invalid("duplicate budget", Minimal + "\n    budget_us: 2\n    budget_us: 1", 7);
        Invalid("empty budget", Minimal + "\n    budget_us:", 6);
        foreach (string domain in new[] { "", "a.b", "3d", "left side", "视图" })
            Invalid("invalid domain '" + domain + "'", Minimal + "\n    domain: " + domain, 6);
        Invalid("missing name", Header + "\n  - type: sensor.v1" + Node, 4);
        Invalid("missing type", Header + "\n  - name: sensor", 4);
        Invalid("tab indentation", Header + "\n\t- type: sensor.v1\n    name: sensor", 4);
        Invalid("extra indentation", Minimal + "\n     period: 2", 6);
        Invalid("adjacent comment", Minimal + "#suffix", 5);
        Invalid("quoted name", Header + "\n  - type: sensor.v1\n    name: 'sensor'", 5);
        Invalid("dotted name", Header + "\n  - type: sensor.v1\n    name: sensor.one", 5);
        Invalid("empty type segment", Header + "\n  - type: sensor..v1\n    name: sensor", 4);
        Invalid("line error after comments and blanks", Minimal + "\r\n# ignored\r\n\r\n    period: 0", 8);
        foreach (string number in new[] { "0", "-2", "+1", "01", "1.2", "2147483648" })
        {
            Invalid("tick rate " + number, "schema: 1\ntick_hz: " + number + "\ncomponents:" + Node, 2);
            Invalid("period " + number, Minimal + "\n    period: " + number, 6);
            Invalid("budget_us " + number, Minimal + "\n    budget_us: " + number, 6);
        }
        foreach (string pair in new[] { "[a, b.in]", "[a.out, b.n.in]", "[a.out, 1b.in]", "[a.out, b.in, c.in]", "[a.out, b.in] extra" })
            Invalid("invalid link " + pair, Links + "\n  - " + pair, 7);
    }
}

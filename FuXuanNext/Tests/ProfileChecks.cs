#nullable enable

using System;
using System.Linq;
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
        }
        foreach (string pair in new[] { "[a, b.in]", "[a.out, b.n.in]", "[a.out, 1b.in]", "[a.out, b.in, c.in]", "[a.out, b.in] extra" })
            Invalid("invalid link " + pair, Links + "\n  - " + pair, 7);
    }
}

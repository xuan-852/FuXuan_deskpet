using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

public sealed class R35ProfileTests
{
    static string Profiles => Path.Combine(Application.streamingAssetsPath, "Profiles");
    const string Header = "schema: 3\ncomponents:\n";

    [TestCase("daily", true)]
    [TestCase("hybrid", true)]
    [TestCase("independent", true)]
    [TestCase("matching", true)]
    [TestCase("soul", true)]
    [TestCase("standard", false)]
    [TestCase("palm", false)]
    public void YamlWinsAndBindsExactlyTheSelectedComponents(string name, bool daily)
    {
        var text = FxProfile.Read(Profiles, name);
        var profile = FxProfile.Parse(text);
        Assert.AreEqual(3, (int)profile["schema"]);
        var requested = ((JArray)profile["components"]).Values<string>().ToArray();
        var graph = FxRuntime.Compile(text, daily, name == "palm");
        CollectionAssert.AreEquivalent(requested, graph.Units.Select(node => node.Id).ToArray());
        Assert.IsTrue(graph.Units.All(node => graph.Count(node.Id) == 0));
        // The archived JSON is still loadable, but must not override the YAML.
        var old = File.ReadAllText(Path.Combine(Profiles, name + ".json"));
        Assert.That((int)FxProfile.Parse(old)["schema"], Is.LessThan(3));
        Assert.IsTrue(graph.Contains("services.feed"));
        Assert.AreEqual(daily, graph.Contains("plan.goal"));
        Assert.IsFalse(name == "palm" && graph.Contains("ToolCallInvoker"));
    }

    [Test]
    public void ReadsPlainListWithUtf8BomCommentsAndWindowsLineEndings()
    {
        var text = "\uFEFF# 机器配置\r\nschema: 3 # version\r\ncomponents:\r\n\r\n" +
            "  - motion.m17    # backend\r\n  # services\r\n  - ChatManager";
        CollectionAssert.AreEqual(new[] { "motion.m17", "ChatManager" },
            ((JArray)FxProfile.Parse(text)["components"]).Values<string>().ToArray());
    }

    [TestCase("schema: 2\ncomponents:\n  - existing")]
    [TestCase("components:\n  - existing")]
    [TestCase("schema: 3\nschema: 3\ncomponents:\n  - existing")]
    [TestCase("schema: 3\ncomponents: [motion.m17]")]
    [TestCase(Header)]
    [TestCase(Header + "  - *alias")]
    [TestCase(Header + "  - &anchor motion.m17")]
    [TestCase(Header + "  - null")]
    [TestCase(Header + "  - false")]
    [TestCase(Header + "\t- motion.m17")]
    [TestCase(Header + "  - ../motion.m17")]
    [TestCase(Header + "  - motion.m17#bad")]
    [TestCase(Header + "  - motion.m17\n  - motion.m17")]
    [TestCase(Header + "  - motion.m17\n  - override: true")]
    [TestCase(Header + "  - motion.m17\ncomponents:\n  - chat")]
    [TestCase(Header + "  - motion.m17\n---\nschema: 3")]
    [TestCase("{\"schema\":3,\"components\":[\"motion.m17\"]}")]
    public void AmbiguityOrUnknownSyntaxStopsBeforeGraphCreation(string invalid)
    {
        Assert.Throws<InvalidDataException>(() => FxProfile.Parse(invalid));
    }

    [Test]
    public void BoundedSizeAndSafeBaseName()
    {
        string many = Header + string.Join("\n", Enumerable.Range(0, 257).Select(i => "  - provider." + i));
        Assert.Throws<InvalidDataException>(() => FxProfile.Parse(many));
        Assert.Throws<InvalidDataException>(() => FxProfile.Parse(Header + "  - " + new string('a', 65)));
        Assert.Throws<InvalidDataException>(() => FxProfile.Parse(Header + "  - x # " + new string('界', 22000)));
        Assert.Throws<InvalidDataException>(() => FxProfile.Read(Profiles, "../daily"));
    }
}

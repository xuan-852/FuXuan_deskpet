using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

public sealed class CharacterPackIntegrationTests
{
    private string _root;
    private string _templates;

    [SetUp]
    public void SetUp()
    {
        string isolated = Environment.GetEnvironmentVariable("FU_XUAN_DATA");
        if (string.IsNullOrEmpty(isolated) || !File.Exists(Path.Combine(isolated, ".test_mode")))
            Assert.Ignore("Requires the isolated build test data root");
        _root = Path.Combine(isolated, "s6-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _templates = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "characters", "templates"));
    }

    [TearDown]
    public void CleanUp()
    {
        if (_root != null && Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Test]
    public void ImportRollbackAndReinstallPreserveMemoryAndSupersedeCachedTemplate()
    {
        var loader = new CharacterPackLoader(_root, new[] { _templates });
        loader.InitializeAndRestore();
        string source = Path.Combine(_templates, "firefly");
        string memory = Path.Combine(_root, "characters", "firefly", "pet_memory.json");
        Directory.CreateDirectory(Path.GetDirectoryName(memory));
        File.WriteAllText(memory, "synthetic");
        var installed = loader.ImportPackFromDirectory(source, false, out var errors);
        Assert.That(installed, Is.Not.Null, string.Join(", ", errors));
        Assert.That(installed.ManifestPath, Is.EqualTo(Path.Combine(_root, "CharacterPacks", "firefly", "character.json")));
        Assert.That(loader.ImportPackFromDirectory(source, false, out errors, true), Is.Null);
        Assert.That(File.Exists(installed.ManifestPath), Is.True);
        Assert.That(loader.ImportPackFromDirectory(source, false, out errors), Is.Not.Null);
        Assert.That(File.ReadAllText(memory), Is.EqualTo("synthetic"));
        loader.SyncFromBridge("firefly", 2);
        Assert.That(loader.ActiveEntry.ManifestPath, Is.EqualTo(installed.ManifestPath));
        Assert.That(CharacterRigAdaptation.FromEntry(loader.ActiveEntry).HeightMeters, Is.EqualTo(1.65f).Within(.001f));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string link, string existing, IntPtr unused);

    // Mirrors scripts/test/role_pack_firefly_e2e.cjs --pmx-only. The small
    // model header exercises installation; it is not a renderable PMX.
    [Test]
    public void PmxTextureImportIsBoundedAndPreservesPathsAndManifest()
    {
        var loader = new CharacterPackLoader(_root);
        var source = Path.Combine(_root, "source");
        var model = Path.Combine(source, "model");
        var installed = Path.Combine(_root, "CharacterPacks", "firefly");
        var original = Path.Combine(source, "character.json");
        var manifest = Newtonsoft.Json.Linq.JObject.Parse(
            File.ReadAllText(Path.Combine(_templates, "firefly", "character.json")));
        void WriteManifest(string format, string name, byte[] bytes)
        {
            var file = Path.Combine(model, name);
            File.WriteAllBytes(file, bytes);
            manifest["model"]["format"] = format;
            manifest["model"]["assetlessTemplate"] = false;
            manifest["model"]["relativePath"] = "model/" + name;
            manifest["model"]["sha256"] = CharacterPackLoader.ComputeSha256Hex(file);
            File.WriteAllText(original, manifest.ToString(Newtonsoft.Json.Formatting.None) + "\n");
        }
        void Reject(string reason)
        {
            Assert.IsNull(loader.ImportPackFromDirectory(source, true, out var problems));
            StringAssert.Contains(reason, string.Join(", ", problems));
            Assert.AreEqual("left", File.ReadAllText(Path.Combine(installed, "model/甲/face.png")));
        }
        Directory.CreateDirectory(Path.Combine(model, "甲"));
        Directory.CreateDirectory(Path.Combine(model, "乙"));
        File.WriteAllText(Path.Combine(model, "甲/face.png"), "left");
        File.WriteAllText(Path.Combine(model, "乙/face.png"), "right");
        File.WriteAllText(Path.Combine(model, "乙/ignore.js"), "not a texture");
        WriteManifest("pmx_imported", "firefly.pmx", System.Text.Encoding.ASCII.GetBytes("PMX     "));
        var srcTexture = Path.Combine(model, "乙/face.png");
        File.SetAttributes(srcTexture, File.GetAttributes(srcTexture) | FileAttributes.ReadOnly);
        try
        {
            var previous = loader.ImportPackFromDirectory(source, true, out var reasons);
            Assert.IsNotNull(previous, string.Join(", ", reasons));
            Assert.AreNotEqual(0, (int)(File.GetAttributes(srcTexture) & FileAttributes.ReadOnly));
            Assert.AreEqual(0, (int)(File.GetAttributes(Path.Combine(installed, "model/乙/face.png")) & FileAttributes.ReadOnly));
        }
        finally
        {
            File.SetAttributes(srcTexture, File.GetAttributes(srcTexture) & ~FileAttributes.ReadOnly);
        }
        var result = loader.ImportPackFromDirectory(source, true, out var errors);
        Assert.IsNotNull(result, string.Join(", ", errors));
        CollectionAssert.AreEqual(File.ReadAllBytes(original), File.ReadAllBytes(result.ManifestPath));
        Assert.AreEqual("left", File.ReadAllText(Path.Combine(installed, "model/甲/face.png")));
        Assert.AreEqual("right", File.ReadAllText(Path.Combine(installed, "model/乙/face.png")));
        Assert.IsFalse(File.Exists(Path.Combine(installed, "model/乙/ignore.js")));

        // An older installer may already have persisted read-only flags.
        var oldTexture = Path.Combine(installed, "model/乙/face.png");
        File.SetAttributes(oldTexture, File.GetAttributes(oldTexture) | FileAttributes.ReadOnly);
        File.WriteAllText(Path.Combine(model, "乙/face.png"), "upgraded");
        try
        {
            result = loader.ImportPackFromDirectory(source, true, out errors);
            Assert.IsNotNull(result, string.Join(", ", errors));
            Assert.AreEqual("upgraded", File.ReadAllText(oldTexture));
        }
        finally
        {
            foreach (var file in Directory.GetFiles(_root, "face.png", SearchOption.AllDirectories))
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }

        File.WriteAllText(Path.Combine(model, "甲/face.png"), "changed");
        for (int i = 1; i <= 5; i++)
            using (var file = File.Create(Path.Combine(model, i + ".png")))
                file.SetLength(53L * 1024 * 1024);
        Reject("PMX texture budget");
        for (int i = 1; i <= 5; i++) File.Delete(Path.Combine(model, i + ".png"));
        Directory.CreateDirectory(Path.Combine(model, "d/2/3/4/5/6/7/8/9"));
        Reject("PMX texture depth");
        Directory.Delete(Path.Combine(model, "d"), true);
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            var outside = Path.Combine(_root, "foreign.png");
            var link = Path.Combine(model, "hardlink.png");
            File.WriteAllText(outside, "outside");
            Assert.IsTrue(CreateHardLink(link, outside, IntPtr.Zero));
            Reject("PMX link");
            File.Delete(link);
        }
        WriteManifest("vrm1", "firefly.vrm", new byte[] { 0x67, 0x6c, 0x54, 0x46, 2, 0, 0, 0, 12, 0, 0, 0 });
        result = loader.ImportPackFromDirectory(source, true, out errors);
        Assert.IsNotNull(result, string.Join(", ", errors));
        Assert.IsFalse(File.Exists(Path.Combine(installed, "model/甲/face.png")));
    }

    [Test]
    public void RestartRestoresBridgeEpochAndRejectsLateRoleWithoutWritingBack()
    {
        string state = Path.Combine(_root, "active_character.json");
        const string json = "{\"activePackId\":\"firefly\",\"characterEpoch\":7}";
        File.WriteAllText(state, json);
        var loader = new CharacterPackLoader(_root, new[] { _templates });
        loader.InitializeAndRestore();
        Assert.That(loader.ActivePackId, Is.EqualTo("firefly"));
        Assert.That(loader.CharacterEpoch, Is.EqualTo(7));
        int switches = 0;
        loader.OnCharacterSwitched += (sender, args) => switches++;
        loader.SyncFromBridge("fuxuan", 6);
        Assert.That(loader.ActivePackId, Is.EqualTo("firefly"));
        loader.SyncFromBridge("fuxuan", 8);
        loader.SyncFromBridge("fuxuan", 8);
        Assert.That(loader.ActivePackId, Is.EqualTo("fuxuan"));
        Assert.That(switches, Is.EqualTo(1));
        Assert.That(File.ReadAllText(state), Is.EqualTo(json));
    }

    [Test]
    public void FireflyDoesNotInheritDefaultSpeechOrTriggeredLore()
    {
        var saved = CharacterPackLoader.Shared;
        var previous = Environment.GetEnvironmentVariable("FU_XUAN_LOCAL_PROMPT_VARIANT");
        try
        {
            Environment.SetEnvironmentVariable("FU_XUAN_LOCAL_PROMPT_VARIANT", null);
            var loader = new CharacterPackLoader(_root, new[] { _templates });
            loader.InitializeAndRestore();
            CharacterPackLoader.ResetSharedForTests(loader);
            loader.SyncFromBridge("firefly", 2);
            var prompt = LocalRoleplayPromptBuilder.Build("", "", "景元最近在做什么？");
            StringAssert.Contains("流萤", prompt);
            StringAssert.DoesNotContain("本座", prompt);
            StringAssert.DoesNotContain("景元是罗浮将军", prompt);
            loader.SyncFromBridge("fuxuan", 3);
            prompt = LocalRoleplayPromptBuilder.Build("", "", "景元最近在做什么？");
            StringAssert.Contains("景元是罗浮将军", prompt);
            StringAssert.DoesNotContain("流萤", prompt);
        }
        finally
        {
            CharacterPackLoader.ResetSharedForTests(saved);
            Environment.SetEnvironmentVariable("FU_XUAN_LOCAL_PROMPT_VARIANT", previous);
        }
    }

    [Test]
    public void DefaultLongTermMemoryMatchesBridgeAndImportedAssetsAreSeparate()
    {
        Assert.That(DataPathConfig.ResolveCharacterDataFile("pet_memory.json", "fuxuan"),
            Is.EqualTo(Path.Combine(DataPathConfig.DataRoot, "pet_memory.json")));
        Assert.That(DataPathConfig.ResolveCharacterDataFile("pet_memory.json", "firefly"),
            Is.EqualTo(Path.Combine(DataPathConfig.DataRoot, "characters", "firefly", "pet_memory.json")));
        Assert.That(string.Equals(DataPathConfig.CharactersRootDir, Path.Combine(DataPathConfig.DataRoot, "characters"),
            StringComparison.OrdinalIgnoreCase), Is.False);
    }
}

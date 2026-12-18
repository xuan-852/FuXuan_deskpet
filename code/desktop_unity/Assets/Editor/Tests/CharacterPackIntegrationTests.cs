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

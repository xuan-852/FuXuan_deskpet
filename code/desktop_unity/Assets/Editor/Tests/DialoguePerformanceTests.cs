using FuXuanPet.Core.M1;
using FuXuanPet.Core.M2;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public sealed class DialoguePerformanceTests
{
    private ExpressionProfile _profile;

    [SetUp]
    public void SetUp() => _profile = ScriptableObject.CreateInstance<ExpressionProfile>();

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_profile);

    [TestCase("，")]
    [TestCase("。")]
    [TestCase("？")]
    [TestCase("！")]
    [TestCase("……")]
    [TestCase("...")]
    public void PunctuationClosesMouthDuringVisiblePause(string punctuation)
    {
        var dialogue = new DialoguePerformance(_profile);
        string pause = "我" + punctuation;
        dialogue.Start(pause + "在听");
        AdvanceUntilText(dialogue, "我");
        dialogue.Step(.06f);
        Assert.That(TotalMouth(dialogue), Is.GreaterThan(20f));
        AdvanceUntilText(dialogue, pause);
        Assert.That(dialogue.MouthQuiet, Is.True);
        dialogue.Step(.26f);
        Assert.That(dialogue.VisibleText, Is.EqualTo(pause));
        Assert.That(TotalMouth(dialogue), Is.Zero);
    }

    [Test]
    public void LastCharacterReleasesMouthWhileBubbleHolds()
    {
        var dialogue = new DialoguePerformance(_profile);
        dialogue.Start("我听着");
        AdvanceUntilText(dialogue, "我听着");
        Assert.That(dialogue.FinishedText, Is.True);
        Assert.That(dialogue.MouthQuiet, Is.True);
        dialogue.Step(.28f);
        Assert.That(TotalMouth(dialogue), Is.Zero);
        Assert.That(dialogue.Opacity, Is.GreaterThan(.9f));
        Assert.That(dialogue.VisibleText, Is.EqualTo("我听着"));
    }

    [Test]
    public void RecallReplacesPendingCharactersAndGrabFadesEveryChannel()
    {
        var dialogue = new DialoguePerformance(_profile);
        dialogue.Start("我方才在看那边");
        AdvanceUntilText(dialogue, "我方");
        dialogue.Step(.055f);
        Assert.That(TotalMouth(dialogue), Is.GreaterThan(20f));

        float opacity = dialogue.Opacity;
        dialogue.Start("欸，我听着");
        Assert.That(dialogue.VisibleText, Is.Empty);
        Assert.That(dialogue.MouthQuiet, Is.True);
        Assert.That(dialogue.Opacity, Is.EqualTo(opacity));
        AdvanceUntilText(dialogue, "欸，我");
        dialogue.Cancel();
        Assert.That(dialogue.MouthQuiet, Is.True);
        dialogue.Step(.56f);
        Assert.That(TotalMouth(dialogue), Is.Zero);
        Assert.That(dialogue.Face.Brow + dialogue.Face.Wide + dialogue.Face.Squint, Is.Zero);
        Assert.That(dialogue.Active, Is.False);
        Assert.That(dialogue.VisibleText, Is.Empty);
    }

    [Test]
    public void CanonicalMappingResolvesAnAssetDefinedShapeOnAnotherRig()
    {
        var go = new GameObject("fixture", typeof(SkinnedMeshRenderer));
        var skin = go.GetComponent<SkinnedMeshRenderer>();
        var mesh = new Mesh { vertices = new Vector3[3] };
        skin.sharedMesh = mesh;
        var rig = ScriptableObject.CreateInstance<CharacterRigProfile>();
        try
        {
            mesh.AddBlendShapeFrame("custom_lips_fixture", 100f, new Vector3[3], null, null);
            var serialized = new SerializedObject(rig);
            SerializedProperty mappings = serialized.FindProperty("expressions");
            mappings.arraySize = 1;
            SerializedProperty entry = mappings.GetArrayElementAtIndex(0);
            entry.FindPropertyRelative("channel").enumValueIndex = (int)CanonicalExpression.MouthO;
            entry.FindPropertyRelative("shape").stringValue = "custom_lips_fixture";
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(rig.ResolveExpression(skin, CanonicalExpression.MouthO), Is.EqualTo(0));
            Assert.That(rig.ResolveExpression(skin, CanonicalExpression.MouthA), Is.EqualTo(-1));
        }
        finally
        {
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(rig);
        }
    }

    [Test]
    public void DefaultProfileLoadsConfiguredVisemesAndPhrases()
    {
        var asset = Resources.Load<ExpressionProfile>("M2/ExpressionProfile");
        Assert.That(asset, Is.Not.Null);
        Assert.That(asset.mouthChannels, Is.EqualTo(_profile.mouthChannels));
        Assert.That(asset.localLines.Length, Is.GreaterThanOrEqualTo(2));
    }

    private static void AdvanceUntilText(DialoguePerformance dialogue, string expected)
    {
        for (int i = 0; i < 600 && dialogue.VisibleText != expected; i++)
            dialogue.Step(.01f);
        Assert.That(dialogue.VisibleText, Is.EqualTo(expected));
    }

    private static float TotalMouth(DialoguePerformance dialogue)
    {
        float amount = 0f;
        for (int slot = (int)CanonicalExpression.MouthA; slot <= (int)CanonicalExpression.MouthO; slot++)
            amount += dialogue.MouthWeight((CanonicalExpression)slot);
        return amount;
    }
}

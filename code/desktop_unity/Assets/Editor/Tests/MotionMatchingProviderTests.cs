using System;
using System.IO;
using System.Text;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public class MotionMatchingProviderTests
{
    private const float Step = 1f / 60f;
    private MotionBrainProfile _profile;

    [SetUp]
    public void SetUp() => _profile = ScriptableObject.CreateInstance<MotionBrainProfile>();

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_profile);

    [Test]
    public void SearchUsesDeterministicFrameOrderAndIntentMask()
    {
        MotionDatabase library = Fixture();
        var query = new float[MotionDatabase.Dimensions];
        var weights = new float[MotionDatabase.Dimensions];
        Array.Fill(weights, 1f);
        Assert.That(library.Find(query, weights, MotionKind.Left | MotionKind.Right, 20), Is.EqualTo(2));
        Assert.That(library.Find(query, weights, MotionKind.Start, 20), Is.EqualTo(4));
        Assert.That(library.Find(query, weights, 0, 20), Is.EqualTo(-1));
    }

    [Test]
    public void UserControlRejectsStaleIntentAndSettlesFacingFront()
    {
        var body = new BodyControl();
        var provider = new MotionMatchingProvider(Fixture(), _profile);
        Assert.That(provider.Submit(new LocomotionIntent(Vector3.right * .44f, 58f, 0)), Is.True);
        for (int i = 0; i < 140; i++) provider.Advance(Step);
        Assert.That(provider.Velocity.magnitude, Is.GreaterThan(.25f));
        Assert.That(provider.Facing, Is.GreaterThan(40f));

        Assert.That(body.TryTakeControl(ControlAuthority.UserDirectCall), Is.True);
        provider.ObserveControl(body.Current);
        Assert.That(provider.Submit(new LocomotionIntent(Vector3.left, -50f, 0)), Is.False);
        Assert.That(provider.Submit(new LocomotionIntent(Vector3.left, -50f, body.Current.Epoch)), Is.False);
        provider.Advance(Step);
        Assert.That(provider.Current.ControlEpoch, Is.EqualTo(body.Current.Epoch));
        Assert.That(provider.CurrentKind, Is.EqualTo(MotionKind.Stop));
        Assert.That(provider.Velocity.magnitude, Is.GreaterThan(.25f));
        for (int i = 0; i < 250; i++) provider.Advance(Step);
        Assert.That(provider.Settled, Is.True);
        Assert.That(provider.Velocity.magnitude, Is.LessThan(.02f));
        Assert.That(provider.Facing, Is.EqualTo(0f).Within(.7f));
    }

    [Test]
    public void ActionChunkSupportsPoseSeedingAndInertialTransitions()
    {
        var source = new MotionMatchingProvider(Fixture(), _profile);
        var replacement = new MotionMatchingProvider(Fixture(), _profile);
        ActionChunk chunk = source.Current;
        Assert.That(source.Submit(new LocomotionIntent(Vector3.forward * .4f, 0f, 0)), Is.True);
        source.Advance(Step);
        Assert.That(Quaternion.Angle(Quaternion.identity, chunk.Rotations[0]), Is.LessThan(.02f));
        for (int i = 0; i < 36; i++) source.Advance(Step);
        Assert.That(source.Current, Is.SameAs(chunk));
        Assert.That(source.Current.Bones, Is.EqualTo(new[] { HumanBodyBones.Hips }));
        replacement.Seed(source.Current, source.Facing);
        Assert.That(Quaternion.Angle(replacement.Current.Rotations[0], chunk.Rotations[0]), Is.LessThan(.02f));
        Assert.That(replacement.Current.Hips, Is.EqualTo(chunk.Hips));
        Assert.That(replacement.Current.Translation, Is.EqualTo(Vector3.zero));
    }

    [Test]
    public void MasksOutFacialAndAccessoryChannels()
    {
        Assert.That(() => Fixture("LeftEye"), Throws.TypeOf<InvalidDataException>());
        Assert.That(() => Fixture("Hair"), Throws.TypeOf<InvalidDataException>());
        Assert.That(_profile.enableMotionMatching, Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DesktopAssetSelectsConfiguredSource(bool enabled)
    {
        var asset = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
        Assert.That(asset.enableMotionMatching, Is.True);
        var options = Object.Instantiate(asset);
        var prefab = Resources.Load<GameObject>("FuXuan_Official");
        var model = Object.Instantiate(prefab);
        try
        {
            options.enableMotionMatching = enabled;
            var bridge = new ActionChunkBridge(model.GetComponentInChildren<Animator>(),
                Resources.Load<FuXuanPet.Core.M1.CharacterRigProfile>("M1/CharacterRigProfile"), options);
            Assert.That(bridge.TryEnableConfigured(0), Is.EqualTo(enabled));
            Assert.That(bridge.Source is MotionMatchingProvider, Is.EqualTo(enabled));
        }
        finally { Object.DestroyImmediate(model); Object.DestroyImmediate(options); }
    }

    private static MotionDatabase Fixture(string bone = "Hips")
    {
        const int frames = 6;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0x4432344d);
        writer.Write(1);
        writer.Write(60);
        writer.Write(frames);
        writer.Write(1);
        writer.Write(MotionDatabase.Dimensions);
        writer.Write((ushort)bone.Length);
        writer.Write(Encoding.ASCII.GetBytes(bone));
        for (int i = 0; i < MotionDatabase.Dimensions; i++) writer.Write(0f);
        for (int i = 0; i < MotionDatabase.Dimensions; i++) writer.Write(1f);
        for (int i = 0; i < frames; i++) writer.Write(i);
        for (int i = 0; i < frames; i++) writer.Write(1 << i);
        for (int i = 0; i < frames; i++) writer.Write((byte)(i == 0 ? 3 : 1));
        for (int i = 0; i < frames * MotionDatabase.Dimensions; i++) writer.Write(0f);
        for (int i = 0; i < frames; i++)
        {
            Quaternion q = Quaternion.Euler(i == 0 ? 0f : 28f, 0, 0);
            writer.Write(q.x);
            writer.Write(q.y);
            writer.Write(q.z);
            writer.Write(q.w);
        }
        for (int i = 0; i < frames * 6; i++) writer.Write(0f);
        for (int i = 0; i < frames; i++)
        {
            writer.Write(i);
            writer.Write(i + 1 < frames ? i + 1 : -1);
            writer.Write(-1);
            writer.Write(0);
            writer.Write((1 << frames) - (1 << i));
        }
        return MotionDatabase.Load(stream.ToArray());
    }
}

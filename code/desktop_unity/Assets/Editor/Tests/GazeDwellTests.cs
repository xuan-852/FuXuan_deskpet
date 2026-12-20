using System.Reflection;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.Perception;
using FuXuanPet.Core.M2;
using NUnit.Framework;
using UnityEngine;

public sealed class GazeDwellTests
{
    private GazeDwell dwell;
    private void Sample(double time, bool head = true, bool follows = true)
    {
        dwell.Commit(time, Vector2.right, Vector2.right * 11, head ? Vector2.right * 12 : Vector2.zero, follows);
    }

    [SetUp] public void Reset() => dwell = default;

    [Test]
    public void RequestsAndRepeatedFrameAreNotProgress()
    {
        Assert.IsFalse(dwell.TryConsume(0));
        Sample(0); Sample(0); Sample(.11);
        Assert.IsFalse(dwell.TryConsume(.11));
    }

    [Test]
    public void OnlyOneReceiptUntilRetarget()
    {
        Sample(0); Sample(.06); Sample(.11);
        Assert.IsTrue(dwell.TryConsume(.14));
        Sample(.2); Sample(.26); Sample(.31);
        Assert.IsFalse(dwell.TryConsume(.31));
        dwell = default;
        Sample(.37);
        Assert.IsFalse(dwell.TryConsume(.37));
    }

    [Test]
    public void LosingDirectionOrAuthorityInvalidatesTheStreak()
    {
        Sample(0); Sample(.06);
        dwell.Commit(.08, Vector2.right, Vector2.left * 11, Vector2.right * 12, true);
        Sample(.11); Sample(.17);
        Assert.IsFalse(dwell.TryConsume(.18));
        dwell = default;
        Sample(.22);
        Assert.IsFalse(dwell.TryConsume(.22));
    }

    [Test]
    public void AnEyeOnlyGlanceDoesNotRequireHeadMotion()
    {
        Sample(0, false); Sample(.06, false); Sample(.11, false);
        Assert.IsFalse(dwell.TryConsume(.12));
        Sample(.2, false, false); Sample(.26, false, false); Sample(.31, false, false);
        Assert.IsTrue(dwell.TryConsume(.32));
    }

    [Test]
    public void NoCreditAcrossStallsOrFromStaleFrames()
    {
        Sample(0); Sample(.06); Sample(.3);
        Assert.IsFalse(dwell.TryConsume(.31));
        Sample(.36); Sample(.41);
        Assert.IsFalse(dwell.TryConsume(.6));
    }

    [TestCase("valid", true)]
    [TestCase("offered-only", false)]
    [TestCase("preempted", false)]
    [TestCase("dragged", false)]
    [TestCase("privacy", false)]
    [TestCase("typing", false)]
    [TestCase("retargeted", false)]
    public void RendererChecksAuthorityAndContextAgainAtConsumption(string change, bool allowed)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var host = new GameObject("ambient receipt");
        host.SetActive(false);
        var profile = ScriptableObject.CreateInstance<ScreenPerceptionProfile>();
        try
        {
            var renderer = host.AddComponent<Model3DRenderer>();
            var pet = host.AddComponent<DesktopPet>();
            var type = typeof(Model3DRenderer);
            void Set(string name, object value) => type.GetField(name, flags).SetValue(renderer, value);
            void Begin() => type.GetMethod("BeginAmbientDwell", flags).Invoke(renderer, new object[] { true });

            pet.onGround = true;
            Set("_pet", pet);
            Set("_overlayOwnerActive", true);
            Set("_bodyPoseCommit", host.AddComponent<BodyPoseCommit>());
            var attention = new ScreenAttention(profile, _ => { }, 2);
            double now = Time.realtimeSinceStartupAsDouble;
            var hit = new ScreenHotspot(new Vector2(50, 30), .8f, now, now + 2);
            Assert.IsTrue(attention.Offer(hit, new StagePoint(Vector3.forward, 1), 1, now,
                Vector2.zero, Vector2.zero, 0, ambient: true));
            Set("_screenAttention", attention);
            Set("_ambientObserving", true);
            Begin();
            if (change != "offered-only")
            {
                Sample(now - .11); Sample(now - .055); Sample(now);
                Set("_ambientDwell", dwell);
            }
            if (change == "retargeted") Begin();
            if (change == "preempted") attention.Call(now, "test");
            if (change == "dragged") pet.isDragging = true;
            var geometry = new DesktopGeometry(new DesktopRect(0, 0, 1920, 1080), 1920, 1080);
            var world = new WorldStateSnapshot(System.DateTime.UtcNow, change == "privacy",
                ApertureMode.Companion, null, System.Array.Empty<VisibleDesktopWindow>(), default,
                new InputRhythm(100, 200, 0, 0, change == "typing" ? 2 : 0, false, false),
                System.Array.Empty<RadarHotspot>(), geometry, false);
            bool Consume() => (bool)type.GetMethod("ConsumeAmbientDwell", flags)
                .Invoke(renderer, new object[] { world });
            Assert.AreEqual(allowed, Consume());
            Assert.IsFalse(Consume());
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(profile);
        }
    }
}

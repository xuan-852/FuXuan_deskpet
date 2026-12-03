using System;
using System.Linq;
using System.Text;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.Perception;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

public sealed class DesktopPerceptionTests
{
    private static readonly DesktopRect Grid = new DesktopRect(0, 0, ChangeRadar.Width, ChangeRadar.Height);
    private static readonly DesktopRect[] NoMasks = Array.Empty<DesktopRect>();

    [Test]
    public void PhysicalGeometryConvertsMixedDpiAndNegativeMonitorOriginsWithoutWrapping()
    {
        var geometry = new DesktopGeometry(new DesktopRect(-2560, -180, 0, 1260), 1707, 960);
        var rect = new DesktopRect(-1960, -30, -1360, 420);
        var stage = geometry.ToStage(rect);
        Assert.That(stage, Is.EqualTo(new DesktopRect(400, 100, 800, 400)));
        Assert.That(geometry.ToPhysical(stage), Is.EqualTo(rect));
        Assert.That(geometry.TryStageCenter(new DesktopRect(100, 50, 900, 900), out _, out _), Is.False);
        Assert.That(geometry.TryStageCenter(new DesktopRect(-50, 10, 60, 50), out int x, out int y), Is.True);
        Assert.That(x, Is.InRange(0, 1706));
        Assert.That(y, Is.InRange(0, 959));
    }

    [Test]
    public void MovingCharacterAndBubbleCannotGenerateAnEchoAcrossConsecutiveFrames()
    {
        var radar = new ChangeRadar();
        var character = new DesktopRect(30, 40, 60, 62);
        var bubble = new DesktopRect(34, 18, 71, 36);
        var moved = new DesktopRect(50, 40, 80, 62);
        var movedBubble = new DesktopRect(54, 18, 91, 36);
        Assert.That(radar.Compare(Paint(character, bubble), Grid, new[] { character, bubble }, 0), Is.Empty);
        Assert.That(radar.Compare(Paint(moved, movedBubble), Grid, new[] { moved, movedBubble }, .5), Is.Empty);
        Assert.That(radar.Compare(Paint(), Grid, NoMasks, 1), Is.Empty);
        var outside = new DesktopRect(104, 25, 130, 44);
        RadarHotspot change = radar.Compare(Paint(outside), Grid, NoMasks, 1.5).Single();
        Assert.That(change.Region, Is.EqualTo(outside));
        Assert.That(change.Transition, Is.EqualTo(RadarTransition.Appeared));
        Assert.That(change.AreaRatio, Is.EqualTo(26d * 19d / ChangeRadar.PixelCount).Within(.00001));
    }

    [Test]
    public void ChangesBelowOnePercentAreSilentAndExactlyOnePercentIsEligible()
    {
        var radar = new ChangeRadar();
        radar.Compare(Paint(), Grid, NoMasks, 0);
        Assert.That(radar.Compare(Paint(new DesktopRect(10, 10, 25, 20)), Grid, NoMasks, .5), Is.Empty);
        radar.Compare(Paint(), Grid, NoMasks, 1);
        Assert.That(radar.Compare(Paint(new DesktopRect(50, 20, 66, 30)), Grid, NoMasks, 1.5).Single().AreaRatio,
            Is.EqualTo(.01));
    }

    [Test]
    public void FourSecondsOfRecurringMotionProducesOneHabituationTransitionAndRearmsAfterQuiet()
    {
        var radar = new ChangeRadar();
        var video = new DesktopRect(40, 25, 88, 58);
        radar.Compare(Paint(), Grid, NoMasks, 0);
        Assert.That(radar.Compare(Paint(video), Grid, NoMasks, .5).Single().Transition, Is.EqualTo(RadarTransition.Appeared));
        for (int tick = 2; tick <= 16; tick++)
        {
            RadarHotspot[] events = radar.Compare(tick % 2 == 0 ? Paint() : Paint(video), Grid, NoMasks, tick * .5);
            if (tick == 9) Assert.That(events.Single().Transition, Is.EqualTo(RadarTransition.Habituated));
            else Assert.That(events, Is.Empty, $"tick={tick}");
        }
        radar.ForgetQuiet(10);
        Assert.That(radar.Compare(Paint(video), Grid, NoMasks, 10.5).Single().Transition, Is.EqualTo(RadarTransition.Appeared));
    }

    [TestCase("1Password.exe", "account")]
    [TestCase("KeePassXC", "notes")]
    [TestCase("msedge", "InPrivate window")]
    [TestCase("chrome", "网上银行")]
    [TestCase("msedge", "Bank of America")]
    [TestCase("chrome", "Payment Checkout")]
    [TestCase("WeChat", "File transfer")]
    [TestCase("chrome", "Private chat")]
    public void SensitiveMetadataClosesRadarAndSerializesOnlyProtectedMarker(string process, string title)
    {
        Assert.That(PerceptionPrivacy.IsSensitive(process, title), Is.True);
        var aperture = new AttentionAperture();
        aperture.RequestCuriosity(1, 2);
        Assert.That(aperture.AllowsRadar(true, true, false), Is.False);
        WorldStateSnapshot snapshot = Snapshot(true, new ForegroundApp(process, title));
        Assert.That(snapshot.ForegroundApp, Is.Null);
        Assert.That(snapshot.VisibleWindows, Is.Empty);
        Assert.That(snapshot.RadarHotspots, Is.Empty);
        CollectionAssert.AreEquivalent(new[] { "schemaVersion", "timestampUtc", "privacyProtected" },
            JObject.Parse(snapshot.Serialize()).Properties().Select(p => p.Name));
    }

    [Test]
    public void SnapshotIsImmutableAndKeepsUtf8WithinConservativeTokenCeiling()
    {
        var app = new ForegroundApp("ordinary-browser", string.Concat(Enumerable.Repeat("符玄😀\\\n", 60)));
        WorldStateSnapshot snapshot = Snapshot(false, app);
        string json = snapshot.Serialize();
        var row = JObject.Parse(json);
        Assert.That(Encoding.UTF8.GetByteCount(json), Is.LessThanOrEqualTo(WorldStateSnapshot.MaxWireBytes));
        Assert.That(row.Value<int>("schemaVersion"), Is.EqualTo(1));
        Assert.That(row["inputRhythm"].Count(), Is.EqualTo(7));
        Assert.That(row["radarHotspots"].Count(), Is.GreaterThan(0));
        Assert.That(snapshot.VisibleWindows.Count, Is.EqualTo(5));
        Assert.That(snapshot.FocusRoiSummary, Is.Null);
        Assert.That(PerceptionPrivacy.IsSensitive("code", "Program.cs – Desktop Pet"), Is.False);
    }

    [Test]
    public void ApertureExpiresAndAssistantRequiresExplicitTransition()
    {
        var aperture = new AttentionAperture();
        Assert.That(aperture.Mode, Is.EqualTo(ApertureMode.Companion));
        Assert.That(aperture.AllowsRadar(false, false, false), Is.False);
        aperture.RequestCuriosity(2, 1);
        Assert.That(aperture.Mode, Is.EqualTo(ApertureMode.Curious));
        Assert.That(aperture.AllowsRadar(true, false, false), Is.True);
        aperture.Advance(3);
        Assert.That(aperture.Mode, Is.EqualTo(ApertureMode.Companion));
        aperture.RequestAssistant(4, 2);
        aperture.RequestCuriosity(5, 3);
        Assert.That(aperture.Mode, Is.EqualTo(ApertureMode.Assistant));
        Assert.That(aperture.AllowsRadar(true, false, false), Is.False);
        aperture.Advance(6);
        Assert.That(aperture.Mode, Is.EqualTo(ApertureMode.Companion));
    }

    [TestCase(false, 5, .05, false, true)]
    [TestCase(true, 3, .05, false, true)]
    [TestCase(true, 5, .92, false, true)]
    [TestCase(true, 5, .2, true, true)]
    [TestCase(true, 5, .2, false, false)]
    public void HostActivityCanPauseRadar(bool unlocked, int shellState, double cpu, bool fullscreen, bool pause)
        => Assert.That(HostRadarGate.ShouldPause(unlocked, shellState, cpu, fullscreen), Is.EqualTo(pause));

    [Test]
    public void InputRhythmCountsActivityAndClipboardSequenceWithoutAnyInputContent()
    {
        var meter = new InputRhythmMeter();
        meter.Update(0, -100, 20, false, 1, 4);
        for (uint i = 1; i <= 4; i++) meter.Update(i * .125, -100, 20, false, i + 1, 4);
        InputRhythm active = meter.Update(.625, -90, 20, false, 6, 5);
        Assert.That(active.InFlow, Is.True);
        Assert.That(active.KeyboardPerSecond, Is.EqualTo(4));
        Assert.That(active.MousePerSecond, Is.EqualTo(1));
        Assert.That(active.ClipboardChanged, Is.True);
        InputRhythm idle = meter.Update(2, -90, 20, false, 6, 5);
        Assert.That(idle.InFlow, Is.False);
        Assert.That(idle.DwellMs, Is.GreaterThan(1000));
        Assert.That(idle.ClipboardChanged, Is.False);
    }

    [Test]
    public void AmbientHotspotOffersEyesOrHeadThroughExistingUserPreemption()
    {
        var profile = ScriptableObject.CreateInstance<ScreenPerceptionProfile>();
        try
        {
            profile.observationWeights = new Vector3(.01f, .1f, 100f);
            profile.randomTemperature = 0;
            var attention = new ScreenAttention(profile, _ => { }, 2);
            var hit = new ScreenHotspot(new Vector2(50, 30), .8f, 1, 3);
            Assert.That(attention.Offer(hit, new StagePoint(Vector3.forward, 1), 1, 1,
                Vector2.zero, Vector2.zero, 0, ambient: true), Is.True);
            Assert.That(attention.Mode, Is.EqualTo(ObservationMode.TurnHead));
            Assert.That(attention.PinsFeet, Is.False);
            Assert.That(attention.Call(1.2, "local shortcut"), Is.True);
            Assert.That(attention.CurrentControl.Epoch, Is.EqualTo(1));
            Assert.That(attention.Observing, Is.False);
        }
        finally { UnityEngine.Object.DestroyImmediate(profile); }
    }

    private static WorldStateSnapshot Snapshot(bool privacy, ForegroundApp app)
    {
        var geo = new DesktopGeometry(new DesktopRect(-10240, -5760, 0, 0), 2048, 1152);
        var windows = Enumerable.Range(0, 8).Select(i => new VisibleDesktopWindow(
            new DesktopRect(-4000 + i, -3020 + i, 6700 + i, 8020 + i), geo)).ToArray();
        var hits = new[] { new RadarHotspot(long.MaxValue, new DesktopRect(-882, -591, 789, 283), .54,
            RadarTransition.Appeared, 1) };
        var snapshot = new WorldStateSnapshot(DateTime.UtcNow, privacy, ApertureMode.Curious, app, windows,
            new DesktopRect(0, 1530, 2560, 1600), new InputRhythm(-7781, 2829, 200, 3, 2, true, false), hits, geo, false);
        windows[0] = default;
        if (!privacy) Assert.That(snapshot.VisibleWindows[0].Physical.Valid, Is.True);
        return snapshot;
    }

    private static byte[] Paint(params DesktopRect[] boxes)
    {
        var gray = new byte[ChangeRadar.PixelCount];
        foreach (var box in boxes)
            for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++) gray[y * ChangeRadar.Width + x] = 230;
        return gray;
    }
}

#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Perception;
using NUnit.Framework;

public sealed class LifeWindowMotionTests
{
    static readonly DesktopGeometry Screen = new DesktopGeometry(new DesktopRect(0, 0, 2560, 1600), 64, 36);
    static readonly VisibleDesktopWindow Back = new VisibleDesktopWindow(Screen.PhysicalStage, Screen);
    static VisibleDesktopWindow Box(int x, int y = 440) =>
        new VisibleDesktopWindow(new DesktopRect(x, y, x + 140, y + 95), Screen);

    static LifeWindowPulse Read(M15DesktopSense sensor, double t, params VisibleDesktopWindow[] windows)
    {
        var pointer = sensor.TestSample(t, 1, 8, 8, geometry: Screen, windows: windows);
        Assert.Zero(pointer.Strength, "Window motion cannot impersonate a pointer.");
        return sensor.Window;
    }

    [Test]
    public void WinningPulseDoesNotEraseAnotherWindowsMatchedMovement()
    {
        using var sensor = new M15DesktopSense { ObserveWindows = true };
        Read(sensor,0,Box(1280),Back);
        var target=Read(sensor,.25,Box(1280),Box(400),Back);
        Assert.IsTrue(target.Appeared);
        var winner=Read(sensor,.5,Box(520),Box(1520),Back);
        var same=sensor.ContinueWindow(target.X,target.Y,target.Width,target.Height);
        Assert.Greater(winner.X,.5f);
        Assert.AreEqual(3f/64,same.DX,.001f);
        Assert.Less(same.Strength,winner.Strength);
        Read(sensor,.75,Back);
        Assert.Zero(sensor.ContinueWindow(target.X,target.Y,target.Width,target.Height).Strength);
        sensor.ObserveWindows=false;
        Assert.Zero(sensor.ContinueWindow(same.X,same.Y,same.Width,same.Height).Strength);
    }

    [Test]
    public void SmallWindowMotionIsContinuousAcrossReorderingAndStopsInOneSample()
    {
        using var sensor = new M15DesktopSense { ObserveWindows = true };
        Assert.Zero(Read(sensor, 0, Box(400), Back).Strength);
        Assert.Zero(Read(sensor, .25, Back, Box(400)).Strength);
        var pulse = Read(sensor, .5, Box(520), Back);
        Assert.That(pulse.Strength, Is.InRange(.6f, 1f));
        Assert.IsFalse(pulse.Appeared || pulse.Gone);
        Assert.IsTrue(sensor.ContainsWindow(pulse.X,pulse.Y,pulse.Width,pulse.Height));
        Assert.IsFalse(sensor.ContainsWindow(pulse.X,pulse.Y,.9f,.9f));
        Assert.AreEqual(15f / 64, pulse.X, .0001f);
        Assert.AreEqual(11f / 36, pulse.Y, .0001f);
        Assert.AreEqual(3f / 64, pulse.DX, .0001f);
        Assert.Zero(pulse.DY);
        pulse = Read(sensor, .75, Box(720, 618), Back);
        Assert.AreEqual(5f / 64, pulse.DX, .0001f);
        Assert.AreEqual(4f / 36, pulse.DY, .0001f);
        Assert.Less(Read(sensor, 1, Box(560), Back).DX, 0);
        Assert.AreEqual(default(LifeWindowPulse), Read(sensor, 1.25, Box(560), Back));
    }

    [Test]
    public void SlowDragAccumulatesAcrossSamplesWhileSingleCellReboundsCancel()
    {
        using var sensor = new M15DesktopSense { ObserveWindows = true };
        var screen = new DesktopGeometry(new DesktopRect(0, 0, 2557, 1600), 64, 36);
        var back = new VisibleDesktopWindow(screen.PhysicalStage, screen);
        LifeWindowPulse Step(int tick, int left)
        {
            var box = new VisibleDesktopWindow(new DesktopRect(left, 440, left + 140, 535), screen);
            var windows = tick % 2 == 0 ? new[] { box, back } : new[] { back, box };
            sensor.TestSample(.25 * tick, 1, 8, 8, geometry: screen, windows: windows);
            return sensor.Window;
        }

        // 160 px/s at 4 Hz is only one grid cell per sample.
        for (int tick = 0; tick <= 8; ++tick)
        {
            var pulse = Step(tick, 400 + 40 * tick);
            if (tick == 0 || tick % 2 != 0) Assert.Zero(pulse.Strength);
            else
            {
                Assert.Greater(pulse.Strength, 0);
                Assert.AreEqual(2f / 64, pulse.DX, .0001f);
                Assert.AreEqual((12f + tick) / 64, pulse.X, .0001f);
            }
        }
        for (int tick = 9; tick <= 18; ++tick)
            Assert.Zero(Step(tick, 720 - 40 * (tick % 2)).Strength);
        Assert.Zero(Step(19, 680).Strength);
        Assert.AreEqual(-2f / 64, Step(20, 640).DX, .0001f);
        Assert.Zero(Step(21, 640).Strength);
    }

    [Test]
    public void ForegroundAppearanceAndLossOutrankEvictionAtTheListLimit()
    {
        using var sensor = new M15DesktopSense { ObserveWindows = true };
        Read(sensor, 0, Box(800), Box(1200), Box(1600), Box(2000), Back);
        var added = Read(sensor, .25, Box(400), Box(800), Box(1200), Box(1600), Box(2000));
        Assert.IsTrue(added.Appeared);
        var removed = Read(sensor, .5, Box(800), Box(1200), Box(1600), Box(2000), Back);
        Assert.IsTrue(removed.Gone);
        Assert.AreEqual(added.X, removed.X);
        Assert.Zero(removed.DX);
    }

    [Test]
    public void OnlyVisiblePartOfPrimaryStageCreatesATarget()
    {
        using var sensor = new M15DesktopSense { ObserveWindows = true };
        Read(sensor, 0);
        Assert.Zero(Read(sensor, .25, Box(-200)).Strength);
        var clipped = Read(sensor, .5, Box(-60));
        Assert.IsTrue(clipped.Appeared);
        Assert.AreEqual(1f / 64, clipped.X, .0001f);
        Assert.IsTrue(Read(sensor, .75).Gone);
        Assert.Zero(Read(sensor, 1).Strength);
    }

    [Test]
    public void RevocationPrivacyAndDiscontinuitiesClearBothPulseAndBaseline()
    {
        using var sensor = new M15DesktopSense();
        Read(sensor, 0, Box(400));
        Assert.Zero(Read(sensor, .25, Box(520)).Strength);
        sensor.ObserveWindows = true;
        Assert.Zero(Read(sensor, .5, Box(400)).Strength);
        Assert.Greater(Read(sensor, .75, Box(520)).Strength, 0);
        sensor.ObserveWindows = false;
        Assert.AreEqual(default(LifeWindowPulse), sensor.Window);
        sensor.ObserveWindows = true;
        Assert.Zero(Read(sensor, 1, Box(400)).Strength);
        Assert.Greater(Read(sensor, 1.25, Box(520)).Strength, 0);
        sensor.TestSample(1.5, 1, 8, 8, true, Screen, new[] { Box(600) });
        Assert.AreEqual(default(LifeWindowPulse), sensor.Window);
        Assert.Zero(Read(sensor, 1.75, Box(400)).Strength);
        sensor.TestAway(2, 1);
        Assert.Zero(Read(sensor, 2.25, Box(520)).Strength);
        Assert.Zero(Read(sensor, 4, Box(400)).Strength);
        sensor.TestSample(4.25, 1, 8, 8, geometry: Screen, windows: null);
        Assert.Zero(sensor.Window.Strength);
        Assert.Zero(Read(sensor, 4.5, Box(520)).Strength);
        Assert.Greater(Read(sensor, 4.75, Box(400)).Strength, 0);
        sensor.Dispose();
        Assert.AreEqual(default(LifeWindowPulse), sensor.Window);
        Assert.IsFalse(sensor.ObserveWindows);
    }
}
#endif

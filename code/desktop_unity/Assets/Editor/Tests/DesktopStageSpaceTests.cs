using FuXuanPet.Core.M3;
using NUnit.Framework;

public sealed class DesktopStageSpaceTests
{
    [Test]
    public void LogicalEdgesAndDepthUseDesktopCoordinates()
    {
        var stage = new DesktopStageSpace(1000, .10f, .90f, 60, true);
        Assert.That(stage.SideOf(99), Is.EqualTo(StageSide.Left));
        Assert.That(stage.SideOf(100), Is.EqualTo(StageSide.Inside));
        Assert.That(stage.SideOf(899), Is.EqualTo(StageSide.Inside));
        Assert.That(stage.SideOf(900), Is.EqualTo(StageSide.Right));
        Assert.That(stage.OutsideGoal(StageSide.Left), Is.EqualTo(40));
        Assert.That(stage.OutsideGoal(StageSide.Right), Is.EqualTo(960));
    }

    [Test]
    public void OcclusionAndAlphaBothGatePointerHits()
    {
        var stage = new DesktopStageSpace(1000, .10f, .90f, 60, true);
        Assert.That(stage.IsExposed(99, 255, 80), Is.False);
        Assert.That(stage.IsExposed(900, 255, 80), Is.False);
        Assert.That(stage.IsExposed(100, 79, 80), Is.False);
        Assert.That(stage.IsExposed(100, 80, 80), Is.True);
        Assert.That(stage.IsExposed(899, 255, 80), Is.True);
    }

    [TestCase(StageSide.Left)]
    [TestCase(StageSide.Right)]
    public void WalkingSolverSettlesAtBothCrossingLimitsWithoutOvershoot(StageSide side)
    {
        var stage = new DesktopStageSpace(1000, .10f, .90f, 60, true);
        int position = 500;
        int sign = side == StageSide.Left ? -1 : 1;
        int goal = stage.OutsideGoal(side);
        bool arrived = false;
        for (int i = 0; i < 120; i++)
            position = stage.LimitWalk(position, position + sign * (1 + i % 23), goal, out arrived);
        Assert.That(arrived, Is.True);
        Assert.That(position, Is.EqualTo(goal));

        int inside = stage.InsideGoal(side, 70);
        for (int i = 0; i < 30; i++)
            position = stage.LimitWalk(position, position - sign * 31, inside, out arrived);
        Assert.That(arrived, Is.True);
        Assert.That(stage.SideOf(position), Is.EqualTo(StageSide.Inside));
        Assert.That(position, Is.EqualTo(inside));
    }

    [Test]
    public void DisabledCrossingClampsToTheLogicalPlane()
    {
        var stage = new DesktopStageSpace(1000, .10f, .90f, 60, false);
        Assert.That(stage.LimitWalk(200, 0, 40, out bool stopped), Is.EqualTo(100));
        Assert.That(stopped, Is.True);
        Assert.That(stage.LimitWalk(800, 999, 960, out stopped), Is.EqualTo(899));
        Assert.That(stopped, Is.True);
    }
}

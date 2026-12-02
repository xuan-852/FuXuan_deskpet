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
            position = stage.LimitWalk(position, position + sign * (1 + i % 23), goal, out arrived, hasPeekIntent: true);
        Assert.That(arrived, Is.True);
        Assert.That(position, Is.EqualTo(goal));

        int inside = stage.InsideGoal(side, 70);
        for (int i = 0; i < 30; i++)
            position = stage.LimitWalk(position, position - sign * 31, inside, out arrived, hasPeekIntent: true);
        Assert.That(arrived, Is.True);
        Assert.That(stage.SideOf(position), Is.EqualTo(StageSide.Inside));
        Assert.That(position, Is.EqualTo(inside));
    }

    [TestCase(StageSide.Left, -1)]
    [TestCase(StageSide.Right, 1)]
    public void OrdinaryWalkCannotUseAPeekDestination(StageSide side, int direction)
    {
        var stage = new DesktopStageSpace(1000, .10f, .90f, 60, true);
        int edge = stage.InsideGoal(side, 75);
        Assert.That(stage.EdgeTravelGoal(side, 75, false, 36), Is.EqualTo(edge));
        Assert.That(stage.EdgeTravelGoal(side, 75, true, 36), Is.EqualTo(stage.OutsideGoal(side, 36)));

        int proposed = stage.OutsideGoal(side);
        int end = stage.LimitWalk(500, proposed, proposed, out bool arrived, clearance: 75);
        Assert.That(end, Is.EqualTo(edge));
        Assert.That(arrived, Is.True);
        Assert.That(stage.LimitWalk(edge, edge + direction * 20, null, out _, clearance: 75), Is.EqualTo(edge));
    }

    [TestCase(StageSide.Left, -1)]
    [TestCase(StageSide.Right, 1)]
    public void ExistingOutsidePositionCanRecoverOneStepAtATime(StageSide side, int direction)
    {
        var stage = new DesktopStageSpace(1000, .10f, .90f, 60, true);
        int start = stage.OutsideGoal(side, 25);
        int goal = stage.InsideGoal(side, 65);
        Assert.That(stage.LimitWalk(start, start + direction * 8, goal, out bool arrived, clearance: 65), Is.EqualTo(start));
        Assert.That(arrived, Is.False);
        int step = stage.LimitWalk(start, start - direction * 8, goal, out arrived, clearance: 65);
        Assert.That(step, Is.EqualTo(start - direction * 8));
        Assert.That(arrived, Is.False);
        Assert.That(stage.LimitWalk(step, goal - direction * 50, goal, out arrived, clearance: 65), Is.EqualTo(goal));
        Assert.That(arrived, Is.True);
    }

    [Test]
    public void ClearanceCollapsesToValidCenterOnNarrowWorkArea()
    {
        var stage = new DesktopStageSpace(5, .40f, .60f, 60, true);
        Assert.That(stage.InsideClamp(-200, 80), Is.EqualTo(2));
        Assert.That(stage.InsideClamp(200, 80), Is.EqualTo(2));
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

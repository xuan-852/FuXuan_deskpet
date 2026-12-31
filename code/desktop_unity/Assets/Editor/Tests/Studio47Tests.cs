#if UNITY_EDITOR
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class Studio47Tests
{
    [Test]
    public void TheWholeExhibitMustFitAfterMovingOrChangingScale()
    {
        var stage = new DesktopStageSpace(1600, .1f, .9f, 100, true);
        Assert.IsTrue(Studio47Light.Fits(stage, 1100, 1100, 140, 245));
        Assert.IsFalse(Studio47Light.Fits(stage, 1100, 1100, 185, 324));
        Assert.IsFalse(Studio47Light.Fits(stage, 1100, 720, 140, 245));
        Assert.IsFalse(Studio47Light.Fits(stage, 1100, 1460, 140, 245));
        Assert.IsFalse(Studio47Light.Fits(stage, 1100, 1100, float.NaN, 245));
    }

    [Test]
    public void AProtectedWorkspaceOrUnfinishedExitHasPriority()
    {
        var idle = new R32Workspace.Sample(.5f, .5f, 8000, 0, 0, false);
        var pointer = new R32Workspace.Sample(.5f, .5f, 12, 0, 3, false, freshInput: false);
        var flow = new R32Workspace.Sample(.5f, .5f, 8000, 0, 0, true);
        const R32Workspace.ExitState free = R32Workspace.ExitState.Idle;
        Assert.IsFalse(Studio47Light.Occupied(idle, free, false, false));
        Assert.IsTrue(Studio47Light.Occupied(pointer, free, false, false));
        Assert.IsTrue(Studio47Light.Occupied(flow, free, false, false));
        Assert.IsTrue(Studio47Light.Occupied(idle, free, true, false));
        Assert.IsTrue(Studio47Light.Occupied(idle, free, false, true));
        Assert.IsTrue(Studio47Light.Occupied(idle, R32Workspace.ExitState.Moving, false, false));
        Assert.IsTrue(Studio47Light.Occupied(idle, R32Workspace.ExitState.Settling, false, false));
        Assert.IsTrue(Studio47Light.Occupied(idle, R32Workspace.ExitState.Recheck, false, false));
    }

    [Test]
    public void ReleaseLeavesACompactGlimmerAndNeverReexpandsDuringFade()
    {
        float prior=1;
        for (int i=100;i>=0;--i)
        {
            float size=Studio47Light.RemainingRadius(i*.01f);
            Assert.LessOrEqual(size,prior);
            Assert.Greater(size,0);
            prior=size;
        }
        Assert.AreEqual(1,Studio47Light.RemainingRadius(1));
        Assert.Less(Studio47Light.RemainingRadius(.5f),.5f);
    }

    [Test]
    public void SoftReleasePassesEveryMeasuredOpacityButRevocationCutsItOff()
    {
        for (int n = 10; n >= 0; --n)
        {
            float opacity = n * .1f;
            Assert.AreEqual(opacity, Studio47Light.Afterglow(opacity, true, false, 8, 8));
            Assert.Zero(Studio47Light.Afterglow(opacity, false, false, 8, 8));
            Assert.Zero(Studio47Light.Afterglow(opacity, true, true, 8, 8));
            Assert.Zero(Studio47Light.Afterglow(opacity, true, false, 9, 8));
        }
        Assert.Zero(Studio47Light.Afterglow(float.NaN, true, false, 1, 1));
    }

    [Test]
    public void RefusesToRecreateAStaleFieldBetweenSelectionAndExecution()
    {
        Assert.IsTrue(Studio47Light.CanUseField(true, false, false, 0, 0));
        Assert.IsTrue(Studio47Light.CanUseField(true, true, true, 7, 7));
        Assert.IsTrue(Studio47Light.CanUseField(false, false, false, 7, 7));
        Assert.IsFalse(Studio47Light.CanUseField(true, true, true, 7, 0));
        Assert.IsFalse(Studio47Light.CanUseField(true, true, true, 7, 9));
        Assert.IsFalse(Studio47Light.CanUseField(false, false, false, 7, 0));
        Assert.IsFalse(Studio47Light.CanUseField(true, true, false, 7, 7));
        Assert.IsFalse(Studio47Light.CanUseField(true, false, false, 7, 7));
    }

    [Test]
    public void ReleaseDoesNotRetainHiddenResourcesForever()
    {
        Assert.IsTrue(Studio47Light.Retain(13, 13));
        Assert.IsTrue(Studio47Light.Retain(26.99, 13));
        Assert.IsFalse(Studio47Light.Retain(27, 13));
        Assert.IsFalse(Studio47Light.Retain(12, 13));
        Assert.IsFalse(Studio47Light.Retain(double.NaN, 13));
    }

    [Test]
    public void CoverageComesOnlyFromTheLightField()
    {
        Assert.Zero(Studio47Light.Coverage(0, 0));
        Assert.Zero(Studio47Light.Coverage(0, 23));
        Assert.AreEqual(.25f, Studio47Light.Coverage(2, 8));
        Assert.AreEqual(1, Studio47Light.Coverage(8, 8));
    }

    [Test]
    public void ProgressNeedsANewReceiptAfterTheLastPoint()
    {
        float lit = Studio47Light.Advance(0, 1, 0, 0, false, 0, 0);
        float cast = Studio47Light.Advance(lit, 1, 1.2f, 0, false, 0, 0);
        float retry = Studio47Light.Advance(cast, 1, .2f, 0, false, 0, 0);
        float open = Studio47Light.Advance(retry, 1, 1.5f, 1, true, 1, 0);
        float seen = Studio47Light.Advance(open, 1, 1.5f, 1, true, 1, 1);
        Assert.Greater(cast, lit);
        Assert.AreEqual(cast, retry);
        Assert.Greater(open, retry);
        Assert.Greater(seen, open);
        Assert.Less(seen, 1);
        Assert.AreEqual(seen, Studio47Light.Advance(seen, 1, 1.5f, 1, true, 1, 1));
    }

    [Test]
    public void OnlyRecentMotionNearTheProjectionCanInviteAGlance()
    {
        var observation = new M18Input { Height = .2f, Aspect = 2, Sense = new M14Sense(false, .1f, .5f) };
        var point = new Vector2(.55f, .62f);
        var fresh = new R32Workspace.Sample(.57f, .62f, 20, 0, 1, false, freshInput: false);
        var parked = new R32Workspace.Sample(.57f, .62f, 2000, 0, 0, false, freshInput: false);
        Assert.IsTrue(Studio47Attention.Near(fresh, observation, point));
        Assert.IsFalse(Studio47Attention.Near(parked, observation, point));
        Assert.IsFalse(Studio47Attention.Near(fresh, observation, new Vector2(.8f, .62f)));
        observation.Revoked = true;
        Assert.IsFalse(Studio47Attention.Near(fresh, observation, point));
        observation.Revoked = false;
        observation.Sense = default;
        Assert.IsFalse(Studio47Attention.Near(fresh, observation, point));
    }

    [Test]
    public void NoAutomaticViewerPoseOnCompletionOrOnACueDuringManipulation()
    {
        var a = new Studio47Attention();
        a.Decide(0, false, .6f, .4f, true, false);
        Assert.IsFalse(a.Viewer || a.Detached);
        a.Decide(1, true, .1f, .2f, false, false);
        Assert.IsFalse(a.Viewer || a.Detached);
        a.Decide(2, true, .7f, .38f, false, false);
        Assert.IsTrue(a.Detached);
        Assert.IsFalse(a.Viewer);
        a.Decide(3, true, .7f, .38f, true, true);
        Assert.IsFalse(a.Viewer);
    }

    [Test]
    public void ReturnFromGlanceRequiresCommittedGazeOrWithdrawalAndCannotRepeatOnOneCue()
    {
        var a = new Studio47Attention();
        a.Decide(1, true, .7f, .45f, true, false);
        Assert.IsTrue(a.Viewer && a.Detached);
        var goal = new Vector2(.4f, 0);
        a.Witness(1.01, goal, Vector2.zero, Vector2.zero);
        a.Decide(1.08, true, .7f, .45f, true, false);
        Assert.IsTrue(a.Viewer);
        foreach (double t in new[] { 1.09, 1.15, 1.21 })
            a.Witness(t, goal, new Vector2(4.4f, 0), new Vector2(5.4f, 0));
        a.Decide(1.25, true, .7f, .45f, true, false);
        Assert.IsFalse(a.Viewer);
        a.Decide(1.5, true, .7f, .45f, true, false);
        Assert.IsFalse(a.Viewer);
        a.Decide(1.75, true, .7f, .45f, false, false);
        a.Decide(2, true, .7f, .45f, true, false);
        Assert.IsTrue(a.Viewer);
        a.Interrupt();
        a.Decide(2.25, true, .7f, .45f, true, false);
        Assert.IsFalse(a.Viewer);
        Assert.IsTrue(a.Detached);
        a.Decide(2.5, true, .7f, .45f, false, false);
        a.Decide(2.75, true, .7f, .45f, true, false);
        Assert.IsTrue(a.Viewer);
        a.Decide(3, true, .7f, .45f, false, false);
        Assert.IsFalse(a.Viewer);
    }
}
#endif

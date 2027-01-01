#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using Layout = FuXuanPet.Core.M4.R32Workspace.Layout;
using Sample = FuXuanPet.Core.M4.R32Workspace.Sample;
using State = FuXuanPet.Core.M4.R32Workspace.ExitState;

public sealed class NextWorkspaceTests
{
    static Layout At(int x = 640) => new Layout {
        Width = 1280, Height = 720, Center = x, MinCenter = 90, MaxCenter = 1190,
        Top = 410, Bottom = 710, HalfWidth = 64, PixelsPerMetre = 180
    };

    static Sample Caret => new Sample(.1f, .1f, 800, 4, 0, true, .5f, .82f);
    static Sample Parked => new Sample(.5f, .82f, 16000, 4, 0, true);

    static void Offer(FxNextWorkspace policy)
    {
        Assert.IsFalse(policy.Reserve(0, 1, Caret, At(), true));
        Assert.Zero(policy.Evaluate(0, 1, Caret, At(), true, true, 0, 0).RequestPixels);
        Assert.IsTrue(policy.Reserve(.25, 1, Caret, At(), true));
        Assert.AreEqual(117, policy.Evaluate(.25, 1, Caret, At(), true, true, 0, 0).RequestPixels);
        Assert.AreEqual(State.Idle, policy.State);
        Assert.Zero(policy.Attempts);
    }

    [Test]
    public void AssemblySelectsTheAdapterPerResident()
    {
        string yaml = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Profiles", "r51.yaml"));
        using var all = FxRuntime.Compile(yaml.Replace("workspace.priority37", "workspace.next"), true);
        using var graph = new FxGraph(all.Units.Where(u =>
            !u.Output.Name.StartsWith("unity/", System.StringComparison.Ordinal)), 3);
        graph.Run(FxDomain.Startup, null);
        Assert.AreEqual("workspace.next", graph.Provider(FxRuntime.Clearance));
        var factory = graph.Read(FxRuntime.Clearance);
        using var first = (FxNextWorkspace)factory.Create();
        using var second = (FxNextWorkspace)factory.Create();
        Offer(first);
        first.Accepted(true);
        Assert.AreEqual(State.Moving, first.State);
        Assert.AreEqual(5, first.Steps);
        Assert.Zero(second.Steps);
        Assert.AreEqual(State.Idle, second.State);
    }

    [Test]
    public void ConfirmedTravelBrakesOnExitAndRequiresRealSettlement()
    {
        using var policy = new FxNextWorkspace();
        Offer(policy);
        policy.Accepted(true);
        policy.Accepted(true);
        Assert.AreEqual(1, policy.Attempts);
        Assert.IsFalse(policy.Reserve(.5, 1, Caret, At(685), true));
        var move = policy.Evaluate(.5, 1, Caret, At(685), true, false, 1, 0, false);
        Assert.IsTrue(move.Clearing);
        Assert.IsFalse(move.Brake);
        Assert.Zero(move.RequestPixels);
        Assert.AreEqual(State.Moving, policy.State);
        policy.Reserve(.75, 1, Caret, At(730), true);
        Assert.IsTrue(policy.Evaluate(.75, 1, Caret, At(730), true, false, 1, 0, false).Brake);
        Assert.AreEqual(State.Settling, policy.State);
        policy.Reserve(1, 1, Caret, At(730), true);
        Assert.Zero(policy.Evaluate(1, 1, Caret, At(730), true, true, 0, 0, true).RequestPixels);
        Assert.AreEqual(State.Cleared, policy.State);
    }

    [Test]
    public void RepeatedPreviewCannotAdvanceInputOrReleaseUnreadyMovement()
    {
        using var policy = new FxNextWorkspace();
        for (int i = 0; i < 8; ++i)
            Assert.IsFalse(policy.Reserve(0, 1, Caret, At(), true));
        Assert.Zero(policy.Evaluate(0, 1, Caret, At(), true, true, 0, 0).RequestPixels);
        Assert.IsTrue(policy.Reserve(.25, 1, Caret, At(), true));
        Assert.Zero(policy.Evaluate(.25, 1, Caret, At(), true, false, 0, 0).RequestPixels);
        policy.Accepted(true);
        Assert.Zero(policy.Attempts);
        Assert.AreEqual(117, policy.Evaluate(.5, 1, Caret, At(), true, true, 0, 0).RequestPixels);
    }

    [Test]
    public void OldPointerAndNativeCaretNeedSeparateEvidence()
    {
        using var policy = new FxNextWorkspace();
        for (int i = 1; i <= 4; ++i)
        {
            Assert.AreEqual(i >= 3, policy.Reserve(i * .25, 1, Parked, At(), true));
            Assert.AreEqual(i >= 3, policy.Fallback);
            var step = policy.Evaluate(i * .25, 1, Parked, At(), true, true, 0, 0);
            Assert.AreEqual(i == 4, step.RequestPixels != 0);
        }
        Assert.IsFalse(policy.Reserve(1.25, 1, Caret, At(), true));
        Assert.IsFalse(policy.Fallback);
        policy.Accepted(false);
        Assert.Zero(policy.Attempts);
        Assert.Zero(policy.Evaluate(1.25, 1, Caret, At(), true, true, 0, 0).RequestPixels);
    }

    [Test]
    public void ManualControlAndLostOrUntrustedObservationsWithdrawOffers()
    {
        using var policy = new FxNextWorkspace();
        Offer(policy);
        policy.Accepted(false);
        policy.Accepted(true);
        Assert.Zero(policy.Attempts);
        Assert.IsFalse(policy.Reserve(.5, 1, Caret, At(), false));
        Assert.IsTrue(policy.Evaluate(.5, 1, Caret, At(), false, true, 0, 0).Brake);
        Assert.AreEqual(State.Idle, policy.State);
        Assert.IsTrue(policy.Evaluate(.75, 1, default, At(), true, true, 0, 0).Brake);
        Assert.IsTrue(policy.Evaluate(1, 1, Caret, At(), true, true, 0, int.MaxValue).Brake);
        Assert.IsTrue(policy.Evaluate(1.25, 1, Caret, At(), true, true, 3, 0).Brake);
        policy.Reset();
        Offer(policy);
        policy.Interrupt(null, true);
        policy.Accepted(true);
        Assert.AreEqual(State.Idle, policy.State);
        Assert.Zero(policy.Attempts);
    }

    [Test]
    public void StaleAuthorityAndMissingSamplesCannotResumeAnOldJourney()
    {
        using var policy = new FxNextWorkspace();
        Offer(policy);
        policy.Accepted(true);
        Assert.IsFalse(policy.Reserve(.5, 2, Caret, At(), true));
        Assert.IsTrue(policy.Evaluate(.5, 2, Caret, At(), true, true, 0, 0).Brake);
        Assert.AreEqual(State.Idle, policy.State);
        Assert.IsTrue(policy.Evaluate(.75, 1, Caret, At(), true, true, 0, 0).Brake);
        Assert.Zero(policy.Evaluate(1, 2, Caret, At(), true, true, 0, 0).RequestPixels);
        Assert.IsFalse(policy.Reserve(2, 2, Caret, At(), true));
        Assert.Zero(policy.Evaluate(2, 2, Caret, At(), true, true, 0, 0).RequestPixels);
    }
}
#endif

using FuXuanPet.Core.M0;
using NUnit.Framework;
using UnityEngine;

public class BodyM0ControlTests
{
    [Test]
    public void DelayedProposalCannotAcquireFreshControlAfterRecovery()
    {
        var control = new BodyControl();
        ObservationProposal delayed = Proposal(control.Current.Epoch);
        Assert.That(control.TryTakeControl(ControlAuthority.UserDirectCall), Is.True);
        Assert.That(control.TryRelease(control.Current), Is.True);
        Assert.That(control.TryCompleteRecovery(control.Current), Is.True);

        Assert.That(control.TryAccept(control.Issue(delayed), 2, 1), Is.EqualTo(BodyCommandResult.StaleEpoch));
        Assert.That(control.TryAccept(control.Issue(Proposal(control.Current.Epoch)), 2, 1),
            Is.EqualTo(BodyCommandResult.Accepted));
    }

    [Test]
    public void DirectCallAndOldReleaseCannotInterruptNewGrab()
    {
        var control = new BodyControl();
        Assert.That(control.TryTakeControl(ControlAuthority.UserGrab), Is.True);
        ControlToken oldOwner = control.Current;
        Assert.That(control.TryTakeControl(ControlAuthority.UserDirectCall), Is.False);
        Assert.That(control.TryRelease(oldOwner), Is.True);
        Assert.That(control.TryTakeControl(ControlAuthority.UserGrab), Is.True);

        Assert.That(control.TryRelease(oldOwner), Is.False);
        Assert.That(control.Current.Authority, Is.EqualTo(ControlAuthority.UserGrab));
        Assert.That(control.TryAccept(control.Issue(Proposal(control.Current.Epoch)), 2, 1),
            Is.EqualTo(BodyCommandResult.WrongAuthority));
    }

    [Test]
    public void RejectsExpiredWrongStageAndOutOfOrderCommands()
    {
        var control = new BodyControl();
        BodyCommand older = control.Issue(Proposal(control.Current.Epoch));
        BodyCommand newer = control.Issue(Proposal(control.Current.Epoch));
        Assert.That(control.TryAccept(newer, 6, 1), Is.EqualTo(BodyCommandResult.Expired));
        Assert.That(control.TryAccept(newer, 2, 2), Is.EqualTo(BodyCommandResult.StaleStage));
        Assert.That(control.TryAccept(newer, 2, 1), Is.EqualTo(BodyCommandResult.Accepted));
        Assert.That(control.TryAccept(older, 2, 1), Is.EqualTo(BodyCommandResult.OutOfOrder));
        Assert.That(control.TryAccept(newer, 2, 1), Is.EqualTo(BodyCommandResult.OutOfOrder));
    }

    private static ObservationProposal Proposal(long epoch)
    {
        return new ObservationProposal(new StagePoint(Vector3.up, 1), ObservationMode.TurnHead, 5, epoch, 10);
    }
}

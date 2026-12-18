using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class BodyDriveGateTests
{
    [Test]
    public void EveryCombinationMatchesOriginalEligibilityAndReportsEachKnownBlock()
    {
        for (int mask = 0; mask < 1 << 17; ++mask)
        {
            var input = new BodyDriveGate
            {
                OverlayActive = (mask & (1 << 0)) == 0,
                HasPet = (mask & (1 << 1)) == 0,
                OnGround = (mask & (1 << 2)) == 0,
                Dragging = (mask & (1 << 3)) != 0,
                Paused = (mask & (1 << 4)) != 0,
                Walking = (mask & (1 << 5)) != 0,
                RuleTravel = (mask & (1 << 6)) != 0,
                BrainMoving = (mask & (1 << 7)) != 0,
                PlayingAction = (mask & (1 << 8)) != 0,
                ImportedMovementLock = (mask & (1 << 9)) != 0,
                DesktopGrab = (mask & (1 << 10)) != 0,
                GrabProbe = (mask & (1 << 11)) != 0,
                LandingDemo = (mask & (1 << 12)) != 0,
                LocomotionDemo = (mask & (1 << 13)) != 0,
                MicroLifeInspection = (mask & (1 << 14)) != 0,
                StageReview = (mask & (1 << 15)) != 0,
                MaintainingPosture = (mask & (1 << 16)) != 0,
            };
            bool original = input.OverlayActive && input.HasPet && input.OnGround &&
                !input.Dragging && !input.Paused && !input.Walking && !input.RuleTravel &&
                !input.BrainMoving && !input.PlayingAction && !input.ImportedMovementLock &&
                !input.DesktopGrab && !input.GrabProbe && !input.LandingDemo &&
                !input.LocomotionDemo && !input.MicroLifeInspection && !input.StageReview &&
                !input.MaintainingPosture;
            var expected = (BodyDriveBlock)mask;
            if (!input.HasPet)
                expected &= ~(BodyDriveBlock.Airborne | BodyDriveBlock.Dragging | BodyDriveBlock.Paused);
            bool allowed = input.AllowsDrive(out var observed);
            if (allowed != original || observed != expected)
                Assert.Fail($"mask={mask}: expected {original}/{expected}, got {allowed}/{observed}");
        }
    }
}

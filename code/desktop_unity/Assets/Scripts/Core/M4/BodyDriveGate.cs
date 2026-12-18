using System;

namespace FuXuanPet.Core.M4
{
    [Flags]
    public enum BodyDriveBlock
    {
        None = 0,
        OverlayInactive = 1 << 0,
        PetMissing = 1 << 1,
        Airborne = 1 << 2,
        Dragging = 1 << 3,
        Paused = 1 << 4,
        Walking = 1 << 5,
        RuleTravel = 1 << 6,
        BrainMoving = 1 << 7,
        PlayingAction = 1 << 8,
        ImportedMovementLock = 1 << 9,
        DesktopGrab = 1 << 10,
        GrabProbe = 1 << 11,
        LandingDemo = 1 << 12,
        LocomotionDemo = 1 << 13,
        MicroLifeInspection = 1 << 14,
        StageReview = 1 << 15,
        MaintainingPosture = 1 << 16,
    }

    // One frame of L2 eligibility. No Unity objects, persistent state or pose writes.
    public struct BodyDriveGate
    {
        public bool OverlayActive, HasPet, OnGround, Dragging, Paused;
        public bool Walking, RuleTravel, BrainMoving, PlayingAction, ImportedMovementLock;
        public bool DesktopGrab, GrabProbe, LandingDemo, LocomotionDemo;
        public bool MicroLifeInspection, StageReview, MaintainingPosture;

        public bool AllowsDrive(out BodyDriveBlock blocks)
        {
            blocks = BodyDriveBlock.None;
            if (!OverlayActive) blocks |= BodyDriveBlock.OverlayInactive;
            if (!HasPet) blocks |= BodyDriveBlock.PetMissing;
            else
            {
                if (!OnGround) blocks |= BodyDriveBlock.Airborne;
                if (Dragging) blocks |= BodyDriveBlock.Dragging;
                if (Paused) blocks |= BodyDriveBlock.Paused;
            }
            if (Walking) blocks |= BodyDriveBlock.Walking;
            if (RuleTravel) blocks |= BodyDriveBlock.RuleTravel;
            if (BrainMoving) blocks |= BodyDriveBlock.BrainMoving;
            if (PlayingAction) blocks |= BodyDriveBlock.PlayingAction;
            if (ImportedMovementLock) blocks |= BodyDriveBlock.ImportedMovementLock;
            if (DesktopGrab) blocks |= BodyDriveBlock.DesktopGrab;
            if (GrabProbe) blocks |= BodyDriveBlock.GrabProbe;
            if (LandingDemo) blocks |= BodyDriveBlock.LandingDemo;
            if (LocomotionDemo) blocks |= BodyDriveBlock.LocomotionDemo;
            if (MicroLifeInspection) blocks |= BodyDriveBlock.MicroLifeInspection;
            if (StageReview) blocks |= BodyDriveBlock.StageReview;
            if (MaintainingPosture) blocks |= BodyDriveBlock.MaintainingPosture;
            return blocks == BodyDriveBlock.None;
        }
    }
}

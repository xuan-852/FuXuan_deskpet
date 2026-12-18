using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    private L2RealtimePoseController _l2Realtime;

    // Null until evaluated, or after disposal. Eligibility is independent of L2 blend-out.
    public BodyDriveBlock? L2DriveBlockers { get; private set; }

    private bool IsL2RealtimeDrivingBody => _l2Realtime != null && _l2Realtime.IsDrivingBody;

    private void InitializeL2Realtime()
    {
        if (_bodyPoseCommit == null || _animator == null || _modelRoot == null || _motion == null) return;
        _l2Realtime = L2RealtimePoseController.TryCreate(_bodyPoseCommit, _animator, _modelRoot.transform);
        if (_l2Realtime != null)
            _motion.L2RealtimeWriter = _l2Realtime.TryWritePose;
    }

    private void UpdateL2Realtime(bool isWalking)
    {
        if (_l2Realtime == null) return;
        bool brainMoving = _brainActive && (_brainDirection != 0 || (_brain != null && !_brain.Source.Settled));
        bool hasPet = _pet != null;
        var gate = new BodyDriveGate
        {
            OverlayActive = _overlayOwnerActive,
            HasPet = hasPet,
            OnGround = hasPet && _pet.onGround,
            Dragging = hasPet && _pet.isDragging,
            Paused = hasPet && _pet.isPaused,
            Walking = isWalking,
            RuleTravel = RuleTravel,
            BrainMoving = brainMoving,
            PlayingAction = _motionDirector?.IsPlayingAction ?? false,
            ImportedMovementLock = _ownsImportedMovementLock,
            DesktopGrab = _desktopGrab,
            GrabProbe = _m0GrabProbe != null,
            LandingDemo = _m1LandingDemo != null,
            LocomotionDemo = _m12Locomotion != null,
            MicroLifeInspection = _microLifeInspection,
            StageReview = _stageReview,
            MaintainingPosture = _motion?.MaintainsPosture ?? false
        };
        bool canDrive = gate.AllowsDrive(out var blocks);
        L2DriveBlockers = blocks;
        _l2Realtime.UpdateFrameState(
            isolatedWorldOrigin + Vector3.up * (_motion?.GroundOffset ?? 0f),
            Quaternion.Euler(0f, _smoothYaw, 0f),
            canDrive,
            Mathf.Min(Time.deltaTime, 0.05f));
    }

    private void DisposeL2Realtime()
    {
        if (_motion != null) _motion.L2RealtimeWriter = null;
        _l2Realtime?.Dispose();
        _l2Realtime = null;
        L2DriveBlockers = null;
    }

    private void OnApplicationQuit()
    {
        DisposeL2Realtime();
    }
}

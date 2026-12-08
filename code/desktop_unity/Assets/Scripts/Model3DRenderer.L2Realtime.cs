using UnityEngine;

public partial class Model3DRenderer
{
    private L2RealtimePoseController _l2Realtime;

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
        bool canDrive = _overlayOwnerActive && _pet != null && _pet.onGround && !_pet.isDragging &&
            !_pet.isPaused && !isWalking && !RuleTravel && !brainMoving &&
            !(_motionDirector?.IsPlayingAction ?? false) && !_ownsImportedMovementLock &&
            !_desktopGrab && _m0GrabProbe == null && _m1LandingDemo == null &&
            _m12Locomotion == null && !_microLifeInspection && !_stageReview &&
            !(_motion?.MaintainsPosture ?? false);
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
    }

    private void OnApplicationQuit()
    {
        DisposeL2Realtime();
    }
}

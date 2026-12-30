#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    void ConfigureR32Stride()
    {
        // Skip controlled motion benchmarks and other installs.
        if (!R32DailyActive || _m17Recovery == null) return;
        if (_m17 is IResidentMotorSetup setup)
            setup.EaseLaunch = Environment.GetEnvironmentVariable("FX_R32_LAUNCH") != "0";
    }

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
    // Called only by an already-open, isolated gait trace. A stale switch
    // in a daily launch must never configure a second garment projection.
    void ConfigureR32Arm(M21Garment fit)
    {
        if (_r32Gait == null || _m17Recovery == null || fit == null) return;
        string arm = Environment.GetEnvironmentVariable("FX_R32_ARM");
        if (arm != "1" && arm != "outer" && Environment.GetEnvironmentVariable("FX_R32_GARMENT") != "1")
            return;
        fit.ConfigureArm(arm == "1",arm == "outer");
        fit.Stride = R32FreeStride;
        fit.Forward = Vector3.ProjectOnPlane(_proceduralMotion.LocalCharacterForward, Vector3.up).normalized;
        fit.ClearSleeve = (left, old, next) => _r32Gait != null && _springBone != null &&
            _springBone.ClearsR32Garment(left, old, next);
    }

    float R32FreeStride()
    {
        if (_r32Gait == null || !M17Active || M17Degraded || _m17.SuppressFootLock || _m17.Carrying || !_lifeEnabled ||
            _m18Plan.Carrying || _m18Plan.Reach > 0 || _m18Plan.Pair > 0 || _m18Plan.Brace > 0 ||
            _m17Call || _desktopGrab || _pet == null || !_pet.onGround || _pet.isPaused ||
            _pet.isDragging || DailyUserActive || DialogueActive || ScreenOwnsPose || SoulBridgeEnabled ||
            _motion.HasPhysicalControl || _motion.ActivePoseSourceId != PoseSourceId.Locomotion ||
            _screenAttention == null || _screenAttention.CurrentControl.Authority != ControlAuthority.Autonomous ||
            _screenAttention.CurrentControl.Epoch != _m17.Current.ControlEpoch ||
            !_m17.BodyState.IsValid || !_m17.BodyState.LinearVelocity.HasValue) return 0;
        float travel = R32Garment.Travel(_m17.BodyState.LinearVelocity.Value.magnitude,
            _m17.Current.Yaw, _m17.RequestedHeading);
        if (_m17.Operation == "walk" && _m17.RequestedGeneration == _m17.PublishedGeneration)
            return travel;
        if (travel > 0 && M17Walking && (_m17.Operation == "stop" || _m17.Operation == "hold"))
            return R32Garment.Releasing;
        return 0;
    }
#endif
}
#endif

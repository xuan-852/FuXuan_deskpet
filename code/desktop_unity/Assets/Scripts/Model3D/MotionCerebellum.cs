using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M4;
using UnityEngine;

public enum PoseSourceId
{
    None, Physical, Diagnostic, Posture, DesktopChunk, L2Realtime, Locomotion, Fallback
}

// The body keeps one action source. This executor owns transitions between motion providers
// and prioritizes the physical body over authored or generated motion while it has control.
public class MotionCerebellum : IPoseSource, IDisposable
{
    private const float PickupBlendSeconds = .24f;
    private readonly BodyPoseCommit _body;
    private readonly IPoseSource _fallback;
    private readonly FuXuanLookAtController _lookAt;
    private readonly ActionChunkBridge _locomotion;
    private readonly PerchPoseSource _posture;
    private readonly PoseFrame _pickup = new PoseFrame();
    private readonly float _frontYaw;
    private DesktopActionChunks _chunks;
    private IPoseSource _diagnostic;
    private M0GrabProbe _grab;
    private PoseFrame _standingReference;
    private bool _physicsSettled, _lastGrabFrameCommitted, _cushionEnded, _restoreFallback, _fallbackBeforeGrab;
    private float _pickupAge, _pickupProjection;

    public MotionCerebellum(BodyPoseCommit body, IPoseSource fallback, ActionChunkBridge locomotion,
        Vector3 localForward, float frontYaw, FuXuanLookAtController lookAt = null)
    {
        _body = body;
        _fallback = fallback;
        _locomotion = locomotion;
        _lookAt = lookAt;
        _frontYaw = frontYaw;
        if (locomotion != null) _posture = new PerchPoseSource(body.transform, body.Rig, localForward);
        _pickup.Bind(body.transform, body.Rig);
        locomotion?.BindFrame(body.Frame);
        body.Source = this;
        body.PoseCommitted += OnPoseCommitted;
    }

    public bool UsesLocomotion { get; private set; }
    // Last completed WritePose. Physical and L2 retain ownership while composing local poses.
    public PoseSourceId ActivePoseSourceId { get; private set; }
    public bool MaintainsPosture => _posture?.Active ?? false;
    public bool SeatSupport => _posture?.Seated ?? false;
    public PerchPhase PosturePhase => _posture?.Phase ?? PerchPhase.Inactive;
    public CompanionActivity? Posture => MaintainsPosture ? _posture.Activity : (CompanionActivity?)null;
    public float ResponseWeight => _posture?.ResponseWeight ?? 0;
    internal Vector2 IdleEyeOffset => HasPhysicalControl ? Vector2.zero : _posture?.IdleEyeOffset ?? Vector2.zero;
    public float PostureWeight => _posture?.Weight ?? 0;
    public bool HasPhysicalControl => _grab != null;
    public int HandoffCount { get; private set; }
    public byte LastHandoffContacts { get; private set; }
    internal bool GrabCanFinish => _lastGrabFrameCommitted;
    internal float GroundOffset { get; private set; }
    internal float SeatProjection => HasPhysicalControl ? _pickupProjection * PickupWeight : _posture?.SeatProjectionMeters ?? 0;

    private float PickupWeight => 1f - Mathf.SmoothStep(0, 1, Mathf.Clamp01(_pickupAge / PickupBlendSeconds));
    private float Facing => Mathf.DeltaAngle(_frontYaw, _body.transform.eulerAngles.y);

    internal void BindDesktopChunks(DesktopActionChunks chunks) => _chunks = chunks;
    internal void SetDiagnosticPose(IPoseSource provider) => _diagnostic = provider;
    internal Func<PoseFrame, Action<PoseFrame>, bool> L2RealtimeWriter { get; set; }

    // A response occupies eyes/head and the posture's upper-body expression. Its support and enter phase stay active.
    public void SetPostureGoal(CompanionActivity? goal, bool responding, bool canEnter, bool accent, float dt,
        bool observationNeedsFeet = false)
    {
        if (_posture == null || HasPhysicalControl) return;
        if (_posture.Active)
        {
            bool passToTurn = observationNeedsFeet && !_posture.Seated;
            _posture.Respond(responding && !passToTurn);
            if (accent && !responding && !passToTurn) _posture.Accent();
            if (passToTurn || (!responding && goal != _posture.Activity)) _posture.Exit();
            _posture.Advance(dt);
            return;
        }
        if (goal.HasValue && !responding && canEnter && !observationNeedsFeet &&
            !_body.PresentingSeed && _locomotion.Source.Settled)
            _posture.Start(goal.Value);
    }

    public void SetPostureLiveBias(float energy, float curiosity, float stimulusPulse, bool activityOwnsAttention) =>
        _posture?.SetLiveBias(energy, curiosity, stimulusPulse, activityOwnsAttention);

    public void ClearPosture() => _posture?.Release();

    internal void SetGaze(Vector2? target, bool moveHead) => _lookAt?.SetScreenObservation(target, moveHead);
    internal void SetPointerGaze(float? x, float? y) => _lookAt?.SetGazeTarget(x, y);

    public bool BeginLocomotionStep(ControlToken control, float facing)
    {
        if (_locomotion == null || HasPhysicalControl || _diagnostic != null) return false;
        _locomotion.Source.ObserveControl(control);
        if (MaintainsPosture) return false;
        if (!UsesLocomotion)
        {
            EnableLocomotion();
            SeedLocomotion(facing, 0, presentSeed: true);
        }
        return !_body.PresentingSeed;
    }

    public ActionChunk AdvanceLocomotion(LocomotionIntent intent, float dt)
    {
        if (!UsesLocomotion || MaintainsPosture || HasPhysicalControl || _diagnostic != null || _body.PresentingSeed) return null;
        var provider = _locomotion.Source;
        provider.Submit(intent);
        provider.Advance(dt);
        return provider.Current;
    }

    internal void SuspendLocomotion()
    {
        if (!UsesLocomotion) return;
        UsesLocomotion = false;
        if (_fallback is Behaviour behaviour && behaviour != null) behaviour.enabled = _restoreFallback;
    }

    internal void SeedLocomotion(float facing, byte contacts = 0, bool presentSeed = true)
    {
        if (_locomotion == null) return;
        _locomotion.ResumeVisiblePose(facing, contacts);
        _body.PresentingSeed = presentSeed;
    }

    private void EnableLocomotion(bool? restoreFallback = null)
    {
        UsesLocomotion = _locomotion != null;
        if (!UsesLocomotion || !(_fallback is Behaviour behaviour)) return;
        _restoreFallback = restoreFallback ?? behaviour.enabled;
        behaviour.enabled = false;
    }

    internal M0GrabProbe BeginGrab(Vector3 anchor, double now, Action<string> trace, float heightLimit, float tiltLimit)
    {
        _pickup.CaptureVisiblePose();
        _standingReference = MaintainsPosture ? _posture.StandingPose : null;
        _pickupProjection = _posture?.SeatProjectionMeters ?? 0;
        _pickupAge = 0;
        _fallbackBeforeGrab = !(_fallback is Behaviour behaviour) || behaviour.enabled;
        if (_standingReference != null)
            anchor += (Vector3)_standingReference.WorldMatrix(HumanBodyBones.Chest).GetColumn(3) -
                _body.Rig.GetBoneTransform(HumanBodyBones.Chest).position;
        _grab = new M0GrabProbe(_body.transform, _body.Rig, M0GrabProbe.Scenario.Mouse, now, trace,
            poseMeasurements: null, mouseAnchor: anchor,
            mouseHeightLimit: heightLimit, mouseTiltLimit: tiltLimit, standingReference: _standingReference);
        _chunks.BeginGrab();
        _grab.SnapshotCommitted += _chunks.Contact.Read;
        _body.PresentingSeed = false;
        ClearPosture();
        return _grab;
    }

    internal void StepGrab(double now, float dt)
    {
        if (_grab == null || _physicsSettled) return;
        _pickupAge += dt;
        _physicsSettled = _grab.Step(now, dt);
    }

    internal void PresentGrab(float remainder) => _grab?.PresentDesktop(remainder, _chunks.LandingOwnsPose || _cushionEnded);

    internal bool UpdatePresentation(float dt, float remainder, double now)
    {
        _chunks?.UpdatePose(dt, remainder, now);
        if (_grab == null)
        {
            if (!_body.PresentingSeed) GroundOffset *= Mathf.Exp(-dt * 13);
            return false;
        }
        if (!_chunks.Contact.Landed || _chunks.LandingOwnsPose) return false;
        if (_cushionEnded)
        {
            _locomotion?.Source.Advance(dt);
            return false;
        }

        SeedLocomotion(Facing, PhysicsContacts, presentSeed: false);
        _cushionEnded = true;
        return true;
    }

    internal void EndGrab(bool completed, float offsetY = 0)
    {
        if (_grab == null) return;
        if (completed && _locomotion != null)
        {
            byte contacts = PhysicsContacts;
            SeedLocomotion(Facing, contacts);
            ReceiveHandoff(contacts);
            GroundOffset = offsetY;
            EnableLocomotion(_fallbackBeforeGrab);
        }
        _grab.SnapshotCommitted -= _chunks.Contact.Read;
        _grab.Dispose();
        _grab = null;
        _standingReference = null;
        _chunks.EndGrab();
        _physicsSettled = _lastGrabFrameCommitted = _cushionEnded = false;
        _pickupProjection = 0;
    }

    private byte PhysicsContacts => (byte)((_grab?.Current?.LeftFoot.HasContact == true ? 1 : 0) |
        (_grab?.Current?.RightFoot.HasContact == true ? 2 : 0));

    private PoseSourceId LocalSource => UsesLocomotion ? PoseSourceId.Locomotion :
        _fallback != null ? PoseSourceId.Fallback : PoseSourceId.None;

    private PoseSourceId SelectCandidate()
    {
        if (HasPhysicalControl) return PoseSourceId.Physical;
        if (_diagnostic != null) return PoseSourceId.Diagnostic;
        if (MaintainsPosture) return PoseSourceId.Posture;
        if (_chunks?.HasPose == true) return PoseSourceId.DesktopChunk;
        return L2RealtimeWriter != null ? PoseSourceId.L2Realtime : LocalSource;
    }

    public virtual void WritePose(PoseFrame frame)
    {
        var source = SelectCandidate();
        switch (source)
        {
            case PoseSourceId.Physical: WritePhysicalPose(frame); break;
            case PoseSourceId.Diagnostic: _diagnostic.WritePose(frame); break;
            case PoseSourceId.Posture: _posture.WritePose(frame); break;
            case PoseSourceId.DesktopChunk: _chunks.WritePose(frame); break;
            case PoseSourceId.L2Realtime:
                // Capture the local choice before the callback. It may blend it, or decline the frame.
                var local = LocalSource;
                Action<PoseFrame> writer = local == PoseSourceId.Locomotion
                    ? (Action<PoseFrame>)_locomotion.WritePose
                    : (f => _fallback?.WritePose(f));
                if (!L2RealtimeWriter(frame, writer))
                {
                    writer(frame);
                    source = local;
                }
                break;
            case PoseSourceId.Locomotion: _locomotion.WritePose(frame); break;
            case PoseSourceId.Fallback: _fallback.WritePose(frame); break;
            case PoseSourceId.None: break;
        }
        ActivePoseSourceId = source;
    }

    private void WritePhysicalPose(PoseFrame frame)
    {
        if (_chunks.LandingOwnsPose || _cushionEnded)
        {
            _grab.WriteRootPose(frame);
            if (_chunks.LandingOwnsPose) _chunks.WritePose(frame);
            else if (_locomotion != null) _locomotion.WritePose(frame);
            else _fallback?.WritePose(frame);
        }
        else
        {
            frame.CopyFrom(_standingReference ?? _pickup);
            _grab.WritePose(frame);
            frame.BlendLocalPoseFrom(_pickup, PickupWeight);
        }
        byte contacts = PhysicsContacts;
        frame.LeftFootContact = (contacts & 1) != 0 ? 1 : 0;
        frame.RightFootContact = (contacts & 2) != 0 ? 1 : 0;
    }

    private void OnPoseCommitted(IPoseSource source)
    {
        if (source != this) return;
        if (HasPhysicalControl)
        {
            _lastGrabFrameCommitted = _physicsSettled && !_chunks.LandingPlaying;
            return;
        }
        if (_diagnostic != null || _posture?.Phase != PerchPhase.Handoff) return;
        byte contacts = (byte)((_body.Frame.LeftFootContact >= .5f ? 1 : 0) |
            (_body.Frame.RightFootContact >= .5f ? 2 : 0));
        _locomotion.SeedVisiblePose(_body.Frame, Facing, contacts);
        ReceiveHandoff(contacts);
        _body.PresentingSeed = true;
        _posture.Release();
    }

    private void ReceiveHandoff(byte contacts)
    {
        LastHandoffContacts = contacts;
        HandoffCount++;
    }

    public virtual void Dispose()
    {
        EndGrab(completed: false);
        SuspendLocomotion();
        _body.PoseCommitted -= OnPoseCommitted;
        if (_body.Source == this) _body.Source = null;
    }
}

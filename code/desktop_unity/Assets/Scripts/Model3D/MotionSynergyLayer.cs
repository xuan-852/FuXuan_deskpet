using FuXuanPet.Core.Autonomy;
#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
#endif
using UnityEngine;

/// <summary>
/// Physiological motor-synergy &amp; Basal Ganglia DOF gating layer (Order 10).
/// Sits after MicroLife (8) and BoundaryLean (9), and before LookAt (12) and LookBackBenchmark (13):
/// - Releases Contrapposto weight-shift + upper-limb synergy during calm/standing postures;
/// - Suppresses stiff T-pose arm flare during mouse grab (GuardedFold);
/// - Blends five base hand shapes and adapts each palm to the current support surface;
/// - Links autonomous Effort to subtle facial expressions (yielding immediately to Dialogue).
/// </summary>
public sealed class MotionSynergyLayer : MonoBehaviour, IPoseLayer
{
    public int Order => 10;

    private static readonly HumanBodyBones[] LeftFingerProximal =
    {
        HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal,
        HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftLittleProximal
    };

    private static readonly HumanBodyBones[] LeftFingerIntermediate =
    {
        HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftMiddleIntermediate,
        HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftLittleIntermediate
    };

    private static readonly HumanBodyBones[] LeftFingerDistal =
    {
        HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal,
        HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleDistal
    };

    private static readonly HumanBodyBones[] RightFingerProximal =
    {
        HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal,
        HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal
    };

    private static readonly HumanBodyBones[] RightFingerIntermediate =
    {
        HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightMiddleIntermediate,
        HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightLittleIntermediate
    };

    private static readonly HumanBodyBones[] RightFingerDistal =
    {
        HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal,
        HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal
    };

    private struct HandAdjustment
    {
        public float Roll;
#if UNITY_EDITOR || FX_DAILY
        public float Procedural;
#endif
        public float Support;
        public Vector4 Curl;
    }

    private Transform _root;
    private Vector3 _localForward = Vector3.back;
    private MotionCerebellum _cerebellum;
    private LookBackBenchmarkLayer _benchmark;
    private LabanEffort _effort = LabanEffort.FuXuanBaseline;
    private FingerSynergyId _targetSynergy = FingerSynergyId.RelaxedCurl;
    private CompanionActivity _activity = CompanionActivity.SoloDivine;

    private float _clock;
    private float _contrappostoGate, _upperGate, _fingerGate, _grabGuardGate;
    private readonly float[] _leftCurl = new float[4];
    private readonly float[] _rightCurl = new float[4];
    private HandAdjustment _leftHand, _rightHand;
    private float _handBlend, _divinerGate;
    private bool _hasOwnedExternalMorph;
#if UNITY_EDITOR || FX_DAILY
    private readonly AstralHand _astralLeft = new AstralHand(), _astralRight = new AstralHand();
    private M18Plan _handPlan;
    private Vector3 _handStar;
    private bool _handVisible, _handLife;
    private float _handDt;
    private Vector2 _sourceWrist;
    internal bool GuidingHands => _handDt > 0;
    // x = anatomical left. A tracked wrist can own its local rotation without
    // silencing finger articulation, contact, grab reflexes or sleeve projection.
    public static float FreeWrist(float requested, float surface, float grab, bool reaching)
        => surface > 0 || grab > .01f || reaching || !(requested > 0) ? 1f : 1f - Mathf.Clamp01(requested);

    // If the free hand regains weight, seed its smoother from the roll
    // actually visible in the previous pose. A hidden 24 degree request
    // at zero weight must not reappear in one frame on an M4 handoff.
    public static float WristSeed(float roll, float before, float next)
        => next > before && next > 0 ? roll * (before / next) : roll;

    internal System.Action<bool, float, float, float> WristProbe;

    internal void GuideHands(bool active, M18Plan plan, Vector3 starWorld, bool visible, float dt,
        bool life = false, Vector2 sourceWrist = default)
    {
        _sourceWrist = active && dt > 0 && dt <= .12f ? sourceWrist : default;
        _handDt = active ? Mathf.Min(dt, .1f) : 0;
        _handPlan = active ? plan : default;
        _handStar = starWorld;
        _handVisible = active && visible;
        _handLife = active && life;
        if (!(active && dt > 0 && dt <= .12f))
        {
            _astralLeft.Reset();
            _astralRight.Reset();
        }
    }
#endif

    public LabanEffort CurrentEffort => _effort;
    public FingerSynergyId ActiveFingerSynergy => _targetSynergy;
    public float ContrappostoGate => _contrappostoGate;
    public float GrabGuardGate => _grabGuardGate;

    public void Initialize(Transform root, Vector3 localForward, MotionCerebellum cerebellum = null,
        LookBackBenchmarkLayer benchmark = null)
    {
        _root = root;
        _localForward = localForward.sqrMagnitude > 1e-5f ? localForward.normalized : Vector3.back;
        _cerebellum = cerebellum;
        _benchmark = benchmark;
    }

    public void SetBenchmarkLayer(LookBackBenchmarkLayer benchmark) => _benchmark = benchmark;

    public void UpdateAutonomousState(CompanionActivity activity, LabanEffort effort, FingerSynergyId synergy,
        bool hasPhysicalControl, bool usesLocomotion, bool seated, bool maintainsPosture, float responseWeight, float dt)
    {
        _activity = activity;
        _effort = effort;
        _targetSynergy = synergy;
        _clock += Mathf.Max(0f, dt);

        BasalGangliaGate target = BasalGangliaGate.Compute(
            hasPhysicalControl, usesLocomotion, seated, maintainsPosture, responseWeight);

        float blend = 1f - Mathf.Exp(-Mathf.Max(0.001f, dt) * (hasPhysicalControl ? 10f : 4.5f));
        _contrappostoGate = Mathf.Lerp(_contrappostoGate, target.ContrappostoGate, blend);
        _upperGate = Mathf.Lerp(_upperGate, target.UpperSynergyGate, blend);
        _fingerGate = Mathf.Lerp(_fingerGate, target.FingerSynergyGate, blend);
        _grabGuardGate = Mathf.Lerp(_grabGuardGate, target.GrabGuardGate, blend);

        EvaluateFingerTargets(synergy, effort, out float[] lTarget, out float[] rTarget);
        float fingerBlend = 1f - Mathf.Exp(-Mathf.Max(0.001f, dt) * 6.5f);
        _handBlend = 1f - Mathf.Exp(-Mathf.Max(0f, dt) * 12f);
        _divinerGate = Mathf.Lerp(_divinerGate, synergy == FingerSynergyId.DivinerPoint ? 1f : 0f, _handBlend);
        for (int i = 0; i < 4; i++)
        {
            _leftCurl[i] = Mathf.Lerp(_leftCurl[i], lTarget[i], fingerBlend);
            _rightCurl[i] = Mathf.Lerp(_rightCurl[i], rTarget[i], fingerBlend);
        }
    }

    public void StepExpression(FuXuanExpressionController expression, bool dialogueOwnsAttention)
    {
        if (expression == null) return;
        if (dialogueOwnsAttention || (_benchmark != null && _benchmark.IsActive))
        {
            if (_hasOwnedExternalMorph)
            {
                expression.ClearExternalMorphFrame();
                _hasOwnedExternalMorph = false;
            }
            return;
        }

        if (_grabGuardGate > 0.35f)
        {
            expression.SetExternalMorphFrame(
                new[] { "困る", "じと目", "口角下げ" },
                new[] { 42f, 22f, 18f },
                _grabGuardGate * 0.85f);
            _hasOwnedExternalMorph = true;
            return;
        }

        switch (_activity)
        {
            case CompanionActivity.SoloDivine:
                float concentrating = Mathf.Clamp01((_cerebellum?.IdleEyeOffset.y ?? 0f) / 6f);
                expression.SetExternalMorphFrame(
                    new[] { "なごみ", "ｷﾘｯ1" },
                    new[] { 14f, Mathf.Lerp(12f, 23f, concentrating) },
                    0.75f);
                _hasOwnedExternalMorph = true;
                break;
            case CompanionActivity.QuietWatch:
                expression.SetExternalMorphFrame(
                    new[] { "じと目1", "口角上げ", "ｷﾘｯ1" },
                    new[] { 20f, 14f, 18f },
                    0.7f);
                _hasOwnedExternalMorph = true;
                break;
            case CompanionActivity.PerchRest:
                expression.SetExternalMorphFrame(
                    new[] { "なごみ", "口角上げ" },
                    new[] { 24f, 18f },
                    0.65f);
                _hasOwnedExternalMorph = true;
                break;
            default:
                if (_hasOwnedExternalMorph)
                {
                    expression.ClearExternalMorphFrame();
                    _hasOwnedExternalMorph = false;
                }
                break;
        }
    }

    private float FreeWrist(PoseFrame frame, bool left)
    {
#if UNITY_EDITOR || FX_DAILY
        if (_sourceWrist != Vector2.zero)
        {
            var support = left ? frame.LeftHandSupport : frame.RightHandSupport;
            return FreeWrist(left ? _sourceWrist.x : _sourceWrist.y, support.Weight, _grabGuardGate,
                _handPlan.Reach > .001f || _handPlan.Pair > .001f || _handVisible);
        }
#endif
        return 1;
    }

    public void ApplyPose(PoseFrame frame)
    {
        if (frame == null || _root == null) return;

        Vector3 forward = Vector3.ProjectOnPlane(_root.TransformDirection(_localForward), Vector3.up);
        if (forward.sqrMagnitude < 1e-5f) forward = Vector3.forward;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

        // 1. Contrapposto S-curve + non-periodic calm weight shift (gated by Basal Ganglia)
        if (_contrappostoGate > 0.01f)
        {
            float slowDrift = Mathf.Sin(_clock * 0.45f) * 0.6f + Mathf.Sin(_clock * 0.21f + 1.1f) * 0.4f;
            float shiftBias = (0.70f + 0.30f * slowDrift) * _contrappostoGate;
            frame.AddWorldRotation(HumanBodyBones.Hips, forward, 4.2f * shiftBias);
            frame.AddWorldRotation(HumanBodyBones.Spine, forward, -2.2f * shiftBias);
            frame.AddWorldRotation(HumanBodyBones.Chest, forward, -2.0f * shiftBias);
            frame.AddWorldRotation(HumanBodyBones.LeftUpperLeg, forward, -3.0f * shiftBias);
            frame.AddWorldRotation(HumanBodyBones.RightUpperLeg, forward, 2.2f * shiftBias);
            frame.AddWorldRotation(HumanBodyBones.LeftLowerLeg, right, 3.6f * Mathf.Max(0f, shiftBias));
        }

        // 2. Subtle clavicle/shoulder & wrist follow-through modulated by LabanEffort
        if (_upperGate > 0.01f)
        {
            float flow = 1f - 0.50f * _effort.Boundness;
            float breath = Mathf.Sin(_clock * 1.42f) * 0.65f + Mathf.Sin(_clock * 0.51f + 0.6f) * 0.35f;
            float shoulderDrop = (2.4f + 1.4f * breath) * flow * _upperGate;
            frame.AddWorldRotation(HumanBodyBones.LeftShoulder, forward, shoulderDrop);
            frame.AddWorldRotation(HumanBodyBones.RightShoulder, forward, -shoulderDrop);
            frame.AddWorldRotation(HumanBodyBones.LeftHand, right, (4.5f + 3.2f * breath) * flow * _upperGate * FreeWrist(frame, true));
            frame.AddWorldRotation(HumanBodyBones.RightHand, right, (3.8f - 2.6f * breath) * flow * _upperGate * FreeWrist(frame, false));
        }

        // 3. Anti-T-Pose GuardedFold during mouse pickup/suspension
        if (_grabGuardGate > 0.01f)
        {
            float g = _grabGuardGate;
            frame.AddWorldRotation(HumanBodyBones.LeftUpperArm, forward, -24f * g);
            frame.AddWorldRotation(HumanBodyBones.RightUpperArm, forward, 24f * g);
            frame.AddWorldRotation(HumanBodyBones.LeftLowerArm, Vector3.up, 28f * g);
            frame.AddWorldRotation(HumanBodyBones.RightLowerArm, Vector3.up, -28f * g);
            frame.AddWorldRotation(HumanBodyBones.LeftUpperLeg, right, -10f * g);
            frame.AddWorldRotation(HumanBodyBones.RightUpperLeg, right, -14f * g);
            frame.AddWorldRotation(HumanBodyBones.LeftLowerLeg, right, 18f * g);
            frame.AddWorldRotation(HumanBodyBones.RightLowerLeg, right, 24f * g);
        }

        if (_benchmark != null && _benchmark.IsActive)
        {
            _leftHand = _rightHand = default;
            return;
        }
        if (_fingerGate <= 0.01f) return;
        ShapeHand(frame, true, frame.LeftHandSupport, _leftCurl, ref _leftHand);
        ShapeHand(frame, false, frame.RightHandSupport, _rightCurl, ref _rightHand);
    }

    private void ShapeHand(PoseFrame frame, bool left, PoseFrame.HandSupport surface, float[] baseCurl,
        ref HandAdjustment adjustment)
    {
        var wrist = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        var proximal = left ? LeftFingerProximal : RightFingerProximal;
        var intermediate = left ? LeftFingerIntermediate : RightFingerIntermediate;
        var distal = left ? LeftFingerDistal : RightFingerDistal;
        if (!frame.HasBone(wrist) || !frame.HasBone(proximal[0]) ||
            !frame.HasBone(proximal[1]) || !frame.HasBone(proximal[3])) return;
        Vector3 origin = Position(frame, wrist);
        Vector3 palm = Position(frame, proximal[1]) - origin;
        if (palm.sqrMagnitude < 1e-8f) return;
        Vector3 direction = palm.normalized;
        Vector3 knuckles = Position(frame, proximal[0]) - Position(frame, proximal[3]);
        Vector3 inward = Vector3.Cross(direction, knuckles).normalized * (left ? -1f : 1f);
        float contact = SupportInfluence(surface, origin, palm.magnitude) * (1f - _grabGuardGate);

        float roll = SurfaceRoll(direction, inward, surface.SurfaceNormal) * contact;
#if UNITY_EDITOR || FX_DAILY
        float surfaceRoll = roll;
#endif
        float lift = 0f;
        if (_divinerGate > .01f && frame.HasBone(HumanBodyBones.Hips) && frame.HasBone(HumanBodyBones.Chest))
        {
            Vector3 hips = Position(frame, HumanBodyBones.Hips);
            float torso = Mathf.Max(.1f, Position(frame, HumanBodyBones.Chest).y - hips.y);
            lift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.30f, .9f, (origin.y - hips.y) / torso));
            Vector3 outside = Vector3.ProjectOnPlane(origin - hips, Vector3.up).normalized;
            float freeRoll = SurfaceRoll(direction, inward, outside) * (1f - lift);
            if (lift > .01f && frame.HasBone(HumanBodyBones.Head))
            {
                Vector3 awayFromFace = (origin - Position(frame, HumanBodyBones.Head)).normalized;
                freeRoll += SurfaceRoll(direction, inward, awayFromFace) * lift;
            }
            roll += freeRoll * _divinerGate * (1f - contact) * .86f;
        }
        if (_grabGuardGate > .01f && frame.HasBone(HumanBodyBones.Chest))
        {
            Vector3 fromChest = origin - Position(frame, HumanBodyBones.Chest);
            float nearChest = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2f, 5f, fromChest.magnitude / palm.magnitude));
            roll += SurfaceRoll(direction, inward, fromChest.normalized) * nearChest * _grabGuardGate * .55f;
        }
#if UNITY_EDITOR || FX_DAILY
        var astral = left ? _astralLeft : _astralRight;
        var arm = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
        var forearm = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
        bool guided = _handDt > 0 && _grabGuardGate < .01f && frame.HasBone(arm) && frame.HasBone(forearm);
        if (guided)
        {
            var opposite = left ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand;
            var eye = left ? HumanBodyBones.LeftEye : HumanBodyBones.RightEye;
            var torso = frame.HasBone(HumanBodyBones.Chest) ? HumanBodyBones.Chest : HumanBodyBones.Spine;
            astral.Observe(left, _handPlan, origin, Position(frame, arm), Position(frame, forearm),
                palm, inward, _handStar, _handVisible, _handDt, _handLife,
                _handLife && frame.HasBone(torso) ? frame.WorldRotation(torso) : Quaternion.identity,
                _handLife && frame.HasBone(opposite) ? Position(frame, opposite) : (Vector3?)null,
                _handLife && frame.HasBone(eye) ? Position(frame, eye) :
                _handLife && frame.HasBone(HumanBodyBones.Head) ? Position(frame,HumanBodyBones.Head) : (Vector3?)null);
            // Keep M21's local plane authoritative during contact.
            if (_handLife) roll = Mathf.Lerp(surfaceRoll, roll, astral.Engagement);
            roll = Mathf.Lerp(roll, astral.Roll, (1f - contact) * astral.Engagement);
        }
        else astral.Reset();
#endif
        float procedural = FreeWrist(frame, left);
#if UNITY_EDITOR || FX_DAILY
        adjustment.Roll = WristSeed(adjustment.Roll, adjustment.Procedural, procedural);
        adjustment.Procedural = procedural;
#endif
        adjustment.Roll = Mathf.Lerp(adjustment.Roll, roll, _handBlend);
        adjustment.Support = Mathf.Lerp(adjustment.Support, contact, _handBlend);
        float appliedRoll = adjustment.Roll * procedural;
        frame.AddWorldRotation(wrist, direction, appliedRoll);
        inward = Quaternion.AngleAxis(appliedRoll, direction) * inward;

#if UNITY_EDITOR || FX_DAILY
        float free = guided ? 1f - contact : 0f;
        WristProbe?.Invoke(left, adjustment.Roll, free * astral.Bend, procedural);
        if (free > 0f && procedural > 0f)
        {
            Vector3 flexAxis = Vector3.Cross(direction, inward).normalized;
            frame.AddWorldRotation(wrist, flexAxis, free * astral.Bend * procedural);
            direction = (Position(frame, proximal[1]) - origin).normalized;
            knuckles = Position(frame, proximal[0]) - Position(frame, proximal[3]);
            inward = Vector3.Cross(direction, knuckles).normalized * (left ? -1f : 1f);
        }
#endif
        float facing = Mathf.Clamp01(Vector3.Dot(inward, -surface.SurfaceNormal));
        float shapeLimit = _divinerGate * (1f - .22f * lift);
        for (int i = 0; i < proximal.Length; i++)
        {
            if (!frame.HasBone(proximal[i]) || !frame.HasBone(intermediate[i])) continue;
#if UNITY_EDITOR || FX_DAILY
            if (free > 0)
                frame.AddWorldRotation(proximal[i], Vector3.Cross(direction, knuckles).normalized,
                    free * astral.Fan(i));
#endif
            Vector3 start = Position(frame, proximal[i]);
            Vector3 middle = Position(frame, intermediate[i]);
            bool hasDistal = frame.HasBone(distal[i]);
            Vector3 last = hasDistal ? Position(frame, distal[i]) : middle;
            Vector3 tip = last + (last - (hasDistal ? middle : start)) * .65f;
            Vector3 hinge = Vector3.Cross(middle - start, inward).normalized;
            float openCurl = RelaxedFingerCurl(i, _effort) * (1f - .30f * lift);
            float curl = Mathf.Lerp(baseCurl[i], openCurl, shapeLimit) * _fingerGate;
#if UNITY_EDITOR || FX_DAILY
            if (guided)
            {
                float gesture = _handLife
                    ? astral.FreeCurl(i, curl, openCurl * _fingerGate)
                    : astral.Curl(i, curl);
                curl = Mathf.Lerp(curl, gesture, free);
            }
#endif
            float clearance = Vector3.Dot(tip - surface.SurfacePoint, surface.SurfaceNormal);
            float safeCurl = ConformCurl(curl, clearance, Vector3.Distance(tip, start), contact * facing);
            adjustment.Curl[i] = Mathf.Lerp(adjustment.Curl[i], safeCurl - curl, _handBlend);
            curl = Mathf.Max(0f, curl + adjustment.Curl[i]);
            float knuckleCurl = curl * .72f, jointCurl = curl * .90f;
#if UNITY_EDITOR || FX_DAILY
            if (_handLife && free > 0f)
            {
                Vector3 first = (middle - start).normalized;
                knuckleCurl = AstralHand.FreeJoint(knuckleCurl, Vector3.Dot(first, inward), free);
                if (hasDistal)
                {
                    Vector3 second = (last - middle).normalized;
                    jointCurl = AstralHand.FreeJoint(jointCurl, Vector3.Dot(Vector3.Cross(first, second), hinge), free);
                }
            }
#endif
            frame.AddWorldRotation(proximal[i], hinge, knuckleCurl);
            frame.AddWorldRotation(intermediate[i], hinge, jointCurl);
            if (hasDistal) frame.AddWorldRotation(distal[i], hinge, curl * .25f);
        }

        var thumb = left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal;
        var thumbMiddle = left ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate;
        if (!frame.HasBone(thumb) || !frame.HasBone(thumbMiddle)) return;
#if UNITY_EDITOR || FX_DAILY
        if (free > 0f)
        {
            Vector3 bone = Position(frame, thumbMiddle) - Position(frame, thumb);
            Vector3 oppose = Vector3.Cross(bone, -knuckles).normalized;
            frame.AddWorldRotation(thumb, oppose, astral.ThumbOpposition * free);
            var end = left ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal;
            if (frame.HasBone(end))
            {
                Vector3 joint = Position(frame, thumbMiddle);
                Vector3 jointAxis = Vector3.Cross(Position(frame, end) - joint, inward).normalized;
                frame.AddWorldRotation(thumbMiddle, jointAxis, astral.ThumbFlexion * free);
            }
        }
#endif
        Vector3 thumbAxis = Vector3.Cross(Position(frame, thumbMiddle) - Position(frame, thumb), inward).normalized;
        float thumbCurl = Mathf.Lerp(10f + 8f * _grabGuardGate, 4f, adjustment.Support);
        thumbCurl = Mathf.Lerp(thumbCurl, 2f + 2f * lift, _divinerGate);
#if UNITY_EDITOR || FX_DAILY
        if (_handLife) thumbCurl *= 1f - .60f * free;
#endif
        frame.AddWorldRotation(thumb, thumbAxis, thumbCurl * _fingerGate);
    }

    private static Vector3 Position(PoseFrame frame, HumanBodyBones bone) => frame.WorldMatrix(bone).GetColumn(3);

    private static float RelaxedFingerCurl(int finger, LabanEffort effort) =>
        (7f + 2.5f * finger) * (.85f + .30f * effort.Boundness);

    internal static float SupportInfluence(PoseFrame.HandSupport surface, Vector3 wrist, float palmLength)
    {
        float reach = Vector3.Distance(surface.WristTarget, wrist) / palmLength;
        return surface.Weight * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.35f, 1.45f, reach)));
    }

    internal static float SurfaceRoll(Vector3 direction, Vector3 inward, Vector3 normal)
    {
        Vector3 goal = Vector3.ProjectOnPlane(-normal, direction);
        if (goal.sqrMagnitude < .001f) return 0f;
        return Mathf.Clamp(Vector3.SignedAngle(inward, goal, direction), -36f, 36f);
    }

    internal static float ConformCurl(float curl, float clearance, float span, float weight)
    {
        if (span < .001f || weight <= 0f) return curl;
        float limit = Mathf.Asin(Mathf.Clamp01(clearance / span)) * Mathf.Rad2Deg / 1.87f;
        return Mathf.Lerp(curl, Mathf.Min(curl, limit), weight);
    }

    public static void EvaluateFingerTargets(FingerSynergyId id, LabanEffort effort, out float[] leftDeg, out float[] rightDeg)
    {
        float tension = 0.85f + 0.30f * effort.Boundness;
        switch (id)
        {
            case FingerSynergyId.SleeveGather:
                leftDeg = new[] { 16f * tension, 22f * tension, 28f * tension, 34f * tension };
                rightDeg = new[] { 16f * tension, 22f * tension, 28f * tension, 34f * tension };
                break;
            case FingerSynergyId.DivinerPoint:
                leftDeg = new[] { 14f, 20f, 26f, 32f };
                rightDeg = new[] { 6f, 18f, 32f, 38f }; // Right index gently poised while ring/little curl
                break;
            case FingerSynergyId.ChinPoise:
                leftDeg = new[] { 18f, 24f, 30f, 36f };
                rightDeg = new[] { 8f, 14f, 26f, 34f }; // Delicate chin-rest curve
                break;
            case FingerSynergyId.GuardedFold:
                leftDeg = new[] { 34f, 40f, 44f, 48f };
                rightDeg = new[] { 34f, 40f, 44f, 48f };
                break;
            default: // RelaxedCurl
                leftDeg = new[] { RelaxedFingerCurl(0, effort), RelaxedFingerCurl(1, effort),
                    RelaxedFingerCurl(2, effort), RelaxedFingerCurl(3, effort) };
                rightDeg = (float[])leftDeg.Clone();
                break;
        }
    }
}

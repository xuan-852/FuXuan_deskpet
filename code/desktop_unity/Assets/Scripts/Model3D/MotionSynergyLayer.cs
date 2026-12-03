using FuXuanPet.Core.Autonomy;
using UnityEngine;

/// <summary>
/// Physiological motor-synergy &amp; Basal Ganglia DOF gating layer (Order 10).
/// Sits after MicroLife (8) and BoundaryLean (9), and before LookAt (12) and LookBackBenchmark (13):
/// - Releases Contrapposto weight-shift + upper-limb synergy during calm/standing postures;
/// - Suppresses stiff T-pose arm flare during mouse grab (GuardedFold);
/// - Drives 20+ finger DOFs via 5 physiological synergy bases modulated by LabanEffort;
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
    private bool _hasOwnedExternalMorph;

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
            frame.AddWorldRotation(HumanBodyBones.LeftHand, right, (4.5f + 3.2f * breath) * flow * _upperGate);
            frame.AddWorldRotation(HumanBodyBones.RightHand, right, (3.8f - 2.6f * breath) * flow * _upperGate);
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

        // 4. 20+ Finger DOFs via 5 physiological synergy bases (yields if LookBackBenchmark is active)
        if (_fingerGate > 0.01f && (_benchmark == null || !_benchmark.IsActive))
        {
            for (int i = 0; i < 4; i++)
            {
                float lDeg = _leftCurl[i] * _fingerGate;
                float rDeg = -_rightCurl[i] * _fingerGate;
                frame.AddWorldRotation(LeftFingerProximal[i], forward, lDeg * 0.72f);
                frame.AddWorldRotation(LeftFingerIntermediate[i], forward, lDeg * 0.90f);
                frame.AddWorldRotation(RightFingerProximal[i], forward, rDeg * 0.72f);
                frame.AddWorldRotation(RightFingerIntermediate[i], forward, rDeg * 0.90f);
            }
            frame.AddWorldRotation(HumanBodyBones.LeftThumbProximal, Vector3.up, -12f * _fingerGate);
            frame.AddWorldRotation(HumanBodyBones.RightThumbProximal, Vector3.up, 12f * _fingerGate);
        }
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
                leftDeg = new[] { 12f * tension, 16f * tension, 22f * tension, 28f * tension };
                rightDeg = new[] { 12f * tension, 16f * tension, 22f * tension, 28f * tension };
                break;
        }
    }
}

using System;
using System.Collections.Generic;

namespace FuXuanPet.Soul
{
    // Semantic motivation families. None of these names maps to a fixed animation
    // clip or fixed timeline; each is a continuous parameter-space target family.
    public enum SoulIntentFamily
    {
        QuietPresence = 0,
        AttendStimulus = 1,
        InvestigateReach = 2,
        ApproachUser = 3,
        Reposition = 4,
        ExpressAffect = 5,
        SelfSoothe = 6,
        RestSettle = 7,
        ShareWonder = 8,
        SpeechEmbodied = 9
    }

    public enum SoulOutcomeKind
    {
        Completed = 0,
        Stalled = 1,
        Blocked = 2,
        InterruptedByUser = 3,
        Superseded = 4,
        SafetyVeto = 5,
        PartialProgress = 6
    }

    public enum SoulSuccessKind
    {
        HoldAttitude = 0,      // maintain continuous posture/affect for flexible horizon
        WristReach = 1,        // requires measured wrist elevation/progress evidence
        RelocateStage = 2,     // requires measured stage position displacement
        OrientGaze = 3,        // requires gaze orientation + dwell
        SpeechBound = 4        // ends with speech turn or explicit interruption
    }

    public static class SoulMath
    {
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static double Clamp01(double v) => v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
    }

    public struct SoulDriveState
    {
        public float Energy;     // 0..1 physical reserve
        public float Curiosity;  // 0..1
        public float Social;     // 0..1 desire for closeness/attention
        public float Absorption; // 0..1 quiet absorption in own world
        public float RestNeed;   // 0..1
        public float Valence;    // -1..1
        public float Arousal;    // 0..1
        public float Tension;    // 0..1
        public float Warmth;     // 0..1 toward user

        public static SoulDriveState Baseline() => new SoulDriveState
        {
            Energy = 0.78f, Curiosity = 0.42f, Social = 0.44f, Absorption = 0.48f,
            RestNeed = 0.26f, Valence = 0.12f, Arousal = 0.34f, Tension = 0.14f, Warmth = 0.55f
        };

        public void ClampAll()
        {
            Energy = SoulMath.Clamp01(Energy); Curiosity = SoulMath.Clamp01(Curiosity);
            Social = SoulMath.Clamp01(Social); Absorption = SoulMath.Clamp01(Absorption);
            RestNeed = SoulMath.Clamp01(RestNeed); Valence = SoulMath.Clamp(Valence, -1f, 1f);
            Arousal = SoulMath.Clamp01(Arousal); Tension = SoulMath.Clamp01(Tension);
            Warmth = SoulMath.Clamp01(Warmth);
        }

        public string ContextBucket(bool flow, int hour)
        {
            int night = (hour >= 22 || hour < 7) ? 1 : 0;
            int en = Energy < 0.42f ? 0 : (Energy > 0.72f ? 2 : 1);
            return (flow ? "flow" : "free") + "_n" + night + "_e" + en;
        }
    }

    public struct SoulStimulus
    {
        public double TimeSec;         // monotonic seconds
        public float UserFlow;         // 0..1 user typing/concentration
        public float NoveltyCue;       // 0..1 fresh environmental cue salience
        public float CueBearing;       // -1..1 relative horizontal bearing (positive = screen right)
        internal float? WorkPalmOffsetHeights { get; set; } // measured hand target, independent of desktop cursor
        public float CueOffsetHeights; // geometric signed offset from avatar to cue in body heights (screen-right positive)
        public float CueHeight;        // -1..1 relative vertical cue offset
        // Optional body-local observations. A zero id keeps the historical
        // untracked cue contract. No name or object semantics travel here.
        public int VisualId;
        // The screen is a visual plane. Its pointer is not a hand target.
        public bool VisualOnlyCue;
        public float VisualGain;        // bounded local forecast, never a receipt
        public float VisualDwell;       // continuous post-commit seconds for this goal
        public bool UserAbsent;
        public bool UserEngaged;       // active conversation turn
        public bool UserSpeaking;      // avatar mouth is speaking
        public float SpeechProgress;  // 0..1 estimated speech progress
        public float TextValence, TextArousal, TextWarmth, TextOpenness, TextGestureEnergy;
        public bool HardInterrupt;    // grab/drag/pause/user-direct-call/epoch hard preemption edge
        public bool ControlAvailable; // control authority allows autonomous body drive
        public long ControlEpoch;
        public bool OnGround, Dragging, Paused, MotionLocked, ScreenOwnsPose, SpaceValid;
        public bool BodyStable;       // measured M17 feedback stability
        public string M17Operation;   // hold/walk/face/stop
        public bool M17Declined;      // worker safety decline (environment verdict)
        public float LeftWristProgress, RightWristProgress; // measured wrist elevation
        public float MeasuredGazeX, MeasuredGazeY; // measured normalized eye/gaze direction
        public float BodySpeed;       // measured m/s
        public bool Locomoting;
        public float StageOffsetHeights; // current signed stage position relative to home in body heights (screen-right positive)
        public float RoomLeftMetres, RoomRightMetres; // available stage margins from current position (screen-left / screen-right positive metres)
        public int HourOfDay;
    }

    // Continuous M18Goal-compatible 10D motor space. Sanitize enforces both
    // worker.py validation and M18Goal constructor invariants before any body use.
    [Serializable]
    public struct SoulBodyParam
    {
        public int Side;
        public float Reach, Lift, Spread, Pair, Offset, Depth, Bend, Incline, Brace;

        public const float MinActiveReach = 0.06f;

        public static SoulBodyParam Neutral => default;

        public SoulBodyParam Sanitize()
        {
            SoulBodyParam r = this;
            r.Reach = SoulMath.Clamp(r.Reach, 0f, 1f);
            if (r.Reach < MinActiveReach)
                return default; // exact rest condition; worker rejects reach==0 with bend/pair
            r.Side = r.Side >= 0 ? 1 : -1;
            r.Lift = SoulMath.Clamp(r.Lift, -1f, 1f);
            r.Spread = SoulMath.Clamp(r.Spread, -1f, 1f);
            r.Pair = SoulMath.Clamp(r.Pair, 0f, 1f);
            r.Offset = r.Pair < 0.02f ? 0f : SoulMath.Clamp(r.Offset, -1f, 1f);
            r.Depth = SoulMath.Clamp(r.Depth, -1f, 1f);
            r.Bend = SoulMath.Clamp(r.Bend, 0f, 1f);
            r.Incline = SoulMath.Clamp(r.Incline, 0f, 1f);
            if (r.Incline < 0.08f) r.Incline = 0f; // avoid tiny whole-body noise triggers
            if (r.Bend < 0.08f) r.Bend = 0f;
            r.Brace = SoulMath.Clamp(r.Brace, 0f, 1f);
            if (r.Brace < 0.05f || r.Pair < 0.05f || r.Incline < 0.08f)
                r.Brace = 0f;
            if (r.Brace > 0f && r.Incline < 0.15f) r.Incline = 0.15f;
            // Keep wrist off extreme overhead hazard corner unless intentionally exploring it
            return r;
        }

        public static float Distance(SoulBodyParam a, SoulBodyParam b)
        {
            float sideDiff = (a.Side != b.Side && (a.Reach >= MinActiveReach && b.Reach >= MinActiveReach)) ? 0.55f : 0f;
            float d = 1.2f * (a.Reach - b.Reach) * (a.Reach - b.Reach)
                + 0.8f * (a.Lift - b.Lift) * (a.Lift - b.Lift)
                + 0.5f * (a.Spread - b.Spread) * (a.Spread - b.Spread)
                + 0.8f * (a.Pair - b.Pair) * (a.Pair - b.Pair)
                + 0.35f * (a.Offset - b.Offset) * (a.Offset - b.Offset)
                + 0.4f * (a.Depth - b.Depth) * (a.Depth - b.Depth)
                + 0.9f * (a.Bend - b.Bend) * (a.Bend - b.Bend)
                + 0.8f * (a.Incline - b.Incline) * (a.Incline - b.Incline)
                + 0.8f * (a.Brace - b.Brace) * (a.Brace - b.Brace)
                + sideDiff * sideDiff;
            return (float)Math.Sqrt(d);
        }

        // Pure linear interpolation of continuous goal parameters. The downstream M17
        // neural motion model interpolates physical poses continuously; no multiplicative
        // damping here (per-tick damping caused steady-state reach attenuation).
        public static SoulBodyParam Interpolate(SoulBodyParam a, SoulBodyParam b, float t)
        {
            t = SoulMath.Clamp01(t);
            SoulBodyParam r;
            r.Side = t < 0.5f ? a.Side : b.Side;
            r.Reach = SoulMath.Lerp(a.Reach, b.Reach, t);
            r.Lift = SoulMath.Lerp(a.Lift, b.Lift, t);
            r.Spread = SoulMath.Lerp(a.Spread, b.Spread, t);
            r.Pair = SoulMath.Lerp(a.Pair, b.Pair, t);
            r.Offset = SoulMath.Lerp(a.Offset, b.Offset, t);
            r.Depth = SoulMath.Lerp(a.Depth, b.Depth, t);
            r.Bend = SoulMath.Lerp(a.Bend, b.Bend, t);
            r.Incline = SoulMath.Lerp(a.Incline, b.Incline, t);
            r.Brace = SoulMath.Lerp(a.Brace, b.Brace, t);
            return r.Sanitize();
        }

        public float[] ToVector()
        {
            return new[] { (float)Side * Reach, Reach, Lift, Spread, Pair, Offset, Depth, Bend, Incline, Brace };
        }
    }

    public struct SoulAffectParam
    {
        public float HeadTiltRollDeg; // [-10, 10]
        public float HeadNodDeg;      // [-8, 10] positive = nod down
        public float LeanForwardDeg;  // [-5, 10]
        public float LeanSideDeg;     // [-7, 7]
        public float ChestTwistDeg;   // [-12, 12]
        public float Openness;        // [-1, 1]
        public float GazeX;           // [-1, 1]
        public float GazeY;           // [-1, 1]
        public float EffortTime;      // 0 = sustain, 1 = quick/sudden (Laban time)
        public float EffortWeight;    // 0 = light, 1 = strong
        public float EffortFlow;      // 0 = bound, 1 = free
        public string ExpressionKey;  // semantic affect preset name for face tracks

        public static SoulAffectParam Calm() => new SoulAffectParam
        {
            HeadTiltRollDeg = 0f, HeadNodDeg = 0f, LeanForwardDeg = 1.5f, LeanSideDeg = 0f,
            ChestTwistDeg = 0f, Openness = 0f, GazeX = 0f, GazeY = 0f,
            EffortTime = 0.25f, EffortWeight = 0.28f, EffortFlow = 0.55f, ExpressionKey = "neutral"
        };

        public SoulAffectParam Sanitize()
        {
            SoulAffectParam r = this;
            r.HeadTiltRollDeg = SoulMath.Clamp(r.HeadTiltRollDeg, -10f, 10f);
            r.HeadNodDeg = SoulMath.Clamp(r.HeadNodDeg, -8f, 10f);
            r.LeanForwardDeg = SoulMath.Clamp(r.LeanForwardDeg, -5f, 10f);
            r.LeanSideDeg = SoulMath.Clamp(r.LeanSideDeg, -7f, 7f);
            r.ChestTwistDeg = SoulMath.Clamp(r.ChestTwistDeg, -12f, 12f);
            r.Openness = SoulMath.Clamp(r.Openness, -1f, 1f);
            r.GazeX = SoulMath.Clamp(r.GazeX, -1f, 1f);
            r.GazeY = SoulMath.Clamp(r.GazeY, -1f, 1f);
            r.EffortTime = SoulMath.Clamp01(r.EffortTime);
            r.EffortWeight = SoulMath.Clamp01(r.EffortWeight);
            r.EffortFlow = SoulMath.Clamp01(r.EffortFlow);
            if (string.IsNullOrEmpty(r.ExpressionKey)) r.ExpressionKey = "neutral";
            return r;
        }

        public static SoulAffectParam Lerp(SoulAffectParam a, SoulAffectParam b, float t)
        {
            t = SoulMath.Clamp01(t);
            return new SoulAffectParam
            {
                HeadTiltRollDeg = SoulMath.Lerp(a.HeadTiltRollDeg, b.HeadTiltRollDeg, t),
                HeadNodDeg = SoulMath.Lerp(a.HeadNodDeg, b.HeadNodDeg, t),
                LeanForwardDeg = SoulMath.Lerp(a.LeanForwardDeg, b.LeanForwardDeg, t),
                LeanSideDeg = SoulMath.Lerp(a.LeanSideDeg, b.LeanSideDeg, t),
                ChestTwistDeg = SoulMath.Lerp(a.ChestTwistDeg, b.ChestTwistDeg, t),
                Openness = SoulMath.Lerp(a.Openness, b.Openness, t),
                GazeX = SoulMath.Lerp(a.GazeX, b.GazeX, t),
                GazeY = SoulMath.Lerp(a.GazeY, b.GazeY, t),
                EffortTime = SoulMath.Lerp(a.EffortTime, b.EffortTime, t),
                EffortWeight = SoulMath.Lerp(a.EffortWeight, b.EffortWeight, t),
                EffortFlow = SoulMath.Lerp(a.EffortFlow, b.EffortFlow, t),
                ExpressionKey = t < 0.5f ? a.ExpressionKey : b.ExpressionKey
            };
        }
    }

    // Session-local reference only. The host owns the work and validates the receipt.
    public sealed class SoulWorkInterest
    {
        public readonly string Role, EventId, Receipt;
        public readonly int CharacterEpoch;
        internal readonly double Until;
        internal string Key => "work:" + Role + ":" + CharacterEpoch + ":" + EventId;

        internal SoulWorkInterest(string role, int characterEpoch, string eventId, string receipt, double until)
        {
            Role = role;
            CharacterEpoch = characterEpoch;
            EventId = eventId;
            Receipt = receipt;
            Until = until;
        }
    }

    public struct SoulIntentOption
    {
        internal SoulWorkInterest Work;
        public SoulIntentFamily Family;
        public SoulBodyParam Body;
        public SoulAffectParam Affect;
        public SoulSuccessKind SuccessKind;
        public float TargetWristProgress; // measured threshold for WristReach
        public float TargetStageDelta;    // desired signed change in stage offset (body heights, screen-right positive)
        public float ExpectedDuration;    // flexible horizon in seconds (not a fixed playback timer)
        public float NoveltySignature;    // deterministic hash of parameter shape for satiation
        public string ReasonTag;          // why this candidate was proposed (auditable)
        public bool FromLlmWish;
        public bool TargetsCue;
        // Soft open-loop pull for resuming an unresolved goal thread (scoring only, never body-forced).
        public float OpenThreadScoreBonus;
    }

    public struct SoulReceipt
    {
        public SoulIntentFamily Family;
        public SoulOutcomeKind Outcome;
        public float Progress;     // measured 0..1
        public float EnergyCost;   // estimated physical cost 0..1
        public float DurationSec;
        public double TimeSec;
        public string Reason;
        public SoulBodyParam BodyAtEnd;
        public string ContextBucket;
    }
}

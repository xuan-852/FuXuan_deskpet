#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M2;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    public enum ContextEventKind : byte { None, WindowMove, WindowOpen, WindowResize, WindowVanish, WorkLocus, VisualChange }

    // Layer 1: perceivable facts. Coarse screen fractions, cell pitch and rhythm
    // counts only. No window handle, title, pixel, key code, application identity
    // or software-specific rule crosses this value boundary. Vanish carries its
    // previous coarse centre only for cancelling an existing gaze, never as a target.
    public readonly struct ContextObservation
    {
        public readonly double Now;
        public readonly long Epoch;
        public readonly bool Authorized, ExpressReady, OnGround, Flow, HasCaret, Typing;
        public readonly float ActorX, Yaw, CellX, CaretX, CaretY;
        public readonly ContextEventKind WindowKind;
        public readonly float WX, WY, WW, WH, WStrength;
        public readonly float Curiosity, Absorption, Rest;
        // Coarse pixel-diff hotspot from the existing authorized ScreenChanges
        // pipeline (screen fraction + cluster strength). Never pixels or titles.
        public readonly bool HasVisualChange, VisualAuthorized;
        public readonly float VisualX, VisualY, VisualStrength;
        public readonly float NoseBearingDeg, HeadXFrac;

        public ContextObservation(double now, long epoch, bool authorized, bool expressReady, bool onGround,
            float actorX, float yaw, float cellX, bool flow, bool hasCaret, float caretX, float caretY, bool typing,
            ContextEventKind windowKind, float wx, float wy, float ww, float wh, float wStrength,
            float curiosity = .5f, float absorption = .2f, float rest = .2f,
            bool visualFresh = false, float visualX = 0, float visualY = 0, float visualStrength = 0, bool visualAuthorized = false,
            float noseBearingDeg = 0, float headXFrac = .5f)
        {
            Now = now; Epoch = epoch; Authorized = authorized; ExpressReady = expressReady; OnGround = onGround;
            ActorX = actorX; Yaw = yaw; CellX = cellX; Flow = flow;
            HasCaret = hasCaret; CaretX = caretX; CaretY = caretY; Typing = typing;
            WindowKind = windowKind; WX = wx; WY = wy; WW = ww; WH = wh; WStrength = wStrength;
            Curiosity = curiosity; Absorption = absorption; Rest = rest;
            VisualAuthorized = visualAuthorized;
            VisualX = visualX; VisualY = visualY; VisualStrength = visualStrength;
            NoseBearingDeg = noseBearingDeg; HeadXFrac = headXFrac;
            HasVisualChange = visualFresh && visualAuthorized && visualStrength > .02f &&
                !float.IsNaN(visualX) && !float.IsNaN(visualY) &&
                visualX >= 0 && visualX <= 1 && visualY >= 0 && visualY <= 1;
        }

        // A current visible rectangle for Move/Open/Resize; never for Vanish.
        public bool HasWindowTarget =>
            WindowKind == ContextEventKind.WindowMove || WindowKind == ContextEventKind.WindowOpen ||
            WindowKind == ContextEventKind.WindowResize;

        public Vector2 WindowCentre => new Vector2(WX, WY);

        public static ContextEventKind ClassifyWindow(in LifeWindowPulse w)
        {
            if (!(w.Strength > .02f) || float.IsNaN(w.Strength)) return ContextEventKind.None;
            if (w.Gone) return ContextEventKind.WindowVanish;
            if (w.Appeared) return ContextEventKind.WindowOpen;
            if (Mathf.Abs(w.DX) < 1e-6f && Mathf.Abs(w.DY) < 1e-6f) return ContextEventKind.WindowResize;
            return ContextEventKind.WindowMove;
        }

        public static ContextObservation Capture(M18Input input, R32Workspace.Sample workspace,
            LifeWindowPulse window, float yaw, bool authorized, bool expressReady,
            bool visualFresh = false, Vector2 visualPosition = default, float visualStrength = 0, bool visualAuthorized = false,
            float noseBearingDeg = 0, float headXFrac = .5f)
        {
            bool hasCaret = workspace.Valid && workspace.HasCaret;
            var kind = ClassifyWindow(window);
            bool validBox = window.Width > 0 && window.Height > 0 &&
                window.X >= 0 && window.X <= 1 && window.Y >= 0 && window.Y <= 1;
            return new ContextObservation(input.Desktop.Now, input.Desktop.Control, authorized, expressReady,
                input.Desktop.OnGround, input.ActorX, yaw, input.CellX, input.Sense.Flow,
                hasCaret, hasCaret ? workspace.CaretX : 0, hasCaret ? workspace.CaretY : 0,
                workspace.Valid && workspace.Typing,
                validBox ? kind : ContextEventKind.None, validBox ? window.X : 0, validBox ? window.Y : 0,
                validBox ? window.Width : 0, validBox ? window.Height : 0, validBox ? window.Strength : 0,
                input.Drives.Curiosity, input.Drives.Absorption, input.Drives.RestDrive,
                visualFresh, visualPosition.x, visualPosition.y, visualStrength, visualAuthorized, noseBearingDeg, headXFrac);
        }
    }

    // Extended shared-attention policy. Runs on the same R37AttentionPort and
    // reuses the renderer's Flow lease, gaze, witness and reset owners. It never
    // writes bones, requests turns/steps, reaches for a point or owns a sensor.
    public interface IContextAttention37 : global::ISharedAttention
    {
        bool OfferContext(ref M18Plan plan, in ContextObservation context);
        string Reason { get; }
        ContextEventKind ActiveKind { get; }
        bool IsPresenting { get; }
        float AimUncertainty { get; }
        int WitnessCount { get; }
        global::FuXuanPet.Core.M2.IScreenChangeDetector CreatePixelDetector(global::FuXuanPet.Core.M2.ScreenPerceptionProfile profile);
    }

    public static class ContextGate
    {
        public static bool Open(in ContextObservation c)
        {
            return c.Authorized && c.ExpressReady && c.OnGround && c.Epoch >= 0 &&
                c.Now >= 0 && !double.IsNaN(c.Now) && !double.IsInfinity(c.Now) &&
                !float.IsNaN(c.ActorX) && c.ActorX >= 0 && c.ActorX <= 1 &&
                !float.IsNaN(c.CellX) && c.CellX >= 0 && c.CellX <= .1f;
        }
    }

    // Layer 2: salience, novelty and cooldown rules (pure functions).
    public static class ContextWorth
    {
        public const float LocusTransferDistance = .16f;
        public const float LocusStableSeconds = .75f;
        public const float LocusAbsentBreakSeconds = 4f;
        public const float LocusTransferCooldown = 14f;
        public const float LocusSameReturnAbsence = 60f;
        public const float DiscreteCooldown = 16f;
        public const float DiscreteMemoryRadius = .10f;
        public const float WarmupSeconds = 2.0f;
        public const float VisualMinStrength = .22f;
        public const float VisualSameSpotCooldown = 26f;
        public const float VisualNewSpotCooldown = 8f;
        public const float VisualSameSpotRadius = .12f;

        public static float DriveFactor(float curiosity, float absorption, float rest)
        {
            float c = Mathf.Clamp01(curiosity), a = Mathf.Clamp01(absorption), r = Mathf.Clamp01(rest);
            return Mathf.Clamp(.75f + .45f*c - .15f*a - .12f*r, .5f, 1.2f);
        }

        public static float DiscreteScore(ContextEventKind kind, float strength, float driveFactor)
        {
            float baseScore = kind == ContextEventKind.WindowOpen ? .56f : .50f;
            float normal = Mathf.Clamp01(strength / .65f);
            return baseScore * Mathf.Lerp(.7f, 1f, normal) * driveFactor;
        }

        public static float MoveScore(float strength, float driveFactor)
        {
            return (.42f + .15f * Mathf.Clamp01(strength)) * driveFactor;
        }

        public static float LocusScore(float driveFactor) => .46f * driveFactor;

        public static float VisualScore(float strength, float driveFactor) =>
            Mathf.Clamp01(.38f + .45f * Mathf.Clamp01(strength)) * driveFactor;
    }

    // Layer 3: bounded expression envelope, gaze weight and head participation.
    public static class ContextExpression
    {
        public static Vector2 Aim(Vector2 raw) =>
            new Vector2(Mathf.Clamp(raw.x, .02f, .98f), Mathf.Clamp(raw.y, .02f, .98f));

        public static float Weight(ContextEventKind kind, float score)
        {
            switch (kind)
            {
                case ContextEventKind.WindowOpen: return .78f;
                case ContextEventKind.VisualChange: return .66f;
                case ContextEventKind.WindowResize: return .72f;
                case ContextEventKind.WindowMove: return Mathf.Lerp(.60f, .76f, Mathf.Clamp01(score));
                default: return .64f;
            }
        }

        public static bool FollowHead(ContextEventKind kind, Vector2 aim, float actorX)
        {
            float dx = Mathf.Abs(aim.x - actorX);
            return kind == ContextEventKind.WindowMove ? dx >= .09f : dx >= .06f;
        }

        public static float Duration(ContextEventKind kind)
        {
            switch (kind)
            {
                case ContextEventKind.WindowOpen: return 1.35f;
                case ContextEventKind.WindowResize: return 1.20f;
                case ContextEventKind.WindowMove: return 1.50f;
                case ContextEventKind.VisualChange: return 1.25f;
                default: return 1.30f;
            }
        }
    }

    public sealed class ContextAttention37 : IContextAttention37
    {
        GazeDwell witness;
        double ownerStart = -1, lastCore = -1, lastLocusTypingAt = -100, locusAbsentSince = -1;
        long owner = -1;
        bool looking, followHead;
        ContextEventKind activeKind = ContextEventKind.None;
        Vector2 currentAim;
        double episodeEnd = -1;
        float lastActorX;

        bool clusterValid;
        Vector2 clusterPoint;
        double clusterSince = -1;
        bool hasLastLocusLook;
        Vector2 lastLocusAim;
        double lastLocusLookAt = -100;

        bool hasLastDiscrete;
        ContextEventKind lastDiscreteKind = ContextEventKind.None;
        Vector2 lastDiscreteAim;
        double lastDiscreteAt = -100;

        double lastMovePulse = -100, lastMoveEnd = -100;
        float moveBudget = 1f, budget = 1f;
        bool moveSpent, spent;

        bool resumeAfterLongAbsence, prevTyping;
        bool hasLastVisualLook;
        Vector2 lastVisualAim;
        double lastVisualAt = -100;

        bool pendingDiscrete;
        ContextEventKind pendingKind;
        Vector2 pendingAim;
        double pendingUntil;
        float pendingStrength;
        bool pendingVisual;
        Vector2 pendingVisualAim;
        double pendingVisualUntil;
        float pendingVisualStrength;
        // Activity47 separates candidate evaluation from acquisition. A preview
        // must never spend the glance cooldown or write a motor proposal.
        ContextEventKind proposed47;
        Vector2 proposedAim47;

        public string Reason { get; private set; } = "none";
        public ContextEventKind ActiveKind => looking ? activeKind : ContextEventKind.None;
        public bool IsPresenting => looking;
        public float AimUncertainty { get; private set; }
        public int WitnessCount { get; private set; }
        public global::FuXuanPet.Core.M2.IScreenChangeDetector CreatePixelDetector(global::FuXuanPet.Core.M2.ScreenPerceptionProfile profile) =>
            new global::FuXuanPet.Core.M2.RegionChangeDetector(profile);

        static bool Reachable(in ContextObservation c, Vector2 aim)
        {
            float targetDeg = Mathf.Atan2(aim.x - c.HeadXFrac, .16f) * Mathf.Rad2Deg;
            return Mathf.Abs(Mathf.DeltaAngle(c.NoseBearingDeg, targetDeg)) <= 75f;
        }
        public float Weight { get; private set; }
        public bool FollowHead => looking && followHead;

        public void Reset()
        {
            proposed47 = ContextEventKind.None;
            proposedAim47 = default;
            ownerStart = lastCore = clusterSince = -1;
            lastLocusTypingAt = -100; locusAbsentSince = -1;
            owner = -1;
            looking = followHead = false;
            Weight = 0;
            activeKind = ContextEventKind.None;
            currentAim = default;
            episodeEnd = -1;
            lastActorX = 0;
            clusterValid = false;
            clusterPoint = default;
            hasLastLocusLook = false;
            lastLocusAim = default;
            lastLocusLookAt = -100;
            hasLastDiscrete = false;
            lastDiscreteKind = ContextEventKind.None;
            lastDiscreteAim = default;
            lastDiscreteAt = -100;
            lastMovePulse = -100; lastMoveEnd = -100;
            moveBudget = budget = 1f;
            moveSpent = spent = false;
            pendingDiscrete = false;
            pendingVisual = false; pendingVisualAim = default; pendingVisualUntil = 0; pendingVisualStrength = 0;
            resumeAfterLongAbsence = prevTyping = false;
            hasLastVisualLook = false; lastVisualAim = default; lastVisualAt = -100;
            witness = default;
            WitnessCount = 0;
            AimUncertainty = 0;
            Reason = "none";
        }

        public bool Live(long epoch, double now) =>
            looking && owner == epoch && now >= lastCore && now - lastCore <= .45;

        public bool Witness(long epoch, double now, Vector2 aim, Vector2 eyes, Vector2 head, bool follow)
        {
            if (!Live(epoch, now)) return false;
            witness.Commit(now, aim, eyes, head, follow);
            if (!witness.TryConsume(now)) return false;
            WitnessCount++;
            return true;
        }

        // Legacy bridge on ISharedAttention (e.g. direct SharedAttentionAdapter use).
        public bool Decide(DesktopDecisionSample observation, float curiosity, float absorption, bool canGlance)
        {
            var view = observation.View;
            var kind = view.Desktop && view.VisualId > 0 && view.Strength > .02f
                ? ContextEventKind.WindowMove : ContextEventKind.None;
            var ctx = new ContextObservation(observation.Now, observation.Control, true, canGlance,
                observation.OnGround, .5f, 0, .0156f, true, false, 0, 0, false,
                kind, kind == ContextEventKind.None ? 0 : view.X, kind == ContextEventKind.None ? 0 : view.Y,
                .2f, .2f, kind == ContextEventKind.None ? 0 : view.Strength,
                curiosity, absorption, 0);
            return TickCore(in ctx, true);
        }

        public bool OfferContext(ref M18Plan plan, in ContextObservation context)
        {
            // Only borrow an unoccupied gaze slot: never arms, steps, turns or
            // a competing look. Checked BEFORE salience consumes an offer.
            bool canBorrow = plan.Look == M18Focus.None && !plan.Desktop && plan.Focus == M18Focus.None &&
                plan.Reach <= 0 && !plan.Carrying && plan.Brace <= 0 && plan.Step == 0 && plan.Turn == 0;
            if (!TickCore(in context, canBorrow)) return false;
            WriteGlance(ref plan);
            return true;
        }

        void WriteGlance(ref M18Plan plan)
        {
            plan.Motive = "glimpse";
            plan.Desktop = true;
            plan.Look = M18Focus.Horizon;
            plan.X = currentAim.x;
            plan.Y = currentAim.y;
            plan.FollowWithHead = followHead;
            Weight = ContextExpression.Weight(activeKind, 1f);
        }

        internal void Release47()
        {
            if (looking) EndEpisode("released");
            witness = default;
            currentAim = pendingAim = pendingVisualAim = proposedAim47 = default;
            pendingVisual = pendingDiscrete = false;
            proposed47 = ContextEventKind.None;
        }

        internal bool Preview47(in ContextObservation c, bool eligible, bool pixel, bool caret)
        {
            proposed47 = ContextEventKind.None;
            bool ready = TickCore(in c, eligible, true, pixel, caret);
            if (!ready) return false;
            var kind = looking ? activeKind : proposed47;
            // A window or caret event must not borrow a pixel's activity ticket.
            if ((kind == ContextEventKind.VisualChange) == pixel &&
                (kind == ContextEventKind.WorkLocus) == caret) return true;
            Release47();
            Reason = "other-source";
            return false;
        }

        internal bool Commit47(ref M18Plan plan)
        {
            if (!looking && proposed47 == ContextEventKind.None) return false;
            if (!looking) BeginEpisode(proposed47, proposedAim47, lastCore);
            proposed47 = ContextEventKind.None;
            WriteGlance(ref plan);
            return true;
        }

        // R51 ranks currently permitted sources in one pass. Preview carries
        // no action authority and shares the same gaze budget as R45.
        internal ContextEventKind Preview51(in ContextObservation c, bool window, bool pixel, bool caret)
        {
            proposed47 = ContextEventKind.None;
            if (!window) pendingDiscrete = false;
            if (!pixel) pendingVisual = false;
            if (!TickCore(in c, window || pixel || caret, true, pixel, caret, true, window))
                return ContextEventKind.None;
            return looking ? activeKind : proposed47;
        }

        bool TickCore(in ContextObservation c, bool canBorrow, bool preview47 = false,
            bool pixel = false, bool caret = false, bool compare = false, bool window = false)
        {
            if (!IsFiniteContext(in c) || c.Epoch < 0 ||
                (lastCore > 0 && (c.Now < lastCore || c.Now - lastCore > 1)))
            {
                Reset();
                owner = c.Epoch;
                ownerStart = lastCore = c.Now;
                Reason = "reset";
                return false;
            }
            if (c.Now == lastCore) return looking;

            float dt = lastCore < 0 ? .25f : Mathf.Min(.45f, Mathf.Max(.01f, (float)(c.Now - lastCore)));
            lastCore = c.Now;
            lastActorX = c.ActorX;
            if (owner != c.Epoch)
            {
                // Epoch change drops in-flight gaze, leases and pending offers.
                StopLooking();
                pendingDiscrete = false;
                pendingVisual = false;
                witness = default;
                owner = c.Epoch;
                ownerStart = c.Now;
            }
            if (ownerStart < 0) ownerStart = c.Now;

            budget = Mathf.Clamp01(budget + dt * (looking ? -.55f : .12f));
            moveBudget = Mathf.Clamp01(moveBudget + dt * (looking && activeKind == ContextEventKind.WindowMove ? -.80f : .35f));
            if (budget < .20f) spent = true; else if (budget > .75f) spent = false;
            if (moveBudget < .25f) moveSpent = true; else if (moveBudget > .80f) moveSpent = false;

            // Long typing absence is measured on the rising edge BEFORE
            // refreshing lastLocusTypingAt and latched until consumed by one
            // glance, so the .75s stable-window wait never loses eligibility.
            bool locusTypingNow = c.Typing && (compare ? c.HasCaret : c.Flow);
            double sinceTyping = lastLocusTypingAt < -50 ? c.Now - ownerStart : c.Now - lastLocusTypingAt;
            bool resumedLongAbsence = locusTypingNow && !prevTyping && sinceTyping >= ContextWorth.LocusSameReturnAbsence;
            if (locusTypingNow)
            {
                if (resumedLongAbsence) resumeAfterLongAbsence = true;
                lastLocusTypingAt = c.Now;
                locusAbsentSince = -1;
                float radius = Mathf.Max(.04f, 2.5f * Mathf.Max(.01f, c.CellX));
                Vector2 p = new Vector2(c.CaretX, c.CaretY);
                if (c.HasCaret && (!clusterValid || Vector2.Distance(p, clusterPoint) > radius))
                {
                    clusterValid = true;
                    clusterPoint = p;
                    clusterSince = c.Now;
                }
            }
            else
            {
                if (locusAbsentSince < 0) locusAbsentSince = c.Now;
                if (compare || c.Now - locusAbsentSince >= ContextWorth.LocusAbsentBreakSeconds)
                {
                    clusterValid = false;
                    resumeAfterLongAbsence = false;
                }
            }
            prevTyping = locusTypingNow;

            if ((!compare || window) && ContextGate.Open(in c) && canBorrow && c.Now - ownerStart >= ContextWorth.WarmupSeconds &&
                c.HasWindowTarget &&
                (c.WindowKind == ContextEventKind.WindowOpen || c.WindowKind == ContextEventKind.WindowResize) &&
                c.WStrength > .3f)
            {
                pendingDiscrete = true;
                pendingKind = c.WindowKind;
                pendingAim = new Vector2(c.WX, c.WY);
                pendingStrength = c.WStrength;
                pendingUntil = c.Now + .8f;
            }
            if (c.HasWindowTarget && c.WindowKind == ContextEventKind.WindowMove)
                lastMovePulse = c.Now;
            // An un-consumed queued discrete offer is void once its source
            // rectangle vanishes nearby, even while the body slot is occupied.
            if (pendingDiscrete && c.WindowKind == ContextEventKind.WindowVanish &&
                Vector2.Distance(new Vector2(c.WX, c.WY), pendingAim) <= .18f)
                pendingDiscrete = false;

            if (!c.Authorized)
            {
                // Permission loss or mute wipes every remembered coarse locus,
                // familiarity and pending offer, not just the visible gaze.
                double keepNow = c.Now; long keepEpoch = c.Epoch; float keepActor = c.ActorX;
                Reset();
                owner = keepEpoch; ownerStart = lastCore = keepNow; lastActorX = keepActor;
                Reason = "unauthorized";
                return false;
            }
            if (!c.VisualAuthorized)
            {
                pendingVisual = false;
                if (looking && activeKind == ContextEventKind.VisualChange)
                {
                    EndEpisode("visual-revoked");
                    return false;
                }
            }
            else if ((!compare || pixel) && c.HasVisualChange && c.VisualStrength >= ContextWorth.VisualMinStrength)
            {
                pendingVisual = true;
                pendingVisualAim = new Vector2(c.VisualX, c.VisualY);
                pendingVisualStrength = c.VisualStrength;
                pendingVisualUntil = c.Now + .8;
            }
            else if (pendingVisual && c.Now > pendingVisualUntil)
            {
                pendingVisual = false;
            }
            if (!ContextGate.Open(in c) || !canBorrow)
            {
                if (!ContextGate.Open(in c)) pendingDiscrete = false;
                else if (looking && activeKind == ContextEventKind.WindowMove) lastMoveEnd = c.Now;
                StopLooking();
                Reason = canBorrow ? "not-ready" : preview47 ? "no-target" : "occupied";
                return false;
            }

            float remaining = (float)(episodeEnd - c.Now);
            if (looking && remaining > 0)
            {
                if ((activeKind == ContextEventKind.WindowMove || activeKind == ContextEventKind.WindowOpen ||
                    activeKind == ContextEventKind.WindowResize) &&
                    c.WindowKind == ContextEventKind.WindowVanish &&
                    Vector2.Distance(new Vector2(c.WX, c.WY), currentAim) < .16f)
                {
                    EndEpisode("source-vanished");
                    return false;
                }
                Reason = ReasonFor(activeKind);
                return true;
            }
            if (looking) EndEpisode("envelope");

            if (c.Now - ownerStart < ContextWorth.WarmupSeconds)
            {
                Reason = "warmup";
                return false;
            }

            float drive = ContextWorth.DriveFactor(c.Curiosity, c.Absorption, c.Rest);
            ContextEventKind bestKind = ContextEventKind.None;
            Vector2 bestAim = default;
            float bestScore = 0f;
            bool rejectedArc = false;

            bool allowWindow = compare ? window : !preview47 || !pixel && !caret;
            if (allowWindow && pendingDiscrete && c.Now <= pendingUntil)
            {
                bool duplicate = hasLastDiscrete && lastDiscreteKind == pendingKind &&
                    Vector2.Distance(lastDiscreteAim, pendingAim) < ContextWorth.DiscreteMemoryRadius &&
                    c.Now - lastDiscreteAt < ContextWorth.DiscreteCooldown;
                if (!duplicate)
                {
                    if (!Reachable(in c, pendingAim)) rejectedArc = true;
                    else
                    {
                        float score = ContextWorth.DiscreteScore(pendingKind, pendingStrength, drive);
                        if (score > bestScore) { bestScore = score; bestKind = pendingKind; bestAim = pendingAim; }
                    }
                }
            }

            if (allowWindow && c.HasWindowTarget && c.WindowKind == ContextEventKind.WindowMove &&
                c.Now - lastMovePulse <= .45 && c.Now >= lastMoveEnd + 1.5f && !moveSpent && moveBudget >= .5f)
            {
                if (!Reachable(in c, c.WindowCentre)) rejectedArc = true;
                else
                {
                    float score = ContextWorth.MoveScore(c.WStrength, drive);
                    if (score > bestScore) { bestScore = score; bestKind = ContextEventKind.WindowMove; bestAim = c.WindowCentre; }
                }
            }

            if ((!preview47 || caret) && clusterValid && locusTypingNow && c.HasCaret &&
                c.Now - clusterSince >= ContextWorth.LocusStableSeconds)
            {
                float dist = hasLastLocusLook ? Vector2.Distance(clusterPoint, lastLocusAim) : float.MaxValue;
                bool newRegion = !hasLastLocusLook || dist >= ContextWorth.LocusTransferDistance;
                bool okLocus = newRegion
                    ? c.Now - lastLocusLookAt >= ContextWorth.LocusTransferCooldown
                    : resumeAfterLongAbsence;
                // A continuously re-observed native caret is current evidence,
                // even if a different target occupied the first six seconds.
                bool withinWindow = compare || c.Now - clusterSince <= 6f;
                if (okLocus && withinWindow)
                {
                    if (!Reachable(in c, clusterPoint)) rejectedArc = true;
                    else
                    {
                        float score = ContextWorth.LocusScore(drive);
                        if (compare) score += .16f * drive * Mathf.Clamp01(c.Absorption + (c.Flow ? .75f : 0));
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestKind = ContextEventKind.WorkLocus;
                            bestAim = clusterPoint;
                        }
                    }
                }
            }

            if ((!preview47 || pixel) && pendingVisual && c.VisualAuthorized)
            {
                Vector2 vp = pendingVisualAim;
                float vdist = hasLastVisualLook ? Vector2.Distance(vp, lastVisualAim) : float.MaxValue;
                bool vok = !hasLastVisualLook || (vdist < ContextWorth.VisualSameSpotRadius
                    ? c.Now - lastVisualAt >= ContextWorth.VisualSameSpotCooldown
                    : c.Now - lastVisualAt >= ContextWorth.VisualNewSpotCooldown);
                if (!vok && preview47 && !compare)
                {
                    Reason = "visual-cooldown";
                    return false;
                }
                if (vok)
                {
                    if (!Reachable(in c, vp)) rejectedArc = true;
                    else
                    {
                        float score = ContextWorth.VisualScore(pendingVisualStrength, drive);
                        if (score > bestScore) { bestScore = score; bestKind = ContextEventKind.VisualChange; bestAim = vp; }
                    }
                }
            }

            if (bestKind == ContextEventKind.None || spent || budget < .35f)
            {
                Reason = spent || budget < .35f ? "budget" : rejectedArc ? "out-of-arc" : "none";
                return false;
            }

            if (preview47)
            {
                proposed47 = bestKind;
                proposedAim47 = ContextExpression.Aim(bestAim);
                Reason = "candidate";
                return true;
            }
            BeginEpisode(bestKind, ContextExpression.Aim(bestAim), c.Now);
            return true;
        }

        static string ReasonFor(ContextEventKind kind) =>
            kind == ContextEventKind.WindowOpen ? "open" :
            kind == ContextEventKind.WindowResize ? "resize" :
            kind == ContextEventKind.WindowMove ? "move" :
            kind == ContextEventKind.VisualChange ? "visual" :
            kind == ContextEventKind.WorkLocus ? "locus" : "none";

        void BeginEpisode(ContextEventKind kind, Vector2 aim, double now)
        {
            looking = true;
            activeKind = kind;
            currentAim = aim;
            episodeEnd = now + ContextExpression.Duration(kind);
            Weight = ContextExpression.Weight(kind, 1f);
            followHead = ContextExpression.FollowHead(kind, aim, lastActorX);
            AimUncertainty = kind == ContextEventKind.WorkLocus ? .016f :
                kind == ContextEventKind.VisualChange ? .05f : .02f;
            witness = default;
            Reason = ReasonFor(kind);

            if (kind == ContextEventKind.WorkLocus)
            {
                hasLastLocusLook = true;
                lastLocusAim = aim;
                lastLocusLookAt = now;
                resumeAfterLongAbsence = false;
            }
            else if (kind == ContextEventKind.VisualChange)
            {
                pendingVisual = false;
                hasLastVisualLook = true;
                lastVisualAim = aim;
                lastVisualAt = now;
            }
            else if (kind == ContextEventKind.WindowOpen || kind == ContextEventKind.WindowResize)
            {
                pendingDiscrete = false;
                hasLastDiscrete = true;
                lastDiscreteKind = kind;
                lastDiscreteAim = aim;
                lastDiscreteAt = now;
            }
        }

        void EndEpisode(string reason)
        {
            if (activeKind == ContextEventKind.WindowMove) lastMoveEnd = lastCore;
            StopLooking();
            Reason = reason;
        }

        void StopLooking()
        {
            looking = false;
            followHead = false;
            Weight = 0;
            activeKind = ContextEventKind.None;
            episodeEnd = -1;
            AimUncertainty = 0;
        }

        static bool IsFiniteContext(in ContextObservation c)
        {
            return !float.IsNaN(c.CaretX) && !float.IsNaN(c.CaretY) &&
                !float.IsNaN(c.WX) && !float.IsNaN(c.WY) && !float.IsInfinity(c.WX) && !float.IsInfinity(c.WY) &&
                !float.IsNaN(c.WW) && !float.IsNaN(c.WH) && !float.IsNaN(c.WStrength);
        }
    }

    // RMCS component exports: swap sensor.m15 -> sensor.m15dyn and
    // attention.shared37 -> attention.context37 in a YAML profile. The sensor
    // factory performs the exact same native M15 reads with no extra permission;
    // it only retains coarse appear/resize pulses that baseline M15 drops.
    public static class Context37Exports
    {
        [FxExport("sensor.m15dyn")]
        public static FxUnit Sensor() => FxPerception.Sensor("sensor.m15dyn", CreateDynamicSensor);

        public static IDesktopSense CreateDynamicSensor() =>
            new M15DesktopSense { ActivityOutsideStage = true, RetainWindowTransitions = true };

        [FxExport("attention.context37")]
        public static FxUnit Attention() => FxUnit.Provide("attention.context37", FxDomain.Startup,
            global::FxRuntime.R37AttentionPort, _ => () => new ContextAttention37());
    }
}
#endif

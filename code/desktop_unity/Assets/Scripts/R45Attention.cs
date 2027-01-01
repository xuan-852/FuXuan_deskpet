#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M2;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Optional port for a planner that owns admission. Other profiles keep
    // using OfferContext directly, including its original same-tick semantics.
    public interface IActivityAttention47 : IContextAttention37
    {
        bool Preview47(in ContextObservation observation, long target, bool pixel, bool caret);
        bool Commit47(ref M18Plan plan, long target, double now);
        void Release47();
    }

    // R37 owns admission, salience, cooldown, the detector and the pose receipt.
    // Only correct the destination of a glance that R37 has already admitted.
    public class R45Attention : IActivityAttention47
    {
        [FxExport("attention.context45")]
        public static FxUnit Export() => FxUnit.Provide("attention.context45", FxDomain.Startup,
            global::FxRuntime.R37AttentionPort, _ => () => new R45Attention());

        readonly ContextAttention37 policy = new ContextAttention37();
        long owner = -1;
        double tick = -1, until = -1, lastMatch = -1, lastVisual = -1;
        Vector2 aim, source, windowSize, visual;
        bool visualAllowed;
        long target47;
        bool prepared47;
        ContextObservation frame47;

        public bool IsPresenting => policy.IsPresenting;
        public ContextEventKind ActiveKind => policy.ActiveKind;
        public float AimUncertainty => policy.AimUncertainty;
        public string Reason => policy.Reason;
        public int WitnessCount => policy.WitnessCount;
        public float Weight => policy.Weight;
        public bool FollowHead => policy.FollowHead;
        public IScreenChangeDetector CreatePixelDetector(ScreenPerceptionProfile profile) =>
            policy.CreatePixelDetector(profile);

        public void Reset()
        {
            policy.Reset();
            owner = -1;
            tick = until = lastMatch = lastVisual = -1;
            aim = source = windowSize = visual = default;
            visualAllowed = false;
            target47 = 0;
            prepared47 = false;
            frame47 = default;
        }

        public bool Live(long epoch, double now) => now < until && policy.Live(epoch, now);
        public bool Witness(long epoch, double now, Vector2 requested, Vector2 eyes, Vector2 head, bool follow) =>
            Live(epoch, now) && policy.Witness(epoch, now, requested, eyes, head, follow);

        public bool Decide(DesktopDecisionSample observation, float curiosity, float absorption, bool canGlance)
        {
            // Legacy ISharedAttention callers have geometry only.
            var view = observation.View;
            bool moving = view.Desktop && view.VisualId > 0 && view.Strength > .02f;
            var c = new ContextObservation(observation.Now, observation.Control, true, canGlance,
                observation.OnGround, .5f, 0, .0156f, true, false, 0, 0, false,
                moving ? ContextEventKind.WindowMove : ContextEventKind.None,
                moving ? view.X : 0, moving ? view.Y : 0, .2f, .2f, moving ? view.Strength : 0,
                curiosity, absorption, 0);
            M18Plan plan = default;
            return OfferContext(ref plan, in c);
        }

        public void Release47()
        {
            // A lost target invalidates the actuation and its witness only.
            // The permission epoch still owns warmup, budget and familiarity.
            policy.Release47();
            target47 = 0;
            prepared47 = false;
            frame47 = default;
            aim = source = windowSize = visual = default;
            until = lastMatch = lastVisual = -1;
        }

        public bool Preview47(in ContextObservation c, long target, bool pixel, bool caret)
        {
            if (!Authorized(in c, true)) return false;
            if (tick == c.Now)
            {
                if (target != target47 || !ContextGate.Open(in c)) Release47();
                return false;
            }
            if (target47 != target) Release47();
            target47 = target;
            Remember(in c);
            frame47 = c;
            prepared47 = policy.Preview47(in c, target > 0, pixel, caret);
            if (!prepared47) until = -1;
            return prepared47;
        }

        protected ContextEventKind PreviewSources(in ContextObservation c, long track, bool pixel, long caret)
        {
            if (!Authorized(in c, true)) return ContextEventKind.None;
            if (tick == c.Now)
            {
                if (!ContextGate.Open(in c) || target47 != track && target47 != caret) Release47();
                return ContextEventKind.None;
            }

            // A window moving behind the current work locus must neither
            // cancel that look nor inherit its receipt. Break the lease on
            // transfer to another editing area even during continuous typing.
            bool work = ActiveKind == ContextEventKind.WorkLocus;
            if (target47 > 0 && (work
                ? target47 != caret || Vector2.Distance(source,new Vector2(c.CaretX,c.CaretY)) > ContextWorth.LocusTransferDistance
                : target47 != track || (ActiveKind == ContextEventKind.VisualChange) != pixel))
                Release47();
            Remember(in c);
            frame47 = c;
            var kind = policy.Preview51(in c,track > 0 && !pixel,track > 0 && pixel,caret > 0);
            prepared47 = kind != ContextEventKind.None;
            target47 = !prepared47 ? 0 : kind == ContextEventKind.WorkLocus ? caret : track;
            if (!prepared47) until = -1;
            return kind;
        }

        public bool Commit47(ref M18Plan plan, long target, double now)
        {
            if (!prepared47) return false;
            if (target != target47 || now != tick ||
                plan.Carrying || plan.Reach > 0 || plan.Brace > 0 || plan.Step != 0 ||
                plan.Turn != 0 || plan.Focus != M18Focus.None || plan.Look != M18Focus.None || plan.Desktop)
            {
                Release47();
                return false;
            }
            prepared47 = false;
            var previous = ActiveKind;
            return policy.Commit47(ref plan) && Present(ref plan, in frame47, previous);
        }

        bool Authorized(in ContextObservation c, bool activity47 = false)
        {
            // Revocation must win even if the renderer revisits the same decision tick.
            if (!c.Authorized || c.Epoch < 0 || !(c.Now >= 0 && c.Now < double.PositiveInfinity) ||
                float.IsInfinity(c.VisualStrength) || !Finite(c.NoseBearingDeg) || !Finite(c.HeadXFrac))
            {
                Reset();
                return false;
            }
            if (owner != c.Epoch || c.Now < tick || c.Now - tick > 1) Reset();
            if (visualAllowed && !c.VisualAuthorized)
            {
                Reset();
                return false;
            }
            if (Vanished(in c))
            {
                if (activity47) Release47();
                else Reset();
                return false;
            }
            return true;
        }

        public bool OfferContext(ref M18Plan plan, in ContextObservation c)
        {
            if (!Authorized(in c)) return false;
            if (tick == c.Now)
            {
                if (!ContextGate.Open(in c) || plan.Carrying || plan.Reach > 0 || plan.Brace > 0 ||
                    plan.Step != 0 || plan.Turn != 0 || plan.Focus != M18Focus.None ||
                    plan.Look != M18Focus.None || plan.Desktop) Reset();
                return false;
            }
            Remember(in c);
            var previous = ActiveKind;
            if (!policy.OfferContext(ref plan, in c))
            {
                until = -1;
                return false;
            }
            return Present(ref plan, in c, previous);
        }

        void Remember(in ContextObservation c)
        {
            owner = c.Epoch;
            tick = c.Now;
            visualAllowed = c.VisualAuthorized;
            if (FreshVisual(in c))
            {
                visual = new Vector2(c.VisualX, c.VisualY);
                lastVisual = c.Now;
            }
        }

        bool Present(ref M18Plan plan, in ContextObservation c, ContextEventKind previous)
        {
            if (previous != ActiveKind || c.Now >= until)
            {
                aim = source = new Vector2(plan.X, plan.Y);
                windowSize = new Vector2(c.WW, c.WH);
                lastMatch = c.Now;
                until = c.Now + ContextExpression.Duration(ActiveKind);
            }
            else
            {
                CorrectAim(in c);
                plan.X = aim.x;
                plan.Y = aim.y;
            }
            return true;
        }

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        static bool FreshVisual(in ContextObservation c) =>
            c.HasVisualChange && c.VisualStrength >= ContextWorth.VisualMinStrength;

        bool Vanished(in ContextObservation c)
        {
            if (c.WindowKind != ContextEventKind.WindowVanish) return false;
            // Include the queued, not-yet-expressed hotspot retained by R37.
            if (lastVisual >= 0 && c.Now - lastVisual <= .8 &&
                Vector2.Distance(c.WindowCentre, visual) < ContextWorth.VisualSameSpotRadius) return true;
            return (ActiveKind == ContextEventKind.VisualChange || ActiveKind == ContextEventKind.WindowMove) &&
                Vector2.Distance(c.WindowCentre, source) < ContextWorth.VisualSameSpotRadius;
        }

        void CorrectAim(in ContextObservation c)
        {
            // No raw window identity reaches the policy. Require temporal and spatial
            // continuity on the same channel, and consistent size for a moving box.
            double elapsed = c.Now - lastMatch;
            if (elapsed <= 0 || elapsed > .8) return;
            Vector2 observed;
            if (ActiveKind == ContextEventKind.VisualChange && FreshVisual(in c)) observed = visual;
            else if (ActiveKind == ContextEventKind.WindowMove && c.WindowKind == ActiveKind &&
                c.WStrength > .02f && c.WW > 0 && c.WH > 0 &&
                Mathf.Abs(c.WW - windowSize.x) <= .1f * windowSize.x &&
                Mathf.Abs(c.WH - windowSize.y) <= .1f * windowSize.y)
                observed = c.WindowCentre;
            else return;

            if (!(observed.x >= 0 && observed.x <= 1 && observed.y >= 0 && observed.y <= 1 &&
                Vector2.Distance(source, observed) <= ContextWorth.VisualSameSpotRadius)) return;
            float bearing = Mathf.Atan2(observed.x - c.HeadXFrac, .16f) * Mathf.Rad2Deg;
            if (!(Mathf.Abs(Mathf.DeltaAngle(c.NoseBearingDeg, bearing)) <= 75f)) return;

            source = observed;
            lastMatch = c.Now;
            // A missing observation never advances the aim. Filter sub-cell jitter
            // and correct only part of a measured displacement on each fresh pulse.
            if (Vector2.Distance(aim, source) > Mathf.Max(.0025f, .4f * c.CellX))
                aim = Vector2.Lerp(aim, ContextExpression.Aim(source), 1f - Mathf.Exp(-5f * (float)elapsed));
        }
    }
}
#endif

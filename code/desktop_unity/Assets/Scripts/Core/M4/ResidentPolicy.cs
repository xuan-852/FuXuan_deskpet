#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Soul;

namespace FuXuanPet.Core.M4
{
    // Alternatives for the same resident. All three use the same world
    // attention, interruption, navigation and pose submission owners.
    public enum ResidentPolicy { A, B, C }

    // Why the resident may ask for its own arm. This is not proof that
    // the motor accepted a request or that the world registered contact.
    public enum ResidentArmPurpose { None, Legacy, Style, View, External, LostCue, Wrist }

    // A view carries a transient local observation, never a window title or handle.
    // A visual detail can be looked at but is not a hand/contact target.
    public readonly struct ResidentView
    {
        public readonly bool Enabled;
        public readonly int VisualId;
        public readonly float Dwell, Gain;
        public readonly bool Desktop;
        public readonly float X, Y, Strength;
        public static ResidentView DesktopEmpty => new ResidentView(0,0,0,0,0,0);

        internal ResidentView(int id, float dwell, float gain, float x, float y, float strength)
            : this(id, dwell, gain)
        {
            if (!(x >= 0 && x <= 1 && y >= 0 && y <= 1 && strength >= 0 && strength <= 1) ||
                (id > 0) != (strength > .02f)) throw new ArgumentOutOfRangeException();
            Desktop = true;
            X = x;
            Y = y;
            Strength = strength;
        }

        public ResidentView(int id, float dwell, float gain = 0)
        {
            if (id < 0 || !(dwell >= 0 && dwell < float.PositiveInfinity && gain >= 0 && gain <= 1) ||
                (id == 0 && (dwell > 0 || gain > 0)))
                throw new ArgumentOutOfRangeException();
            Desktop = false;
            X = Y = Strength = 0;
            Enabled = true;
            VisualId = id;
            Dwell = dwell;
            Gain = gain;
        }

        internal ResidentArmPurpose ResolveArm(SoulIntentOption option, bool visible)
        {
            if (!Enabled) return ResidentArmPurpose.Legacy;
            // An unresolved thought can be proposed anew in the very tick
            // its cue is lost. Its old body parameters are not a new target.
            if (option.TargetsCue && !visible) return ResidentArmPurpose.LostCue;
            if (option.SuccessKind == SoulSuccessKind.HoldAttitude) return ResidentArmPurpose.Style;
            if (option.SuccessKind != SoulSuccessKind.WristReach) return ResidentArmPurpose.None;
            if (VisualId > 0) return ResidentArmPurpose.View;
            // Live world contacts have a separate owner with real geometry.
            // Only a self-directed attempt has its end point on our wrist.
            if (visible) return ResidentArmPurpose.External;
            return option.TargetWristProgress > 0 && option.Body.Reach >= SoulBodyParam.MinActiveReach
                ? ResidentArmPurpose.Wrist : ResidentArmPurpose.None;
        }
    }

    // Captured once per planning tick. A renderer can deny motion while still
    // supplying the same measurements to its foreground and shadow policies.
    public struct DesktopDecisionSample
    {
        public readonly double Now;
        public readonly long Control;
        public readonly ResidentView View;
        public float LeftRoom, RightRoom, Offset, GazeX, GazeY, Stature;
        public bool OnGround, Valid, Declined;
        public string Operation;

        public DesktopDecisionSample(double now, long control, ResidentView view) : this()
        {
            if (!(now >= 0 && now < double.PositiveInfinity) || control < 0 || !view.Desktop)
                throw new ArgumentOutOfRangeException();
            Now = now;
            Control = control;
            View = view;
        }
    }

    public sealed partial class CompanionRuntime
    {
        readonly int worldHour;
        int issuedStep = -1;
        bool wristPresented;
        internal void Presented(bool active, int side)
        {
            // Called after the body owner has accepted this goal. A pending
            // generation, a released hand or a different side cannot earn it.
            wristPresented = active && Expressing && side == soul.ActiveOption.Body.Side;
        }
        public ResidentPolicy Policy { get; }
        public int M18Ticks => planner != null || Policy == ResidentPolicy.B ? 0 : Ticks;
        public int SoulTicks { get; private set; }
        public int SoulReceipts => soul?.AuditReceipts.Count ?? 0;
        public int SoulGoal => soul != null && soul.HasActiveOption ? soul.TotalGoalsStarted : 0;
        public bool CueGoal => SoulGoal != 0 && soul.ActiveOption.TargetsCue;
        public bool Expressing => Policy != ResidentPolicy.A && SoulGoal != 0;
        internal SoulAffectParam Affect => Expressing ? soul.SmoothedAffect : default;
        internal void StepIssued() => issuedStep = SoulGoal;
        internal int ShownGoal => soul?.Ledger.LastShownGoal ?? 0;
        internal int ShownCount => soul?.Ledger.ShownCount ?? 0;
        internal float ProposedOpening => Expressing && armPurpose == ResidentArmPurpose.Style
            ? soul.ActiveOption.Affect.Openness : 0;
        internal void SeeOpening(double now, float result)
        {
            if (Policy != ResidentPolicy.C || soul == null) return;
            soul.Ledger.ObserveOpening(now,SoulGoal,ProposedOpening,result);
        }

        internal void SetDisplayAvailability(Func<float,bool> available)
        {
            if (Policy == ResidentPolicy.C && soul != null) soul.OpeningAvailable = available;
        }
        internal bool AutonomousDisplay => Policy == ResidentPolicy.C && ArmPurpose == ResidentArmPurpose.Style &&
            SoulPlanner.SpontaneousDisplay(soul.ActiveOption);
        internal bool FinishShownDisplay(int goal) => AutonomousDisplay && soul.FinishShownDisplay(goal);

        ResidentArmPurpose armPurpose;
        public ResidentArmPurpose ArmPurpose => Expressing ? armPurpose : ResidentArmPurpose.None;
        public int VisualGoal { get; private set; }
        public bool Observing(int id) => Expressing && id > 0 && id == VisualGoal && CueGoal &&
            soul.ActiveOption.SuccessKind == SoulSuccessKind.OrientGaze;

        M18Plan Dispatch(M18Input s, ResidentView view)
        {
            var p = new M18Plan { Motive = "rest", Result = "none" };
            var option = soul.ActiveOption;
            bool desktopTarget = view.Desktop && view.VisualId > 0;
            armPurpose = view.ResolveArm(option, (desktopTarget || s.Sense.Strength > .02f) && !s.Away && !s.Revoked);
            if (!Expressing || !s.Free || s.Cancel || s.Revoked || s.Away || s.Sense.Call || s.Sense.Flow)
                p.Motive = "interrupted";
            else if (view.VisualId > 0 && Observing(view.VisualId))
            {
                p.Motive = "watch";
                // DesktopAttention decides whether and how far to turn. Never
                // substitute a front-facing mouse gaze for a rear-plane target.
                p.Desktop = desktopTarget;
                p.Look = desktopTarget ? M18Focus.Horizon : M18Focus.Cue;
                p.FollowWithHead = true;
                p.X = desktopTarget ? view.X : (1 - s.Sense.Cue)*.5f;
                p.Y = desktopTarget ? view.Y : s.CueY;
            }
            else if (s.Walking || s.Speed > .13f) p.Motive = "moving";
            else if (!s.Stable) p.Motive = "unstable";
            else if (desktopTarget || s.Sense.Strength > .02f) p.Motive = "watch";
            else if (option.SuccessKind == SoulSuccessKind.RelocateStage)
            {
                // The world adapter marks the request issued only if reachable.
                p.Motive = "step";
                if (issuedStep != SoulGoal) p.Step = option.TargetStageDelta;
            }
            // Style keeps the affect and posture. Incidental reach inside
            // an attitude, a gaze or a lost external goal is not a hand task.
            else if (view.Enabled && ArmPurpose != ResidentArmPurpose.Wrist)
                p.Motive = ArmPurpose == ResidentArmPurpose.Style ? "affect" : "rest";
            else if (option.Body.Reach >= SoulBodyParam.MinActiveReach)
            {
                // B uses the live direct attractor. C uses that intention's
                // destination, then M18 owns its measured rise and release.
                var b = Policy == ResidentPolicy.B ? soul.SmoothedBody : option.Body;
                if (b.Reach >= SoulBodyParam.MinActiveReach)
                {
                    p = new M18Plan {
                        Focus = M18Focus.Hand, Side = b.Side, Reach = b.Reach,
                        Lift = b.Lift, Spread = b.Spread, Pair = b.Pair, Offset = b.Offset,
                        Depth = b.Depth, Bend = b.Bend, Incline = b.Incline, Brace = b.Brace,
                        HoldTravel = true, Motive = "direct", Result = "none"
                    };
                    // A self-experiment can look at its actual wrist. Ordinary
                    // gesticulation does not imply a gaze target or a contact.
                    if (option.SuccessKind == SoulSuccessKind.WristReach && !option.TargetsCue)
                    {
                        p.Look = M18Focus.Hand;
                        p.FollowWithHead = true;
                    }
                }
            }
            return Policy == ResidentPolicy.C ? Mind.Execute(s,SoulGoal,p) : p;
        }

        internal const string PolicyFields =
            ",policy,soulTicks,m18Ticks,soulIntent,soulReason,soulGoal,soulOutcome,soulReach,soulSide,soulCue,soulExpression,executor,motorMotive,motorResult,motorReach,motorSide,motorPending,soulSuccess45,armPurpose45";
        internal string TracePolicy(M18Plan p, bool pending)
        {
            var opt = SoulGoal == 0 ? default : soul.ActiveOption;
            string owner = planner != null ? "provider" : Policy == ResidentPolicy.A ? "M18" : Policy == ResidentPolicy.B ? "Soul" : "SoulM18";
            return FormattableString.Invariant($",{Policy},{SoulTicks},{M18Ticks},{SoulIntent},{opt.ReasonTag ?? "none"},{SoulGoal},{soul?.LastOutcomeLabel ?? "off"},{opt.Body.Reach:F4},{opt.Body.Side},{(CueGoal?1:0)},{opt.Affect.ExpressionKey ?? "none"},{owner},{p.Motive},{p.Result},{p.Reach:F4},{p.Side},{(pending?1:0)},{(SoulGoal == 0 ? "none" : opt.SuccessKind.ToString())},{ArmPurpose}");
        }
    }
}
#endif

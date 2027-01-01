#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;

namespace FuXuanPet.Core.M4
{
    // Installed once, instantiated per resident. This policy never owns a
    // pose, a process or a timer. The first handoff ends its retry budget.
    public sealed class Startup50
    {
        public static readonly FxPort<Func<Startup50>> Factory =
            new FxPort<Func<Startup50>>("motion/startup");

        [FxExport("motion.startup50")]
        public static FxUnit Install() => FxUnit.Provide("motion.startup50", FxDomain.Startup,
            Factory, _ => () => new Startup50(), FxRuntime.Worker);

        public string Phase { get; private set; } = "calibration";
        public string Block { get; private set; } = "none";
        public string LastBlock { get; private set; } = "none";
        public string Failure { get; private set; } = "none";
        public int Retries { get; private set; }
        public bool Acquired { get; private set; }
        double retryAt, missingSince = -1;

        internal bool Retry(Exception error, double now)
        {
            // Called only on the live communication channel's Poll. Installation,
            // schema, calibration and avatar errors cannot reach this path.
            if (Acquired || Retries != 0 || !(error is TimeoutException || error is IOException))
                return false;
            Failure = ResidentRecovery.Reason(null, error);
            Retries++;
            retryAt = now + 2;
            Phase = "retry-wait";
            return true;
        }

        internal bool MayRestart(double now) => Phase == "retry-wait" && now >= retryAt;
        internal void Restarted() => Phase = "calibration";
        internal void Calibrated() => Phase = "first-packet";
        internal void Ready() => Phase = "ready";

        internal static string BodyBlock(BodyDriveBlock flags)
        {
            if ((flags & BodyDriveBlock.Paused) != 0) return "paused";
            if ((flags & (BodyDriveBlock.Dragging | BodyDriveBlock.DesktopGrab)) != 0) return "dragging";
            if ((flags & BodyDriveBlock.OverlayInactive) != 0) return "overlay-inactive";
            if ((flags & BodyDriveBlock.Airborne) != 0) return "airborne";
            if ((flags & BodyDriveBlock.RuleTravel) != 0) return "rule-travel";
            if ((flags & BodyDriveBlock.PlayingAction) != 0) return "action";
            if ((flags & BodyDriveBlock.ImportedMovementLock) != 0) return "movement-lock";
            if ((flags & BodyDriveBlock.MaintainingPosture) != 0) return "posture";
            if ((flags & BodyDriveBlock.PetMissing) != 0) return "pet-missing";
            return "inspection";
        }

        // Time under another owner's control is not a startup failure. Only
        // missing prerequisites and a stuck handoff on an otherwise free body
        // may time out. A hidden, paused or grabbed interval breaks that clock.
        public void ObserveBlock(string reason, double now)
        {
            if (Acquired) return;
            Block = reason ?? "none";
            if (reason != null) LastBlock = reason;
            if (Phase != "ready" || !(reason == "attention-missing" || reason == "boundary-missing" ||
                reason == "pet-missing" || reason == "seed" || reason == "m4-settling"))
            {
                missingSince = -1;
                return;
            }
            if (missingSince < 0) missingSince = now;
            if (now - missingSince >= 15)
            {
                Failure = "handoff-timeout";
                throw new InvalidOperationException("M17 startup blocked by " + reason);
            }
        }

        internal void Handoff()
        {
            Acquired = true;
            Block = "none";
            Phase = "awaiting-pose";
        }

        internal void Presented() => Phase = "presented";

        internal void Failed(Exception error)
        {
            if (Failure != "handoff-timeout") Failure = ResidentRecovery.Reason(null, error);
            Phase = "failed";
        }
    }
}
#endif

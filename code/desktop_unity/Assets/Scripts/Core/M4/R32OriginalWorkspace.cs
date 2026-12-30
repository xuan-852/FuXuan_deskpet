#if UNITY_EDITOR || FX_DAILY
using System;

namespace FuXuanPet.Core.M4
{
    public sealed partial class R32Workspace
    {
        // R32 (6007aa5e) shares the identical Zone and Exit calculations.
        // This version spends one attempt per burst. It has no settled
        // receipt, so it must never claim a verified clearance.
        internal sealed class OriginalPolicy : IWorkspacePolicy
        {
            public ExitState State => clearing ? ExitState.Moving : ExitState.Idle;
            public int Attempts => spent ? 1 : 0;

            long owner;
            double last=-1, quiet;
            int blocked;
            bool spent, clearing, native;

            public void Reset()
            {
                last=-1;
                quiet=blocked=0;
                spent=clearing=native=false;
            }

            // A handoff can suspend the next 4 Hz sample indefinitely. Retire
            // its gaze ticket now. Ordinary braking and setbacks keep familiarity.
            public void Interrupt(ResidentAttention focus, bool controlLost)
            {
                Reset();
                if (controlLost) focus?.Reset();
            }

            // Called only after the ordinary locomotor has accepted the request.
            public void Accepted(bool hasCaret)
            {
                spent=clearing=true;
                native=hasCaret;
            }

            public Decision Evaluate(double now, long epoch, Sample sample, Layout body, bool allowed,
                bool ready, int walkingDirection, int proposedPixels, bool? settled = null)
            {
                var stop=new Decision(true);
                if (!allowed || !sample.Valid || !body.Valid || !(now>=0 && now<double.MaxValue))
                {
                    Reset();
                    return stop;
                }
                bool interrupted=last>=0 && (owner!=epoch || now<=last || now-last>.8);
                if (interrupted) Reset();
                double elapsed=last<0 ? 0 : now-last;
                last=now;
                owner=epoch;
                if (interrupted) return stop;

                var pointer=new Zone(body,sample.X,sample.Y);
                var caret=sample.HasCaret ? new Zone(body,sample.CaretX,sample.CaretY) : default;
                var work=sample.HasCaret ? caret : pointer;
                var other=sample.HasCaret && sample.StillMs>=500 ? pointer : default;
                int center=body.Center;
                bool covered=work.Covers(center);
                quiet=sample.Busy || sample.Moves>0 ? 0 : quiet+elapsed;
                if (quiet>=2 && !clearing) spent=false;
                // A rolling rate can outlive a placement. Count only newly
                // observed input in the current lease, never the same tick twice.
                if (!sample.Typing || !covered) blocked=0;
                else if (sample.FreshInput) blocked=Math.Min(2,blocked+1);

                if (clearing && walkingDirection!=0)
                {
                    // Do not steer an accepted walk. Stop on actual clearance,
                    // loss of its evidence, or a new obstruction on this path.
                    int next=center+walkingDirection*(int)Math.Ceiling(.31f*body.PixelsPerMetre);
                    if (native==sample.HasCaret && (native || sample.StillMs>=500) && covered &&
                        (other.Covers(center) || !other.Crosses(center,next)))
                        return new Decision(false,true);
                    clearing=false;
                    return stop;
                }
                clearing=false;
                if (walkingDirection!=0)
                    proposedPixels=walkingDirection*(int)Math.Ceiling(.31f*body.PixelsPerMetre);
                if (sample.Busy || pointer.Crosses(center,center+proposedPixels) ||
                    caret.Crosses(center,center+proposedPixels))
                {
                    if (walkingDirection!=0 || !ready || !sample.FreshInput || spent || blocked<2) return stop;
                    int left=Exit(body,work,other,-1);
                    int right=Exit(body,work,other,1);
                    bool preferLeft=left<right || left==right && center-body.MinCenter>body.MaxCenter-center;
                    int offset=left!=0 && (right==0 || preferLeft) ? -left : right;
                    return new Decision(true,false,offset);
                }
                return default;
            }
        }
    }
}
#endif

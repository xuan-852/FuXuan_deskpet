#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M3;

namespace FuXuanPet.Core.M4
{
    // A short-lived exclusion area on the existing walking line. No point,
    // window identity or planned destination survives a decision.
    public sealed partial class R32Workspace : IWorkspacePolicy
    {
        public readonly struct Sample
        {
            public readonly float X, Y, CaretX, CaretY;
            public readonly int StillMs, Keys, Moves;
            public readonly bool Valid, Flow, FreshInput;
            public bool HasCaret => Valid && CaretX >= 0 && CaretX <= 1 && CaretY >= 0 && CaretY <= 1;
            public bool Busy => Flow || Keys > 0 || Moves >= 2;
            public bool MutePointer => !Valid || Busy || StillMs >= 1000;
            public bool Typing => Keys >= 2 && (HasCaret || Flow && StillMs >= 500 && StillMs <= 12000);

            // Fractions at cell centres. Keys counts changed last-input ticks
            // without coarse motion, never key codes or characters.
            public Sample(float x, float y, int stillMs, int keys, int moves, bool flow,
                float caretX = -1, float caretY = -1, bool freshInput = true)
            {
                X=x; Y=y; StillMs=stillMs; Keys=keys; Moves=moves; Flow=flow;
                CaretX=caretX; CaretY=caretY; FreshInput=freshInput;
                Valid=x>=0 && x<=1 && y>=0 && y<=1 && stillMs>=0 && keys>=0 && moves>=0;
            }
        }

        public struct Layout
        {
            public int Width, Height, Center, MinCenter, MaxCenter;
            public float Top, Bottom, HalfWidth, PixelsPerMetre;

            // A manually parked centre can be inside the stage but closer to
            // the edge than the costume margin. Share the walker's limits:
            // hold or step inward there, never acquire extra outward room.
            public Layout(DesktopStageSpace stage, int center, int clearance) : this()
            {
                Center=center;
                MinCenter=stage.LimitWalk(center,stage.Left,null,out _,false,clearance);
                MaxCenter=stage.LimitWalk(center,stage.Right-1,null,out _,false,clearance);
            }

            public bool Valid => Width>0 && Height>0 && Center>=MinCenter && Center<=MaxCenter &&
                MinCenter>=0 && MaxCenter<Width && Top>=0 && Top<Bottom && Bottom<=Height &&
                HalfWidth>0 && HalfWidth<Width && PixelsPerMetre>0 && PixelsPerMetre<Width*10f;
        }

        public readonly struct Decision
        {
            public readonly bool Brake, Clearing;
            public readonly int RequestPixels;
            public Decision(bool brake, bool clearing = false, int request = 0)
            { Brake=brake; Clearing=clearing; RequestPixels=request; }
        }

        readonly struct Zone
        {
            readonly float x, radius;
            public Zone(Layout body, float column, float row)
            {
                x=column*body.Width;
                // Include quantisation error, sleeves and adjacent text.
                float pad=Math.Max(body.Height/36f, (body.Bottom-body.Top)*.08f);
                radius=row*body.Height>=body.Top-pad && row*body.Height<=body.Bottom+pad
                    ? body.HalfWidth+Math.Max(body.Width/64f,pad) : 0;
            }

            public bool Covers(int center) => radius>0 && Math.Abs(center-x)<=radius;

            // A free endpoint across the user's line of work is still a crossing.
            public bool Crosses(int center, int goal)
            {
                if (radius<=0 || center==goal) return false;
                if (Covers(center)) return (goal-center)*(center-x)<0;
                return Math.Min(center,goal)<=x+radius && Math.Max(center,goal)>=x-radius;
            }

            public float Exit(int center, int side) => radius+(x-center)*side;
        }

        // A locomotion receipt starts a check. Only fresh geometry after
        // braking can close it. Never store coordinates across observations.
        public enum ExitState { Idle, Moving, Settling, Cleared, Recheck, Blocked, Lost }
        public ExitState State { get; private set; }
        public int Attempts { get; private set; }
        const int MaxAttempts = 2;
        long owner;
        double last=-1, quiet, retryUntil;
        int blocked;
        bool native, leftZone;

        public void Reset()
        {
            last=-1;
            quiet=blocked=0;
            ResetBurst();
        }

        // A handoff can suspend the next 4 Hz sample indefinitely. Retire
        // its gaze ticket now. Ordinary braking and setbacks keep familiarity.
        public void Interrupt(ResidentAttention focus, bool controlLost)
        {
            Reset();
            if (controlLost) focus?.Reset();
        }

        void ResetBurst()
        {
            State=ExitState.Idle;
            Attempts=0;
            blocked=0;
            native=leftZone=false;
            retryUntil=0;
        }

        // Called only after the ordinary locomotor has accepted the request.
        public void Accepted(bool hasCaret)
        {
            if (State!=ExitState.Idle && State!=ExitState.Recheck) return;
            State=ExitState.Moving;
            Attempts++;
            native=hasCaret;
            leftZone=false;
            blocked=0;
        }

        static int Exit(Layout body, Zone work, Zone other, int side)
        {
            float distance=work.Exit(body.Center,side);
            if (other.Covers(body.Center)) distance=Math.Max(distance,other.Exit(body.Center,side));
            // M14 anticipates the last part of a step from measured speed.
            int pixels=(int)Math.Ceiling(Math.Max(.25f*body.PixelsPerMetre,distance+.16f*body.PixelsPerMetre));
            int goal=body.Center+side*pixels;
            if (goal<body.MinCenter || goal>body.MaxCenter || pixels>1.55f*body.PixelsPerMetre ||
                !other.Covers(body.Center) && other.Crosses(body.Center,goal)) return 0;
            return pixels;
        }

        public Decision Evaluate(double now, long epoch, Sample sample, Layout body, bool allowed,
            bool ready, int walkingDirection, int proposedPixels, bool? settled = null)
            => EvaluateSample(now,epoch,sample,body,allowed,ready,walkingDirection,proposedPixels,settled,false);

        internal Decision EvaluateSample(double now, long epoch, Sample sample, Layout body, bool allowed,
            bool ready, int walkingDirection, int proposedPixels, bool? settled, bool renewed)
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
            if (quiet>=2 && State!=ExitState.Moving && State!=ExitState.Settling) ResetBurst();
            // A rolling rate can outlive a placement. Count only newly
            // observed input in the current lease, never the same tick twice.
            if (!(sample.Typing || renewed) || !covered) blocked=0;
            else if (sample.FreshInput) blocked=Math.Min(2,blocked+1);

            bool sameSource=native==sample.HasCaret && (native || sample.StillMs>=500);
            if (State==ExitState.Moving || State==ExitState.Settling)
            {
                if (!sameSource)
                {
                    State=ExitState.Lost;
                    return stop;
                }
                if (State==ExitState.Moving && walkingDirection!=0)
                {
                    int next=center+walkingDirection*(int)Math.Ceiling(.31f*body.PixelsPerMetre);
                    if (covered && (other.Covers(center) || !other.Crosses(center,next)))
                        return new Decision(false,true);
                }
                // A stop request precedes a settled pose. If the zone already
                // cleared in motion, don't chase a new target in the same burst.
                State=ExitState.Settling;
                leftZone |= !covered;
                if (walkingDirection!=0 || !(settled ?? ready)) return stop;
                if (!covered && !other.Covers(center)) State=ExitState.Cleared;
                else if (leftZone || Attempts>=MaxAttempts) State=ExitState.Blocked;
                else
                {
                    State=ExitState.Recheck;
                    retryUntil=now+2;
                    blocked=0; // Require two new input ticks after the stop.
                }
            }
            if (State==ExitState.Recheck)
            {
                if (!sameSource || !covered) State=ExitState.Lost;
                else if (now>=retryUntil) State=ExitState.Blocked;
            }
            if (walkingDirection!=0)
                proposedPixels=walkingDirection*(int)Math.Ceiling(.31f*body.PixelsPerMetre);
            if (sample.Busy || pointer.Crosses(center,center+proposedPixels) ||
                caret.Crosses(center,center+proposedPixels))
            {
                bool canOffer=State==ExitState.Idle || State==ExitState.Recheck;
                if (walkingDirection!=0 || !ready || !sample.FreshInput || !canOffer || blocked<2) return stop;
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
#endif

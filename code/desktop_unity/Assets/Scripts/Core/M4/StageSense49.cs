#if UNITY_EDITOR || FX_DAILY
namespace FuXuanPet.Core.M4
{
    // A parked pointer on the other monitor need not mean work moved there.
    // Use only existing, consented local caret cells and input clock changes.
    public sealed class StageSense49
    {
        [FxExport("sensor.stage49")]
        public static FxUnit Unit() => FxPerception.Sensor("sensor.stage49", Create);

        public static IDesktopSense Create() => new M15DesktopSense {
            ActivityOutsideStage=true, RetainWindowTransitions=true, StageWork=new StageSense49()
        };

        double previous=-1, lastEdit=-1;
        uint previousTick;
        float previousX, previousY;
        int changes;

        public void Clear()
        {
            previous=lastEdit=-1;
            previousTick=0;
            previousX=previousY=0;
            changes=0;
        }

        public R32Workspace.Sample Measure(double now,uint tick,float x,float y)
        {
            if (!(now>=0 && now<double.PositiveInfinity && x>=0 && x<=1 && y>=0 && y<=1))
            {
                Clear();
                return default;
            }
            if (now<=previous || now-previous>1) Clear();
            bool fresh=previous>=0 && previousTick!=tick;
            bool edited=fresh && (previousX!=x || previousY!=y);
            previous=now; previousX=x; previousY=y; previousTick=tick;
            if (now-lastEdit>1.5) changes=0;
            if (edited)
            {
                lastEdit=now;
                changes=System.Math.Min(2,changes+1);
            }
            // Nothing is projected from the far display. Position is a local
            // caret, with pointer attention muted. Repeated ticks cannot add proof.
            if (changes==0) return default;
            return new R32Workspace.Sample(x,y,0,changes,0,true,x,y,edited);
        }
    }
}
#endif

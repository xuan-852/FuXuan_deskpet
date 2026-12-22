#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using FuXuanPet.Core.M3;

namespace FuXuanPet.Core.M4
{
    // Two original set widths across the working area. Landmarks, gaze,
    // hand positions and the final compositor share the same extended UVs.
    public static class WingSpace
    {
        public const float Bottom=.105f, Span=.73f;
        public const float Opening=.296f;
        public static Rect Frame(int width,int floor)
        {
            int w=width&~1;
            int h=2*Mathf.FloorToInt(w*9f/64*Span);
            return new Rect(0,Mathf.Max(0,floor-h),w,h);
        }
        // A projected body must fit in half a monitor at the original set
        // scale. Otherwise stage clamping can make the table unreachable.
        public static float Fit(int width,float bodyPixels) =>
            Mathf.Min(bodyPixels,(width&~1)*9f/32*CourtyardProjection.Body);
        public static DesktopStageSpace Stage(int width,float bodyPixels)
        {
            float span=bodyPixels*16/(9*CourtyardProjection.Body);
            float half=.848f*span/Mathf.Max(1,width);
            return new DesktopStageSpace(width,.5f-half,.5f+half,0,false);
        }
        public static Vector2 ToWing(Vector2 p) =>
            new Vector2(p.x>.5f ? p.x+1:p.x,p.y);
        public static Vector2 Local(Vector2 p) =>
            new Vector2(p.x>1 ? p.x-1:p.x,p.y);
        public static Vector2 FromFrame(Vector2 p) => new Vector2(p.x*2,Bottom+p.y*Span);

        // Do not compress the rest of the monitor into a strip above the actor.
        public static Vector2 Landmark(Rect frame,Vector2 screen,Vector2 point) =>
            FromFrame(new Vector2((point.x*screen.x-frame.xMin)/frame.width,
                1-(point.y*screen.y-frame.yMin)/frame.height));
        public static bool Visible(Rect frame,Vector2 screen,Vector2 point)
        {
            if (!(frame.width>0 && frame.height>0 && screen.x>0 && screen.y>0 &&
                point.x>0 && point.x<1 && point.y>0 && point.y<1)) return false;
            var uv=Landmark(frame,screen,point);
            return uv.y>Bottom+Span || uv.x>Opening && uv.x<2-Opening;
        }

        // A distant point can warrant a closer view. A good view already
        // within reach costs no steps. Effort and evidence are in body units.
        public static float InspectRange(float interest,float rest,float progress) =>
            Mathf.Lerp(1.66f,1.08f,Mathf.Clamp01(interest-.34f*rest-.42f*progress));

        public static bool Lean(ref M18Plan p,int side,float curiosity,float rest,float progress)
        {
            if (p.Reach>0 || p.Look!=M18Focus.Horizon || Mathf.Abs(side)!=1 || !(progress>=0 && progress<1)) return false;
            float effort=Mathf.Clamp01(.98f+.22f*curiosity-.28f*rest)*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.54f,1,progress)));
            if (effort<.12f) return false;
            // MotionBricks accepts a torso request only with arm clearance.
            // Leave one wrist loose, well below the gaze. No hand target in the scene.
            p.Side=side;
            p.Focus=M18Focus.Hand;
            p.Reach=.09f;
            p.Lift=-.94f;
            p.Depth=-.89f;
            p.Spread=.04f;
            p.Incline=effort;
            p.Bend=.48f*effort;
            return true;
        }
    }
}
#endif

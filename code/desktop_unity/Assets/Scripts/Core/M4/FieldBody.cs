#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Reusable affordances for a standing rig. A bid is a spatial condition
    // for one neural continuation. There are no joint samples or clip ids.
    public static class FieldBody
    {
        public const int Count = 4;
        public static void Refine(ref M18Plan p,float effort,float strength,float need,bool restore)
        {
            // Keep the same effector. A large response invites a smaller
            // test, a weak one a more open exploratory reach.
            float open=restore ? need : 1-strength;
            // Couple the free arm when extra leverage is useful, shifting
            // the centre of a two-arm condition toward the original side.
            if (!restore && p.Pair==0 && open>.26f)
            {
                p.Pair=.42f+.36f*open;
                p.Offset=p.Side*(.38f+.33f*open);
                p.Depth=-.42f;
            }
            p.Reach=Mathf.Clamp(effort+.25f*(open-.55f),.56f,.93f);
            p.Lift=Mathf.Clamp(p.Lift+.73f*(open-.5f)-(restore ? 0 : .32f),-.59f,.72f);
            p.Spread=Mathf.Clamp(p.Spread+.76f*(open-.3f),-.89f,.96f);
            p.Incline=.26f+.52f*open;
            p.Bend=Mathf.Lerp(.45f,.09f,open);
            p.Motive=restore ? "recover" : "vary";
        }
        public static M18Plan Bid(int index, Vector2 aim, Vector2 motion,
            float effort, float fatigue, float facing, float freeLeft, float freeRight,
            out float utility)
        {
            float side = index%2==0 ? 1 : -1;
            float room = side>0 ? freeLeft : freeRight;
            float across = Mathf.Clamp01(.5f-side*aim.x*1.65f);
            float distance = Mathf.InverseLerp(.09f,.61f,aim.magnitude);
            float high = Mathf.InverseLerp(-.27f,.26f,aim.y+.28f*motion.y);
            float narrow = Mathf.InverseLerp(.56f,.25f,room);
            float together = index>=2 ? Mathf.Lerp(.94f,.54f,across) : 0;
            float energy = Mathf.Clamp01(.51f+.42f*effort-.24f*fatigue);
            float width = Mathf.Clamp(.20f+.96f*distance-.95f*across-.48f*narrow,-.8f,.82f);
            bool pair = together>0;
            // A shared reach preserves a supporting arm near the body.
            // A free hand can open laterally toward a remote target.
            float spread = pair ? -.83f+.36f*distance+.16f*side*motion.x : width;
            var p = new M18Plan {
                Motive=pair ? "gather" : "extend", Result="none", Side=(int)side,
                Look=M18Focus.Horizon, Focus=M18Focus.Hand, FollowWithHead=true, HoldTravel=true,
                Reach=Mathf.Clamp01(.42f+.40f*energy+.09f*distance-.10f*narrow),
                Lift=Mathf.Clamp(-.57f+.98f*high+.18f*energy-(pair ? .25f : 0),-.56f,.77f),
                Spread=Mathf.Clamp(spread,-.96f,.89f), Pair=together,
                Offset=pair ? side*(.12f+.23f*high) : 0,
                Depth=pair ? -.84f+.31f*high : .46f-.58f*distance,
                Bend=pair ? .39f+.28f*energy : .16f+.37f*across,
                Incline=Mathf.Clamp01(.26f+.46f*(1-high)+.28f*distance-.12f*fatigue)
            };
            utility=.8f-.48f*across-.29f*narrow+.08f*facing*side;
            if (!pair && across>.92f) utility-=.41f;
            if (pair) utility+=.18f-.31f*distance-.16f*fatigue-.12f*energy;
            if (room<.27f || Mathf.Abs(facing)>.64f) utility=-2;
            return p;
        }
    }
}
#endif

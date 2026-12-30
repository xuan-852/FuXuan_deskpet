#if UNITY_EDITOR || FX_DAILY
using System;

namespace FuXuanPet.Core.M4
{
    // A receipt for one ordinary relocation. No destination, gaze, motor
    // command or user input is retained here. The drive owns stopping.
    public sealed class R32Travel
    {
        long epoch;
        int generation, origin, width, direction;
        float stature;
        public bool Pending => direction!=0;
        public int Bids { get; private set; }
        public int Moved { get; private set; }
        public int Retired { get; private set; }
        public string Status { get; private set; } = "idle";

        // Same forward clearance test as the resident's ground planner.
        // This contributes demand to the one existing Choose call.
        public static bool NeedsRoom(float facing, float left, float right) =>
            Math.Abs(facing)>.45f && Math.Abs(facing)<=1 && left>=0 && right>=0 &&
            left+right<float.PositiveInfinity && (facing>0 ? right : left)<.84f;

        public bool Issue(long owner, int published, int center, int screenWidth, float height, int side)
        {
            if (Pending || owner<0 || published<0 || center<0 || center>=screenWidth ||
                !(height>0 && height<float.PositiveInfinity) || (side!=1 && side!=-1)) return false;
            epoch=owner;
            generation=published;
            origin=center;
            width=screenWidth;
            stature=height;
            direction=side;
            Bids++;
            Status="pending";
            return true;
        }

        public void Retire()
        {
            if (!Pending) return;
            direction=0;
            Retired++;
            Status="retired";
        }

        // A command can precede the worker's first matching, committed walk
        // frame. A hold, a turn, or one pixel of root sway earns no movement.
        public float Observe(long owner, int published, int center, int screenWidth, float height,
            int ownedDirection, bool walkPose)
        {
            if (!Pending) return 0;
            float delta=center-origin;
            if (owner!=epoch || ownedDirection!=direction || width!=screenWidth ||
                center<0 || center>=width || !(Math.Abs(height-stature)<1) ||
                Math.Abs(delta)>.42f*stature)
            {
                Retire();
                return 0;
            }
            if (!walkPose || published<=generation || delta*direction<Math.Max(2,.01f*stature)) return 0;
            direction=0;
            Moved++;
            Status="moved";
            return delta/stature;
        }
    }
}
#endif

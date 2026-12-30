#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // M17 owns the stride. M21 can trim a forward separation only after
    // checking the actual hand against the original contact and live outfit.
    public static class R32Garment
    {
        public enum Choice { Off, Plane, Spread, Hand, Sleeve, Accepted }

        public readonly struct Arm
        {
            public readonly Vector3 Elbow, Wrist, Knuckle, Tip;
            public Arm(Vector3 elbow, Vector3 wrist, Vector3 knuckle, Vector3 tip)
            {
                Elbow = elbow;
                Wrist = wrist;
                Knuckle = knuckle;
                Tip = tip;
            }

            public Arm Rotate(Vector3 shoulder, Quaternion q) => new Arm(
                shoulder + q * (Elbow - shoulder), shoulder + q * (Wrist - shoulder),
                shoulder + q * (Knuckle - shoulder), shoulder + q * (Tip - shoulder));

            public float Length(Vector3 shoulder) =>
                Vector3.Distance(shoulder, Elbow) + Vector3.Distance(Elbow, Wrist);
        }

        public static float Travel(float speed, float yaw, float facing)
        {
            if (!(speed > .16f && speed < 1.6f && Mathf.Abs(yaw) <= 180 && Mathf.Abs(facing) <= 180))
                return 0;
            // Facing is the unnegated intent supplied to the renderer.
            float aligned = Mathf.InverseLerp(21, 6, Mathf.Abs(Mathf.DeltaAngle(yaw, -facing)));
            float moving = Mathf.InverseLerp(.16f, .30f, speed);
            return Mathf.SmoothStep(0, 1, aligned * moving);
        }

        // Horizontal extent of the rotated palm/finger hull on the tangent
        // of the original support plane. All coordinates are hip-local metres.
        public struct Band
        {
            float first, last, low, high;
            bool ready, invalid;
            public float Near { get; private set; }
            public bool Valid => ready && !invalid;
            public float Height => (high+low)*.5f;

            public void Include(Vector3 point, Vector3 normal)
            {
                float along = point.z*normal.x-point.x*normal.z;
                float depth = Vector3.Dot(point,normal);
                if (!(Mathf.Abs(normal.sqrMagnitude-1) < .001f && Mathf.Abs(along) < 5 &&
                      Mathf.Abs(depth) < 5 && Mathf.Abs(point.y) < 5))
                {
                    invalid = true;
                    return;
                }
                if (!ready)
                {
                    first = last = along;
                    low = high = point.y;
                    Near = depth;
                    ready = true;
                    return;
                }
                first = Mathf.Min(first,along);
                last = Mathf.Max(last,along);
                low = Mathf.Min(low,point.y);
                high = Mathf.Max(high,point.y);
                Near = Mathf.Min(Near,depth);
            }

            // Keep the full M21 sample radius at both ends of the hand.
            // Outside it, taper over another radius to avoid face switches.
            public float Influence(Vector3 point, Vector3 normal, float scale)
            {
                if (!Valid || !(scale > 0)) return 1;
                float x = point.z*normal.x-point.x*normal.z;
                float radius = .024f*scale;
                float outside = Mathf.Max(first-x,x-last);
                return Mathf.SmoothStep(1,0,(outside-radius)/radius);
            }

            // The last skinned cloth/trim can be farther out than the fitted
            // section. Keep the greater trim margin for all live panel points.
            public float DrapeLimit(Vector3[] panel, Vector3 normal, float scale)
            {
                if (!Valid || !(scale > 0) || panel == null || panel.Length == 0)
                    return float.PositiveInfinity;
                float depth = 0, radius = .024f*scale;
                foreach (Vector3 p in panel)
                {
                    if (!(p.sqrMagnitude < 25)) return float.PositiveInfinity;
                    if (p.y < low-radius || p.y > high+radius) continue;
                    float d = Vector3.Dot(p,normal)+.005f*scale;
                    if (d > depth) depth = Mathf.Max(depth,d*Influence(p,normal,scale));
                }
                return depth;
            }
        }

        // A confirmed braking movement may give back an existing clearance
        // adjustment but can never start one. Loss of authority returns zero.
        public const float Releasing = -1;

        public static float Recovery(float broad, float local, float available, float travel,
            float previous, float scale, float dt)
        {
            if (!(broad > local && broad < 5 && local >= 0 && available > 0 && available < 5 &&
                  scale > 0 && scale <= 5 && dt > 0 && dt <= .08f && previous >= 0 && previous < 5 &&
                   (travel == Releasing || travel > 0 && travel <= 1))) return 0;
            float room = Mathf.Min(broad-local,Mathf.Min(available,.06f*scale));
            float target = travel == Releasing ? 0 : room*travel;
            float rate = target > previous ? .18f : .26f;
            return Mathf.Min(room,Mathf.MoveTowards(previous,target,rate*scale*Mathf.Min(dt,.025f)));
        }

        public static bool PreservesReach(Vector3 shoulder, Arm original, Arm candidate,
            Vector3 outwards, Vector3 forward)
        {
            float length = original.Length(shoulder);
            Vector3 diff = candidate.Wrist - original.Wrist;
            return length > .05f && Vector3.Dot(diff, forward) < 0 &&
                Vector3.Dot(diff, outwards) <= 0 &&
                Vector3.Dot(candidate.Elbow - original.Elbow, outwards) <= 0 &&
                diff.y <= .025f * length;
        }

        // An inward finger can reach the skirt before the wrist. Share only
        // that contact with the hand, starting from the source on every frame.
        public static float HandRelief(Arm source, Vector3 side, Vector3 pressure, float intrusion,
            float travel, float previous, float dt, out Vector3 axis)
        {
            Vector3 palm = source.Knuckle-source.Wrist;
            Vector3 finger = source.Tip-source.Knuckle;
            axis = Vector3.Cross(palm,side).normalized;
            float reach = (source.Tip-source.Wrist).magnitude;
            if (!(axis.sqrMagnitude > .99f && reach > .02f && finger.sqrMagnitude > .00001f &&
                  intrusion > .05f*reach && intrusion < reach && dt > 0 && dt <= .08f &&
                  previous >= 0 && previous <= 14 && (travel == Releasing || travel > 0 && travel <= 1)))
                return 0;
            float inward = -Vector3.Dot(finger.normalized,side);
            float adjacent = -Vector3.Dot(finger.normalized,pressure);
            if (!(inward > 0 && adjacent > 0)) return 0;
            float cant = Mathf.Asin(Mathf.Clamp01(inward))*Mathf.Rad2Deg;
            float need = Mathf.Asin(intrusion/reach)*Mathf.Rad2Deg;
            float target = travel == Releasing ? 0 : travel*Mathf.Min(14,Mathf.Min(.5f*cant,need));
            return Mathf.MoveTowards(previous,target,(target > previous ? 50 : 80)*Mathf.Min(.025f,dt));
        }

        public static bool KeepsHand(Arm original, Arm next, Vector3 side, Vector3 forward, float scale)
        {
            Vector3 palm = ((next.Wrist-original.Wrist)+(next.Knuckle-original.Knuckle))*.5f;
            Vector3 tip = next.Tip-original.Tip;
            Vector3 fore = next.Wrist-next.Elbow, hand = next.Knuckle-next.Wrist;
            return scale > 0 && fore.sqrMagnitude > .0001f && hand.sqrMagnitude > .0001f &&
                Vector3.Angle(fore,hand) <= 20 && Vector3.Dot(palm,side) >= -.002f*scale &&
                Vector3.Dot(tip,side) >= 0 && Vector3.Dot(tip,forward) <= .006f*scale;
        }

        // Use a separate vertical section for each part of the hand. The
        // body remains a hard bound in Support. Never spend an existing
        // penetration, or a close contact, to reduce a shoulder correction.
        public static bool KeepsMargin(Band old, Band next, M21Garment.Point[] section,
            M21Garment.Point[] body, Vector3[] drape, Vector3 normal, float scale)
        {
            if (!(old.Valid && next.Valid && section != null && section.Length > 0 &&
                  scale > 0 && scale <= 5 && Mathf.Abs(normal.sqrMagnitude-1)<.001f)) return false;
            // An existing shortfall at a skirt panel is never credit against
            // the body, even if the dominant panel changes during contact.
            if (body == null || body.Length == 0 ||
                !(next.Near >= M21Garment.Support(body,normal,next.Height,scale))) return false;
            float oldLimit = M21Garment.Support(section,normal,old.Height,scale,old);
            float newLimit = M21Garment.Support(section,normal,next.Height,scale,next);
            if (!(next.Near >= newLimit+Mathf.Min(.005f*scale,old.Near-oldLimit))) return false;
            float oldLive = old.DrapeLimit(drape,normal,scale);
            float newLive = next.DrapeLimit(drape,normal,scale);
            return oldLive < float.PositiveInfinity && newLive < float.PositiveInfinity &&
                next.Near >= newLive+Mathf.Min(.005f*scale,old.Near-oldLive);
        }

        // Dense projected neighbourhood of just this hand, not a copy of
        // the character mesh. One table is reused for both arms and all
        // candidates. Positions are hip-local and relative to the wrist.
        public sealed class Corridor
        {
            const int Size = 32;
            struct Cell
            {
                public float Body, Cloth, Trim, Live, OldCloth, OldTrim, OldLive;
            }
            readonly Cell[] cells = new Cell[Size*Size];
            Vector3 n, origin;
            float units, reserve;
            bool ready;

            public bool Prepare(Vector3 wrist, Vector3 normal, float scale,
                M21Garment.Point[] section, Vector3[] drape)
            {
                ready = false;
                if (!(scale > 0 && scale <= 5 && Mathf.Abs(normal.sqrMagnitude-1) < .001f &&
                    Mathf.Abs(normal.y) < .001f && wrist.sqrMagnitude < 25 &&
                    section != null && section.Length > 0 && drape != null && drape.Length > 0))
                    return false;
                n = normal;
                origin = wrist;
                units = 1/(.016f*scale);
                reserve = .005f*scale;
                System.Array.Clear(cells,0,cells.Length);
                bool body = false;
                foreach (var p in section)
                {
                    body |= p.Surface == M21Garment.Kind.Body;
                    if (!Mark(p.Position,p.Surface,scale)) return false;
                }
                foreach (var p in drape)
                    if (!Mark(p,M21Garment.Kind.Ignore,scale)) return false;
                ready = body;
                return ready;
            }

            float Along(Vector3 p) => ((p.z-origin.z)*n.x-(p.x-origin.x)*n.z)*units+Size/2;
            float Height(Vector3 p) => (p.y-origin.y)*units+Size/2;

            bool Mark(Vector3 p,M21Garment.Kind kind,float scale)
            {
                if (!(p.sqrMagnitude < 25)) return false;
                float depth = Vector3.Dot(p,n);
                if (depth <= 0) return true;
                float x = Along(p), y = Height(p);
                // The sweep includes whole cells, the original 24 mm
                // neighbourhood and its taper, plus 2 mm of arc sagitta.
                // An old overlap must be proved at the *farthest* corner.
                // Reusing the near bound for both would credit an overlap
                // before the approaching finger even touches this sample.
                const float radius = .024f/.016f, chord = .002f/.016f;
                int x0 = Mathf.Max(0,Mathf.FloorToInt(x-2*radius-chord));
                int x1 = Mathf.Min(Size-1,Mathf.FloorToInt(x+2*radius+chord));
                int y0 = Mathf.Max(0,Mathf.FloorToInt(y-radius-chord));
                int y1 = Mathf.Min(Size-1,Mathf.FloorToInt(y+radius+chord));
                if (x1 < x0 || y1 < y0) return true;
                for (int col=x0; col<=x1; ++col)
                {
                    float dx = Mathf.Abs(x-col-.5f);
                    float near = Mathf.SmoothStep(1,0,(dx-.5f-chord-radius)/radius);
                    float far = Mathf.SmoothStep(1,0,(dx+.5f-radius)/radius);
                    for (int row=y0; row<=y1; ++row)
                    {
                        ref Cell c = ref cells[row*Size+col];
                        float old = Mathf.Abs(y-row-.5f)+.5f <= radius ? far : 0;
                        switch (kind)
                        {
                            case M21Garment.Kind.Body:
                                c.Body = Mathf.Max(c.Body,depth+.009f*scale);
                                break;
                            case M21Garment.Kind.Cloth:
                                float cloth = depth-.004f*scale;
                                c.Cloth = Mathf.Max(c.Cloth,near*cloth);
                                c.OldCloth = Mathf.Max(c.OldCloth,old*cloth);
                                break;
                            case M21Garment.Kind.Trim:
                                c.Trim = Mathf.Max(c.Trim,near*(depth+reserve));
                                c.OldTrim = Mathf.Max(c.OldTrim,old*(depth+reserve));
                                break;
                            default:
                                c.Live = Mathf.Max(c.Live,near*(depth+reserve));
                                c.OldLive = Mathf.Max(c.OldLive,old*(depth+reserve));
                                break;
                        }
                    }
                }
                return true;
            }

            // Each palm sample keeps its own old margin. A clear fingertip
            // cannot mask a wrist collision, or use a different point's debt.
            public bool Keeps(Vector3 before, Vector3 after)
            {
                if (!ready || !(before.sqrMagnitude < 25 && after.sqrMagnitude < 25)) return false;
                int x = Mathf.FloorToInt(Along(before)), u = Mathf.FloorToInt(Along(after));
                int y = Mathf.FloorToInt(Height(before)), v = Mathf.FloorToInt(Height(after));
                if ((uint)x >= Size || (uint)u >= Size || (uint)y >= Size || (uint)v >= Size) return false;
                float oldDepth = Vector3.Dot(before,n);
                float depth = Vector3.Dot(after,n);
                Cell source = cells[y*Size+x];
                // The rectangular sweep includes all intermediate projected
                // cells. Only a micron is allowed for rotation roundoff.
                float allowed = Mathf.Min(oldDepth,depth)+.000001f;
                float cloth = allowed-Mathf.Min(reserve,oldDepth-source.OldCloth);
                float trim = allowed-Mathf.Min(reserve,oldDepth-source.OldTrim);
                float live = allowed-Mathf.Min(reserve,oldDepth-source.OldLive);
                int last = Mathf.Max(y,v), end = Mathf.Max(x,u);
                for (int row=Mathf.Min(y,v); row<=last; ++row)
                    for (int col=Mathf.Min(x,u); col<=end; ++col)
                    {
                        Cell c = cells[row*Size+col];
                        if (c.Body > allowed || c.Cloth > cloth || c.Trim > trim || c.Live > live) return false;
                    }
                return true;
            }
        }

        // Compute an arc about the original pressure normal. Its sign and
        // size come from the undesired forward correction and available
        // lateral room. Do not add motion to an uncorrected or backward arm.
        public static float AlongSurface(Vector3 shoulder, Arm source, Arm solved, Vector3 normal,
            Vector3 side, Vector3 forward, float previous, float travel, float dt, out Vector3 axis)
        {
            axis = normal;
            float length = solved.Length(shoulder);
            float added = Vector3.Dot(solved.Wrist-source.Wrist,forward);
            if (!(length > .05f && added > .002f*length && dt > 0 && dt <= .08f &&
                  previous >= 0 && previous <= .12f && Mathf.Abs(normal.sqrMagnitude-1) < .001f &&
                  (travel == Releasing || travel > 0 && travel <= 1))) return 0;
            Vector3 wrist = solved.Wrist-shoulder, elbow = solved.Elbow-shoulder;
            if (Vector3.Dot(Vector3.Cross(axis,wrist),forward) > 0) axis = -normal;
            Vector3 w = Vector3.Cross(axis,wrist), e = Vector3.Cross(axis,elbow);
            float back = -Vector3.Dot(w,forward);
            if (!(back > .2f*length)) return 0;
            float room = .32f*length-Vector3.Dot(wrist,side);
            float upper = .275f*length-Vector3.Dot(elbow,side);
            if (!(room > 0 && upper > 0)) return 0;
            // A sleeve can veto every candidate on the next frame. Keep the
            // full offset within one ordinary release step, so a hard veto
            // cannot leave a large unreturnable rotation (or a stale pose).
            float frame = Mathf.Min(.025f,dt);
            float arc = Mathf.Min(.64f*frame,added/back);
            float dw = Vector3.Dot(w,side), de = Vector3.Dot(e,side);
            if (dw > 0) arc = Mathf.Min(arc,.95f*room/dw);
            if (de > 0) arc = Mathf.Min(arc,.95f*upper/de);
            // Give tight spaces a soft approach instead of stepping from
            // full clearance to the original projection at the next frame.
            float target = travel == Releasing ? 0 : arc*travel;
            return Mathf.Min(arc,Mathf.MoveTowards(previous,target,
                (target>previous ? .44f : .64f)*frame));
        }

        // Compare the proposed and original capsules with the same solved
        // strand. Reject new or deeper overlap, including at either endpoint.
        public static bool Clears(Arm original, Arm candidate, Vector3 anchor, Vector3 rod,
            float forearm, float palm, float fingers)
        {
            bool Safe(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float radius)
            {
                if (!(radius > 0)) return false;
                float next = M19SleeveMath.Separation(anchor, rod, c, d, out _, 0).sqrMagnitude;
                if (next >= radius * radius) return true;
                float old = M19SleeveMath.Separation(anchor, rod, a, b, out _, 0).sqrMagnitude;
                return next >= old;
            }
            return Safe(original.Elbow, original.Wrist, candidate.Elbow, candidate.Wrist, forearm) &&
                   Safe(original.Wrist, original.Knuckle, candidate.Wrist, candidate.Knuckle, palm) &&
                   Safe(original.Knuckle, original.Tip, candidate.Knuckle, candidate.Tip, fingers);
        }
    }
}
#endif

#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Independent point mass in stage metres (+x right, +y up, +z away).
    // The avatar is sampled after pose commit. No goals or planned hand paths enter here.
    public sealed class M18Star
    {
        public const float Radius = .056f;   // outermost visible point
        public const float CoreRadius = .021f; // only the solid inset strikes a forearm
        public const float ArmRadius = .033f;
        const float Aspect = 2.95f;
        const float FreeRate = .74f;
        static readonly Vector3 Axis = new Vector3(0, -.6f, .8f);
        public bool Ready { get; private set; }
        bool ignited;
        public Vector3 Position { get; private set; }
        public Vector3 Velocity { get; private set; }
        public Vector3 Anchor { get; private set; }
        public Vector3 Tilt { get; private set; }
        public float Roll { get; private set; } // radians around the face normal
        public float Spin { get; private set; } // radians / second
        // Circulation of the surrounding field, independent of facet spin.
        public float Circulation { get; private set; }
        // Vertical shear of the surrounding field (metres up per metre
        // right). A blow near one end can raise it and lower the other.
        public float Slope { get; private set; }
        public float LeftGap { get; private set; }
        public float RightGap { get; private set; }
        public Vector3 WindDelta { get; private set; }
        public Vector3 ImpactDelta { get; private set; }
        public int HitSide { get; private set; }
        public int Hits { get; private set; }
        public int HitSegment { get; private set; } // -1 none, 0 forearm, 1 palm, 2..4 fingers

        struct Arm
        {
            internal Vector3 Elbow, Wrist;
            internal Arm(Vector3 elbow, Vector3 wrist) { Elbow = elbow; Wrist = wrist; }
            internal Arm At(Arm next, float t) => new Arm(Vector3.Lerp(Elbow, next.Elbow, t),
                Vector3.Lerp(Wrist, next.Wrist, t));

            internal Vector3 Separation(Vector3 point, out float u)
            {
                Vector3 delta = Wrist - Elbow;
                u = Mathf.Clamp01(Vector3.Dot(point - Elbow, delta) / Mathf.Max(1e-9f, delta.sqrMagnitude));
                return point - (Elbow + u * delta);
            }

            internal float Travel(Arm next) => Mathf.Max((next.Elbow - Elbow).magnitude,
                (next.Wrist - Wrist).magnitude);
        }

        Arm left, right;
        M21Hand leftHand,rightHand;

        // Choose one closest capsule per side. Shared endpoints must not
        // inject a second impulse as contact rolls from palm to fingertip.
        static Arm Part(Arm a,M21Hand hand,int segment) =>
            segment==0 ? a : new Arm(segment==1 ? a.Wrist : hand.Knuckle,hand.End(segment));

        static float Gap(Vector3 point,Arm a,M21Hand hand)
        {
            float gap=a.Separation(point,out _).magnitude-ArmRadius;
            if(hand.Active)
                for(int i=1;i<=4;i++)
                    gap=Mathf.Min(gap,Part(a,hand,i).Separation(point,out _).magnitude-hand.Radius(i));
            return gap-CoreRadius;
        }
        Vector3 lastChest, lastHead;
        // Force from the live hand's field is independent of the solid core.
        // This input cannot generate or confirm a touch by itself.
        public Vector3 FieldAcceleration { get; set; }
        public float FieldInfluence { get; set; }
        bool touchingLeft, touchingRight;

        // Isolated, unpresented control. Only value types are held here.
        // Copies the full integrator state before a contact, including the
        // preceding measured limb segments. No state flows back to the actor.
        internal void CopyState(M18Star source)
        {
            FieldAcceleration = source.FieldAcceleration;
            FieldInfluence = source.FieldInfluence;
            Ready = source.Ready;
            Position = source.Position;
            Velocity = source.Velocity;
            Anchor = source.Anchor;
            Tilt = source.Tilt;
            Roll = source.Roll;
            Spin = source.Spin;
            Circulation = source.Circulation;
            Slope = source.Slope;
            left = source.left;
            right = source.right;
            leftHand=source.leftHand;
            rightHand=source.rightHand;
            lastChest = source.lastChest;
            lastHead = source.lastHead;
            touchingLeft = source.touchingLeft;
            touchingRight = source.touchingRight;
            Hits = source.Hits;
        }

        public void Reset()
        {
            ignited = false;
            FieldAcceleration = Vector3.zero;
            FieldInfluence = 0;
            Ready = touchingLeft = touchingRight = false;
            Hits = HitSide = 0;
            HitSegment=-1;
            leftHand=rightHand=default;
            Circulation = Slope = Spin = Roll = 0;
            Position = Velocity = Tilt = Anchor = WindDelta = ImpactDelta = Vector3.zero;
            LeftGap = RightGap = float.PositiveInfinity;
        }

        static bool Valid(Vector3 v) => v.sqrMagnitude < 1e8f;

        // Creation only, before the new star has a contact history. An
        // existing light can never be repositioned by the intention planner.
        public bool Ignite(Vector3 fingertip)
        {
            if (!Ready || ignited || !Valid(fingertip) || Hits != 0 || (fingertip-Anchor).sqrMagnitude > .36f)
                return false;
            ignited = true;
            Position = fingertip;
            Circulation *= .27f;
            return true;
        }
        static Vector3 Centre(Vector3 chest, Vector3 head, int side)
            => new Vector3(chest.x + .025f * side, Mathf.Min(chest.y - .055f, head.y - .24f), chest.z - .224f);

        public void Step(float dt, int side, Vector3 chest, Vector3 head,
            Vector3 leftElbow, Vector3 leftWrist, Vector3 rightElbow, Vector3 rightWrist,
            bool wind = true, bool contacts = true,
            float stageLeft = float.NegativeInfinity, float stageRight = float.PositiveInfinity,
            Vector2 draft = default, M21Hand palmL = default, M21Hand palmR = default)
        {
            WindDelta = ImpactDelta = Vector3.zero;
            HitSide = 0;
            HitSegment=-1;
            if (!Valid(chest) || !Valid(head) || !Valid(leftElbow) || !Valid(leftWrist) ||
                !Valid(rightElbow) || !Valid(rightWrist) || float.IsNaN(dt) || float.IsInfinity(dt))
            {
                Reset();
                return;
            }

            side = side < 0 ? -1 : 1;
            var nextLeft = new Arm(leftElbow, leftWrist);
            var nextRight = new Arm(rightElbow, rightWrist);
            if (!Ready)
            {
                Anchor = Centre(chest, head, side);
                Position = Anchor + new Vector3(.215f * side, .016f, .008f);
                Circulation = FreeRate * side;
                Tilt = new Vector3(-9, side * 12, side * 7);
                Ready = true;
            }
            else
            {
                float travel = Mathf.Max(left.Travel(nextLeft), right.Travel(nextRight));
                travel = Mathf.Max(travel, (chest - lastChest).magnitude);
                travel = Mathf.Max(travel,Mathf.Max(leftHand.Travel(palmL),rightHand.Travel(palmR)));
                // Never turn a resume, teleport or stale sample into a gust or strike.
                if (dt > 0 && dt <= .2f && travel <= .07f + 6f * dt)
                {
                    if (wind && draft.sqrMagnitude > 0 && draft.sqrMagnitude < 1)
                    {
                        var breeze = Vector2.ClampMagnitude(draft, .36f);
                        Impulse(new Vector3(breeze.x, breeze.y, 0));
                    }
                    // Sweep the measured segments, subdividing both by time and
                    // distance so a quick crossing cannot step over the core.
                    int count = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(dt * 120f,
                        (travel + Velocity.magnitude * dt) / .008f)));
                    float h = dt / count;
                    Vector3 torsoVelocity = (chest - lastChest) / dt;
                    for (int i = 1; i <= count; i++)
                    {
                        float t = (float)i / count;
                        Vector3 torso = Vector3.Lerp(lastChest, chest, t);
                        var a = left.At(nextLeft, t);
                        var b = right.At(nextRight, t);
                        Advance(h, side, torso, Vector3.Lerp(lastHead, head, t), stageLeft, stageRight);
                        if (wind)
                        {
                            Vector3 dv = h * (Wake(torsoVelocity, (Position - torso).magnitude, .62f, 1.8f) +
                                ArmWake(left, nextLeft, a, dt) + ArmWake(right, nextRight, b, dt));
                            WindDelta += dv;
                            Velocity += dv;
                        }
                        Position += Velocity * h;
                        if (contacts)
                        {
                            Resolve(left, nextLeft, a, dt, 1, ref touchingLeft,leftHand,palmL,t);
                            Resolve(right, nextRight, b, dt, -1, ref touchingRight,rightHand,palmR,t);
                        }
                        else touchingLeft = touchingRight = false;
                    }
                }
                else touchingLeft = touchingRight = false;
            }
            left = nextLeft;
            right = nextRight;
            lastChest = chest;
            lastHead = head;
            leftHand=palmL; rightHand=palmR;
            LeftGap=Gap(Position,left,leftHand);
            RightGap=Gap(Position,right,rightHand);
        }

        // External momentum can also entrain the vortex. Work in the
        // ellipse's circular coordinates, so radial impacts have zero
        // torque. Direction is never sampled or tied to the actor's plan.
        void Impulse(Vector3 delta)
        {
            Velocity += delta;
            Vector3 radius = Position - Anchor;
            // Torque in the display plane. A radial impulse has no moment.
            // The vortex is compliant and can store part of an off-centre
            // impulse. Changing the field never displaces the object directly.
            float moment = radius.x * delta.y - radius.y * delta.x;
            // Both moments must use the field as it was before the impulse.
            radius.y -= radius.x * Slope;
            delta.y -= delta.x * Slope;
            radius.x /= Aspect;
            delta.x /= Aspect;
            Vector3 tangent = Vector3.Cross(Axis, radius);
            float rate = Vector3.Dot(delta, tangent) / Mathf.Max(.004f, tangent.sqrMagnitude);
            Circulation = Mathf.Clamp(Circulation + .30f * rate, -1.35f, 1.35f);
            Slope = Mathf.Clamp(Slope + 6f * moment, -.89f, .89f);
        }

        void Advance(float h, int side, Vector3 chest, Vector3 head, float stageLeft, float stageRight)
        {
            Anchor += (Centre(chest, head, side) - Anchor) * (1 - Mathf.Exp(-7f * h));
            Vector3 q = Position - Anchor;
            // A driven field with two stable directions. Weak disturbances
            // wash out. Sufficient tangential momentum can reverse the flow.
            float drive = FreeRate * Mathf.Clamp(Circulation / .25f, -1, 1);
            Circulation += (drive - Circulation) * (1 - Mathf.Exp(-1.7f * h));
            Slope *= Mathf.Exp(-.052f * h);
            // A radial face repulsor alone can balance the circulating
            // force and pin a star beside the cheek. Deflect the centre
            // of the field under the face before the upper arc arrives.
            // Preserve the tangential drive and the emergency repulsor.
            float dx = Position.x - head.x;
            float clearance = head.y - .224f + 2.70f * dx * dx;
            float arch = Mathf.Min(q.x * Slope, clearance - Anchor.y - .072f);
            q.y -= arch;
            q.x /= Aspect;
            Vector3 normal = Vector3.Dot(Axis, q) * Axis;
            Vector3 radial = q - normal;
            float spin = Circulation;
            float stiffness = spin * spin + 32 * Mathf.Clamp((radial.magnitude - .083f) / .09f, -.35f, 1);
            Vector3 field = Vector3.Cross(Axis, radial) * (spin * 4.2f) - radial * stiffness - normal * 27;
            field.x *= Aspect;
            field.y += field.x * Slope;
            // Let the flying orbit yield to a nearby raised palm. Keep inertia,
            // deflections, face clearance and the stage boundaries independent.
            if (FieldInfluence > 0 && Valid(FieldAcceleration))
            {
                field *= 1f - .86f * Mathf.Clamp01(FieldInfluence);
                field += Vector3.ClampMagnitude(FieldAcceleration, 4.5f);
            }
            q.x *= Aspect;
            q.y += arch;
            // Avoid traversing the face when the screen-side preference changes.
            Vector3 face = Position - head;
            face.z = 0;
            float separation = face.magnitude;
            if (separation < .22f)
                field += (separation > .001f ? face / separation : Vector3.down) * (130 * (.22f - separation));
            // Deflect the field before the whole gem disappears beyond a
            // stage edge. Never clamp a position to the displayed window.
            const float margin = Radius + .097f;
            float l = Mathf.Max(0, stageLeft + margin - Position.x);
            float r = Mathf.Max(0, Position.x + margin - stageRight);
            field.x += 81 * (l - r);
            Velocity += (field - Velocity * (4.2f + 4 * Mathf.Min(Velocity.sqrMagnitude, 3))) * h;

            Vector3 lean = new Vector3(-9 + Mathf.Clamp(q.z * 180 + Velocity.y * 18, -17, 17),
                side * 12 + Mathf.Clamp(Velocity.x * 27 - q.x * 120, -21, 21),
                side * 7 + Mathf.Clamp(q.y * 160 - Velocity.x * 44, -35, 35));
            Tilt += (lean - Tilt) * (1 - Mathf.Exp(-8f * h));
            Roll += Spin * h;
            Spin *= Mathf.Exp(-2.3f * h);
        }

        static Vector3 Wake(Vector3 velocity, float distance, float reach, float strength)
        {
            float weight = Mathf.Clamp01(1 - distance / reach);
            return velocity * (weight * weight * strength);
        }

        static Vector3 SurfaceVelocity(Arm from, Arm to, float u, float dt) =>
            Vector3.Lerp(to.Elbow - from.Elbow, to.Wrist - from.Wrist, u) / dt;

        Vector3 ArmWake(Arm from, Arm to, Arm arm, float dt)
        {
            float distance = arm.Separation(Position, out float u).magnitude;
            return Wake(SurfaceVelocity(from, to, u, dt), distance, .27f, 3.2f);
        }

        void Resolve(Arm from, Arm to, Arm arm, float dt, int side, ref bool touching,M21Hand start,M21Hand end,float t)
        {
            Vector3 offset = arm.Separation(Position, out float u);
            float distance = offset.magnitude;
            float depth = CoreRadius + ArmRadius - distance;
            int segment=0;
            if(start.Active && end.Active)
            {
                for(int i=1;i<=4;i++)
                {
                    var first=Part(from,start,i);
                    var last=Part(to,end,i);
                    Vector3 delta=first.At(last,t).Separation(Position,out float v);
                    float d=delta.magnitude;
                    float overlap=CoreRadius+Mathf.Lerp(start.Radius(i),end.Radius(i),t)-d;
                    if(overlap<=depth) continue;
                    depth=overlap; distance=d; offset=delta; u=v; segment=i;
                }
                from=Part(from,start,segment);
                to=Part(to,end,segment);
            }
            if (depth < 0)
            {
                // A brief separation during a glancing blow can still be
                // part of the same sweep. Re-arm after a full core radius.
                if (depth < -CoreRadius) touching = false;
                return;
            }

            Vector3 relative = SurfaceVelocity(from, to, u, dt) - Velocity;
            Vector3 n = distance > .00001f ? offset / distance : relative.normalized;
            if (n.sqrMagnitude < .5f) n = Vector3.back;
            Position += n * depth;
            float closing = Vector3.Dot(relative, n);
            if (closing > 0)
            {
                // Only the tangential component of a glancing contact can
                // spin the inset. Unit mass, disk inertia, one free axis.
                float normal = 1.2f * closing;
                const float inertia = .5f * CoreRadius * CoreRadius;
                Vector3 lever = Vector3.Cross(Vector3.forward, -CoreRadius * n);
                float length = lever.magnitude;
                Vector3 delta = n * normal;
                if (length > 1e-5f)
                {
                    Vector3 tangent = lever / length;
                    float slip = Vector3.Dot(relative, tangent) - Spin * length;
                    float rolling = Mathf.Clamp(slip / (1 + length * length / inertia),
                        -.24f * normal, .24f * normal);
                    delta += rolling * tangent;
                    Spin += rolling * length / inertia;
                }
                Impulse(delta);
                ImpactDelta += delta;
                HitSide = side;
                HitSegment = segment;
                if (!touching) Hits++;
            }
            touching = true;
        }
    }
}
#endif

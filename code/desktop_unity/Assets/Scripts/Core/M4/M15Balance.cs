#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // A stance preference only. No phase, clip selection or bone writes.
    // Geometry is a proxy for load, not an estimate of ground reaction force.
    public sealed class M15Balance
    {
        float half, accumulated, preference, still, look;
        bool valid;
        public bool Eligible { get; private set; }
        // R32 can lend a measured landing preference until this controller
        // develops its own. The usual eligibility and rate bounds still apply.
        internal float LandingBias { get; set; }
        internal int LegSolves { get; private set; }
        public float Measured { get; private set; }
        public float Lean { get; private set; }
        // The neutral SOMA ankle span differs from the fitted avatar's.
        public float GoalMetres => Mathf.Clamp(Lean*half,-.05f,.05f);

        // Debounce a pause between input bursts only for *starting* an
        // excursion. Never delay a recall, gaze release or an ongoing stop.
        int clear;
        public bool RoomToMove(M14Sense sense)
        {
            clear = sense.Flow || sense.Call || sense.Strength>.02f ? 0 : Mathf.Min(clear+1,20);
            return clear==20;
        }

        public void Observe(Vector3 hips, Vector3 left, Vector3 right, float dt)
        {
            Vector3 across = left-right;
            across.y = 0;
            float span = across.magnitude;
            valid = span > .10f && span < .38f && Mathf.Abs(left.y-right.y) < .045f;
            if (!valid) return;
            half = span * .5f;
            float offset = Vector3.Dot(hips - (left+right)*.5f, across / span);
            Measured = Mathf.Lerp(Measured, offset, 1-Mathf.Exp(-dt/.40f));
        }

        // M14 invokes this on its existing 4 Hz observation boundary. An actual
        // sustained bias is needed to unload a side. A new glance can modulate
        // a preference but never request a walk, turn or gesture.
        public void Update(bool available, bool stable, float rest, float curiosity, bool flow, float gaze)
        {
            const float dt = .25f;
            if (!available)
            {
                still = look = accumulated = preference = Lean = 0;
                Eligible = false;
                return;
            }
            still = stable && valid ? still+dt : 0;
            Eligible = still >= .75f;
            if (!Eligible)
            {
                look = 0;
                Lean = Mathf.MoveTowards(Lean,0,dt*.18f);
                return;
            }
            float bias = Mathf.Clamp(Measured / half, -1, 1);
            accumulated = Mathf.MoveTowards(accumulated, 0, dt*.018f) + dt*bias;
            look = flow ? 0 : Mathf.Lerp(look,gaze,.34f);
            // Settle into the side already bearing more of the stance after
            // standing or braking. Neutral observations cannot start a cycle.
            // A small persistent asymmetry is not a request to cross the
            // whole stance. Scale both settling and unloading by its size.
            if (preference==0 && Mathf.Abs(accumulated)>.32f)
                preference = Mathf.Clamp(bias,-.8f,.8f);
            float limit = Mathf.Lerp(3.6f, 2.3f, rest);
            if (Mathf.Abs(accumulated) > limit)
            {
                preference = -bias;
                accumulated = 0;
            }
            float comfort = Mathf.Lerp(.20f,.34f,rest) * (flow ? .75f : 1);
            float side = preference == 0 ? Mathf.Clamp(LandingBias,-.8f,.8f) : preference;
            float goal = comfort*side + (.11f+.1f*curiosity)*look;
            Lean = Mathf.MoveTowards(Lean, Mathf.Clamp(goal,-.42f,.42f), dt*.18f);
        }

        // In extended holds the body may lean far beyond the drift of
        // the ankle. Keep the support point on the rendered floor until
        // lift-off or a turn really requires a new placement.
        public struct FacingGate
        {
            // In the direct desktop worker the target is origin-request.
            // The packet subtracts origin, then Publish negates the packet
            // yaw. The rendered yaw therefore has the request's sign.
            public static float Error(float presented, float request, bool directYaw) =>
                Mathf.DeltaAngle(presented, directYaw ? request : -request);

            bool turning;
            float settled, elapsed;
            public void Begin()
            {
                turning=true;
                settled=elapsed=0;
            }

            public bool Ready(float errorDegrees,float stepDegrees,float dt)
            {
                if(!turning) return true;
                // "face" is acknowledged as soon as prediction branches.
                // That can be a full second before the actual turn finishes.
                elapsed+=dt;
                bool slow=Mathf.Abs(stepDegrees)<=16f*dt;
                bool aligned=Mathf.Abs(errorDegrees)<11f || elapsed>2.5f;
                settled=slow && aligned ? settled+dt : 0;
                if(settled>=.22f) turning=false;
                return !turning;
            }
        }

        public struct FootPlant
        {
            public Pose Anchor { get; private set; }
            float load;
            bool releasing;
            public float Resolve(Pose current,float legLength,float dt,bool reset)
            {
                if(reset || load<=0)
                {
                    Anchor=current;
                    load=1;
                    releasing=false;
                }
                Vector3 delta=current.position-Anchor.position;
                float planar=delta.x*delta.x+delta.z*delta.z;
                float limit=.195f*legLength;
                // Retarget noise and bending knees are not a new step.
                // A real lift or an excessive twist must release the foot
                // before the support can be captured at another position.
                if(delta.y>.04f*legLength || planar>limit*limit ||
                    Quaternion.Angle(current.rotation,Anchor.rotation)>58f)
                    releasing=true;
                if(releasing) load=Mathf.MoveTowards(load,0f,Mathf.Min(dt,.05f)*5f);
                return load;
            }
        }

        readonly FootPlant[] feet = new FootPlant[2];
        readonly Pose[] anchors = new Pose[2];
        float planting;

        // A handoff can move the entire stage while this controller is idle.
        // Reacquire stance from committed measurements in the new frame.
        public void Reset()
        {
            half = accumulated = preference = still = look = planting = 0;
            Lean = Measured = LandingBias = 0;
            valid = Eligible = false;
            clear = 0;
            System.Array.Clear(feet,0,feet.Length);
            System.Array.Clear(anchors,0,anchors.Length);
        }

        // Resolve residual retarget drift on the *same* uncommitted pose.
        // No second transform writer. Preserve the model's knee plane and
        // extension, fixing horizontal drift only during quiet double support.
        public void Support(PoseFrame frame, bool holding, float dt, Vector3? stage=null)
        {
            bool planted = holding && Eligible;
            float next = Mathf.MoveTowards(planting,planted ? 1 : 0,dt*(planted ? 4 : 10));
            if (next > 0)
            {
                for(int i=0;i<2;i++)
                {
                    var ankle = i==0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot;
                    var hip = i==0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
                    var knee = i==0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;
                    Vector3 p = frame.WorldMatrix(ankle).GetColumn(3);
                    Quaternion q = frame.WorldRotation(ankle);
                    Vector3 origin = frame.WorldMatrix(hip).GetColumn(3);
                    Vector3 middle = frame.WorldMatrix(knee).GetColumn(3);
                    Vector3 leg = p-origin;
                    Vector3 pole = Vector3.ProjectOnPlane(middle-origin,leg);
                    Vector3 floor=p+stage.GetValueOrDefault();
                    float influence=next;
                    if (stage.HasValue)
                    {
                        float length=(middle-origin).magnitude+(p-middle).magnitude;
                        influence*=feet[i].Resolve(new Pose(floor,q),length,dt,planting==0);
                        anchors[i]=feet[i].Anchor;
                    }
                    else if (planting==0) anchors[i]=new Pose(p,q);
                    Vector3 offset = anchors[i].position-floor;
                    offset.y = 0;
                    // Preserve the old probes' unshifted coordinate system.
                    if (!stage.HasValue && (offset.sqrMagnitude>.05f*.05f || Mathf.Abs(anchors[i].position.y-p.y)>.025f))
                    {
                        anchors[i] = new Pose(p,q);
                        continue;
                    }
                    if (influence<=0) continue;
                    Vector3 aim = leg + offset * influence;
                    float square = leg.sqrMagnitude-aim.x*aim.x-aim.z*aim.z;
                    if (square<=0 || pole.sqrMagnitude<1e-8f) continue;
                    aim.y = -Mathf.Sqrt(square);
                    LegSolves++;
                    frame.SolveLeg(i,origin+aim,pole,1,Quaternion.Slerp(q,anchors[i].rotation,influence));
                }
            }
            planting = next;
        }
    }
}
#endif

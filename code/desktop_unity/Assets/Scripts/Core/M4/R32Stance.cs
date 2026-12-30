#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;
using Sample = H45SoleReadback.Sample;

namespace FuXuanPet.Core.M4
{
    // Remember the shape of a real landing, never a world-space target or a
    // saved pose. Only fresh, distinct, committed M17 samples count as evidence.
    public struct R32Landing
    {
        public bool Retained { get; private set; }
        public float Width { get; private set; }
        public float Depth { get; private set; }
        public float Bias { get; private set; }
        long previous, epoch;
        Vector3 l, r, start, last, firstSpan, sourceSpan, placed;
        float heading, initial, placedYaw, quiet, steady;
        bool moving, armed;

        static Vector3 Across(float yaw)
        {
            float angle = yaw * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(angle),0,-Mathf.Sin(angle));
        }

        public void Observe(long sequence, long owner, float dt, Vector3 stage, float yaw,
            bool hold, bool grounded, Vector3 hips, Vector3 left, Vector3 right, float speed,
            Vector3 appliedSpan = default)
        {
            if (!(sequence > 0 && dt > 0 && dt <= .12f && speed >= 0 && speed < 3 &&
                Mathf.Abs(yaw) <= 360 && stage.sqrMagnitude < float.PositiveInfinity &&
                (hips-left).sqrMagnitude < 4 && (hips-right).sqrMagnitude < 4))
            { this = default; return; }
            if (owner != epoch || sequence < previous) this = default;
            if (sequence == previous) return;
            Vector3 a = left + stage, b = right + stage;
            float turn = Mathf.Abs(Mathf.DeltaAngle(heading,yaw));
            bool slow = previous > 0 && turn <= 16 * dt && speed < .105f;
            bool settled = slow && (a-l).magnitude < .16f * dt && (b-r).magnitude < .16f * dt &&
                Mathf.Abs(a.y-l.y) < .075f * dt && Mathf.Abs(b.y-r.y) < .075f * dt;
            // The release of our own last correction is never a new step.
            Vector3 unaltered = right-left-appliedSpan;
            if (!slow && previous > 0)
            {
                if (!moving) { start = last; initial = heading; firstSpan = sourceSpan; }
                moving = true;
                // A torso turn above stationary shoes can change the heading
                // by 20 degrees. Only a changed footprint or travel can arm.
                Vector3 change = unaltered-firstSpan;
                change.y = 0;
                armed |= (Mathf.Abs(Mathf.DeltaAngle(initial,yaw)) > 11 && change.magnitude > .018f) ||
                    (stage-start).magnitude > .065f;
            }
            sourceSpan = unaltered;
            previous = sequence;
            epoch = owner;
            heading = yaw;
            last = stage;
            l = a;
            r = b;
            quiet = slow ? quiet + dt : 0;
            if (quiet > .18f) moving = false;
            if (quiet > .85f) armed = false;
            if (Retained && (!hold || !grounded || speed >= .105f || turn > 40*dt ||
                Mathf.Abs(Mathf.DeltaAngle(placedYaw,yaw)) > 11)) Retained = false;
            if (Retained) return;
            steady = armed && hold && grounded && settled && appliedSpan.sqrMagnitude == 0 ?
                steady + dt : 0;
            if (steady < .06f) return;

            // The heading is the actor's actual forward vector in world XZ.
            // Keep the observed sign. Symmetric or crossed feet cannot seed.
            Vector3 side = Across(yaw);
            Vector3 delta = right-left;
            Vector3 span = new Vector3(Vector3.Dot(side,delta),delta.y,Vector3.Dot(Vector3.Cross(side,Vector3.up),delta));
            if (!(span.x > .10f && span.x < .32f && Mathf.Abs(span.y) < .02f &&
                Mathf.Abs(span.z) > .10f * span.x && Mathf.Abs(span.z) < .85f * span.x)) return;
            float bias = Vector3.Dot(side,left+right-2*hips) / span.x;
            if (!(Mathf.Abs(bias) < .95f)) return;
            Retained = true;
            armed = moving = false;
            steady = 0;
            placed = delta;
            placedYaw = yaw;
            Width = span.x;
            Depth = span.z;
            Bias = bias; // positive towards the left, like M15Balance.Measured
        }

        public Vector3 Correction(Vector3 span)
        {
            if (!Retained) return Vector3.zero;
            // Keep the landed foot vector fixed as the torso looks around.
            var difference = placed - span;
            difference.y = 0;
            return Vector3.ClampMagnitude(difference * .5f, Mathf.Min(.035f,.2f*Width));
        }

        // Tiny deltas may be indistinguishable from the uncorrected joint
        // rotation. Retain the landing and wait for a resolvable difference.
        public static bool NeedsSolve(Vector3 offset) => offset.sqrMagnitude >= .0012f*.0012f;

        // Near full extension, even a few millimetres can snap the knee
        // straight. Bound the horizontal change by the available vertical
        // clearance. The same factor applies to BOTH legs around their midpoint.
        public static float Fraction(Vector3 leg, Vector3 shift, float clearance)
        {
            if (!(leg.y < -.1f && clearance > .0005f && shift.y == 0 &&
                leg.sqrMagnitude < 4 && shift.sqrMagnitude < .01f)) return 0;
            float margin = Mathf.Min(.002f,clearance-.0005f);
            float budget = margin * (-2*leg.y-margin);
            float cost = 2*Mathf.Abs(Vector3.Dot(leg,shift)) + shift.sqrMagnitude;
            return cost <= budget ? 1 : budget/cost;
        }

        public static bool Flat(float bottom, float top, float toeSpan) =>
            bottom >= 0 && top >= bottom && top < .045f && top-bottom < .018f &&
            toeSpan > .065f && toeSpan < .45f;
    }

    // M15 and the normal upper-body layers have already made their proposal.
    // Solve both legs in scratch space. The sole model is a visual clearance
    // estimate only. No root change and no transform writer outside BodyPoseCommit.
    internal sealed class R32Stance : IPoseLayer
    {
        static readonly H[] Legs = { H.LeftUpperLeg,H.LeftLowerLeg,H.LeftFoot,
            H.RightUpperLeg,H.RightLowerLeg,H.RightFoot };
        readonly PoseFrame trial = new PoseFrame();
        readonly IResidentMotorState source;
        readonly H45SoleReadback sole;
        readonly Transform root, hips, left, right;
        readonly Vector3 localForward;
        readonly float ground;
        readonly Func<bool> available;
        R32Landing landing;
        Vector3 shift, appliedSpan;
        float elapsed;
        long sequence, epoch;
        public int Order => 16;

        internal R32Stance(BodyPoseCommit body, SkinnedMeshRenderer skin, IResidentMotorState model,
            Vector3 forward, float floor, Func<bool> active)
        {
            source = model;
            available = active;
            root = body.transform;
            localForward = forward;
            ground = floor;
            var rig = body.Rig;
            hips = rig.GetBoneTransform(H.Hips);
            left = rig.GetBoneTransform(H.LeftFoot);
            right = rig.GetBoneTransform(H.RightFoot);
            trial.Bind(root,rig);
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                skin.BakeMesh(mesh);
                sole = H45SoleReadback.Bind(rig,skin,mesh);
            }
            finally { UnityEngine.Object.Destroy(mesh); }
        }

        internal void Reset()
        {
            landing = default;
            shift = appliedSpan = Vector3.zero;
            source.Balance.LandingBias = 0;
            sequence = 0;
            elapsed = 0;
        }

        float Yaw
        {
            get
            {
                var front = root.rotation * localForward;
                return Mathf.Atan2(front.x,front.z)*Mathf.Rad2Deg;
            }
        }

        bool Grounded(Sample lh, Sample lf, Sample rh, Sample rf, float yaw)
        {
            float low = Mathf.Min(Mathf.Min(lh.LowY,lf.LowY),Mathf.Min(rh.LowY,rf.LowY));
            float high = Mathf.Max(Mathf.Max(lh.LowY,lf.LowY),Mathf.Max(rh.LowY,rf.LowY));
            var across = Quaternion.Euler(0,yaw,0) * Vector3.right;
            return R32Landing.Flat(low-ground,high-ground,Vector3.Dot(rf.Fixed-lf.Fixed,across));
        }

        internal void Committed(float dt)
        {
            var state = source.BodyState;
            if (!available() || !state.LinearVelocity.HasValue ||
                !sole.Read(out var lh,out var lf,out var rh,out var rf))
            { Reset(); return; }
            elapsed += dt;
            if (state.Sequence == sequence) return;
            sequence = state.Sequence;
            epoch = source.ControlEpoch;
            float yaw = Yaw;
            bool retained = landing.Retained;
            landing.Observe(sequence,epoch,elapsed,source.Position,yaw,source.Operation=="hold",
                Grounded(lh,lf,rh,rf,yaw),hips.position,left.position,right.position,
                state.LinearVelocity.Value.magnitude,appliedSpan);
            elapsed = 0;
            if (!retained && landing.Retained)
                Debug.Log(FormattableString.Invariant($"[R32Stance] landing seq={sequence} width={landing.Width:F4} depth={landing.Depth:F4} bias={landing.Bias:F3}"));
        }

        bool Solve(int side, Vector3 offset)
        {
            int i = side*3;
            Vector3 hip = trial.WorldMatrix(Legs[i]).GetColumn(3);
            Vector3 knee = trial.WorldMatrix(Legs[i+1]).GetColumn(3);
            var ankle = trial.WorldMatrix(Legs[i+2]);
            Vector3 foot = ankle.GetColumn(3);
            var pole = Vector3.ProjectOnPlane(knee-hip,foot-hip);
            if (!(pole.sqrMagnitude > 1e-8f)) return false;
            Vector3 leg = foot-hip;
            Vector3 aim = leg+offset;
            float square = leg.sqrMagnitude-aim.x*aim.x-aim.z*aim.z;
            if (!(square > 0)) return false;
            aim.y = -Mathf.Sqrt(square);
            Vector3 target = hip+aim;
            if (!(trial.SolveLeg(side,target,pole,1,ankle.rotation) < .0005f)) return false;
            Vector3 solved = trial.WorldMatrix(Legs[i+2]).GetColumn(3);
            Vector3 bent = trial.WorldMatrix(Legs[i+1]).GetColumn(3);
            return (solved-target).sqrMagnitude < .0006f*.0006f &&
                (bent-knee).sqrMagnitude < .023f*.023f;
        }

        public void ApplyPose(PoseFrame frame)
        {
            appliedSpan = Vector3.zero;
            float dt = Time.unscaledDeltaTime;
            if (!available() || !(dt > 0 && dt <= .12f) || epoch != source.ControlEpoch ||
                !source.BodyState.IsFresh(MotionBodyState.Now,.12))
            { Reset(); return; }
            bool retain = landing.Retained && source.Operation=="hold";
            source.Balance.LandingBias = 0;
            if (!retain && shift.sqrMagnitude == 0) return;
            trial.CopyFrom(frame);
            if (!trial.HasRootPose) trial.SetRootPose(root.position,root.rotation);
            float yaw = Yaw;
            if (!sole.Preview(trial,out var lh,out var lf,out var rh,out var rf) ||
                !Grounded(lh,lf,rh,rf,yaw)) { Reset(); return; }
            Vector3 At(H bone) => trial.WorldMatrix(bone).GetColumn(3);
            Vector3 l = At(H.LeftFoot), r = At(H.RightFoot);
            var across = Quaternion.Euler(0,yaw,0) * Vector3.right;
            float width = Vector3.Dot(r-l,across);
            if (!(width > .10f && width < .32f)) { Reset(); return; }
            Vector3 request = retain ? landing.Correction(r-l) : Vector3.zero;
            // During a slow render frame avoid unwinding a planted offset in
            // one visible step. Loss of authority or contact still exits above.
            float limit = retain ? dt*.16f : Mathf.Min(dt*.45f,.008f);
            shift = Vector3.MoveTowards(shift,request,limit);
            shift *= Mathf.Min(
                R32Landing.Fraction(l-At(H.LeftUpperLeg),-shift,Mathf.Min(lh.LowY,lf.LowY)-ground),
                R32Landing.Fraction(r-At(H.RightUpperLeg),shift,Mathf.Min(rh.LowY,rf.LowY)-ground));
            if (!R32Landing.NeedsSolve(shift)) return;
            if (!Solve(0,-shift) || !Solve(1,shift) ||
                !(Vector3.Dot(At(H.RightLowerLeg)-At(H.LeftLowerLeg),across) > .085f) ||
                !(Vector3.Dot(At(H.RightFoot)-At(H.LeftFoot),across) > .10f) ||
                (Mathf.Abs(across.x) > .65f &&
                    (At(H.RightFoot).x-At(H.LeftFoot).x)*Mathf.Sign(across.x) < .045f) ||
                !sole.Preview(trial,out var a,out var b,out var c,out var d) ||
                !Grounded(a,b,c,d,yaw) ||
                Mathf.Abs(a.LowY-lh.LowY) > .0025f || Mathf.Abs(b.LowY-lf.LowY) > .0025f ||
                Mathf.Abs(c.LowY-rh.LowY) > .0025f || Mathf.Abs(d.LowY-rf.LowY) > .0025f)
            { Reset(); return; }
            appliedSpan = At(H.RightFoot)-At(H.LeftFoot)-(r-l);
            foreach (var bone in Legs) frame.SetRotation(bone,trial.GetRotation(bone));
            if (retain) source.Balance.LandingBias = landing.Bias;
        }
    }
}
#endif

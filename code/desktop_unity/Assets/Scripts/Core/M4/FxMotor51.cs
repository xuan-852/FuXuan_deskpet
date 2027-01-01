#if UNITY_EDITOR || FX_DAILY
using System.Collections.Generic;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

namespace FuXuanPet.Core.M4
{
    // Same worker and packet history as M17. Only bridge a newly accepted
    // branch in avatar-local space, after retargeting and before pose layers.
    internal sealed class FxMotor51
    {
        [FxExport("motion.flow51")]
        static FxUnit Install() => FxUnit.Provide("motion.flow51", FxDomain.Startup, FxRuntime.Worker,
            _ => new FxRuntime.MotorBinding((body, yaw, channels, root, review) =>
            {
                var motor = (M17Backend)ResidentMotors.M17(body, yaw, channels, root, review);
                if (review == null) motor.EnableFlow51(body.Frame);
                return motor;
            }));

        struct Joint
        {
            internal int Index;
            internal Quaternion Visible, Step, Emitted, Offset;
        }

        const float Fade = .12f;
        const double Fresh = .080;
        readonly PoseFrame owner;
        readonly ActionChunk chunk;
        readonly Joint[] joints;
        readonly System.Func<int> renderFrame;
        MotionBodyState last;
        long awaiting;
        int plan, batch;
        float age, pendingDt, measuredDt;
        bool paired, reportJoin;

        internal FxMotor51(PoseFrame owner, ActionChunk chunk, System.Func<int> renderFrame)
        {
            this.owner = owner;
            this.chunk = chunk;
            this.renderFrame = renderFrame;
            var tracked = new List<Joint>(4);
            for (int i = 0; i < chunk.Bones.Length; i++)
            {
                H h = chunk.Bones[i];
                if ((h == H.Spine || h == H.Chest || h == H.LeftShoulder || h == H.RightShoulder)
                    && owner.HasBone(h)) tracked.Add(new Joint { Index = i });
            }
            joints = tracked.ToArray();
            Reset();
        }

        internal void Reset()
        {
            age = Fade;
            paired = reportJoin = false;
            last = default;
            awaiting = 0;
            plan = 0;
        }

        static bool Valid(Quaternion q)
        {
            float norm = Quaternion.Dot(q, q);
            return norm > .98f && norm < 1.02f;
        }

        // The host calls this only for the actual locomotion owner after
        // BodyPoseCommit. Re-presenting a held frame cannot create velocity.
        internal void Observe(PoseFrame frame, MotionBodyState state)
        {
            if (!ReferenceEquals(frame, owner) || !state.IsFresh(MotionBodyState.Now, Fresh) ||
                awaiting != state.Sequence)
            {
                Reset();
                return;
            }
            if (last.Sequence == state.Sequence) return;
            for (int i = 0; i < joints.Length; ++i)
            {
                ref Joint j = ref joints[i];
                var visible = frame.GetRotation(chunk.Bones[j.Index]);
                var emitted = chunk.Rotations[j.Index];
                if (!Valid(visible) || !Valid(emitted)) { Reset(); return; }
                j.Step = last.IsValid ? visible * Quaternion.Inverse(j.Visible) : Quaternion.identity;
                j.Visible = visible;
                j.Emitted = emitted;
            }
            paired = last.IsValid;
            measuredDt = pendingDt;
            last = state;
            if (reportJoin) FxRuntime.Report("motor-flow51", "joined");
            reportJoin = false;
        }

        internal void Publish(int acceptedPlan, MotionBodyState state, float dt)
        {
            // Several fixed steps can precede one visible frame. Count the
            // elapsed source time, but never treat an unshown step as a pose.
            int frame = renderFrame();
            bool sameBatch = awaiting > last.Sequence && awaiting + 1 == state.Sequence && frame == batch;
            float interval = sameBatch ? pendingDt + dt : dt;
            if ((!sameBatch && last.Sequence + 1 != state.Sequence) ||
                !last.IsFresh(state.Timestamp, Fresh) || interval > Fresh || acceptedPlan < plan)
            {
                Reset();
                interval = dt;
            }
            batch = frame;
            awaiting = state.Sequence;
            pendingDt = interval;
            bool branch = acceptedPlan > plan && paired;
            plan = acceptedPlan;
            if (branch) age = 0;
            if (age >= Fade) return;
            float weight = .65f * (1 - Mathf.SmoothStep(0, 1, age / Fade));
            for (int i = 0; i < joints.Length; ++i)
            {
                ref Joint j = ref joints[i];
                var raw = chunk.Rotations[j.Index];
                if (branch)
                {
                    // Continue the measured angular velocity for at most one
                    // output step. Undo the last layer contribution: a fixed
                    // lean or shrug will be applied again by its own writer.
                    var step = Quaternion.SlerpUnclamped(Quaternion.identity, j.Step,
                        Mathf.Min(1.5f, interval / measuredDt));
                    var projected = Quaternion.RotateTowards(Quaternion.identity, step, 90f * interval) * j.Visible;
                    var layer = j.Visible * Quaternion.Inverse(j.Emitted);
                    var delta = Quaternion.Inverse(layer) * projected * Quaternion.Inverse(raw);
                    j.Offset = Quaternion.RotateTowards(Quaternion.identity, delta, 2.5f);
                    reportJoin |= Quaternion.Angle(Quaternion.identity, j.Offset) > .1f;
                }
                chunk.Rotations[j.Index] = Quaternion.Slerp(Quaternion.identity, j.Offset, weight) * raw;
            }
            age += dt;
        }
    }
}
#endif

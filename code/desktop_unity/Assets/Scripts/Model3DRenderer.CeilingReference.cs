#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    // Controlled test inputs only. No production policy can request a reference.
    // A and B share timing, handedness and intent, NOT a joint-space command.
    // C (and all normal accounts) takes neither the goal nor the pose override.
    UpperReference _upperReference;

    void CeilingReference(float elapsed, string mode, ref M18Goal goal)
    {
        if ((mode != "A" && mode != "B" && mode != "D") || !LifeReview.Empty ||
            Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD") != "1" ||
            Environment.GetEnvironmentVariable("FX_CEILING") != mode ||
            !_bodyPoseCommit || !_bodyPoseCommit.Rig || elapsed < 0 || !M17Active) return;
        if (mode == "B")
        {
            goal = CeilingTrial.At(elapsed).Condition();
            return;
        }

        goal = default;
        if (_upperReference == null || _upperReference.Commit != _bodyPoseCommit)
        {
            if (_upperReference != null && _upperReference.Commit)
                _upperReference.Commit.UnregisterLayer(_upperReference);
            _upperReference = new UpperReference(this, _bodyPoseCommit);
            _bodyPoseCommit.RegisterLayer(_upperReference);
        }
        _upperReference.Refresh(elapsed);
    }

    // Three nonrepeating, isolated kinematic probes. Long gaps intentionally
    // leave room to inspect the held silhouette and the motor's own recovery.
    internal readonly struct CeilingTrial
    {
        internal readonly int Lead, Sample;
        internal readonly float T;
        CeilingTrial(float t, int lead, int sample)
        {
            T = t;
            Lead = lead;
            Sample = sample;
        }

        internal static CeilingTrial At(float elapsed) =>
            elapsed < 33 ? new CeilingTrial(elapsed - 2, 1, 0) :
            elapsed < 85 ? new CeilingTrial(elapsed - 50, -1, 1) :
            new CeilingTrial(elapsed - 103, 1, 2);

        static float Ramp(float t, float start, float end)
        {
            float x = Mathf.InverseLerp(start, end, t);
            return x*x*x*(10f + x*(-15f + 6f*x));
        }

        internal float Shape(float start, float high, float release, float end, float delay = 0) =>
            Ramp(T-delay, start, high) - Ramp(T-delay, release, end);

        // B is limited to the existing planted M17 workspace. An unpaired,
        // zero-reach condition cannot request independent torso or head yaw.
        // The nonzero incline selects the worker's full-body condition branch.
        internal M18Goal Condition()
        {
            float ready = Shape(0, .87f, 1.08f, 2.42f);
            float arm = Shape(1.2f, 3.6f, 6.6f, 9f);
            float follow = Shape(7.4f, 8.77f, 8.96f, 10.6f);
            float effort = .14f * ready + .12f * follow;
            float weight = Mathf.Lerp(effort, 1, arm);
            if (weight < .02f) return default;
            return new M18Goal(new M18Plan
            {
                Focus = M18Focus.Hand,
                Side = Lead,
                Reach = weight,
                Lift = Mathf.Lerp(-.50f, 1f, arm),
                Pair = Sample == 1 ? .972f : 1f,
                Spread = Mathf.Lerp(.30f, 1f, arm),
                Depth = Sample == 2 ? -.68f : -.98f,
                Offset = Lead * (Sample == 2 ? -.18f : -.06f),
                Bend = .23f * ready + .11f * follow,
                Incline = .055f + .35f * ready + .14f * follow
            });
        }
    }

    // A is a retargeted upper-body reference. Apply before micro-life, hand,
    // garment, gaze and stance layers so they remain measurable and enabled.
    // Neither the hips, root nor feet can be written by this layer.
    sealed class UpperReference : IPoseLayer
    {
        static readonly H[] Upper = {
            H.Spine, H.Chest, H.UpperChest, H.Neck, H.Head,
            H.LeftShoulder, H.LeftUpperArm, H.LeftLowerArm, H.LeftHand,
            H.RightShoulder, H.RightUpperArm, H.RightLowerArm, H.RightHand
        };
        readonly Model3DRenderer host;
        readonly Quaternion[] rest = new Quaternion[Upper.Length];
        readonly Quaternion[] incoming = new Quaternion[Upper.Length];
        float refreshedAt, seconds;
        bool calibrated;
        public int Order => 1;
        internal readonly BodyPoseCommit Commit;

        internal UpperReference(Model3DRenderer host, BodyPoseCommit commit)
        {
            this.host = host;
            Commit = commit;
        }

        internal void Refresh(float elapsed)
        {
            refreshedAt = Time.unscaledTime;
            seconds = elapsed;
        }

        void Calibrate(PoseFrame frame)
        {
            // Frame.Bind() captured the imported bind pose before playback.
            // Save and restore the whole source frame without touching the rig.
            var saved = new PoseFrame();
            saved.Bind(Commit.transform, Commit.Rig);
            saved.CopyFrom(frame);
            try
            {
                frame.CaptureRestPose();
                for (int i=0; i<Upper.Length; i++) rest[i] = frame.GetRotation(Upper[i]);
            }
            finally { frame.CopyFrom(saved); }
            calibrated = true;
        }

        static Vector3 P(PoseFrame f, H bone) => f.WorldMatrix(bone).GetColumn(3);

        static void Aim(PoseFrame f, H bone, H tip, Vector3 desired)
        {
            var original = P(f, tip) - P(f, bone);
            if (original.sqrMagnitude < .00001f) return;
            var delta = Quaternion.FromToRotation(original, desired);
            var q = f.WorldRotation(bone);
            f.SetRotation(bone, f.GetRotation(bone) * Quaternion.Inverse(q) * delta * q);
        }

        static void Arm(PoseFrame f, CeilingTrial trial, int side, Quaternion facing, float bias)
        {
            bool left = side > 0;
            bool lead = side == trial.Lead;
            H collar = left ? H.LeftShoulder : H.RightShoulder;
            H upper = left ? H.LeftUpperArm : H.RightUpperArm;
            H lower = left ? H.LeftLowerArm : H.RightLowerArm;
            H wrist = left ? H.LeftHand : H.RightHand;
            float lag = lead ? 0f : .16f;
            float lift = trial.Shape(1.2f, 3.54f, 6.62f, 9f, lag);
            float extend = trial.Shape(1.42f, 3.72f, 6.4f, 9.1f, lag);
            float open = trial.Shape(1.16f, 2.4f, 7.2f, 8.92f, lag);
            float gather = trial.Shape(0, .93f, 1.14f, 2.88f, lag);
            float drop = trial.Shape(7.57f, 8.72f, 8.87f, 10.4f, lag);
            float late = trial.Shape(2.8f, 4.73f, 5.61f, 6.8f, lag);
            float wide = trial.Sample == 2 ? 7 : 0;

            f.AddWorldRotation(collar, facing * Vector3.forward, side * (13*lift - 3*gather - 2*drop));
            f.AddWorldRotation(collar, Vector3.up, side * (4*gather - 5*open));

            // Resolve each limb from measured bind directions in its own
            // chest basis. Sweep beyond the headdress rather than through it.
            float a = Mathf.Lerp(13 + 2*side*bias, (lead ? 151 : 143) - wide, lift);
            float b = Mathf.Lerp(-3 - 5*side*bias, lead ? 176 : 166, extend);
            a = (a + 3*gather + 2*drop + 3*late) * Mathf.Deg2Rad;
            b = (b - 9*gather - 6*drop) * Mathf.Deg2Rad;
            var humerus = facing * new Vector3(side * Mathf.Sin(a), -Mathf.Cos(a),
                -.034f - .088f*open + .055f*gather);
            var forearm = facing * new Vector3(side * Mathf.Sin(b), -Mathf.Cos(b),
                -(.28f + .07f*side*bias) - .29f*gather - .19f*drop + .11f*extend);
            Aim(f, upper, lower, humerus);
            Aim(f, lower, wrist, forearm);
            f.AddWorldRotation(wrist, forearm.normalized, side * (11 - 34*extend));
            f.AddWorldRotation(wrist, facing * Vector3.forward, side * (5 + 7*lift - 5*drop));
        }

        public void ApplyPose(PoseFrame f)
        {
            if (!host || host._bodyPoseCommit != Commit || !host.M17Active ||
                !LifeReview.Empty || host.DailyUserActive ||
                !f.HasBone(H.LeftHand) || !f.HasBone(H.RightHand)) return;
            if (!calibrated) Calibrate(f);
            float t = seconds + Mathf.Max(0, Time.unscaledTime - refreshedAt);
            var trial = CeilingTrial.At(t);
            float blend = Mathf.SmoothStep(0, 1, t / 1.25f);
            for (int i=0; i<Upper.Length; i++)
            {
                incoming[i] = f.GetRotation(Upper[i]);
                f.SetRotation(Upper[i], rest[i]);
            }
            Vector3 span = P(f, H.LeftUpperArm) - P(f, H.RightUpperArm);
            var right = Vector3.ProjectOnPlane(span, Vector3.up).normalized;
            if (right.sqrMagnitude < .5f) right = Vector3.right;
            var axis = Quaternion.LookRotation(Vector3.Cross(right, Vector3.up), Vector3.up);
            float prep = trial.Shape(0, .89f, 1.12f, 2.8f);
            float chest = trial.Shape(1.26f, 3.57f, 6.58f, 8.86f);
            float reach = trial.Shape(2.83f, 4.97f, 5.56f, 6.93f);
            float ease = trial.Shape(7.72f, 8.97f, 9.2f, 10.6f);
            // Head initiates the two changes of bearing ahead of the shoulders.
            // The lead switches in dead time, with no discontinuity in the pose.
            float turn = 1 - 2*Mathf.SmoothStep(0,1,(t-34)/2.36f)
                + 1.66f*Mathf.SmoothStep(0,1,(t-94)/2.8f);
            float look = 1 - 2*Mathf.SmoothStep(0,1,(t-33.53f)/1.71f)
                + 1.66f*Mathf.SmoothStep(0,1,(t-93.6f)/1.94f);
            float yaw = 18*turn*(1 - .72f*chest);
            float back = -1.8f - 8*prep + 12*chest - 4.6f*ease;
            float roll = 2.9f*turn + trial.Lead*(3*chest + 3.1f*reach);
            if (CeilingProbe.Mode=="D") CeilingLegReference(f,axis,blend,prep,chest,ease,turn);
            var chestAxis = Quaternion.AngleAxis(yaw, Vector3.up) * axis;
            foreach (H h in Spine)
            {
                float w = h == H.Spine ? .43f : .57f;
                f.AddWorldRotation(h, Vector3.up, yaw*w);
                f.AddWorldRotation(h, chestAxis * Vector3.right, back*w);
                f.AddWorldRotation(h, chestAxis * Vector3.forward, roll*w);
            }
            f.AddWorldRotation(H.Neck, Vector3.up, 13*look - yaw*.44f);
            f.AddWorldRotation(H.Head, Vector3.up, 17*look - yaw*.56f);
            f.AddWorldRotation(H.Head, chestAxis * Vector3.forward, -6.7f*turn + 2*reach*trial.Lead);
            f.AddWorldRotation(H.Head, chestAxis * Vector3.right, -3.1f - 3*prep + 10*chest + 3*ease);
            Arm(f, trial, 1, chestAxis, turn);
            Arm(f, trial, -1, chestAxis, turn);
            if (blend < 1)
                for (int i=0; i<Upper.Length; i++)
                    f.SetRotation(Upper[i], Quaternion.Slerp(incoming[i], f.GetRotation(Upper[i]), blend));
        }

        static readonly H[] Spine = { H.Spine, H.Chest };
    }
}
#endif

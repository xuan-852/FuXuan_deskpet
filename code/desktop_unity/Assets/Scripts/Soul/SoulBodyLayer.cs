using UnityEngine;

namespace FuXuanPet.Soul
{
    /// <summary>
    /// Continuous attitude layer (Order 14) submitted through BodyPoseCommit.
    /// Applies spring-damped additive posture angles parameterized by inner affect
    /// and Laban effort. Never writes transforms directly, never moves root, and
    /// never plays fixed keyframe timelines.
    /// </summary>
    public sealed class SoulBodyLayer : MonoBehaviour, IPoseLayer
    {
        public int Order => 14;

        private Vector3 _bodyForward = Vector3.back;
        private float _rollPos, _rollVel;
        private float _nodPos, _nodVel;
        private float _leanFwdPos, _leanFwdVel;
        private float _leanSidePos, _leanSideVel;
        private float _twistPos, _twistVel;

        public void SetBodyForward(Vector3 forwardHorizontal)
        {
            forwardHorizontal.y = 0f;
            if (forwardHorizontal.sqrMagnitude > 1e-5f)
                _bodyForward = forwardHorizontal.normalized;
        }

        public void ApplyPose(PoseFrame frame)
        {
            if (frame == null) return;
            float dt = Mathf.Clamp(Time.deltaTime, 0.001f, 0.05f);

            var target = _target.Sanitize();
            float tempo = target.EffortTime;
            float omega = 4.2f + 6.5f * tempo; // Laban time shapes stiffness/responsiveness

            StepSpring(ref _rollPos, ref _rollVel, target.HeadTiltRollDeg, omega, dt);
            StepSpring(ref _nodPos, ref _nodVel, target.HeadNodDeg, omega * 1.15f, dt);
            StepSpring(ref _leanFwdPos, ref _leanFwdVel, target.LeanForwardDeg, omega * 0.85f, dt);
            StepSpring(ref _leanSidePos, ref _leanSideVel, target.LeanSideDeg, omega * 0.85f, dt);
            StepSpring(ref _twistPos, ref _twistVel, target.ChestTwistDeg, omega, dt);

            Vector3 up = Vector3.up;
            Vector3 pitchAxis = Vector3.Cross(up, _bodyForward).normalized; // positive angle leans forward / nods down
            Vector3 rollAxis = _bodyForward;

            frame.AddWorldRotation(HumanBodyBones.Spine, pitchAxis, _leanFwdPos * 0.38f);
            frame.AddWorldRotation(HumanBodyBones.Spine, rollAxis, _leanSidePos * 0.35f);
            frame.AddWorldRotation(HumanBodyBones.Chest, pitchAxis, _leanFwdPos * 0.62f);
            frame.AddWorldRotation(HumanBodyBones.Chest, rollAxis, _leanSidePos * 0.65f);
            frame.AddWorldRotation(HumanBodyBones.Chest, up, _twistPos);

            // Head nod & roll applied via neck/head small angles (bounded in Sanitize)
            frame.AddWorldRotation(HumanBodyBones.Neck, pitchAxis, _nodPos * 0.55f);
            frame.AddWorldRotation(HumanBodyBones.Head, pitchAxis, _nodPos * 0.45f);
            frame.AddWorldRotation(HumanBodyBones.Head, rollAxis, _rollPos);
        }

        private SoulAffectParam _target = SoulAffectParam.Calm();

        public void SetTarget(SoulAffectParam target)
        {
            _target = target;
        }

        private static void StepSpring(ref float pos, ref float vel, float target, float omega, float dt)
        {
            // Semi-implicit damped harmonic oscillator, substeps for numerical stability
            int steps = 2;
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                float acc = omega * omega * (target - pos) - 2f * omega * vel;
                vel += acc * h;
                pos += vel * h;
            }
            pos = SoulMath.Clamp(pos, -25f, 25f);
        }
    }
}

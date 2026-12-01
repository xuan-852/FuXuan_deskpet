using UnityEngine;

namespace FuXuanPet.Core.M3
{
    [DefaultExecutionOrder(9)]
    internal sealed class BoundaryLean : MonoBehaviour, IPoseLayer
    {
        private Transform _spine, _chest;
        private float _velocity;
        private float _target, _damping;
        public float Angle { get; private set; }
        public int Order => 9;

        public void Initialize(Animator rig)
        {
            if (rig == null || !rig.isHuman) return;
            _spine = rig.GetBoneTransform(HumanBodyBones.Spine);
            _chest = rig.GetBoneTransform(HumanBodyBones.Chest);
        }

        public void SetTarget(float target, float damping)
        {
            _target = target;
            _damping = damping;
        }

        public void Restore()
        {
            // PoseFrame layers are recomputed from the base pose every frame.
        }

        private void LateUpdate()
        {
            if (_spine == null) return;
            Angle = Mathf.SmoothDamp(Angle, _target, ref _velocity, Mathf.Max(.02f, _damping),
                Mathf.Infinity, Time.deltaTime);
        }

        public void ApplyPose(PoseFrame frame)
        {
            if (_spine == null || frame == null) return;
            frame.AddWorldRotation(_spine, Vector3.forward, Angle * .77f);
            if (_chest != null) frame.AddWorldRotation(_chest, Vector3.forward, Angle * .23f);
        }

        private void OnDisable()
        {
            _velocity = _target = Angle = 0f;
        }
    }
}

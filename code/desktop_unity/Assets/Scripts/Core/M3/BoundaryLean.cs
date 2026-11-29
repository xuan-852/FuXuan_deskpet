using UnityEngine;

namespace FuXuanPet.Core.M3
{
    [DefaultExecutionOrder(9)]
    internal sealed class BoundaryLean : MonoBehaviour
    {
        private Transform _spine, _chest;
        private Quaternion _baseSpine, _baseChest;
        private bool _wrotePose;
        private float _velocity;
        private float _target, _damping;
        public float Angle { get; private set; }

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
            if (!_wrotePose) return;
            if (_spine != null) _spine.localRotation = _baseSpine;
            if (_chest != null) _chest.localRotation = _baseChest;
            _wrotePose = false;
        }

        private void LateUpdate()
        {
            if (_spine == null) return;
            Angle = Mathf.SmoothDamp(Angle, _target, ref _velocity, Mathf.Max(.02f, _damping),
                Mathf.Infinity, Time.deltaTime);
            if (Mathf.Abs(Angle) < .02f) return;
            _baseSpine = _spine.localRotation;
            if (_chest != null) _baseChest = _chest.localRotation;
            _wrotePose = true;
            _spine.rotation = Quaternion.AngleAxis(Angle * .77f, Vector3.forward) * _spine.rotation;
            if (_chest != null)
                _chest.rotation = Quaternion.AngleAxis(Angle * .23f, Vector3.forward) * _chest.rotation;
        }

        private void OnDisable()
        {
            Restore();
            _velocity = _target = Angle = 0f;
        }
    }
}

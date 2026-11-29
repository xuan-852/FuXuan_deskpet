using FuXuanPet.Core.M0;
using UnityEngine;

namespace FuXuanPet.Core.M2
{
    [DefaultExecutionOrder(7)]
    internal sealed class ObservationFootSupport : MonoBehaviour
    {
        private sealed class Foot
        {
            public M0TwoBoneLeg Solver;
            public Pose LocalRest;
            public Pose Plant;
            public float Yaw;
            public Transform Shin, Ankle;
            public Vector3 ShinPosition, AnklePosition;
        }

        private readonly Foot[] _feet = new Foot[2];
        private Vector3 _localForward;
        private float _threshold, _duration, _lift;
        private int _swing = -1, _last = 1;
        private float _progress, _destinationYaw;
        private Pose _destination;
        public bool HasStep => _swing >= 0;

        public void Begin(Animator rig, Vector3 forward, M1.LocomotionProfile profile)
        {
            if (enabled && _feet[0] != null) return;
            if (!M0GrabProbe.CanBind(rig) || profile == null) return;
            _localForward = forward;
            _threshold = profile.turnThreshold * 1.7f;
            _duration = profile.turnStepSeconds;
            _lift = profile.swingHeight;
            _feet[0] = Bind(rig, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
            _feet[1] = Bind(rig, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
            enabled = true;
        }

        private Foot Bind(Animator rig, HumanBodyBones thigh, HumanBodyBones shin, HumanBodyBones ankle)
        {
            Transform knee = rig.GetBoneTransform(shin);
            Transform end = rig.GetBoneTransform(ankle);
            return new Foot
            {
                Solver = new M0TwoBoneLeg(rig.GetBoneTransform(thigh), knee, end),
                LocalRest = new Pose(transform.InverseTransformPoint(end.position), Quaternion.Inverse(transform.rotation) * end.rotation),
                Plant = new Pose(end.position, end.rotation), Yaw = transform.eulerAngles.y,
                Shin = knee, Ankle = end, ShinPosition = knee.localPosition, AnklePosition = end.localPosition
            };
        }

        private void LateUpdate()
        {
            if (_feet[0] == null) return;
            float yaw = transform.eulerAngles.y;
            if (_swing < 0)
            {
                int next = 1 - _last;
                if (Mathf.Abs(Mathf.DeltaAngle(_feet[next].Yaw, yaw)) <= _threshold) next = _last;
                if (Mathf.Abs(Mathf.DeltaAngle(_feet[next].Yaw, yaw)) > _threshold)
                {
                    _swing = next;
                    Foot foot = _feet[next];
                    Vector3 position = transform.TransformPoint(foot.LocalRest.position);
                    position.y = foot.Plant.position.y;
                    _destination = new Pose(position, transform.rotation * foot.LocalRest.rotation);
                    _destinationYaw = yaw;
                    _progress = 0f;
                }
            }

            for (int i = 0; i < _feet.Length; i++)
            {
                Foot foot = _feet[i];
                Pose pose = foot.Plant;
                if (_swing == i)
                {
                    _progress = Mathf.Min(1f, _progress + Time.deltaTime / Mathf.Max(0.1f, _duration));
                    float ease = Mathf.SmoothStep(0f, 1f, _progress);
                    pose = new Pose(Vector3.Lerp(foot.Plant.position, _destination.position, ease) +
                        Vector3.up * (_lift * Mathf.Sin(Mathf.PI * _progress)),
                        Quaternion.Slerp(foot.Plant.rotation, _destination.rotation, ease));
                    if (_progress >= 1f)
                    {
                        foot.Plant = _destination;
                        foot.Yaw = _destinationYaw;
                        _last = i;
                        _swing = -1;
                    }
                }
                foot.Solver.Solve(pose.position, transform.TransformDirection(_localForward), 1f, pose.rotation);
            }
        }

        private void OnDisable()
        {
            foreach (Foot foot in _feet)
            {
                if (foot == null) continue;
                foot.Shin.localPosition = foot.ShinPosition;
                foot.Ankle.localPosition = foot.AnklePosition;
            }
            _swing = -1;
            _feet[0] = _feet[1] = null;
        }
    }
}

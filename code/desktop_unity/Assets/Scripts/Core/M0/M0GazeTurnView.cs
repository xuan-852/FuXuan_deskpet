using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FuXuanPet.Core.M0
{
    [DefaultExecutionOrder(18)]
    internal sealed class M0GazeTurnView : MonoBehaviour, IPoseLayer
    {
        private Transform _root;
        private Transform _head;
        private Transform _leftEye;
        private Transform _rightEye;
        private Vector3 _headForward;
        private Vector3 _leftForward;
        private Vector3 _rightForward;
        private Camera _camera;
        private Func<bool> _hasGaze;
        private Func<Vector2> _desktopSize;
        private Action<string> _write;
        private Vector3 _target;
        private Plane _screen;
        private Material _material;
        private LineRenderer _plane;
        private LineRenderer _ray;
        private LineRenderer _cross;
        private readonly Vector3[] _planted = new Vector3[2];
        private readonly Vector3[] _rest = new Vector3[2];
        private readonly Quaternion[] _plantRotation = new Quaternion[2];
        private readonly Quaternion[] _restRotation = new Quaternion[2];
        private readonly float[] _footYaw = new float[2];
        private readonly Pose[] _pendingFootTargets = new Pose[2];
        private readonly Quaternion[] _pendingJointRotations = new Quaternion[3];
        private readonly Transform[] _pendingJoints = new Transform[3];
        private readonly float[] _pendingJointLimits = new float[3];
        private int _swing = -1;
        private int _lastSwing = 1;
        private float _phase;
        private Vector3 _from;
        private Vector3 _to;
        private Quaternion _fromRotation;
        private Quaternion _toRotation;
        private float _stepYaw;
        private double _started;
        private float _initialYaw;
        private string _stepEvent;
        public bool HasPendingStep => _swing >= 0;
        public int Order => 18;

        public bool Initialize(Transform root, Animator rig, Camera camera, Vector3 characterForward,
            Func<bool> hasGaze, Func<Vector2> desktopSize, Action<string> write)
        {
            if (!M0GrabProbe.CanBind(rig))
                return false;
            if (root.GetComponent<BodyPoseCommit>() == null) return false;

            _root = root;
            _camera = camera;
            _hasGaze = hasGaze;
            _desktopSize = desktopSize;
            _write = write;
            _started = Time.realtimeSinceStartupAsDouble;
            _initialYaw = root.eulerAngles.y;
            _footYaw[0] = _footYaw[1] = _initialYaw;
            _head = rig.GetBoneTransform(HumanBodyBones.Head);
            Transform[] bones = root.GetComponentsInChildren<Transform>(true);
            _leftEye = rig.GetBoneTransform(HumanBodyBones.LeftEye) ?? bones.FirstOrDefault(b => b.name == "目.L");
            _rightEye = rig.GetBoneTransform(HumanBodyBones.RightEye) ?? bones.FirstOrDefault(b => b.name == "目.R");
            if (_head == null || _leftEye == null || _rightEye == null)
                return false;
            _pendingJoints[0] = _head;
            _pendingJoints[1] = _leftEye;
            _pendingJoints[2] = _rightEye;

            Vector3 forward = root.TransformDirection(characterForward);
            _headForward = _head.InverseTransformDirection(forward);
            _leftForward = _leftEye.InverseTransformDirection(forward);
            _rightForward = _rightEye.InverseTransformDirection(forward);
            CaptureRestFoot(rig, 0, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg,
                HumanBodyBones.LeftFoot);
            CaptureRestFoot(rig, 1, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg,
                HumanBodyBones.RightFoot);

            _target = root.position + new Vector3(0.57f, 1.58f, 0.31f);
            _screen = new Plane(Vector3.forward, _target);
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
                return false;
            _material = new Material(shader);
            _plane = CreateLine("screen-plane", new Color(0.39f, 0.66f, 1f, 0.5f), 0.003f);
            _ray = CreateLine("gaze-ray", new Color(1f, 0.73f, 0.28f), 0.005f);
            _cross = CreateLine("screen-target", new Color(0.27f, 1f, 0.82f), 0.006f);
            Vector3 x = Vector3.right * 0.14f;
            Vector3 y = Vector3.up * 0.12f;
            _plane.positionCount = 5;
            _plane.SetPositions(new[] { _target - x - y, _target + x - y, _target + x + y, _target - x + y, _target - x - y });
            _cross.positionCount = 5;
            _cross.SetPositions(new[] { _target - x * 0.2f, _target + x * 0.2f, _target,
                _target - y * 0.22f, _target + y * 0.22f });
            return true;
        }

        private LineRenderer CreateLine(string label, Color color, float width)
        {
            var node = new GameObject(label);
            node.layer = _root.gameObject.layer;
            node.transform.SetParent(transform, false);
            LineRenderer line = node.AddComponent<LineRenderer>();
            line.sharedMaterial = _material;
            line.startColor = line.endColor = color;
            line.widthMultiplier = width;
            return line;
        }

        private void LateUpdate()
        {
            if (_root == null || _ray == null)
                return;

            JObject feet = StepFeet(Time.deltaTime);
            Array.Clear(_pendingJointLimits, 0, _pendingJointLimits.Length);
            float turned = Mathf.Abs(Mathf.DeltaAngle(_initialYaw, _root.eulerAngles.y));
            bool hasGaze = _hasGaze();
            bool tracking = hasGaze && turned > 43f;
            if (hasGaze && turned > 26f)
            {
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(26f, 44f, turned));
                _pendingJointLimits[0] = 42f * blend;
                _pendingJointLimits[1] = _pendingJointLimits[2] = 30f * blend;
            }

            Vector3 eyes = (_leftEye.position + _rightEye.position) * 0.5f;
            Vector3 direction = (_leftEye.TransformDirection(_leftForward) +
                _rightEye.TransformDirection(_rightForward)).normalized;
            Ray ray = new Ray(eyes, direction);
            bool intersects = _screen.Raycast(ray, out float distance);
            _ray.enabled = intersects && _hasGaze();
            if (_ray.enabled)
            {
                _ray.positionCount = 2;
                _ray.SetPositions(new[] { eyes, ray.GetPoint(Mathf.Min(distance, 1.6f)) });
            }

            var row = new JObject { ["time"] = Time.realtimeSinceStartupAsDouble - _started,
                ["tracking"] = tracking, ["settledTracking"] = tracking && turned >= 61f, ["feet"] = feet };
            if (intersects)
            {
                Vector3 a = _camera.WorldToViewportPoint(ray.GetPoint(distance));
                Vector3 b = _camera.WorldToViewportPoint(_target);
                Vector2 span = _desktopSize();
                if (a.z > 0f && b.z > 0f)
                    row["pixelError"] = Vector2.Scale(new Vector2(a.x - b.x, a.y - b.y), span).magnitude;
            }
            _write(row.ToString(Newtonsoft.Json.Formatting.None));
        }

        public void ApplyPose(PoseFrame frame)
        {
            if (_root == null || frame == null) return;
            Aim(frame, _head, _headForward, _pendingJointLimits[0]);
            Aim(frame, _leftEye, _leftForward, _pendingJointLimits[1]);
            Aim(frame, _rightEye, _rightForward, _pendingJointLimits[2]);
            float leftError = frame.SolveLeg(0, _pendingFootTargets[0].position,
                _root.TransformDirection(Vector3.back), 1f, _pendingFootTargets[0].rotation);
            float rightError = frame.SolveLeg(1, _pendingFootTargets[1].position,
                _root.TransformDirection(Vector3.back), 1f, _pendingFootTargets[1].rotation);
        }

        private void CaptureRestFoot(Animator rig, int index, HumanBodyBones thigh,
            HumanBodyBones shin, HumanBodyBones foot)
        {
            Transform ankle = rig.GetBoneTransform(foot);
            _planted[index] = ankle.position;
            _rest[index] = _root.InverseTransformPoint(ankle.position);
            _plantRotation[index] = ankle.rotation;
            _restRotation[index] = Quaternion.Inverse(_root.rotation) * ankle.rotation;
            _pendingFootTargets[index] = new Pose(ankle.position, ankle.rotation);
            _footYaw[index] = _initialYaw;
        }

        private void Aim(PoseFrame frame, Transform joint, Vector3 forward, float max)
        {
            if (joint == null || max <= 0f) return;
            Matrix4x4 pose = frame.WorldMatrix(joint == _head ? HumanBodyBones.Head :
                joint == _leftEye ? HumanBodyBones.LeftEye : HumanBodyBones.RightEye);
            Vector3 position = pose.GetColumn(3);
            Quaternion rotation = pose.rotation;
            Quaternion delta = Quaternion.FromToRotation(rotation * forward, _target - position);
            frame.SetWorldPose(joint, position, Quaternion.RotateTowards(Quaternion.identity, delta, max) * rotation);
        }

        private JObject StepFeet(float dt)
        {
            _stepEvent = null;
            float yaw = _root.eulerAngles.y;
            if (_swing < 0)
            {
                int preferred = 1 - _lastSwing;
                int other = _lastSwing;
                int index = Mathf.Abs(Mathf.DeltaAngle(_footYaw[preferred], yaw)) > 25f ? preferred :
                    (Mathf.Abs(Mathf.DeltaAngle(_footYaw[other], yaw)) > 38f ? other : -1);
                if (index >= 0)
                {
                    _swing = index;
                    _phase = 0f;
                    _from = _planted[index];
                    _to = _root.TransformPoint(_rest[index]);
                    _to.y = _from.y;
                    _fromRotation = _plantRotation[index];
                    _toRotation = _root.rotation * _restRotation[index];
                    _stepYaw = yaw;
                    _stepEvent = "swing_started";
                }
            }

            Vector3 left = _planted[0];
            Vector3 right = _planted[1];
            Quaternion leftRotation = _plantRotation[0];
            Quaternion rightRotation = _plantRotation[1];
            if (_swing >= 0)
            {
                _phase = Mathf.Min(1f, _phase + dt / 0.30f);
                Vector3 target = Vector3.Lerp(_from, _to, Mathf.SmoothStep(0f, 1f, _phase)) +
                    Vector3.up * (Mathf.Sin(_phase * Mathf.PI) * 0.055f);
                Quaternion rotation = Quaternion.Slerp(_fromRotation, _toRotation, Mathf.SmoothStep(0f, 1f, _phase));
                if (_swing == 0)
                {
                    left = target;
                    leftRotation = rotation;
                }
                else
                {
                    right = target;
                    rightRotation = rotation;
                }
                if (_phase >= 1f)
                {
                    _planted[_swing] = _to;
                    _plantRotation[_swing] = _toRotation;
                    _footYaw[_swing] = _stepYaw;
                    _lastSwing = _swing;
                    _swing = -1;
                    _stepEvent = "foot_replanted";
                }
            }

            Vector3 forward = Quaternion.Euler(0f, yaw - _initialYaw, 0f) * Vector3.back;
            _pendingFootTargets[0] = new Pose(left, leftRotation);
            _pendingFootTargets[1] = new Pose(right, rightRotation);
            float leftError = 0f;
            float rightError = 0f;
            return new JObject { ["swing"] = _swing, ["event"] = _stepEvent,
                ["leftAnkleErrorM"] = leftError, ["rightAnkleErrorM"] = rightError };
        }

        private void OnDestroy()
        {
            if (_material != null)
                Destroy(_material);
        }
    }
}

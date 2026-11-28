using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FuXuanPet.Core.M0
{
    // An isolated articulated PhysX fixture. The rendered rig reads the proxies after each step.
    internal sealed class M0GrabProbe : IDisposable
    {
        internal enum Scenario { Side, Lift, Leg }

        private const float StepSeconds = 1f / 120f;
        private const double GrabAt = 0.65;
        private const double ReleaseAt = 2.65;
        private readonly Scene _scene;
        private readonly PhysicsScene _physics;
        private readonly Transform _root;
        private readonly Vector3 _origin;
        private readonly Quaternion _rootRotation;
        private readonly Segment _torso;
        private readonly Segment _leftThigh;
        private readonly Segment _rightThigh;
        private readonly Segment _leftShin;
        private readonly Segment _rightShin;
        private readonly Segment _leftFoot;
        private readonly Segment _rightFoot;
        private readonly Segment[] _legs;
        private readonly Segment[] _segments;
        private readonly Segment _grabbed;
        private readonly Scenario _scenario;
        private readonly M0Trace _trace;
        private readonly BodyControl _control = new BodyControl();
        private readonly double _startTime;
        private readonly Vector3 _torsoStart;

        private GrabConstraint? _grab;
        private Vector3 _targetStart;
        private float _liftTargetY;
        private Vector3 _lastGrabForce;
        private string _previousCommit;
        private string _controlEvent;
        private long _version;
        private float _accumulator;
        private double _simulationTime;
        private bool _released;
        private bool _recovered;
        private const float LandingDriveRampSeconds = 0.32f;
        private float _supportAge;
        private float _settledSeconds;
        private float _previousDrive = -1f;
        private bool _landingLogged;

        public BodyStateSnapshot Current { get; private set; }

        public static bool CanBind(Animator animator)
        {
            if (animator == null || !animator.isHuman)
                return false;
            foreach (HumanBodyBones bone in new[] { HumanBodyBones.Hips, HumanBodyBones.Chest,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
                HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot })
            {
                if (animator.GetBoneTransform(bone) == null)
                    return false;
            }
            return true;
        }

        public M0GrabProbe(Transform root, Animator animator, Scenario scenario, double now, Action<string> log)
        {
            _root = root;
            _origin = root.position;
            _rootRotation = root.rotation;
            _scenario = scenario;
            _startTime = now;
            _trace = new M0Trace(log);
            _scene = SceneManager.CreateScene("FuXuan M0 Physics " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            _physics = _scene.GetPhysicsScene();

            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            float ankleHeight = Mathf.Min(leftFoot.position.y, rightFoot.position.y) - _origin.y;
            float floor = ankleHeight - 0.045f;
            BoxCollider ground = NewObject("floor").AddComponent<BoxCollider>();
            ground.size = new Vector3(10f, 0.5f, 10f);
            ground.center = new Vector3(0f, floor - 0.25f, 0f);

            _torso = MakeSegment(CanonicalBone.Hips, hips, chest.position - hips.position, 35f, 0.115f);
            _torso.Body.maxAngularVelocity = 4f;
            _leftThigh = MakeLeg(animator, CanonicalBone.UpperLegLeft, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 5f, 0.06f, _torso);
            _rightThigh = MakeLeg(animator, CanonicalBone.UpperLegRight, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 5f, 0.06f, _torso);
            _leftShin = MakeLeg(animator, CanonicalBone.LowerLegLeft, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 3f, 0.045f, _leftThigh);
            _rightShin = MakeLeg(animator, CanonicalBone.LowerLegRight, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 3f, 0.045f, _rightThigh);
            _leftFoot = MakeFoot(leftFoot, CanonicalBone.FootLeft, _leftShin, ground, ankleHeight);
            _rightFoot = MakeFoot(rightFoot, CanonicalBone.FootRight, _rightShin, ground, ankleHeight);
            _legs = new[] { _leftThigh, _rightThigh, _leftShin, _rightShin, _leftFoot, _rightFoot };
            _segments = new[] { _torso, _leftThigh, _rightThigh, _leftShin, _rightShin, _leftFoot, _rightFoot };
            for (int i = 0; i < _segments.Length; i++)
            {
                for (int j = i + 1; j < _segments.Length; j++)
                    Physics.IgnoreCollision(_segments[i].Collider, _segments[j].Collider);
            }

            _torsoStart = _torso.Body.position;
            _grabbed = scenario == Scenario.Leg ? _leftShin : _torso;
        }

        public bool Step(double now, float dt)
        {
            _accumulator += Mathf.Min(dt, 0.05f);
            while (_accumulator >= StepSeconds)
            {
                _accumulator -= StepSeconds;
                _simulationTime += StepSeconds;
                Tick(_simulationTime);
            }
            return now - _startTime >= 7.5;
        }

        private void Tick(double age)
        {
            if (!_grab.HasValue && !_released && age >= GrabAt)
            {
                _control.TryTakeControl(ControlAuthority.UserGrab);
                Vector3 local = _scenario == Scenario.Leg
                    ? _grabbed.Body.transform.InverseTransformPoint(_leftFoot.Body.position)
                    : _grabbed.Body.transform.InverseTransformPoint(_torso.Body.worldCenterOfMass + Vector3.up * 0.12f);
                _targetStart = _grabbed.Body.transform.TransformPoint(local);
                _liftTargetY = _torso.Body.worldCenterOfMass.y + 0.82f;
                _grab = new GrabConstraint(1, _grabbed.Bone, local, new StagePoint(_targetStart, 1));
                _controlEvent = _trace.Record("Arbiter", "grab_engaged", age, _control.Current.Epoch, _version,
                    $"point constraint on {_grabbed.Bone}", new[] { _previousCommit });
            }
            if (!_released && age >= ReleaseAt)
            {
                _grab = null;
                _released = true;
                if (_previousDrive >= 0.99f && (_leftFoot.Contacts.HasContact || _rightFoot.Contacts.HasContact))
                    _supportAge = LandingDriveRampSeconds;
                _control.TryRelease(_control.Current);
                _controlEvent = _trace.Record("Arbiter", "grab_released", age, _control.Current.Epoch, _version,
                    "point constraint removed; linear and angular momentum retained", new[] { _controlEvent, _previousCommit });
            }

            _lastGrabForce = Vector3.zero;
            if (_grab.HasValue)
                ApplyGrab((float)(age - GrabAt));

            bool stands = _leftFoot.Contacts.HasContact || _rightFoot.Contacts.HasContact;
            if (_released)
                _supportAge = stands ? _supportAge + StepSeconds : 0f;
            bool supportCompatibleGrab = _grab.HasValue && stands &&
                _grab.Value.Target.Position.y <= _targetStart.y + 0.035f;
            float drive = _released
                ? LandingSupportStrength(_supportAge)
                : (!_grab.HasValue || supportCompatibleGrab ? 1f : 0f);
            UpdateLegDrive(drive);
            if (drive > 0f)
                ApplyBalance(drive, _released);

            float incomingVerticalSpeed = _torso.Body.velocity.y;
            _leftFoot.Contacts.Clear();
            _rightFoot.Contacts.Clear();
            _physics.Simulate(StepSeconds);
            Publish(age, drive, incomingVerticalSpeed);
        }

        private static float LandingSupportStrength(float supportAge)
        {
            // Catch the first loaded step with a compliant drive, then build up standing strength.
            const float catchSeconds = 0.065f;
            const float catchStrength = 0.40f;
            if (supportAge <= catchSeconds)
                return Mathf.SmoothStep(0f, catchStrength, supportAge / catchSeconds);

            return Mathf.SmoothStep(catchStrength, 1f,
                Mathf.Clamp01((supportAge - catchSeconds) / (LandingDriveRampSeconds - catchSeconds)));
        }

        private void ApplyGrab(float elapsed)
        {
            GrabConstraint constraint = _grab.Value;
            float progress = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 1.05f));
            Vector3 delta = _scenario == Scenario.Side
                ? new Vector3(0.045f, 0f, 0f)
                : new Vector3(0.09f, _liftTargetY - _targetStart.y, 0f);
            Vector3 target = _targetStart + delta * progress;
            _grab = new GrabConstraint(constraint.Id, constraint.Bone, constraint.LocalAnchor, new StagePoint(target, 1));
            Vector3 anchor = _grabbed.Body.transform.TransformPoint(constraint.LocalAnchor);
            _lastGrabForce = Vector3.ClampMagnitude((target - anchor) * 3800f -
                _grabbed.Body.GetPointVelocity(anchor) * 340f, 2000f);
            _grabbed.Body.AddForceAtPosition(_lastGrabForce, anchor);
        }

        private void ApplyBalance(float drive, bool recovering)
        {
            Quaternion correction = _torso.InitialRotation * Quaternion.Inverse(_torso.Body.rotation);
            correction.ToAngleAxis(out float angle, out Vector3 axis);
            Vector3 error = axis * (Mathf.DeltaAngle(0f, angle) * Mathf.Deg2Rad);
            if (recovering)
            {
                // Ease in the supporting torque and bound the desired rate. Physics still owns momentum.
                Vector3 desiredRate = Vector3.ClampMagnitude(error * 3.5f, 2.4f);
                Vector3 torque = (desiredRate - _torso.Body.angularVelocity) * (65f * drive);
                _torso.Body.AddTorque(Vector3.ClampMagnitude(torque, 180f));
            }
            else
            {
                Vector3 torque = error * 180f - _torso.Body.angularVelocity * 24f;
                _torso.Body.AddTorque(Vector3.ClampMagnitude(torque, 230f));
            }

            int support = (_leftFoot.Contacts.HasContact ? 1 : 0) + (_rightFoot.Contacts.HasContact ? 1 : 0);
            if (support == 0)
                return;

            // An extension motor pushes against the measured supporting feet. It cannot lift an airborne body.
            float extension = Mathf.Clamp((_torsoStart.y - _torso.Body.position.y) * 3100f -
                _torso.Body.velocity.y * 230f, 0f, 800f) * drive;
            Vector3 force = Vector3.up * extension;
            _torso.Body.AddForce(force);
            if (_leftFoot.Contacts.HasContact)
                _leftFoot.Body.AddForce(-force / support);
            if (_rightFoot.Contacts.HasContact)
                _rightFoot.Body.AddForce(-force / support);
        }

        private void UpdateLegDrive(float strength)
        {
            if (Mathf.Approximately(_previousDrive, strength))
                return;
            _previousDrive = strength;
            var drive = new JointDrive
            {
                positionSpring = Mathf.Lerp(35f, 900f, strength),
                positionDamper = Mathf.Lerp(7f, 45f, strength),
                maximumForce = Mathf.Lerp(70f, 600f, strength)
            };
            foreach (Segment segment in _legs)
                segment.Joint.slerpDrive = drive;
        }

        private void Publish(double age, float drive, float incomingVerticalSpeed)
        {
            FootContact left = _leftFoot.Contacts.Read(_leftFoot.Body);
            FootContact right = _rightFoot.Contacts.Read(_rightFoot.Body);
            Pose root = ResolvedRoot();
            Vector3 weighted = Vector3.zero;
            float totalMass = 0f;
            var joints = new System.Collections.Generic.Dictionary<CanonicalBone, JointState>();
            foreach (Segment segment in _segments)
            {
                weighted += segment.Body.worldCenterOfMass * segment.Body.mass;
                totalMass += segment.Body.mass;
                Quaternion relative = Quaternion.Inverse(root.rotation) * segment.Body.rotation;
                joints.Add(segment.Bone, new JointState(new Pose(
                    Quaternion.Inverse(root.rotation) * (segment.Body.position - root.position), relative),
                    Quaternion.Inverse(root.rotation) * segment.Body.angularVelocity));
            }
            long next = _version + 1;
            Current = new BodyStateSnapshot(next, age, 1, root, _torso.Body.velocity, _torso.Body.angularVelocity,
                weighted / totalMass, left, right, _grab, joints);
            if (_released && !_recovered)
            {
                bool steady = _supportAge >= LandingDriveRampSeconds && left.HasContact && right.HasContact &&
                    _torso.Body.velocity.sqrMagnitude < 0.12f &&
                    Quaternion.Angle(_torso.Body.rotation, _torso.InitialRotation) < 15f;
                _settledSeconds = steady ? _settledSeconds + StepSeconds : 0f;
            }
            _previousCommit = _trace.Record("GrabProbeRuntime", "body_step_committed", age, _control.Current.Epoch,
                _version, "isolated PhysX scene stepped", new[] { _previousCommit, _controlEvent },
                committedVersion: next,
                sample: new JObject { ["left"] = ContactSample(left), ["right"] = ContactSample(right),
                    ["torsoY"] = _torso.Body.position.y, ["uprightAngle"] = Quaternion.Angle(_torso.Body.rotation, _torso.InitialRotation),
                    ["verticalSpeed"] = _torso.Body.velocity.y,
                    ["angularSpeedDeg"] = _torso.Body.angularVelocity.magnitude * Mathf.Rad2Deg,
                    ["supportDrive"] = drive, ["forceX"] = _lastGrabForce.x, ["forceY"] = _lastGrabForce.y,
                    ["activeGrab"] = _grab.HasValue });
            _version = next;
            if (_released && !_landingLogged && (left.HasContact || right.HasContact))
            {
                _landingLogged = true;
                _trace.Record("GrabProbeRuntime", "supported_after_release", age, _control.Current.Epoch,
                    _version, "foot contact sampled after the physics step", new[] { _previousCommit, _controlEvent },
                    sample: new JObject { ["leftContact"] = left.HasContact, ["rightContact"] = right.HasContact,
                        ["incomingVerticalSpeed"] = incomingVerticalSpeed });
            }
            if (!_recovered && _settledSeconds >= 0.22f && _control.TryCompleteRecovery(_control.Current))
            {
                _recovered = true;
                _controlEvent = _trace.Record("Arbiter", "autonomy_restored", age, _control.Current.Epoch,
                    _version, "both feet supported an upright body for the settle interval", new[] { _previousCommit, _controlEvent });
            }
        }

        private static JObject ContactSample(FootContact contact)
        {
            return new JObject { ["hasContact"] = contact.HasContact, ["loadRatio"] = contact.LoadRatio, ["slipSpeed"] = contact.SlipSpeed };
        }

        private Pose ResolvedRoot()
        {
            Quaternion delta = _torso.Body.rotation * Quaternion.Inverse(_torso.InitialRotation);
            return new Pose(_torso.Body.position - delta * _torso.InitialPosition, delta * _rootRotation);
        }

        public void Present()
        {
            if (Current == null)
                return;
            Pose computed = Current.RootPose;
            _root.SetPositionAndRotation(_origin + computed.position, computed.rotation);
            foreach (Segment segment in _legs)
            {
                if (Current.TryGetJoint(segment.Bone, out JointState state))
                    segment.BoneTransform.SetPositionAndRotation(
                        _origin + computed.position + computed.rotation * state.LocalPose.position,
                        computed.rotation * state.LocalPose.rotation * segment.RigRotation);
            }
        }

        public void Dispose()
        {
            if (_scene.IsValid() && _scene.isLoaded)
                SceneManager.UnloadSceneAsync(_scene);
        }

        private Segment MakeLeg(Animator animator, CanonicalBone bone, HumanBodyBones start,
            HumanBodyBones end, float mass, float radius, Segment parent)
        {
            Transform transform = animator.GetBoneTransform(start);
            Segment segment = MakeSegment(bone, transform, animator.GetBoneTransform(end).position - transform.position,
                mass, radius);
            Join(segment, parent);
            return segment;
        }

        private Segment MakeSegment(CanonicalBone bone, Transform transform, Vector3 span, float mass, float radius)
        {
            Segment segment = NewSegment(bone, transform, mass);
            var capsule = segment.Body.gameObject.AddComponent<CapsuleCollider>();
            capsule.radius = radius;
            capsule.height = Mathf.Max(2f * radius, span.magnitude + radius);
            Vector3 local = segment.Body.transform.InverseTransformDirection(span);
            Vector3 abs = new Vector3(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z));
            capsule.direction = abs.x > abs.y ? (abs.x > abs.z ? 0 : 2) : (abs.y > abs.z ? 1 : 2);
            capsule.center = local * 0.5f;
            segment.Collider = capsule;
            return segment;
        }

        private Segment MakeFoot(Transform transform, CanonicalBone bone, Segment parent, Collider ground, float ankleHeight)
        {
            Segment foot = NewSegment(bone, transform, 1.5f);
            Vector3 position = foot.Body.position;
            position.y = ankleHeight;
            foot.Body.position = position;
            BoxCollider box = foot.Body.gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(0.10f, 0.07f, 0.21f);
            box.center = new Vector3(0f, -0.01f, 0.035f);
            foot.Collider = box;
            foot.Contacts = foot.Body.gameObject.AddComponent<M0FootContacts>();
            foot.Contacts.Configure(ground);
            Join(foot, parent);
            return foot;
        }

        private Segment NewSegment(CanonicalBone bone, Transform transform, float mass)
        {
            GameObject go = NewObject(bone.ToString());
            go.transform.position = transform.position - _origin;
            Rigidbody body = go.AddComponent<Rigidbody>();
            body.mass = mass;
            body.drag = 0.25f;
            body.angularDrag = 1.4f;
            body.sleepThreshold = 0f;
            body.maxAngularVelocity = 10f;
            body.solverIterations = 12;
            body.solverVelocityIterations = 6;
            return new Segment(bone, transform, body);
        }

        private static void Join(Segment child, Segment parent)
        {
            ConfigurableJoint joint = child.Body.gameObject.AddComponent<ConfigurableJoint>();
            joint.connectedBody = parent.Body;
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
            joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Free;
            joint.rotationDriveMode = RotationDriveMode.Slerp;
            joint.slerpDrive = new JointDrive { positionSpring = 65f, positionDamper = 9f, maximumForce = 110f };
            joint.targetRotation = Quaternion.identity;
            child.Joint = joint;
        }

        private GameObject NewObject(string label)
        {
            var go = new GameObject(label);
            SceneManager.MoveGameObjectToScene(go, _scene);
            return go;
        }

        private sealed class Segment
        {
            public readonly CanonicalBone Bone;
            public readonly Transform BoneTransform;
            public readonly Rigidbody Body;
            public readonly Vector3 InitialPosition;
            public readonly Quaternion InitialRotation;
            public readonly Quaternion RigRotation;
            public Collider Collider;
            public ConfigurableJoint Joint;
            public M0FootContacts Contacts;

            public Segment(CanonicalBone bone, Transform boneTransform, Rigidbody body)
            {
                Bone = bone;
                BoneTransform = boneTransform;
                Body = body;
                InitialPosition = body.position;
                InitialRotation = body.rotation;
                RigRotation = boneTransform.rotation;
            }
        }
    }

    internal sealed class M0FootContacts : MonoBehaviour
    {
        private Collider _ground;
        private Vector3 _point;
        private float _normalImpulse;
        public bool HasContact { get; private set; }

        public void Configure(Collider ground) { _ground = ground; }

        public void Clear()
        {
            HasContact = false;
            _point = Vector3.zero;
            _normalImpulse = 0f;
        }

        private void OnCollisionEnter(Collision collision) { Add(collision); }
        private void OnCollisionStay(Collision collision) { Add(collision); }

        private void Add(Collision collision)
        {
            if (collision.collider != _ground || collision.contactCount == 0)
                return;
            HasContact = true;
            _point = collision.GetContact(0).point;
            _normalImpulse += Mathf.Abs(collision.impulse.y);
        }

        public FootContact Read(Rigidbody foot)
        {
            Vector3 velocity = foot.GetPointVelocity(_point);
            const float weightImpulse = 54f * 9.81f / 120f;
            return new FootContact(HasContact, _normalImpulse / weightImpulse, _point,
                HasContact ? new Vector2(velocity.x, velocity.z).magnitude : 0f);
        }
    }
}

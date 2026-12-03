using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FuXuanPet.Core.M0
{
    // An isolated articulated PhysX fixture. The rendered rig reads the proxies after each step.
    internal sealed class M0GrabProbe : IDisposable, IPoseSource
    {
        internal enum Scenario { Side, Lift, Leg, Mouse }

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
        private readonly M0TwoBoneLeg _leftIk;
        private readonly M0TwoBoneLeg _rightIk;
        private readonly Transform _chest;
        private readonly Transform _leftArm;
        private readonly Transform _rightArm;
        private readonly Quaternion _chestRest;
        private readonly Quaternion _leftArmRest;
        private readonly Quaternion _rightArmRest;
        private readonly Action<string> _poseMeasurements;
        private float? _touchdownHeight;
        private Vector3 _mouseDelta;
        private bool _mouseRelease;
        private string _releaseReason;
        public bool IsMouse => _scenario == Scenario.Mouse;
        public bool IsLift => _scenario == Scenario.Lift;
        public string LimitReason => _releaseReason;
        private readonly Vector3 _torsoStart;
        private float _presentationAlpha;
        private float _presentationCompression;
        private readonly Pose[] _presentedLegs = new Pose[6];
        private readonly bool[] _hasPresentedLeg = new bool[6];
        private Pose? _leftIkTarget, _rightIkTarget;
        private float _leftIkWeight, _rightIkWeight;
        private Pose _presentedRoot;
        private bool _hasPresentedRoot;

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
        private float _liftPlantWeight;
        private float _liftPlantVelocity;
        private float _liftIkWeight;
        private float _liftIkVelocity;
        private float _liftCompression;
        private float _liftCompressionVelocity;
        private double _lastLiftPresentation;

        public BodyStateSnapshot Current { get; private set; }
        public Pose? PresentedRootPose => _hasPresentedRoot ? _presentedRoot : (Pose?)null;
        public event Action<BodyStateSnapshot, float> SnapshotCommitted;
        private readonly float _mouseHeightLimit;
        private readonly float _mouseTiltLimit;
        private readonly float _standingAnkleHeight;
        private Vector3? _mouseLandingCenter;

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

        public M0GrabProbe(Transform root, Animator animator, Scenario scenario, double now, Action<string> log, Action<string> poseMeasurements = null, Vector3? mouseAnchor = null,
            float mouseHeightLimit = .55f, float mouseTiltLimit = 38f)
            : this(root, animator, scenario, now, log, poseMeasurements, mouseAnchor, mouseHeightLimit, mouseTiltLimit, null)
        {
        }

        public M0GrabProbe(Transform root, Animator animator, Scenario scenario, double now, Action<string> log,
            Action<string> poseMeasurements, Vector3? mouseAnchor, float mouseHeightLimit, float mouseTiltLimit,
            PoseFrame standingReference)
        {
            _root = root;
            _origin = root.position;
            _rootRotation = root.rotation;
            _scenario = scenario;
            _startTime = now;
            _lastLiftPresentation = now;
            _trace = new M0Trace(log);
            _poseMeasurements = poseMeasurements;
            _mouseHeightLimit = mouseHeightLimit;
            _mouseTiltLimit = mouseTiltLimit;
            _scene = SceneManager.CreateScene("FuXuan M0 Physics " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            _physics = _scene.GetPhysicsScene();

            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            _chest = chest;
            _leftArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _rightArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            _chestRest = chest.localRotation;
            _leftArmRest = _leftArm != null ? _leftArm.localRotation : Quaternion.identity;
            _rightArmRest = _rightArm != null ? _rightArm.localRotation : Quaternion.identity;
            Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            Pose leftFootPose = RigPose(leftFoot, HumanBodyBones.LeftFoot, standingReference);
            Pose rightFootPose = RigPose(rightFoot, HumanBodyBones.RightFoot, standingReference);
            float ankleHeight = Mathf.Min(leftFootPose.position.y, rightFootPose.position.y) - _origin.y;
            _standingAnkleHeight = ankleHeight;
            float floor = ankleHeight - 0.045f;
            BoxCollider ground = NewObject("floor").AddComponent<BoxCollider>();
            ground.size = new Vector3(10f, 0.5f, 10f);
            ground.center = new Vector3(0f, floor - 0.25f, 0f);

            Pose hipPose = RigPose(hips, HumanBodyBones.Hips, standingReference);
            Pose chestPose = RigPose(chest, HumanBodyBones.Chest, standingReference);
            _torso = MakeSegment(CanonicalBone.Hips, hips, hipPose, chestPose.position - hipPose.position, 35f, 0.115f);
            _torso.Body.maxAngularVelocity = 4f;
            _leftThigh = MakeLeg(animator, CanonicalBone.UpperLegLeft, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 5f, 0.06f, _torso, standingReference);
            _rightThigh = MakeLeg(animator, CanonicalBone.UpperLegRight, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 5f, 0.06f, _torso, standingReference);
            _leftShin = MakeLeg(animator, CanonicalBone.LowerLegLeft, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 3f, 0.045f, _leftThigh, standingReference);
            _rightShin = MakeLeg(animator, CanonicalBone.LowerLegRight, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 3f, 0.045f, _rightThigh, standingReference);
            _leftFoot = MakeFoot(leftFoot, leftFootPose, CanonicalBone.FootLeft, _leftShin, ground, ankleHeight);
            _rightFoot = MakeFoot(rightFoot, rightFootPose, CanonicalBone.FootRight, _rightShin, ground, ankleHeight);
            _legs = new[] { _leftThigh, _rightThigh, _leftShin, _rightShin, _leftFoot, _rightFoot };
            _segments = new[] { _torso, _leftThigh, _rightThigh, _leftShin, _rightShin, _leftFoot, _rightFoot };
            for (int i = 0; i < _segments.Length; i++)
            {
                for (int j = i + 1; j < _segments.Length; j++)
                    Physics.IgnoreCollision(_segments[i].Collider, _segments[j].Collider);
            }

            _torsoStart = _torso.Body.position;
            _leftIk = new M0TwoBoneLeg(_leftThigh.BoneTransform, _leftShin.BoneTransform, _leftFoot.BoneTransform);
            _rightIk = new M0TwoBoneLeg(_rightThigh.BoneTransform, _rightShin.BoneTransform, _rightFoot.BoneTransform);
            _grabbed = scenario == Scenario.Leg ? _leftShin : _torso;
            if (scenario == Scenario.Lift)
                SampleLiftBodies();
            if (mouseAnchor.HasValue)
                BeginGrab(mouseAnchor.Value - _origin, 0.0);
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
            return IsMouse ? _recovered : now - _startTime >= 7.5;
        }

        public void MoveMouse(Vector3 delta) { _mouseDelta = delta; }
        public void ReleaseMouse() { _mouseRelease = true; }

        private void BeginGrab(Vector3 anchor, double age)
        {
            _control.TryTakeControl(ControlAuthority.UserGrab);
            Vector3 local = _grabbed.Body.transform.InverseTransformPoint(anchor);
            _targetStart = anchor;
            _liftTargetY = _torso.Body.worldCenterOfMass.y + 0.82f;
            _grab = new GrabConstraint(1, _grabbed.Bone, local, new StagePoint(_targetStart, 1));
            _controlEvent = _trace.Record("Arbiter", "grab_engaged", age, _control.Current.Epoch, _version,
                $"point constraint on {_grabbed.Bone}", new[] { _previousCommit });
        }

        private void Tick(double age)
        {
            if (!IsMouse && !_grab.HasValue && !_released && age >= GrabAt)
                BeginGrab(_scenario == Scenario.Leg ? _leftFoot.Body.position :
                    _torso.Body.worldCenterOfMass + Vector3.up * 0.12f, age);

            if (IsMouse && !_released)
            {
                float tilt = Vector3.Angle(_torso.Body.rotation * Vector3.up, Vector3.up);
                if (_mouseDelta.y > _mouseHeightLimit)
                    _releaseReason = "grab_height_limit";
                else if (tilt > _mouseTiltLimit)
                    _releaseReason = "grab_tilt_limit";
            }
            if (!_released && (IsMouse ? _mouseRelease || _releaseReason != null : age >= ReleaseAt))
            {
                _grab = null;
                _released = true;
                if (_previousDrive >= 0.99f && (_leftFoot.Contacts.HasContact || _rightFoot.Contacts.HasContact))
                    _supportAge = LandingDriveRampSeconds;
                _control.TryRelease(_control.Current);
                _controlEvent = _trace.Record("Arbiter", "grab_released", age, _control.Current.Epoch, _version,
                    _releaseReason ?? "point constraint removed; linear and angular momentum retained",
                    new[] { _controlEvent, _previousCommit });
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
            if (IsMouse && (_grab.HasValue || _released))
                StabilizeMousePelvis(stands && _released);
            if (drive > 0f)
                ApplyBalance(drive, _released);

            if (_scenario == Scenario.Lift && (_grab.HasValue || _released))
            {
                ApplyLiftRollControl(stands);
                if (stands && _leftFoot.LiftPlant.HasValue && _rightFoot.LiftPlant.HasValue)
                    ApplyLiftStanceBalance();
            }

            float incomingVerticalSpeed = _torso.Body.velocity.y;
            _leftFoot.Contacts.Clear();
            _rightFoot.Contacts.Clear();
            _physics.Simulate(StepSeconds);
            if (_released && Quaternion.Angle(_torso.Body.rotation, _torso.InitialRotation) < 55f)
            {
                FootContact left = _leftFoot.Contacts.Read(_leftFoot.Body);
                FootContact right = _rightFoot.Contacts.Read(_rightFoot.Body);
                if (left.HasContact || right.HasContact)
                {
                    _touchdownHeight ??= _torso.Body.position.y;
                    if (IsMouse)
                        _mouseLandingCenter ??= (_leftFoot.Body.position + _rightFoot.Body.position) * .5f;
                }
                if (_scenario == Scenario.Lift)
                {
                    CaptureLiftPlant(_leftFoot, left);
                    CaptureLiftPlant(_rightFoot, right);
                }
                else if (!IsMouse)
                {
                    PinContact(_leftFoot, left);
                    PinContact(_rightFoot, right);
                }
            }
            UpdateAerialBias(!_leftFoot.Contacts.HasContact && !_rightFoot.Contacts.HasContact);
            Publish(age, drive, incomingVerticalSpeed);
            SnapshotCommitted?.Invoke(Current, incomingVerticalSpeed);
            if (_scenario == Scenario.Lift || SnapshotCommitted != null)
                SampleLiftBodies();
        }

        private static void PinContact(Segment foot, FootContact contact)
        {
            if (!contact.HasContact || foot.Pin != null)
                return;

            ConfigurableJoint pin = foot.Body.gameObject.AddComponent<ConfigurableJoint>();
            pin.autoConfigureConnectedAnchor = false;
            pin.anchor = foot.Body.transform.InverseTransformPoint(contact.Point);
            pin.connectedAnchor = contact.Point;
            pin.xMotion = pin.yMotion = pin.zMotion = ConfigurableJointMotion.Locked;
            pin.angularXMotion = pin.angularYMotion = pin.angularZMotion = ConfigurableJointMotion.Free;
            foot.Pin = pin;
        }

        private void UpdateAerialBias(bool airborne)
        {
            _leftThigh.Joint.targetRotation = airborne ? Quaternion.Euler(0f, 0f, 3f) : Quaternion.identity;
            _rightThigh.Joint.targetRotation = airborne ? Quaternion.Euler(0f, 0f, -3f) : Quaternion.identity;
            _leftShin.Joint.targetRotation = airborne ? Quaternion.Euler(-8f, 0f, 0f) : Quaternion.identity;
            _rightShin.Joint.targetRotation = _leftShin.Joint.targetRotation;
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
            Vector3 target = _targetStart + (IsMouse ? _mouseDelta : delta * progress);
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
            if (!IsMouse || (!_grab.HasValue && !recovering))
            {
                if (recovering)
                {
                    Vector3 desiredRate = Vector3.ClampMagnitude(error * 3.5f, 2.4f);
                    Vector3 torque = (desiredRate - _torso.Body.angularVelocity) * (65f * drive);
                    if (_scenario == Scenario.Lift) torque.z = 0f;
                    _torso.Body.AddTorque(Vector3.ClampMagnitude(torque, 180f));
                }
                else
                {
                    Vector3 torque = error * 180f - _torso.Body.angularVelocity * 24f;
                    _torso.Body.AddTorque(Vector3.ClampMagnitude(torque, 230f));
                }
            }

            int support = (_leftFoot.Contacts.HasContact ? 1 : 0) + (_rightFoot.Contacts.HasContact ? 1 : 0);
            if (support == 0)
                return;

            if (IsMouse && recovering && _mouseLandingCenter.HasValue)
            {
                Vector3 stance = _mouseLandingCenter.Value;
                Vector3 neutralStance = (_leftFoot.InitialPosition + _rightFoot.InitialPosition) * .5f;
                SeatFootForLanding(_leftFoot, stance + _leftFoot.InitialPosition - neutralStance, drive);
                SeatFootForLanding(_rightFoot, stance + _rightFoot.InitialPosition - neutralStance, drive);
                Vector3 offset = Vector3.ProjectOnPlane(stance + _torsoStart - neutralStance - _torso.Body.position, Vector3.up);
                Vector3 horizontal = Vector3.ProjectOnPlane(_torso.Body.velocity, Vector3.up);
                _torso.Body.AddForce(Vector3.ClampMagnitude(offset * 820f - horizontal * 260f, 130f) * drive);
            }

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

        private void StabilizeMousePelvis(bool supported)
        {
            // The shoulder pull applies a moment before contact, particularly when grabbed mid-stride.
            // A bounded angular drive gives in to the pull while arresting bank before the first foot lands.
            Rigidbody pelvis = _torso.Body;
            Vector3 error = Vector3.Cross(pelvis.rotation * Vector3.up, Vector3.up);
            if (_released)
            {
                Vector3 facing = Vector3.ProjectOnPlane(pelvis.rotation * Vector3.forward, Vector3.up);
                float yawError = Vector3.SignedAngle(facing, _torso.InitialRotation * Vector3.forward, Vector3.up);
                error += Vector3.up * (yawError * Mathf.Deg2Rad);
            }
            Vector3 acceleration = error * (supported ? 245f : 260f) - pelvis.angularVelocity * 30f;
            pelvis.AddTorque(Vector3.ClampMagnitude(acceleration, 130f), ForceMode.Acceleration);
        }

        private void SeatFootForLanding(Segment foot, Vector3 stance, float drive)
        {
            Rigidbody sole = foot.Body;
            Vector3 error = Vector3.Cross(sole.rotation * Vector3.up, Vector3.up);
            Vector3 tiltSpeed = Vector3.ProjectOnPlane(sole.angularVelocity, Vector3.up);
            sole.AddTorque(Vector3.ClampMagnitude(error * 190f - tiltSpeed * 24f, 120f) * drive, ForceMode.Acceleration);

            // Guide the feet back into support without pinning the first collision point in three axes.
            Vector3 offset = Vector3.ProjectOnPlane(stance - sole.position, Vector3.up);
            Vector3 slip = Vector3.ProjectOnPlane(sole.velocity, Vector3.up);
            sole.AddForce(Vector3.ClampMagnitude(offset * 510f - slip * 75f, 55f) * drive);
            if (!foot.Contacts.HasContact)
            {
                float down = Mathf.Clamp((sole.position.y - _standingAnkleHeight + .008f) * 2650f + sole.velocity.y * 95f, 0f, 220f) * drive;
                sole.AddForce(Vector3.down * down);
                _torso.Body.AddForce(Vector3.up * down);
            }
        }

        private void ApplyLiftRollControl(bool supported)
        {
            Rigidbody hips = _torso.Body;
            Vector3 up = hips.rotation * Vector3.up;
            float bank = Mathf.Atan2(-up.x, up.y);
            // Act before impact as well so the first supporting foot does not inherit a sideways fall.
            float desiredRate = Mathf.Clamp(-bank * (supported ? 12f : 8f), -1.8f, 1.8f);
            float torque = (desiredRate - hips.angularVelocity.z) * (supported ? 85f : 38f);
            hips.AddTorque(Vector3.forward * Mathf.Clamp(torque, -130f, 130f));
        }

        private Vector3 LiftSupportCenter()
        {
            return 0.5f * (_leftFoot.LiftPlant.Value.position + _rightFoot.LiftPlant.Value.position);
        }

        private Vector3 LiftPelvisOverSupport()
        {
            Vector3 neutralCenter = 0.5f * (_leftFoot.InitialPosition + _rightFoot.InitialPosition);
            return LiftSupportCenter() + _torso.InitialPosition - neutralCenter;
        }

        private void ApplyLiftStanceBalance()
        {
            Rigidbody hips = _torso.Body;
            Vector3 offset = Vector3.ProjectOnPlane(LiftPelvisOverSupport() - hips.position, Vector3.up);
            Vector3 velocity = Vector3.ProjectOnPlane(hips.velocity, Vector3.up);
            Vector3 force = Vector3.ClampMagnitude(offset * 900f - velocity * 300f, 120f);
            hips.AddForce(force);
            int contacts = (_leftFoot.Contacts.HasContact ? 1 : 0) + (_rightFoot.Contacts.HasContact ? 1 : 0);
            if (_leftFoot.Contacts.HasContact)
                _leftFoot.Body.AddForce(-force / contacts);
            if (_rightFoot.Contacts.HasContact)
                _rightFoot.Body.AddForce(-force / contacts);
        }

        private void SampleLiftBodies()
        {
            // The isolated scene is stepped explicitly; sample the authoritative physics poses here.
            // Its engine interpolation clock is not the clock used by this accumulator.
            foreach (Segment segment in _segments)
            {
                segment.Previous = segment.Latest;
                segment.Latest = new Pose(segment.Body.position, segment.Body.rotation);
            }
        }

        private static void CaptureLiftPlant(Segment foot, FootContact contact)
        {
            if (contact.HasContact && !foot.LiftPlant.HasValue)
                foot.LiftPlant = new Pose(foot.Body.position, foot.RigRotation);
        }

        private void UpdateLegDrive(float strength)
        {
            if (Mathf.Approximately(_previousDrive, strength))
                return;
            _previousDrive = strength;
            var drive = new JointDrive
            {
                // The captured desktop pose may be a stride. Allow contact forces to
                // bend it back into a standing base instead of driving that stride into the floor.
                positionSpring = Mathf.Lerp(35f, IsMouse && _released ? 200f : 900f, strength),
                positionDamper = Mathf.Lerp(7f, IsMouse && _released ? 27f : 45f, strength),
                maximumForce = Mathf.Lerp(70f, IsMouse && _released ? 155f : 600f, strength)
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
                    Quaternion.Angle(_torso.Body.rotation, _torso.InitialRotation) < 15f &&
                    (!IsMouse || _torso.Body.angularVelocity.sqrMagnitude < 1f);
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
            _hasPresentedRoot = false;
            Array.Clear(_hasPresentedLeg, 0, _hasPresentedLeg.Length);
            _leftIkTarget = _rightIkTarget = null;
            _leftIkWeight = _rightIkWeight = 0f;
            if (_scenario == Scenario.Lift)
            {
                PresentLift();
                return;
            }

            _presentationAlpha = Mathf.Clamp01(_accumulator / StepSeconds);
            Pose computed = Current.RootPose;
            _presentedRoot = new Pose(_origin + computed.position, computed.rotation);
            _hasPresentedRoot = true;
            for (int i = 0; i < _legs.Length; i++)
            {
                Segment segment = _legs[i];
                if (Current.TryGetJoint(segment.Bone, out JointState state))
                    _presentedLegs[i] = new Pose(_origin + computed.position + computed.rotation * state.LocalPose.position,
                        computed.rotation * state.LocalPose.rotation * segment.RigRotation);
                _hasPresentedLeg[i] = Current.TryGetJoint(segment.Bone, out _);
            }

            float leftError = CaptureFootIk(_leftFoot, 0);
            float rightError = CaptureFootIk(_rightFoot, 1);
            float compression = _touchdownHeight.HasValue
                ? Mathf.Clamp01((_touchdownHeight.Value - _torso.Body.position.y) / 0.14f) : 0f;
            _presentationCompression = compression;

            _poseMeasurements?.Invoke(new JObject
            {
                ["bodyVersion"] = Current.Version, ["time"] = Current.Timestamp,
                ["leftPinned"] = _leftFoot.Pin != null, ["rightPinned"] = _rightFoot.Pin != null,
                ["leftAnkleErrorM"] = leftError, ["rightAnkleErrorM"] = rightError, ["compression"] = compression
            }.ToString(Newtonsoft.Json.Formatting.None));
        }

        public void PresentDesktop(float fixedRemainder, bool sourceOwnsLimbs)
        {
            if (Current == null) return;
            _hasPresentedRoot = false;
            Array.Clear(_hasPresentedLeg, 0, _hasPresentedLeg.Length);
            _leftIkTarget = _rightIkTarget = null;
            _leftIkWeight = _rightIkWeight = 0f;
            float alpha = Mathf.Clamp01(fixedRemainder / Time.fixedDeltaTime);
            _presentationAlpha = alpha;
            Pose pelvis = _torso.Interpolated(alpha);
            Quaternion delta = pelvis.rotation * Quaternion.Inverse(_torso.InitialRotation);
            _presentedRoot = new Pose(_origin + pelvis.position - delta * _torso.InitialPosition,
                delta * _rootRotation);
            _hasPresentedRoot = true;
            if (sourceOwnsLimbs) return;
            for (int i = 0; i < _legs.Length; i++)
            {
                Segment segment = _legs[i];
                Pose pose = segment.Interpolated(alpha);
                _presentedLegs[i] = new Pose(_origin + pose.position, pose.rotation * segment.RigRotation);
                _hasPresentedLeg[i] = true;
            }
        }

        private void PresentLift()
        {
            _hasPresentedRoot = false;
            Array.Clear(_hasPresentedLeg, 0, _hasPresentedLeg.Length);
            _leftIkTarget = _rightIkTarget = null;
            _leftIkWeight = _rightIkWeight = 0f;
            float alpha = Mathf.Clamp01(_accumulator / StepSeconds);
            double now = Time.realtimeSinceStartupAsDouble;
            float dt = Mathf.Clamp((float)(now - _lastLiftPresentation), 0.001f, 0.05f);
            _lastLiftPresentation = now;

            Pose pelvis = _torso.Interpolated(alpha);
            bool planted = _leftFoot.LiftPlant.HasValue || _rightFoot.LiftPlant.HasValue;
            bool bothPlanted = _leftFoot.LiftPlant.HasValue && _rightFoot.LiftPlant.HasValue;
            _liftPlantWeight = Mathf.SmoothDamp(_liftPlantWeight, bothPlanted ? 1f : 0f,
                ref _liftPlantVelocity, 0.13f, Mathf.Infinity, dt);
            _liftIkWeight = Mathf.SmoothDamp(_liftIkWeight, planted && !_recovered ? 1f : 0f,
                ref _liftIkVelocity, _recovered ? 0.20f : 0.065f, Mathf.Infinity, dt);
            float compression = _touchdownHeight.HasValue && !_recovered
                ? Mathf.Clamp01((_touchdownHeight.Value - pelvis.position.y) / 0.115f) : 0f;
            _presentationCompression = compression;
            _liftCompression = Mathf.SmoothDamp(_liftCompression, compression, ref _liftCompressionVelocity,
                0.085f, Mathf.Infinity, dt);

            Quaternion physicalRotation = pelvis.rotation * Quaternion.Inverse(_torso.InitialRotation) * _rootRotation;
            // Keep the standing reference over the planted feet as the additional IK weight fades.
            Quaternion rootRotation = Quaternion.Slerp(physicalRotation, _rootRotation, _liftPlantWeight);
            Quaternion alignment = rootRotation * Quaternion.Inverse(physicalRotation);
            Vector3 presentedPelvis = pelvis.position;
            if (bothPlanted)
            {
                Vector3 centered = LiftPelvisOverSupport();
                centered.y = pelvis.position.y;
                presentedPelvis = Vector3.Lerp(pelvis.position, centered, _liftPlantWeight);
            }
            Vector3 forward = Vector3.ProjectOnPlane(_rootRotation * Vector3.forward, Vector3.up).normalized;
            // Let the hips sit back as they descend, with no lateral offset from the cushioning pose.
            presentedPelvis -= forward * (0.085f * _liftCompression * _liftPlantWeight);
            Vector3 rootPosition = _origin + presentedPelvis -
                rootRotation * Quaternion.Inverse(_rootRotation) * _torso.InitialPosition;
            _presentedRoot = new Pose(rootPosition, rootRotation);
            _hasPresentedRoot = true;

            for (int i = 0; i < _legs.Length; i++)
            {
                Segment segment = _legs[i];
                Pose pose = segment.Interpolated(alpha);
                _presentedLegs[i] = new Pose(
                    _origin + presentedPelvis + alignment * (pose.position - pelvis.position),
                    alignment * pose.rotation * segment.RigRotation);
                _hasPresentedLeg[i] = true;
            }

            float leftError = CaptureLiftFootIk(_leftFoot, 0);
            float rightError = CaptureLiftFootIk(_rightFoot, 1);

            _poseMeasurements?.Invoke(new JObject
            {
                ["bodyVersion"] = Current.Version, ["time"] = Current.Timestamp,
                ["leftPinned"] = _leftFoot.LiftPlant.HasValue, ["rightPinned"] = _rightFoot.LiftPlant.HasValue,
                ["leftAnkleErrorM"] = leftError, ["rightAnkleErrorM"] = rightError, ["compression"] = _liftCompression
            }.ToString(Newtonsoft.Json.Formatting.None));
        }

        public void WritePose(PoseFrame frame)
        {
            if (frame == null || Current == null) return;
            WriteRootPose(frame);
            for (int i = 0; i < _legs.Length; i++)
            {
                Segment segment = _legs[i];
                if (_hasPresentedLeg[i] && TryMapHumanoidBone(segment.Bone, out _))
                    frame.SetWorldPose(segment.BoneTransform, _presentedLegs[i].position, _presentedLegs[i].rotation);
            }

            frame.AddWorldRotation(HumanBodyBones.Chest, _root.right,
                (_scenario == Scenario.Lift ? 10f : 7f) * _presentationCompression);
            frame.AddWorldRotation(HumanBodyBones.LeftUpperArm, _root.forward,
                5f * _presentationCompression);
            frame.AddWorldRotation(HumanBodyBones.RightUpperArm, _root.forward,
                -5f * _presentationCompression);
            Vector3 forward = Vector3.ProjectOnPlane(_rootRotation * Vector3.forward, Vector3.up).normalized;
            if (_leftIkTarget.HasValue)
                frame.SolveLeg(0, _leftIkTarget.Value.position, forward, _leftIkWeight,
                    _leftIkTarget.Value.rotation);
            if (_rightIkTarget.HasValue)
                frame.SolveLeg(1, _rightIkTarget.Value.position, forward, _rightIkWeight,
                    _rightIkTarget.Value.rotation);
        }

        public void WriteRootPose(PoseFrame frame)
        {
            if (frame != null && _hasPresentedRoot)
                frame.SetRootPose(_presentedRoot.position, _presentedRoot.rotation);
        }

        private float CaptureFootIk(Segment foot, int side)
        {
            if (foot.Pin == null) return 0f;
            Vector3 ankle = foot.Pin.connectedAnchor - foot.Body.rotation * foot.Pin.anchor;
            if (side == 0) { _leftIkTarget = new Pose(_origin + ankle, foot.BoneTransform.rotation); _leftIkWeight = 1f; }
            else { _rightIkTarget = new Pose(_origin + ankle, foot.BoneTransform.rotation); _rightIkWeight = 1f; }
            return Vector3.Distance(foot.BoneTransform.position, _origin + ankle);
        }

        private float CaptureLiftFootIk(Segment foot, int side)
        {
            if (!foot.LiftPlant.HasValue || _liftIkWeight < 0.001f) return 0f;
            Pose plant = foot.LiftPlant.Value;
            Pose target = new Pose(_origin + plant.position,
                Quaternion.Slerp(foot.BoneTransform.rotation, plant.rotation, _liftIkWeight));
            if (side == 0) { _leftIkTarget = target; _leftIkWeight = _liftIkWeight; }
            else { _rightIkTarget = target; _rightIkWeight = _liftIkWeight; }
            return Vector3.Distance(foot.BoneTransform.position, target.position);
        }

        private static bool TryMapHumanoidBone(CanonicalBone bone, out HumanBodyBones id)
        {
            switch (bone)
            {
                case CanonicalBone.UpperLegLeft: id = HumanBodyBones.LeftUpperLeg; return true;
                case CanonicalBone.LowerLegLeft: id = HumanBodyBones.LeftLowerLeg; return true;
                case CanonicalBone.FootLeft: id = HumanBodyBones.LeftFoot; return true;
                case CanonicalBone.UpperLegRight: id = HumanBodyBones.RightUpperLeg; return true;
                case CanonicalBone.LowerLegRight: id = HumanBodyBones.RightLowerLeg; return true;
                case CanonicalBone.FootRight: id = HumanBodyBones.RightFoot; return true;
                default: id = HumanBodyBones.LastBone; return false;
            }
        }

        private float ApplyLiftFootIk(M0TwoBoneLeg ik, Segment foot, Vector3 forward)
        {
            if (!foot.LiftPlant.HasValue || _liftIkWeight < 0.001f)
                return 0f;
            Pose plant = foot.LiftPlant.Value;
            Quaternion rotation = Quaternion.Slerp(foot.BoneTransform.rotation, plant.rotation, _liftIkWeight);
            return ik.Solve(_origin + plant.position, forward, _liftIkWeight, rotation);
        }

        private float ApplyFootIk(M0TwoBoneLeg ik, Segment foot)
        {
            if (foot.Pin == null)
                return 0f;
            Vector3 ankle = foot.Pin.connectedAnchor - foot.Body.rotation * foot.Pin.anchor;
            return ik.Solve(_origin + ankle, _rootRotation * Vector3.forward, 1f);
        }

        public void Dispose()
        {
            if (_scene.IsValid() && _scene.isLoaded)
                SceneManager.UnloadSceneAsync(_scene);
        }

        private static Pose RigPose(Transform bone, HumanBodyBones key, PoseFrame reference)
        {
            if (reference == null) return new Pose(bone.position, bone.rotation);
            Matrix4x4 world = reference.WorldMatrix(key);
            return new Pose(world.GetColumn(3), world.rotation);
        }

        private Segment MakeLeg(Animator animator, CanonicalBone bone, HumanBodyBones start,
            HumanBodyBones end, float mass, float radius, Segment parent, PoseFrame reference)
        {
            Transform transform = animator.GetBoneTransform(start);
            Pose from = RigPose(transform, start, reference);
            Vector3 to = RigPose(animator.GetBoneTransform(end), end, reference).position;
            Segment segment = MakeSegment(bone, transform, from, to - from.position, mass, radius);
            Join(segment, parent);
            return segment;
        }

        private Segment MakeSegment(CanonicalBone bone, Transform transform, Pose rigPose, Vector3 span, float mass, float radius)
        {
            Segment segment = NewSegment(bone, transform, rigPose, mass);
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

        private Segment MakeFoot(Transform transform, Pose rigPose, CanonicalBone bone, Segment parent, Collider ground, float ankleHeight)
        {
            Segment foot = NewSegment(bone, transform, rigPose, 1.5f);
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

        private Segment NewSegment(CanonicalBone bone, Transform transform, Pose rigPose, float mass)
        {
            GameObject go = NewObject(bone.ToString());
            go.transform.position = rigPose.position - _origin;
            Rigidbody body = go.AddComponent<Rigidbody>();
            body.mass = mass;
            body.drag = 0.25f;
            body.angularDrag = 1.4f;
            body.sleepThreshold = 0f;
            body.maxAngularVelocity = 10f;
            body.solverIterations = 12;
            body.solverVelocityIterations = 6;
            return new Segment(bone, transform, body, rigPose.rotation);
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
            public ConfigurableJoint Pin;
            public M0FootContacts Contacts;
            public Pose Previous;
            public Pose Latest;
            public Pose? LiftPlant;

            public Pose Interpolated(float alpha)
            {
                return new Pose(Vector3.Lerp(Previous.position, Latest.position, alpha),
                    Quaternion.Slerp(Previous.rotation, Latest.rotation, alpha));
            }

            public Segment(CanonicalBone bone, Transform boneTransform, Rigidbody body, Quaternion rigRotation)
            {
                Bone = bone;
                BoneTransform = boneTransform;
                Body = body;
                InitialPosition = body.position;
                InitialRotation = body.rotation;
                RigRotation = rigRotation;
                Previous = Latest = new Pose(body.position, body.rotation);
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

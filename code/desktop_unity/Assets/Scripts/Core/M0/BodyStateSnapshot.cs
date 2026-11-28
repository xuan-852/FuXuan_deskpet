using System.Collections.Generic;
using UnityEngine;

namespace FuXuanPet.Core.M0
{
    public enum CanonicalBone
    {
        Root, Hips, Spine, Chest, Neck, Head, EyeLeft, EyeRight,
        UpperArmLeft, LowerArmLeft, HandLeft, UpperArmRight, LowerArmRight, HandRight,
        UpperLegLeft, LowerLegLeft, FootLeft, UpperLegRight, LowerLegRight, FootRight
    }

    public readonly struct GrabConstraint
    {
        public long Id { get; }
        public CanonicalBone Bone { get; }
        public Vector3 LocalAnchor { get; }
        public StagePoint Target { get; }

        public GrabConstraint(long id, CanonicalBone bone, Vector3 localAnchor, StagePoint target)
        {
            Id = id;
            Bone = bone;
            LocalAnchor = localAnchor;
            Target = target;
        }
    }

    public readonly struct FootContact
    {
        public bool HasContact { get; }
        public float LoadRatio { get; }
        public Vector3 Point { get; }
        public float SlipSpeed { get; }

        public FootContact(bool hasContact, float loadRatio, Vector3 point, float slipSpeed)
        {
            HasContact = hasContact;
            LoadRatio = hasContact ? Mathf.Clamp01(loadRatio) : 0f;
            Point = point;
            SlipSpeed = slipSpeed;
        }
    }

    public readonly struct JointState
    {
        public Pose LocalPose { get; }
        public Vector3 LocalAngularVelocity { get; }

        public JointState(Pose localPose, Vector3 localAngularVelocity)
        {
            LocalPose = localPose;
            LocalAngularVelocity = localAngularVelocity;
        }
    }

    public sealed class BodyStateSnapshot
    {
        public long Version { get; }
        public double Timestamp { get; }
        public int SpaceVersion { get; }
        public Pose RootPose { get; }
        public Vector3 LinearVelocity { get; }
        public Vector3 AngularVelocity { get; }
        public Vector3 CenterOfMass { get; }
        public FootContact LeftFoot { get; }
        public FootContact RightFoot { get; }
        public GrabConstraint? ActiveGrab { get; }

        private readonly Dictionary<CanonicalBone, JointState> _joints;

        internal BodyStateSnapshot(long version, double timestamp, int spaceVersion, Pose rootPose,
            Vector3 linearVelocity, Vector3 angularVelocity, Vector3 centerOfMass,
            FootContact leftFoot, FootContact rightFoot, GrabConstraint? activeGrab,
            Dictionary<CanonicalBone, JointState> joints)
        {
            Version = version;
            Timestamp = timestamp;
            SpaceVersion = spaceVersion;
            RootPose = rootPose;
            LinearVelocity = linearVelocity;
            AngularVelocity = angularVelocity;
            CenterOfMass = centerOfMass;
            LeftFoot = leftFoot;
            RightFoot = rightFoot;
            ActiveGrab = activeGrab;
            _joints = new Dictionary<CanonicalBone, JointState>(joints);
        }

        public bool TryGetJoint(CanonicalBone bone, out JointState state)
        {
            return _joints.TryGetValue(bone, out state);
        }
    }
}

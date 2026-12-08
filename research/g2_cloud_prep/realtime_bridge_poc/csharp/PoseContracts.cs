// Pure-C# mirror of Unity's IPoseSource -> PoseFrame -> BodyPoseCommit contracts
// for isolated cross-process verification without launching Unity Editor.
using System;
using System.Collections.Generic;

namespace FuXuan.RealtimeBridgePoc
{
    public enum HumanBodyBones
    {
        Hips = 0,
        LeftUpperLeg = 1,
        RightUpperLeg = 2,
        LeftLowerLeg = 3,
        RightLowerLeg = 4,
        LeftFoot = 5,
        RightFoot = 6,
        Spine = 7,
        Chest = 8,
        UpperChest = 9,
        Neck = 10,
        Head = 11,
        LeftShoulder = 12,
        RightShoulder = 13,
        LeftUpperArm = 14,
        RightUpperArm = 15,
        LeftLowerArm = 16,
        RightLowerArm = 17,
        LeftHand = 18,
        RightHand = 19,
        LeftToes = 20,
        RightToes = 21,
        LastBone = 22
    }

    public readonly struct Vec3
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public static readonly Vec3 Zero = new Vec3(0f, 0f, 0f);

        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Vec3 Lerp(Vec3 a, Vec3 b, float t)
        {
            float c = Clamp01(t);
            return new Vec3(a.X + (b.X - a.X) * c, a.Y + (b.Y - a.Y) * c, a.Z + (b.Z - a.Z) * c);
        }

        public static float Distance(Vec3 a, Vec3 b)
        {
            float dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }

    public readonly struct Quat
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float W;

        public static readonly Quat Identity = new Quat(0f, 0f, 0f, 1f);

        public Quat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public static Quat Normalize(Quat q)
        {
            double n = Math.Sqrt((double)q.X * q.X + (double)q.Y * q.Y + (double)q.Z * q.Z + (double)q.W * q.W);
            if (n < 1e-12) return Identity;
            float inv = (float)(1.0 / n);
            return new Quat(q.X * inv, q.Y * inv, q.Z * inv, q.W * inv);
        }

        public static Quat FromEulerXyzRad(float rx, float ry, float rz)
        {
            // Intrinsic XYZ / MuJoCo sequential hinge x -> y -> z composition: qx * qy * qz
            float hx = rx * 0.5f, hy = ry * 0.5f, hz = rz * 0.5f;
            float cx = (float)Math.Cos(hx), sx = (float)Math.Sin(hx);
            float cy = (float)Math.Cos(hy), sy = (float)Math.Sin(hy);
            float cz = (float)Math.Cos(hz), sz = (float)Math.Sin(hz);
            // q = qx * qy * qz
            float w = cx * cy * cz - sx * sy * sz;
            float x = sx * cy * cz + cx * sy * sz;
            float y = cx * sy * cz - sx * cy * sz;
            float z = cx * cy * sz + sx * sy * cz;
            return Normalize(new Quat(x, y, z, w));
        }

        public static Quat Slerp(Quat a, Quat b, float t)
        {
            float c = t < 0f ? 0f : (t > 1f ? 1f : t);
            double dot = (double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z + (double)a.W * b.W;
            float bx = b.X, by = b.Y, bz = b.Z, bw = b.W;
            if (dot < 0.0)
            {
                dot = -dot;
                bx = -bx; by = -by; bz = -bz; bw = -bw;
            }
            if (dot > 0.9995)
            {
                return Normalize(new Quat(
                    a.X + (bx - a.X) * c,
                    a.Y + (by - a.Y) * c,
                    a.Z + (bz - a.Z) * c,
                    a.W + (bw - a.W) * c));
            }
            double theta = Math.Acos(dot);
            double sinTheta = Math.Sin(theta);
            double w0 = Math.Sin((1.0 - c) * theta) / sinTheta;
            double w1 = Math.Sin(c * theta) / sinTheta;
            return Normalize(new Quat(
                (float)(a.X * w0 + bx * w1),
                (float)(a.Y * w0 + by * w1),
                (float)(a.Z * w0 + bz * w1),
                (float)(a.W * w0 + bw * w1)));
        }

        public static float AngleDegrees(Quat a, Quat b)
        {
            double dot = Math.Abs((double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z + (double)a.W * b.W);
            if (dot > 1.0) dot = 1.0;
            return (float)(2.0 * Math.Acos(dot) * (180.0 / Math.PI));
        }
    }

    public interface IPoseSource
    {
        void WritePose(PoseFrame frame);
    }

    public interface IPoseLayer
    {
        int Order { get; }
        void ApplyPose(PoseFrame frame);
    }

    public sealed class PoseFrame
    {
        public const int BoneCount = (int)HumanBodyBones.LastBone;

        private readonly Quat[] _rotations = new Quat[BoneCount];
        private readonly Quat[] _restRotations = new Quat[BoneCount];

        public bool HasRootPose { get; private set; }
        public Vec3 RootWorldPosition { get; private set; }
        public Quat RootWorldRotation { get; private set; } = Quat.Identity;
        public float LeftFootContact { get; set; }
        public float RightFootContact { get; set; }
        public float LeftPalmContact { get; set; }

        public PoseFrame()
        {
            for (int i = 0; i < BoneCount; i++)
            {
                _rotations[i] = Quat.Identity;
                _restRotations[i] = Quat.Identity;
            }
        }

        public Quat GetRotation(HumanBodyBones bone) => _rotations[(int)bone];

        public void SetRotation(HumanBodyBones bone, Quat rotation)
        {
            int idx = (int)bone;
            if (idx >= 0 && idx < BoneCount) _rotations[idx] = rotation;
        }

        public void SetRootPose(Vec3 worldPosition, Quat worldRotation)
        {
            HasRootPose = true;
            RootWorldPosition = worldPosition;
            RootWorldRotation = worldRotation;
        }

        public void CaptureRestPose()
        {
            for (int i = 0; i < BoneCount; i++) _rotations[i] = _restRotations[i];
            HasRootPose = false;
            RootWorldPosition = Vec3.Zero;
            RootWorldRotation = Quat.Identity;
            LeftFootContact = RightFootContact = LeftPalmContact = 0f;
        }

        public void CopyFrom(PoseFrame other)
        {
            Array.Copy(other._rotations, _rotations, BoneCount);
            HasRootPose = other.HasRootPose;
            RootWorldPosition = other.RootWorldPosition;
            RootWorldRotation = other.RootWorldRotation;
            LeftFootContact = other.LeftFootContact;
            RightFootContact = other.RightFootContact;
            LeftPalmContact = other.LeftPalmContact;
        }

        public void BlendLocalPoseFrom(PoseFrame target, float weight)
        {
            float w = weight < 0f ? 0f : (weight > 1f ? 1f : weight);
            if (w <= 0f) return;
            for (int i = 0; i < BoneCount; i++)
                _rotations[i] = Quat.Slerp(_rotations[i], target._rotations[i], w);
            if (HasRootPose && target.HasRootPose)
            {
                RootWorldPosition = Vec3.Lerp(RootWorldPosition, target.RootWorldPosition, w);
                RootWorldRotation = Quat.Slerp(RootWorldRotation, target.RootWorldRotation, w);
            }
            LeftFootContact += (target.LeftFootContact - LeftFootContact) * w;
            RightFootContact += (target.RightFootContact - RightFootContact) * w;
            LeftPalmContact += (target.LeftPalmContact - LeftPalmContact) * w;
        }
    }

    /// <summary>Mirrors Unity BodyPoseCommit single-sink commit discipline.</summary>
    public sealed class BodyPoseCommit
    {
        public PoseFrame Frame { get; } = new PoseFrame();
        public PoseFrame CommittedSnapshot { get; } = new PoseFrame();
        public IPoseSource? Source { get; set; }
        public long CommittedCount { get; private set; }
        private readonly List<IPoseLayer> _layers = new List<IPoseLayer>();

        public void RegisterLayer(IPoseLayer layer)
        {
            if (!_layers.Contains(layer))
            {
                _layers.Add(layer);
                _layers.Sort((a, b) => a.Order.CompareTo(b.Order));
            }
        }

        public void CommitPreparedFrame(IPoseSource? source = null)
        {
            Frame.CaptureRestPose();
            (source ?? Source)?.WritePose(Frame);
            for (int i = 0; i < _layers.Count; i++)
                _layers[i].ApplyPose(Frame);
            CommittedSnapshot.CopyFrom(Frame);
            CommittedCount++;
        }
    }
}

using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    [Flags]
    public enum MotionKind
    {
        Idle = 1, Walk = 2, Left = 4, Right = 8, Start = 16, Stop = 32
    }

    public sealed class MotionDatabase
    {
        public const int Fps = 60;
        public const int TrajectoryDimensions = 12;
        public const int Dimensions = 28;
        public int Count { get; }
        public HumanBodyBones[] Bones { get; }
        public int[] Next { get; }
        public MotionKind[] Kind { get; }
        public byte[] Contacts { get; }
        public Vector3[] Hips { get; }
        public Vector3[] RootMotion { get; }
        private readonly float[] _mean;
        private readonly float[] _scale;
        private readonly float[] _features;
        private readonly Quaternion[] _rotations;
        private readonly Node[] _nodes;

        private struct Node
        {
            public int Row;
            public int Left;
            public int Right;
            public int Axis;
            public MotionKind Mask;
        }

        private MotionDatabase(BinaryReader input)
        {
            if (input.ReadUInt32() != 0x4432344d || input.ReadInt32() != 1 || input.ReadInt32() != Fps)
                throw new InvalidDataException("Unknown M4.2 data format.");
            Count = input.ReadInt32();
            int channels = input.ReadInt32();
            if (Count <= 0 || Count > 300000 || channels <= 0 || channels >= (int)HumanBodyBones.LastBone ||
                input.ReadInt32() != Dimensions)
                throw new InvalidDataException("Invalid motion database shape.");
            Bones = new HumanBodyBones[channels];
            var unique = new System.Collections.Generic.HashSet<HumanBodyBones>();
            for (int i = 0; i < channels; i++)
            {
                int size = input.ReadUInt16();
                var name = Encoding.ASCII.GetString(input.ReadBytes(size));
                if (!Enum.TryParse(name, out HumanBodyBones joint) || !Supports(joint) || !unique.Add(joint))
                    throw new InvalidDataException($"Invalid pose channel {name}");
                Bones[i] = joint;
            }
            if (!unique.Contains(HumanBodyBones.Hips))
                throw new InvalidDataException("The motion asset has no pelvis channel.");
            _mean = Floats(input, Dimensions);
            _scale = Floats(input, Dimensions);
            Next = new int[Count];
            Kind = new MotionKind[Count];
            for (int i = 0; i < Count; i++) Next[i] = input.ReadInt32();
            for (int i = 0; i < Count; i++) Kind[i] = (MotionKind)input.ReadInt32();
            Contacts = input.ReadBytes(Count);
            if (Contacts.Length != Count || Kind[0] != MotionKind.Idle)
                throw new InvalidDataException("Missing idle seed or contact labels.");
            _features = Floats(input, Count * Dimensions);
            _rotations = new Quaternion[Count * channels];
            for (int i = 0; i < _rotations.Length; i++)
                _rotations[i] = new Quaternion(input.ReadSingle(), input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            Hips = Vectors(input);
            RootMotion = Vectors(input);
            _nodes = new Node[Count];
            for (int i = 0; i < Count; i++)
            {
                int row = input.ReadInt32();
                int left = input.ReadInt32();
                int right = input.ReadInt32();
                int axis = input.ReadInt32();
                var mask = (MotionKind)input.ReadInt32();
                if ((uint)Next[i] >= Count || (uint)row >= Count || (uint)axis >= Dimensions ||
                    !ValidChild(i, left) || !ValidChild(i, right))
                    throw new InvalidDataException($"Invalid search node {i}");
                _nodes[i] = new Node { Row = row, Left = left, Right = right, Axis = axis, Mask = mask };
            }
            if (input.BaseStream.Position != input.BaseStream.Length)
                throw new InvalidDataException("Unexpected data at end of motion asset.");
        }

        public static MotionDatabase Load(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var input = new BinaryReader(stream);
            return new MotionDatabase(input);
        }

        private bool ValidChild(int node, int child) => child == -1 || (child > node && child < Count);

        private static bool Supports(HumanBodyBones joint)
        {
            return joint >= 0 && joint < HumanBodyBones.LastBone &&
                   joint != HumanBodyBones.Jaw && joint != HumanBodyBones.LeftEye && joint != HumanBodyBones.RightEye &&
                   joint != HumanBodyBones.UpperChest;
        }

        private static float[] Floats(BinaryReader input, int count)
        {
            var data = new float[count];
            for (int i = 0; i < count; i++) data[i] = input.ReadSingle();
            return data;
        }

        private Vector3[] Vectors(BinaryReader input)
        {
            var data = new Vector3[Count];
            for (int i = 0; i < Count; i++)
                data[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            return data;
        }

        public Quaternion Rotation(int row, int channel) => _rotations[row * Bones.Length + channel];

        public void WriteQuery(int pose, float[] trajectory, float[] destination)
        {
            for (int axis = 0; axis < TrajectoryDimensions; axis++)
                destination[axis] = (trajectory[axis] - _mean[axis]) * _scale[axis];
            Array.Copy(_features, pose * Dimensions + TrajectoryDimensions, destination, TrajectoryDimensions,
                Dimensions - TrajectoryDimensions);
        }

        public float Cost(int row, float[] query, float[] weights)
        {
            int offset = row * Dimensions;
            float distance = 0f;
            for (int i = 0; i < Dimensions; i++)
            {
                float d = query[i] - _features[offset + i];
                distance += d * d * weights[i];
            }
            return distance;
        }

        // Opt-in for slow, sustained courtyard approaches. A search that keeps
        // re-entering the last few frames of a self-terminating walk restarts the
        // same inertial blend indefinitely. Do not alter contact labels or Next.
        private bool[] _shortWalkTail;
        internal void RequireWalkContinuation(int frames)
        {
            if (frames <= 0 || frames > Fps) throw new ArgumentOutOfRangeException(nameof(frames));
            _shortWalkTail = new bool[Count];
            for (int row = 0; row < Count; row++)
            {
                if (Kind[row] != MotionKind.Walk) continue;
                int at = row;
                for (int i = 0; i < frames; i++)
                {
                    int next = Next[at];
                    if (next == at || Kind[next] != MotionKind.Walk)
                    {
                        _shortWalkTail[row] = true;
                        break;
                    }
                    at = next;
                }
            }
        }

        public int Find(float[] query, float[] weights, MotionKind accepted, int budget)
        {
            int best = -1;
            float cost = float.PositiveInfinity;
            Visit(0, query, weights, accepted, ref budget, ref best, ref cost);
            return best;
        }

        private void Visit(int at, float[] query, float[] weights, MotionKind accepted, ref int budget,
            ref int best, ref float bestCost)
        {
            if (at < 0 || budget == 0) return;
            Node node = _nodes[at];
            if ((node.Mask & accepted) == 0) return;
            budget--;
            if ((Kind[node.Row] & accepted) != 0 && !(_shortWalkTail?[node.Row] ?? false))
            {
                float cost = Cost(node.Row, query, weights);
                if (cost < bestCost || (cost == bestCost && node.Row < best))
                {
                    bestCost = cost;
                    best = node.Row;
                }
            }
            float d = query[node.Axis] - _features[node.Row * Dimensions + node.Axis];
            int near = d < 0 ? node.Left : node.Right;
            int far = d < 0 ? node.Right : node.Left;
            Visit(near, query, weights, accepted, ref budget, ref best, ref bestCost);
            if (d * d * weights[node.Axis] <= bestCost)
                Visit(far, query, weights, accepted, ref budget, ref best, ref bestCost);
        }
    }
}

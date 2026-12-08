// Zero-alloc lock-free Windows MemoryMappedFile double-buffer + seqlock pose reader.
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace FuXuan.RealtimeBridgePoc
{
    public enum ShmReadResult
    {
        Disconnected = 0,
        InvalidHeader = 1,
        SchemaMismatch = 2,
        NoData = 3,
        TornRead = 4,
        Ok = 5
    }

    public sealed class PoseSampleBuffer
    {
        public ulong FrameSeq;
        public ulong ControlEpoch;
        public double SimTimeSeconds;
        public long PublishQpc;
        public uint PhysicsStep;
        public uint PolicyStep;
        public uint StatusFlags;
        public uint JointCount;
        public Vec3 RootPosMuJoCo;
        public Quat RootQuatMuJoCo;
        public Vec3 ComPosMuJoCo;
        public float LeftFootLoadN;
        public float RightFootLoadN;
        public float LeftPalmLoadN;
        public readonly float[] JointQpos = new float[SharedMemoryPoseReader.MaxJoints];
        public double SampleAgeMs;
        public uint HeaderFlags;
        public uint PublisherPid;
    }

    public sealed class SharedMemoryPoseReader : IDisposable
    {
        public const uint Magic = 0x31505846u; // "FXP1"
        public const ushort ProtocolVersion = 1;
        public const ushort HeaderBytes = 64;
        public const uint SlotBytes = 416;
        public const int TotalBytes = HeaderBytes + 2 * (int)SlotBytes; // 896
        public const int MaxJoints = 72;
        public const int CanonicalJointCount = 69;

        public const uint HdrFlagReady = 1u << 0;
        public const uint HdrFlagStoppedCleanly = 1u << 1;
        public const uint HdrFlagFeetOnly = 1u << 2;

        public const uint SlotFlagValid = 1u << 0;
        public const uint SlotFlagQpOk = 1u << 1;
        public const uint SlotFlagFallen = 1u << 2;
        public const uint SlotFlagFeetOnly = 1u << 3;
        public const uint SlotFlagSafetyOk = 1u << 4;
        public const uint SlotFlagEof = 1u << 5;

        public static readonly ulong CanonicalSchemaHash = ComputeCanonicalSchemaHash();

        private string _mapName;
        private MemoryMappedFile? _mmf;
        private MemoryMappedViewAccessor? _view;
        private readonly byte[] _slotBuf = new byte[SlotBytes];
        private long _qpcFreqHz = QpcFrequency;

        // FXP1 uses the raw Windows counter. Unity Mono's Stopwatch can use a
        // different epoch even when it reports the same tick frequency.
        internal static readonly long QpcFrequency = GetQpcFrequency();

        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceCounter(out long value);

        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceFrequency(out long value);

        private static long GetQpcFrequency()
        {
            if (!QueryPerformanceFrequency(out long value))
                throw new InvalidOperationException("Windows performance counter is unavailable.");
            return value;
        }

        internal static long ReadQpc()
        {
            QueryPerformanceCounter(out long value);
            return value;
        }

        public long TornRetryCount { get; private set; }

        public SharedMemoryPoseReader(string mapName)
        {
            _mapName = mapName;
        }

        public bool IsConnected => _view != null;

        internal void SwitchMap(string mapName)
        {
            Disconnect();
            _mapName=mapName;
        }

        public bool TryConnect()
        {
            if (_view != null) return true;
            try
            {
                _mmf = MemoryMappedFile.OpenExisting(_mapName, MemoryMappedFileRights.Read);
                _view = _mmf.CreateViewAccessor(0, TotalBytes, MemoryMappedFileAccess.Read);
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (IOException)
            {
                Disconnect();
                return false;
            }
        }

        public void Disconnect()
        {
            _view?.Dispose();
            _view = null;
            _mmf?.Dispose();
            _mmf = null;
        }

        public ShmReadResult TryReadLatest(PoseSampleBuffer output)
        {
            if (_view == null && !TryConnect())
                return ShmReadResult.Disconnected;

            var view = _view!;
            uint magic = view.ReadUInt32(0);
            ushort ver = view.ReadUInt16(4);
            ushort hdrBytes = view.ReadUInt16(6);
            uint slotBytes = view.ReadUInt32(8);
            uint jointCount = view.ReadUInt32(12);
            if (magic != Magic || ver != ProtocolVersion || hdrBytes != HeaderBytes || slotBytes != SlotBytes || jointCount > MaxJoints)
                return ShmReadResult.InvalidHeader;

            ulong schemaHash = view.ReadUInt64(48);
            if (schemaHash != CanonicalSchemaHash)
                return ShmReadResult.SchemaMismatch;

            long qpcFreq = view.ReadInt64(40);
            if (qpcFreq > 0) _qpcFreqHz = qpcFreq;

            output.PublisherPid = view.ReadUInt32(20);
            output.HeaderFlags = view.ReadUInt32(56);

            Thread.MemoryBarrier();
            int activeSlot = view.ReadInt32(16);
            if (activeSlot != 0 && activeSlot != 1)
                return ShmReadResult.NoData;

            long offset = HeaderBytes + activeSlot * (long)SlotBytes;

            // Lock-free seqlock verification (max 2 instant retries, zero sleep/blocking).
            for (int attempt = 0; attempt < 2; attempt++)
            {
                ulong seqBegin = view.ReadUInt64(offset);
                Thread.MemoryBarrier();
                if (seqBegin == 0)
                {
                    TornRetryCount++;
                    continue;
                }

                view.ReadArray(offset, _slotBuf, 0, (int)SlotBytes);
                Thread.MemoryBarrier();
                ulong seqEndLive = view.ReadUInt64(offset + 400);
                ulong bufSeqBegin = BitConverter.ToUInt64(_slotBuf, 0);
                ulong bufSeqEnd = BitConverter.ToUInt64(_slotBuf, 400);

                if (bufSeqBegin != seqBegin || bufSeqEnd != seqBegin || seqEndLive != seqBegin)
                {
                    TornRetryCount++;
                    continue;
                }

                output.FrameSeq = BitConverter.ToUInt64(_slotBuf, 8);
                output.ControlEpoch = BitConverter.ToUInt64(_slotBuf, 16);
                output.SimTimeSeconds = BitConverter.ToDouble(_slotBuf, 24);
                output.PublishQpc = BitConverter.ToInt64(_slotBuf, 32);
                output.PhysicsStep = BitConverter.ToUInt32(_slotBuf, 40);
                output.PolicyStep = BitConverter.ToUInt32(_slotBuf, 44);
                output.StatusFlags = BitConverter.ToUInt32(_slotBuf, 48);
                output.JointCount = BitConverter.ToUInt32(_slotBuf, 52);

                output.RootPosMuJoCo = new Vec3(
                    BitConverter.ToSingle(_slotBuf, 56),
                    BitConverter.ToSingle(_slotBuf, 60),
                    BitConverter.ToSingle(_slotBuf, 64));
                // Wire order: (w, x, y, z) -> Quat(x, y, z, w)
                float qw = BitConverter.ToSingle(_slotBuf, 68);
                float qx = BitConverter.ToSingle(_slotBuf, 72);
                float qy = BitConverter.ToSingle(_slotBuf, 76);
                float qz = BitConverter.ToSingle(_slotBuf, 80);
                output.RootQuatMuJoCo = Quat.Normalize(new Quat(qx, qy, qz, qw));

                output.ComPosMuJoCo = new Vec3(
                    BitConverter.ToSingle(_slotBuf, 84),
                    BitConverter.ToSingle(_slotBuf, 88),
                    BitConverter.ToSingle(_slotBuf, 92));
                output.LeftFootLoadN = BitConverter.ToSingle(_slotBuf, 96);
                output.RightFootLoadN = BitConverter.ToSingle(_slotBuf, 100);
                output.LeftPalmLoadN = BitConverter.ToSingle(_slotBuf, 104);

                int n = (int)Math.Min(output.JointCount, (uint)MaxJoints);
                Buffer.BlockCopy(_slotBuf, 108, output.JointQpos, 0, n * sizeof(float));

                output.SampleAgeMs = (ReadQpc() - output.PublishQpc) * 1000.0 / _qpcFreqHz;
                return ShmReadResult.Ok;
            }

            return ShmReadResult.TornRead;
        }

        public void Dispose() => Disconnect();

        private static ulong ComputeCanonicalSchemaHash()
        {
            string[] joints =
            {
                "L_Hip", "L_Knee", "L_Ankle", "L_Toe",
                "R_Hip", "R_Knee", "R_Ankle", "R_Toe",
                "Torso", "Spine", "Chest", "Neck", "Head",
                "L_Thorax", "L_Shoulder", "L_Elbow", "L_Wrist", "L_Hand",
                "R_Thorax", "R_Shoulder", "R_Elbow", "R_Wrist", "R_Hand"
            };
            var sb = new StringBuilder(512);
            bool first = true;
            foreach (string j in joints)
            {
                foreach (char axis in "xyz")
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(j).Append('_').Append(axis);
                }
            }
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
            return BitConverter.ToUInt64(hash, 0);
        }
    }
}

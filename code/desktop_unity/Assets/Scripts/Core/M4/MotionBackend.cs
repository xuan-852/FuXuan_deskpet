using System;
using System.Diagnostics;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Locomotion is the backend root-motion frame (+X desktop left, +Y up,
    // +Z toward the viewer). Stage positions need a separate space mapping.
    public enum MotionSpace { Unknown, Locomotion, Stage }
    public enum MotionSupport { None, Left, Right, Both }
    public enum BackendStatus { Unseeded, Ready, Faulted, Disposed }

    [Flags]
    public enum MotionCapabilities
    {
        None = 0, RootPosition = 1, LinearVelocity = 2, AngularVelocity = 4,
        Support = 8, Stability = 16, Phase = 32, PreciseStop = 64
    }

    // A sample belongs to one source. Null means unknown, including for
    // stationary motion, unsupported feet and physical stability.
    public readonly struct MotionBodyState
    {
        public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
        public readonly double Timestamp;
        public readonly long Sequence;
        public readonly MotionSpace Space;
        public readonly Vector3? RootPosition;     // metres
        public readonly Vector3? LinearVelocity;  // m/s
        public readonly Vector3? AngularVelocity; // rad/s
        public readonly MotionSupport? Support;
        public readonly bool? Stable;
        public readonly LocomotionPhase? Phase;
        public readonly bool IsValid;

        public MotionBodyState(double timestamp, long sequence, MotionSpace space,
            Vector3? rootPosition = null, Vector3? linearVelocity = null, Vector3? angularVelocity = null,
            MotionSupport? support = null, bool? stable = null, LocomotionPhase? phase = null)
        {
            this = default;
            if (!Finite(timestamp) || timestamp < 0 || sequence <= 0 ||
                (space != MotionSpace.Locomotion && space != MotionSpace.Stage) ||
                !ValidVector(rootPosition) || !ValidVector(linearVelocity) || !ValidVector(angularVelocity) ||
                (support.HasValue && (uint)support.Value > (uint)MotionSupport.Both) ||
                (phase.HasValue && (uint)phase.Value > (uint)LocomotionPhase.Settled)) return;

            Timestamp = timestamp;
            Sequence = sequence;
            Space = space;
            RootPosition = rootPosition;
            LinearVelocity = linearVelocity;
            AngularVelocity = angularVelocity;
            Support = support;
            Stable = stable;
            Phase = phase;
            IsValid = true;
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static bool ValidVector(Vector3? v) => !v.HasValue || Finite(v.Value.sqrMagnitude);

        public bool IsFresh(double now, double maxAge) => IsValid && Finite(now) && Finite(maxAge) &&
            now >= Timestamp && now - Timestamp <= maxAge;

        public static Vector3? ReadLocomotionVelocity(IMotionStateSource source, double now)
        {
            MotionBodyState sample = source?.BodyState ?? default;
            return sample.Space == MotionSpace.Locomotion && sample.IsFresh(now, .080)
                ? sample.LinearVelocity : null;
        }
    }

    public interface IMotionStateSource
    {
        MotionBodyState BodyState { get; }
    }

    // Seed starts a new pose handoff. ObserveControl / Submit / Advance retain
    // their existing ownership and step semantics. Read only after Advance.
    public interface IMotionBackend : IActionChunkSource, IMotionStateSource
    {
        MotionCapabilities Capabilities { get; }
        BackendStatus Status { get; }
        LocomotionPhase Phase { get; }
    }
}

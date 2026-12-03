using System;
using UnityEngine;

namespace FuXuanPet.Core.M0
{
    public enum ControlAuthority { Autonomous, UserGrab, UserDirectCall, Recovering }
    // Wire priorities for the future cross-process epoch. Local BodyControl authority stays independent.
    public enum ControlPriority { P0Safety = 0, P1User = 1, P2Approval = 2, P3TaskReport = 3, P4Autonomy = 4 }
    public enum ObservationMode { Glance, TurnHead, TurnBody, Walk }
    public enum BodyCommandResult { Accepted, StaleEpoch, Expired, StaleStage, OutOfOrder, WrongAuthority }

    public readonly struct ControlToken
    {
        public ControlAuthority Authority { get; }
        public long Epoch { get; }

        internal ControlToken(ControlAuthority authority, long epoch)
        {
            Authority = authority;
            Epoch = epoch;
        }
    }

    public readonly struct StagePoint
    {
        public Vector3 Position { get; }
        public int SpaceVersion { get; }

        public StagePoint(Vector3 position, int spaceVersion)
        {
            Position = position;
            SpaceVersion = spaceVersion;
        }
    }

    public readonly struct ObservationProposal
    {
        public StagePoint Target { get; }
        public ObservationMode Mode { get; }
        public double ValidUntil { get; }
        public long ControlEpoch { get; }
        public long ReadStateVersion { get; }

        public ObservationProposal(StagePoint target, ObservationMode mode, double validUntil,
            long controlEpoch, long readStateVersion)
        {
            Target = target;
            Mode = mode;
            ValidUntil = validUntil;
            ControlEpoch = controlEpoch;
            ReadStateVersion = readStateVersion;
        }
    }

    public readonly struct BodyCommand
    {
        public long Sequence { get; }
        public ObservationProposal Observation { get; }

        internal BodyCommand(long sequence, ObservationProposal observation)
        {
            Sequence = sequence;
            Observation = observation;
        }
    }

    // The same instance grants control and checks commands at the body boundary.
    // Use the simulation's monotonic clock for both proposal creation and expiry.
    public sealed class BodyControl
    {
        public ControlToken Current { get; private set; }

        private long _nextSequence;
        private long _lastAcceptedSequence;

        public bool TryTakeControl(ControlAuthority authority)
        {
            if (authority != ControlAuthority.UserGrab && authority != ControlAuthority.UserDirectCall)
                return false;
            if (Current.Authority == authority || Current.Authority == ControlAuthority.UserGrab)
                return false;

            TransitionTo(authority);
            return true;
        }

        public bool TryRelease(ControlToken owner)
        {
            if (owner.Epoch != Current.Epoch || owner.Authority != Current.Authority)
                return false;
            if (owner.Authority != ControlAuthority.UserGrab && owner.Authority != ControlAuthority.UserDirectCall)
                return false;

            TransitionTo(ControlAuthority.Recovering);
            return true;
        }

        public bool TryCompleteRecovery(ControlToken owner)
        {
            if (owner.Epoch != Current.Epoch || owner.Authority != ControlAuthority.Recovering ||
                Current.Authority != ControlAuthority.Recovering)
                return false;

            TransitionTo(ControlAuthority.Autonomous);
            return true;
        }

        public BodyCommand Issue(ObservationProposal proposal)
        {
            // Preserve the epoch captured at evaluation so a late proposal cannot acquire fresh authority.
            return new BodyCommand(++_nextSequence, proposal);
        }

        public BodyCommandResult TryAccept(BodyCommand command, double now, int spaceVersion)
        {
            ObservationProposal observation = command.Observation;
            if (observation.ControlEpoch != Current.Epoch)
                return BodyCommandResult.StaleEpoch;
            if (Current.Authority != ControlAuthority.Autonomous)
                return BodyCommandResult.WrongAuthority;
            if (!(now <= observation.ValidUntil))
                return BodyCommandResult.Expired;
            if (observation.Target.SpaceVersion != spaceVersion)
                return BodyCommandResult.StaleStage;
            if (command.Sequence <= _lastAcceptedSequence)
                return BodyCommandResult.OutOfOrder;

            _lastAcceptedSequence = command.Sequence;
            return BodyCommandResult.Accepted;
        }

        private void TransitionTo(ControlAuthority authority)
        {
            Current = new ControlToken(authority, Current.Epoch + 1);
        }
    }
}

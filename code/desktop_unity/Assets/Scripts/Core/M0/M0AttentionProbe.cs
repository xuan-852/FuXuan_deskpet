using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FuXuanPet.Core.M0
{
    // This fixture publishes its own presentation command state. It does not own a full-body pose.
    internal sealed class M0AttentionProbe
    {
        private const double ObserveAt = 0.35;
        private const double InterruptAt = 1.0;
        private const double ExpiresAt = 2.85;
        private const float TurnDegrees = -65f;

        private readonly BodyControl _control = new BodyControl();
        private readonly M0Trace _trace;
        private readonly bool _interrupt;
        private readonly double _startedAt;
        private Vector2 _startEyes;
        private Vector2 _startHead;
        private ObservationProposal? _proposal;
        private string _proposalEvent;
        private string _activeDecision;
        private string _controlEvent;
        private string _lastCommit;
        private long? _activeCommand;
        private long _stateVersion;
        private bool _called;
        private bool _deliveredLate;
        private bool _returning;
        private bool _eyesStarted;
        private bool _headStarted;
        private bool _bodyReached;

        public Vector2 Gaze { get; private set; }
        public float YawOffset { get; private set; }
        public bool HasGaze => _proposal.HasValue && _activeCommand.HasValue;
        public bool Complete { get; private set; }

        public M0AttentionProbe(bool interrupt, double now, Action<string> write)
        {
            _interrupt = interrupt;
            _startedAt = now;
            _trace = new M0Trace(write);
        }

        public void Step(double now, float dt, Vector2 eyeAngles, Vector2 headAngles, float actualYaw)
        {
            if (Complete)
                return;

            double age = now - _startedAt;
            if (!_proposal.HasValue && age >= ObserveAt)
            {
                _startEyes = eyeAngles;
                _startHead = headAngles;
                _proposal = new ObservationProposal(new StagePoint(new Vector3(0.9f, -0.72f, 0f), 1),
                    ObservationMode.TurnBody, _startedAt + ExpiresAt, _control.Current.Epoch, _stateVersion);
                string stimulus = Log("TestInput", "stimulus", age, "local upper-right target");
                _proposalEvent = Log("Attention", "target_selected", age, "local target selected", stimulus, _lastCommit);
                SubmitObservation(now, age);
            }

            if (HasGaze && !_eyesStarted && (eyeAngles - _startEyes).sqrMagnitude > 4f)
            {
                _eyesStarted = true;
                Log("PresentationProbe", "eyes_started", age, "eye threshold crossed", _lastCommit);
            }
            if (HasGaze && !_headStarted && (headAngles - _startHead).sqrMagnitude > 9f)
            {
                _headStarted = true;
                Log("PresentationProbe", "head_started", age, "head threshold crossed", _lastCommit);
            }

            if (_interrupt && !_called && age >= InterruptAt)
            {
                _called = true;
                string input = Log("TestInput", "user_call", age, "local user-call trigger");
                _control.TryTakeControl(ControlAuthority.UserDirectCall);
                _controlEvent = _trace.Record("Arbiter", "user_call_preempt", age, _control.Current.Epoch,
                    _stateVersion, "UserDirectCall acquired control", new[] { input, _activeDecision, _lastCommit },
                    cancelledCommandId: _activeCommand);
                BeginReturn(_controlEvent);
            }
            if (_called && !_deliveredLate && age >= InterruptAt + 0.2)
            {
                _deliveredLate = true;
                SubmitObservation(now, age);
            }
            if (HasGaze && age >= ExpiresAt)
            {
                string expired = Log("Attention", "target_expired", age, "target lifetime elapsed", _proposalEvent, _lastCommit);
                BeginReturn(expired);
            }

            float targetYaw = HasGaze && age >= ObserveAt + 0.25 ? TurnDegrees : 0f;
            YawOffset = Mathf.MoveTowards(YawOffset, targetYaw, 70f * dt);
            if (HasGaze && !_bodyReached && Mathf.Abs(actualYaw - TurnDegrees) < 2f)
            {
                _bodyReached = true;
                Log("PresentationProbe", "body_at_target", age, "rendered yaw reached test threshold", _lastCommit);
            }

            long nextVersion = _stateVersion + 1;
            _lastCommit = _trace.Record("AttentionProbeRuntime", "presentation_target_committed", age, _control.Current.Epoch,
                _stateVersion, "commit to the probe presentation adapter", new[] { _lastCommit, _activeDecision },
                committedVersion: nextVersion, commandId: _activeCommand,
                sample: new JObject { ["targetYaw"] = YawOffset, ["observedYaw"] = actualYaw, ["hasGaze"] = HasGaze });
            _stateVersion = nextVersion;

            if (_returning && Mathf.Abs(actualYaw) < 2f && eyeAngles.sqrMagnitude < 12f && headAngles.sqrMagnitude < 12f)
            {
                string settled = Log("PresentationProbe", "settled", age, "yaw and gaze returned inside rest thresholds", _lastCommit);
                if (_called)
                {
                    _control.TryRelease(_control.Current);
                    _controlEvent = Log("Arbiter", "control_released", age, "UserDirectCall -> Recovering", _controlEvent, settled);
                    _control.TryCompleteRecovery(_control.Current);
                    _controlEvent = Log("Arbiter", "autonomy_restored", age, "Recovering -> Autonomous", _controlEvent, settled);
                }
                Complete = true;
                Log("PresentationProbe", "recovered", age, "presentation settled", settled, _controlEvent);
            }
            else if (age >= 6)
            {
                Complete = true;
                Log("PresentationProbe", "recovery_timeout", age, "rest thresholds were not reached", _lastCommit);
            }
        }

        private void SubmitObservation(double now, double age)
        {
            ObservationProposal proposal = _proposal.Value;
            BodyCommand command = _control.Issue(proposal);
            string emitted = _trace.Record("Arbiter", "observation_command", age, _control.Current.Epoch,
                _stateVersion, $"proposalReadVersion={proposal.ReadStateVersion}; commandEpoch={proposal.ControlEpoch}",
                new[] { _proposalEvent, _lastCommit }, commandId: command.Sequence);
            BodyCommandResult result = _control.TryAccept(command, now, 1);
            string reason = result == BodyCommandResult.StaleEpoch
                ? $"commandEpoch={proposal.ControlEpoch} differs from currentEpoch={_control.Current.Epoch}"
                : result.ToString();
            string decision = _trace.Record("AttentionProbeRuntime", _deliveredLate ? "late_observation_command" : "command_checked",
                age, _control.Current.Epoch, _stateVersion, reason, new[] { emitted, _proposalEvent, _controlEvent, _lastCommit },
                commandId: command.Sequence, result: result.ToString());
            if (result != BodyCommandResult.Accepted)
                return;

            _activeDecision = decision;
            _activeCommand = command.Sequence;
            _returning = false;
            Gaze = new Vector2(proposal.Target.Position.x, proposal.Target.Position.y);
        }

        private void BeginReturn(string decision)
        {
            _activeDecision = decision;
            _activeCommand = null;
            _returning = true;
            Gaze = Vector2.zero;
        }

        private string Log(string node, string stage, double age, string reason, params string[] parents)
        {
            return _trace.Record(node, stage, age, _control.Current.Epoch, _stateVersion, reason, parents);
        }
    }
}

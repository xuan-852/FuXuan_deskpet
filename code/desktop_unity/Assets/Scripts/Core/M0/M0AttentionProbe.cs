using System;
using UnityEngine;

namespace FuXuanPet.Core.M0
{
    // Local test fixture. It uses the existing gaze adapter and only owns its test yaw target.
    internal sealed class M0AttentionProbe
    {
        private const float TurnStart = 0.25f;
        private const float InterruptAt = 0.65f;
        private const float TargetLifetime = 2.5f;
        private const float TurnDegrees = -65f;

        private readonly BodyControl _control = new BodyControl();
        private readonly ObservationProposal _proposal;
        private readonly bool _interrupt;
        private readonly double _startedAt;
        private readonly Action<string> _write;
        private Vector2 _startEyes;
        private Vector2 _startHead;

        private int _nextEvent;
        private string _lastEvent;
        private bool _started;
        private bool _called;
        private bool _deliveredLate;
        private bool _returning;
        private bool _eyesStarted;
        private bool _headStarted;
        private bool _bodyReached;

        public Vector2 Gaze { get; private set; }
        public float YawOffset { get; private set; }
        public bool HasGaze => _started && !_returning;
        public bool Complete { get; private set; }

        public M0AttentionProbe(bool interrupt, double now, Action<string> write)
        {
            _interrupt = interrupt;
            _startedAt = now;
            _write = write;
            _proposal = new ObservationProposal(new StagePoint(new Vector3(0.9f, -0.72f, 0f), 1),
                ObservationMode.TurnBody, now + TargetLifetime + 0.35f, _control.Current.Epoch, 0);
        }

        public void Step(double now, float dt, Vector2 eyeAngles, Vector2 headAngles, float actualYaw)
        {
            double age = now - _startedAt;
            if (!_started && age >= 0.35)
            {
                _started = true;
                _startEyes = eyeAngles;
                _startHead = headAngles;
                Log("target_selected", age);
                SubmitObservation(now, age, "observation_command");
            }

            if (!_started)
                return;

            if (!_eyesStarted && (eyeAngles - _startEyes).sqrMagnitude > 4f)
            {
                _eyesStarted = true;
                Log("eyes_started", age);
            }
            if (!_headStarted && (headAngles - _startHead).sqrMagnitude > 9f)
            {
                _headStarted = true;
                Log("head_started", age);
            }

            double observationAge = age - 0.35;
            if (_interrupt && !_called && observationAge >= InterruptAt)
            {
                _called = true;
                _control.TryTakeControl(ControlAuthority.UserDirectCall);
                BeginReturn(age, "user_call_preempt");
            }
            if (_called && !_deliveredLate && observationAge >= InterruptAt + 0.2)
            {
                _deliveredLate = true;
                SubmitObservation(now, age, "late_observation_command");
            }
            if (!_returning && observationAge >= TargetLifetime)
                BeginReturn(age, "target_expired");

            float targetYaw = (!_returning && observationAge >= TurnStart) ? TurnDegrees : 0f;
            YawOffset = Mathf.MoveTowards(YawOffset, targetYaw, 70f * dt);
            if (!_returning && !_bodyReached && Mathf.Abs(actualYaw - TurnDegrees) < 2f)
            {
                _bodyReached = true;
                Log("body_at_target", age);
            }
            if (_returning && Mathf.Abs(actualYaw) < 2f &&
                eyeAngles.sqrMagnitude < 12f && headAngles.sqrMagnitude < 12f)
            {
                if (_called)
                {
                    _control.TryRelease(_control.Current);
                    _control.TryCompleteRecovery(_control.Current);
                }
                Complete = true;
                Log("recovered", age);
            }
            if (!Complete && age >= 6)
            {
                Complete = true;
                Log("recovery_timeout", age);
            }
        }

        private void SubmitObservation(double now, double age, string stage)
        {
            BodyCommand command = _control.Issue(_proposal);
            BodyCommandResult result = _control.TryAccept(command, now, 1);
            Log(stage, age, result.ToString());
            if (result != BodyCommandResult.Accepted)
                return;

            _returning = false;
            Gaze = new Vector2(_proposal.Target.Position.x, _proposal.Target.Position.y);
        }

        private void BeginReturn(double age, string reason)
        {
            _returning = true;
            Gaze = Vector2.zero;
            Log(reason, age);
        }

        private void Log(string stage, double seconds, string result = "")
        {
            string id = "e" + ++_nextEvent;
            _write(JsonUtility.ToJson(new Trace
            {
                eventId = id,
                parentEventId = _lastEvent,
                stage = stage,
                time = seconds,
                controlEpoch = _control.Current.Epoch,
                yawOffset = YawOffset,
                result = result
            }));
            _lastEvent = id;
        }

        [Serializable]
        private sealed class Trace
        {
            public string eventId;
            public string parentEventId;
            public string stage;
            public double time;
            public long controlEpoch;
            public float yawOffset;
            public string result;
        }
    }
}

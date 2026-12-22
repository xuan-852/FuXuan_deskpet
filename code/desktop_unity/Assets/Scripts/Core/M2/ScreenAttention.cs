using System;
using FuXuanPet.Core.M0;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Random = System.Random;

namespace FuXuanPet.Core.M2
{
    public sealed partial class ScreenAttention
    {
        private readonly ScreenPerceptionProfile _profile;
        private readonly BodyControl _control = new BodyControl();
        private readonly M0Trace _trace;
        private readonly Random _random;
        private readonly float[] _fatigue = new float[3];
        private BodyCommand? _active;
        private string _lastCommit, _cause, _eye, _head, _body, _controlEvent, _faced;
        private long _version;
        private double _began, _returnAt;
        private Vector2 _initialEyes, _initialHead;
        private float _initialYaw;
        private bool _returning;
        private bool _responding;
        private bool _turnBody;

        public bool Observing => _active.HasValue;
        public ControlToken CurrentControl => _control.Current;
        internal bool AcceptReading(ObservationProposal proposal, double now, int spaceVersion)
            => _control.TryAccept(_control.Issue(proposal), now, spaceVersion) == BodyCommandResult.Accepted;
        public bool Busy => Observing || _returning;
        public bool PinsFeet => Busy && _turnBody;
        public StagePoint? Target => _active?.Observation.Target;
        public ObservationMode Mode => _active?.Observation.Mode ?? ObservationMode.Glance;
        public double ObservationStartedAt => _began;

        public ScreenAttention(ScreenPerceptionProfile profile, Action<string> write, int? randomSeed = null)
        {
            _profile = profile;
            _trace = new M0Trace(write);
            _random = new Random(randomSeed ?? Guid.NewGuid().GetHashCode());
        }

        public ObservationMode SelectMode(float strength, float offAxis, ObservationMode maximum = ObservationMode.TurnBody)
        {
            float best = float.NegativeInfinity;
            int chosen = 0;
            for (int i = 0; i <= Mathf.Min((int)maximum, _fatigue.Length - 1); i++)
            {
                float suitability = i == 0 ? 1f - 0.42f * offAxis : i == 1 ? 0.61f + 0.35f * offAxis : 0.16f + 0.84f * offAxis;
                float sample = (float)Math.Max(1e-8, _random.NextDouble());
                float noise = _profile.randomTemperature > 0f
                    ? -Mathf.Log(-Mathf.Log(sample)) * _profile.randomTemperature : 0f;
                float score = _profile.observationWeights[i] * suitability * strength - _fatigue[i] + noise;
                if (score <= best) continue;
                best = score;
                chosen = i;
            }
            _fatigue[chosen] += _profile.fatiguePerObservation;
            return (ObservationMode)chosen;
        }

        public bool Offer(ScreenHotspot hit, StagePoint target, float offAxis, double now, Vector2 eyes, Vector2 head, float yaw,
            bool ambient = false, bool upperBodyOnly = false)
        {
            if (Busy || now >= hit.ExpiresAt || _control.Current.Authority != ControlAuthority.Autonomous) return false;
            string captured = _trace.Record("ScreenPerception", "T0_hotspot", hit.CapturedAt, _control.Current.Epoch,
                _version, ambient ? "local radar region changed" : "authorized local pixel blocks changed", Array.Empty<string>(),
                sample: new JObject { ["x"] = hit.Pixel.x, ["y"] = hit.Pixel.y, ["strength"] = hit.Strength });
            ObservationMode mode = SelectMode(hit.Strength, offAxis, ambient || upperBodyOnly ? ObservationMode.TurnHead : ObservationMode.TurnBody);
            string selected = Log("Attention", "T1_target_selected", now, mode.ToString(), captured, _lastCommit);
            var proposal = new ObservationProposal(target, mode, hit.ExpiresAt, _control.Current.Epoch, _version);
            BodyCommand command = _control.Issue(proposal);
            string issued = _trace.Record("Arbiter", "observation_command", now, _control.Current.Epoch,
                _version, "issue epoch-bound observation", new[] { selected }, commandId: command.Sequence);
            var verdict = _control.TryAccept(command, now, target.SpaceVersion);
            _cause = _trace.Record("BodyRuntime", "command_checked", now, _control.Current.Epoch, _version,
                verdict.ToString(), new[] { issued, _lastCommit }, commandId: command.Sequence, result: verdict.ToString());
            if (verdict != BodyCommandResult.Accepted) return false;
            _active = command;
            _initialEyes = eyes;
            _initialHead = head;
            _initialYaw = yaw;
            _eye = _head = _body = _faced = _controlEvent = null;
            _began = now;
            _turnBody = mode == ObservationMode.TurnBody;
            Commit("observation_started", now, _cause);
            return true;
        }

        public bool Call(double now, string source)
        {
            if (!Busy || !_control.TryTakeControl(ControlAuthority.UserDirectCall)) return false;
            string input = Log("UserInput", "user_call", now, source, _body ?? _head ?? _eye ?? _lastCommit);
            _controlEvent = _trace.Record("Arbiter", "user_call_preempt", now, _control.Current.Epoch, _version,
                "UserDirectCall acquired control", new[] { input, _cause, _lastCommit },
                cancelledCommandId: _active?.Sequence);
            _responding = true;
            BeginReturn(now, _controlEvent);
            return true;
        }

        public void Cancel(double now, string reason)
        {
            if (!_active.HasValue) return;
            string cancelled = _trace.Record("Attention", "observation_cancelled", now, _control.Current.Epoch,
                _version, reason, new[] { _body ?? _head ?? _eye, _lastCommit },
                cancelledCommandId: _active.Value.Sequence);
            BeginReturn(now, cancelled);
        }

        public void Tick(double now, float dt, Vector2 eyes, Vector2 head, float yaw,
            bool present = true, bool silentResponse = false)
        {
            float decay = Mathf.Exp(-_profile.fatigueDecayPerSecond * dt);
            for (int i = 0; i < _fatigue.Length; i++) _fatigue[i] *= decay;

            if (_active.HasValue && now >= _active.Value.Observation.ValidUntil)
                Cancel(now, "target TTL expired");

            if (Observing && present)
            {
                if (_eye == null && (eyes - _initialEyes).sqrMagnitude > 2.25f)
                    _eye = Log("Presentation", "T2_eyes_started", now, "rendered eye movement", _lastCommit);
                if (_head == null && Mode != ObservationMode.Glance && (head - _initialHead).sqrMagnitude > 6.25f)
                    _head = Log("Presentation", "T3_head_started", now, "rendered head movement", _eye, _lastCommit);
                if (_body == null && _turnBody && Mathf.Abs(Mathf.DeltaAngle(_initialYaw, yaw)) > 15f)
                    _body = Log("Presentation", "T3_body_entered", now, "rendered body began observing", _head, _eye, _lastCommit);
            }

            if (!_returning) return;
            if (_faced == null && ((!present || Mathf.Abs(yaw) < 2f) || now - _returnAt > 2.0))
            {
                bool facing = present && Mathf.Abs(yaw) < 2f;
                _faced = Log("Presentation", facing ? "user_facing" : "presentation_released", now,
                    facing ? "rendered body returned to front" : "body lease ended", _lastCommit, _controlEvent);
            }
            // A silent direct response can hand back to a body gesture as
            // soon as the listener is looking forward. A natural stance may
            // never cross the two-degree mark. This is not a body-facing receipt.
            bool listening = silentResponse && _responding && present &&
                _control.Current.Authority == ControlAuthority.UserDirectCall &&
                now - _returnAt >= .32 && Mathf.Abs(yaw) <= 16f &&
                head.sqrMagnitude < 92f && eyes.sqrMagnitude < 120f;
            if (listening && _faced == null)
                _faced = Log("Presentation", "listener_ready", now,
                    "silent acknowledgement ready for gesture", _lastCommit, _controlEvent);
            if (_faced == null || (_responding && !listening && now - _returnAt < _profile.responseHoldSeconds)) return;
            if (_responding && _control.TryRelease(_control.Current))
            {
                _controlEvent = Log("Arbiter", "control_released", now, "UserDirectCall -> Recovering", _controlEvent, _faced);
                _control.TryCompleteRecovery(_control.Current);
                _controlEvent = Log("Arbiter", "autonomy_restored", now, "Recovering -> Autonomous", _controlEvent, _faced);
            }
            _returning = _responding = _turnBody = false;
            Commit("idle_restored", now, _faced, _controlEvent);
        }

        private void BeginReturn(double now, string cause)
        {
            _active = null;
            _returning = true;
            _returnAt = now;
            _faced = null;
            Commit("return_started", now, cause);
        }

        private void Commit(string stage, double now, params string[] causes)
        {
            var parents = new string[causes.Length + 1];
            causes.CopyTo(parents, 0);
            parents[causes.Length] = _lastCommit;
            _lastCommit = _trace.Record("BodyRuntime", stage, now, _control.Current.Epoch, _version,
                "screen attention presentation committed", parents, committedVersion: _version + 1, commandId: _active?.Sequence);
            _version++;
        }

        private string Log(string node, string stage, double now, string reason, params string[] parents) =>
            _trace.Record(node, stage, now, _control.Current.Epoch, _version, reason, parents);
    }
}

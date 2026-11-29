using System;
using System.Collections.Generic;
using System.Globalization;
using FuXuanPet.Core.M1;
using UnityEngine;

namespace FuXuanPet.Core.M2
{
    public sealed class DialoguePerformance
    {
        private readonly struct Beat
        {
            public readonly int End;
            public readonly float Duration;
            public readonly bool Quiet;

            public Beat(int end, float duration, bool quiet)
            {
                End = end;
                Duration = duration;
                Quiet = quiet;
            }
        }

        private readonly ExpressionProfile _profile;
        private readonly List<Beat> _beats = new List<Beat>();
        private readonly float[] _mouth = new float[(int)CanonicalExpression.Count];
        private string _line;
        private int _nextBeat;
        private float _age, _nextAt, _lastBeatAt, _fadeAt, _fromOpacity;
        private bool _fading;
        private CanonicalExpression? _mouthTarget;
        public ExpressionSequencer Face { get; }
        public bool Active { get; private set; }
        public bool Typing => Active && !_fading && !FinishedText;
        public bool FinishedText { get; private set; }
        public bool MouthQuiet => !_mouthTarget.HasValue;
        public float Opacity { get; private set; }
        public string VisibleText { get; private set; } = string.Empty;
        internal string FullText => _line;

        public DialoguePerformance(ExpressionProfile profile)
        {
            _profile = profile;
            Face = new ExpressionSequencer(profile);
        }

        public float MouthWeight(CanonicalExpression channel) => _mouth[(int)channel];

        public bool Start(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            _line = line;
            BuildBeats(line);
            Active = true;
            FinishedText = false;
            VisibleText = string.Empty;
            _fading = false;
            _age = _lastBeatAt = 0f;
            _nextAt = Mathf.Max(0f, _profile.firstCharacterDelay);
            _nextBeat = 0;
            _fromOpacity = Opacity;
            _mouthTarget = null;
            Face.Start();
            return true;
        }

        public void Cancel()
        {
            if (!Active || _fading) return;
            _fading = true;
            _fadeAt = _age;
            _fromOpacity = Opacity;
            _mouthTarget = null;
            Face.Start();
        }

        public void Step(float dt)
        {
            if (!Active || dt <= 0f) return;
            _age += dt;
            if (!_fading)
            {
                Opacity = Mathf.Lerp(_fromOpacity, 1f, ExpressionSequencer.Ease(_age, _profile.bubbleFadeIn));
                Face.Present(_age);
                while (_nextBeat < _beats.Count && _age >= _nextAt)
                {
                    int start = _nextBeat == 0 ? 0 : _beats[_nextBeat - 1].End;
                    Beat beat = _beats[_nextBeat++];
                    VisibleText = _line.Substring(0, beat.End);
                    FinishedText = _nextBeat == _beats.Count;
                    _mouthTarget = beat.Quiet || FinishedText ? (CanonicalExpression?)null : ChooseViseme(_line[start]);
                    _lastBeatAt = _nextAt;
                    _nextAt += beat.Duration;
                }
                if (FinishedText && _age - _lastBeatAt >= _profile.readingHold &&
                    _age >= _profile.notice.fadeIn + _profile.notice.hold + _profile.respond.fadeIn + _profile.respond.hold)
                    Cancel();
            }
            if (_fading)
            {
                float fadeAge = _age - _fadeAt;
                Opacity = _fromOpacity * (1f - ExpressionSequencer.Ease(fadeAge, _profile.bubbleFadeOut));
                Face.Fade(fadeAge);
            }

            bool anyMouth = false;
            float blend = 1f - Mathf.Exp(-Mathf.Max(1f, _profile.mouthDamping) * dt);
            for (int i = (int)CanonicalExpression.MouthA; i <= (int)CanonicalExpression.MouthO; i++)
            {
                float target = _mouthTarget == (CanonicalExpression)i ? _profile.openingLimit : 0f;
                float weight = Mathf.Lerp(_mouth[i], target, blend);
                _mouth[i] = target == 0f && weight < .06f ? 0f : weight;
                anyMouth |= _mouth[i] > 0f;
            }
            if (_fading && Opacity <= 0f && !anyMouth &&
                _age - _fadeAt >= Mathf.Max(_profile.respond.fadeOut, _profile.idleReset.Length))
            {
                VisibleText = string.Empty;
                Active = false;
            }
        }

        private CanonicalExpression? ChooseViseme(char character)
        {
            var channels = _profile.mouthChannels;
            if (channels == null || channels.Length == 0) return null;
            var channel = channels[character % channels.Length];
            return channel >= CanonicalExpression.MouthA && channel <= CanonicalExpression.MouthO
                ? channel : (CanonicalExpression?)null;
        }

        private void BuildBeats(string line)
        {
            _beats.Clear();
            int[] offsets = StringInfo.ParseCombiningCharacters(line);
            float spacing = Mathf.Max(.02f, _profile.secondsPerCharacter);
            for (int index = 0; index < offsets.Length; index++)
            {
                char c = line[offsets[index]];
                bool ellipsis = c == '…' || (c == '.' && index + 2 < offsets.Length &&
                    line[offsets[index + 1]] == '.' && line[offsets[index + 2]] == '.');
                if (ellipsis)
                    while (index + 1 < offsets.Length && line[offsets[index + 1]] == c) index++;
                int end = index + 1 < offsets.Length ? offsets[index + 1] : line.Length;
                float pause = ellipsis ? _profile.ellipsisPause : Pause(c);
                bool quiet = ellipsis || char.IsPunctuation(c) || char.IsWhiteSpace(c);
                _beats.Add(new Beat(end, spacing + Mathf.Max(0f, pause), quiet));
            }
        }

        private float Pause(char c)
        {
            switch (c)
            {
                case '，': case ',': case '、': return _profile.commaPause;
                case '。': case '.': return _profile.periodPause;
                case '？': case '?': return _profile.questionPause;
                case '！': case '!': return _profile.exclamationPause;
                default: return 0f;
            }
        }
    }
}

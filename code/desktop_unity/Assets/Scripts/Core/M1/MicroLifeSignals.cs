using System;
using UnityEngine;
using Random = System.Random;

namespace FuXuanPet.Core.M1
{
    [Flags]
    public enum MicroLifeOccupancy { Free = 0, Gaze = 1, Body = 2, Vigorous = 4 }

    public sealed class MicroLifeSignals
    {
        private readonly MicroLifeProfile _profile;
        private readonly Random _blinkRandom;
        private readonly Random _breathRandom;
        private readonly Random _eyeRandom;
        private readonly float _noiseOrigin;
        private double _clock;
        private double _blinkAt;
        private double _nextBlink;
        private bool _pairedBlink;
        private double _breathAt;
        private double _nextBreath;
        private double _nextEye;
        private Vector2 _eyeValue;
        private Vector2 _eyeTarget;
        private Vector2 _eyeFrom;
        private double _eyeAt;
        private float _eyeDuration;
        private float _eyeGate;
        private float _swayGate;
        private float _breathGate;
        private bool _saccadeNeedsNewTarget;

        public int Seed { get; }
        public int BlinkCount { get; private set; }
        public int DoubleBlinkCount { get; private set; }
        public float Blink { get; private set; }
        public float Breath { get; private set; }
        public float ArmBreath { get; private set; }
        public float Sway { get; private set; }
        public Vector2 EyeOffset { get; private set; }
        public float EyeWeight => Gate(_eyeGate);
        public float SwayWeight => Gate(_swayGate);
        public float BreathWeight => Gate(_breathGate);
        public float GlobalWeight { get; private set; }

        public MicroLifeSignals(MicroLifeProfile profile, int? randomSeed = null)
        {
            _profile = profile;
            Seed = randomSeed ?? Guid.NewGuid().GetHashCode();
            var seeds = new Random(Seed);
            _blinkRandom = new Random(seeds.Next());
            _breathRandom = new Random(seeds.Next());
            _eyeRandom = new Random(seeds.Next());
            _noiseOrigin = (float)seeds.NextDouble() * 400f;
            _blinkAt = double.NegativeInfinity;
            _nextBlink = Between(_blinkRandom, profile.blinkIntervalSeconds);
            _nextBreath = Between(_breathRandom, profile.breathPeriodSeconds);
            _nextEye = Between(_eyeRandom, profile.saccadeDwellSeconds);
        }

        public void Advance(float dt, MicroLifeOccupancy occupancy, bool enabled = true)
        {
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)) return;
            _clock += dt;
            GlobalWeight = Blend(GlobalWeight, enabled ? 1f : 0f, dt);
            bool gazeBusy = (occupancy & MicroLifeOccupancy.Gaze) != 0;
            bool bodyBusy = (occupancy & MicroLifeOccupancy.Body) != 0;
            bool vigorous = (occupancy & MicroLifeOccupancy.Vigorous) != 0;
            _eyeGate = Blend(_eyeGate, gazeBusy ? 0f : 1f, dt);
            _swayGate = Blend(_swayGate, bodyBusy ? 0f : 1f, dt);
            _breathGate = Blend(_breathGate, vigorous ? _profile.vigorousBreathWeight : 1f, dt);

            UpdateBlink();
            while (_clock >= _nextBreath)
            {
                _breathAt = _nextBreath;
                _nextBreath += Between(_breathRandom, _profile.breathPeriodSeconds);
            }
            float phase = (float)((_clock - _breathAt) / (_nextBreath - _breathAt));
            Breath = Pulse(phase) * BreathWeight;
            ArmBreath = Pulse(phase - _profile.armPhaseDelay) * BreathWeight;
            Sway = (Mathf.PerlinNoise(_noiseOrigin + (float)_clock * _profile.swayFrequencyHz, 0.35f) * 2f - 1f)
                * SwayWeight;
            UpdateEye(gazeBusy);
        }

        private void UpdateBlink()
        {
            float close = Mathf.Max(0.01f, _profile.closeSeconds);
            float hold = Mathf.Max(0f, _profile.closedSeconds);
            float open = Mathf.Max(0.01f, _profile.openSeconds);
            float total = close + hold + open;

            while (_clock >= _nextBlink)
            {
                _blinkAt = _nextBlink;
                BlinkCount++;
                if (_pairedBlink)
                {
                    DoubleBlinkCount++;
                    _pairedBlink = false;
                    _nextBlink += total + Between(_blinkRandom, _profile.blinkIntervalSeconds);
                }
                else
                {
                    _pairedBlink = _blinkRandom.NextDouble() < _profile.doubleBlinkProbability;
                    _nextBlink += total + (_pairedBlink ? Mathf.Max(0f, _profile.doubleBlinkGapSeconds)
                        : Between(_blinkRandom, _profile.blinkIntervalSeconds));
                }
            }

            float age = (float)(_clock - _blinkAt);
            Blink = age >= total ? 0f : age < close
                ? Mathf.Clamp01(_profile.closeCurve.Evaluate(age / close))
                : age < close + hold ? 1f
                : Mathf.Clamp01(_profile.openCurve.Evaluate((age - close - hold) / open));
        }

        private void UpdateEye(bool gazeBusy)
        {
            if (gazeBusy)
            {
                _saccadeNeedsNewTarget = true;
                EyeOffset = _eyeValue * EyeWeight;
                return;
            }

            if (_saccadeNeedsNewTarget)
            {
                _saccadeNeedsNewTarget = false;
                _eyeTarget = _eyeValue;
                _nextEye = _clock;
            }

            while (_clock >= _nextEye)
            {
                _eyeFrom = _eyeTarget;
                Vector2 limit = _profile.saccadeLimitDegrees;
                _eyeTarget = new Vector2(Signed(_eyeRandom) * limit.x, Signed(_eyeRandom) * limit.y);
                _eyeAt = _nextEye;
                _eyeDuration = Vector2.Distance(_eyeFrom, _eyeTarget) /
                    Mathf.Max(0.1f, _profile.saccadeSpeedDegreesPerSecond);
                _nextEye += _eyeDuration + Between(_eyeRandom, _profile.saccadeDwellSeconds);
            }

            float progress = _eyeDuration > 0f ? (float)((_clock - _eyeAt) / _eyeDuration) : 1f;
            _eyeValue = Vector2.Lerp(_eyeFrom, _eyeTarget, Gate(progress));
            EyeOffset = _eyeValue * EyeWeight;
        }

        private float Blend(float value, float target, float dt) =>
            Mathf.MoveTowards(value, target, dt / Mathf.Max(0.01f, target > value
                ? _profile.fadeInSeconds : _profile.fadeOutSeconds));

        private static float Gate(float progress) => Mathf.SmoothStep(0f, 1f, progress);
        private static float Pulse(float phase) => 0.5f - 0.5f * Mathf.Cos(phase * (2f * Mathf.PI));
        private static float Signed(Random random) => (float)random.NextDouble() * 2f - 1f;

        private static double Between(Random random, Vector2 range)
        {
            double min = Math.Max(0.01d, Math.Min(range.x, range.y));
            return min + random.NextDouble() * (Math.Max(min, Math.Max(range.x, range.y)) - min);
        }
    }
}

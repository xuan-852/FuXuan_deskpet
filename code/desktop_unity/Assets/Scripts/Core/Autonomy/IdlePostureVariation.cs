using UnityEngine;

namespace FuXuanPet.Core.Autonomy
{
    internal enum IdleGesture { None, LookAside, InspectHand, Settle, SwingFoot }

    internal sealed class IdlePostureVariation
    {
        private readonly System.Random _random;
        private IdleGesture _previous;
        private float _wait, _elapsed, _duration, _gate;
        private float _supportFrom, _supportTo;
        private float _armsFrom, _armsTo;
        private bool _yielding;

        public IdlePostureVariation(int? seed) => _random = seed.HasValue ? new System.Random(seed.Value) : new System.Random();

        public IdleGesture Gesture { get; private set; }
        public float RestSide { get; private set; }
        public float SupportSide { get; private set; }
        public float ArmRestHeight { get; private set; }
        public float Side { get; private set; }
        public float Amount { get; private set; }
        private float Progress => Gesture == IdleGesture.None ? 0f : Mathf.Clamp01(_elapsed / _duration);

        public float Eyes => HasGaze ? Envelope(0f, .15f, .63f, .86f) : 0f;
        public float Look => HasGaze ? Envelope(.08f, .29f, .66f, .93f) : 0f;
        public float Hand => Gesture == IdleGesture.InspectHand ? Envelope(.09f, .36f, .64f, 1f) : 0f;
        public float Shift => Gesture == IdleGesture.Settle ? Envelope(0f, .32f, .70f, 1f) : 0f;
        public float Swing => Gesture == IdleGesture.SwingFoot
            ? Mathf.Sin(Progress * 4f * Mathf.PI) * Envelope(0f, .22f, .73f, 1f) : 0f;
        private bool HasGaze => Gesture == IdleGesture.LookAside || Gesture == IdleGesture.InspectHand;

        public void Begin()
        {
            if (Gesture != IdleGesture.None) _previous = Gesture;
            Gesture = IdleGesture.None;
            _wait = Range(2.2f, 5.7f);
            RestSide = _random.Next(2) == 0 ? -1f : 1f;
            _gate = 1f;
            _yielding = false;
            SupportSide = 0f;
            ArmRestHeight = Range(.38f, .82f);
        }

        public void Advance(float dt, CompanionActivity activity, bool available, float energy, float curiosity)
        {
            if (Gesture != IdleGesture.None)
            {
                _yielding |= !available;
                if (_yielding) _gate = Mathf.MoveTowards(_gate, 0f, dt * 3.5f);
                _elapsed += dt;
                if (!_yielding && Gesture == IdleGesture.Settle)
                {
                    float transfer = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.12f, .70f, Progress));
                    SupportSide = Mathf.Lerp(_supportFrom, _supportTo, transfer);
                    if (activity != CompanionActivity.PerchRest)
                        ArmRestHeight = Mathf.Lerp(_armsFrom, _armsTo, transfer);
                }
                if (_elapsed < _duration && _gate > 0f) return;
                _previous = Gesture;
                Gesture = IdleGesture.None;
                _wait = Range(4.5f, 11f) * Mathf.Lerp(1.25f, .77f, energy);
                return;
            }

            if (!available) return;
            _wait -= dt;
            if (_wait > 0f) return;

            bool seated = activity == CompanionActivity.PerchRest;
            float look = Weight(IdleGesture.LookAside, Mathf.Lerp(.8f, 1.65f, curiosity));
            float inspect = Weight(IdleGesture.InspectHand, activity == CompanionActivity.QuietWatch ? 0f : 1.1f);
            float settle = Weight(IdleGesture.Settle, seated ? 1.35f : .7f);
            float swing = Weight(IdleGesture.SwingFoot, seated ? Mathf.Lerp(.5f, 1.4f, energy) : 0f);
            float choice = Range(0f, look + inspect + settle + swing);
            if (choice < look) Gesture = IdleGesture.LookAside;
            else if (choice < look + inspect) Gesture = IdleGesture.InspectHand;
            else if (choice < look + inspect + settle || !seated) Gesture = IdleGesture.Settle;
            else Gesture = IdleGesture.SwingFoot;
            Side = _random.Next(2) == 0 ? -1f : 1f;
            if (seated && Mathf.Abs(SupportSide) > .45f && (Gesture == IdleGesture.InspectHand || Gesture == IdleGesture.SwingFoot))
                Side = -Mathf.Sign(SupportSide);
            Amount = Range(.72f, 1f);
            if (Gesture == IdleGesture.Settle)
            {
                _supportFrom = SupportSide;
                // Seat adjustments can return to center. On two planted feet, the next rest
                // tends to load the lighter foot, then holds that balance after the gesture.
                _supportTo = Mathf.Abs(SupportSide) <= .45f ? Side * Amount :
                    seated ? 0f : -Mathf.Sign(SupportSide) * Amount;
                if (!seated)
                {
                    _armsFrom = ArmRestHeight;
                    _armsTo = ArmRestHeight > .55f ? Range(.22f, .42f) : Range(.78f, .97f);
                }
            }
            _gate = 1f;
            _yielding = false;
            _elapsed = 0f;
            _duration = Gesture == IdleGesture.SwingFoot ? Range(2.3f, 3.3f) : Range(3.0f, 5.8f);
        }

        private float Envelope(float start, float peak, float release, float end)
        {
            float t = Progress;
            float onset = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, peak, t));
            float decay = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(release, end, t));
            return Amount * _gate * onset * decay;
        }

        private float Weight(IdleGesture gesture, float weight) => gesture == _previous ? weight * .23f : weight;
        private float Range(float lo, float hi) => lo + (hi - lo) * (float)_random.NextDouble();
    }
}

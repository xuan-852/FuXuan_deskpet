#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // One history per autonomous face owner. No timeline, clip, target selection
    // or bone writes. Only the renderer translates these signals into morphs.
    public struct LifeExpression
    {
        public struct Evidence
        {
            public float Focus, Ease, Social, Weariness, Urgency, Presented;
            public float Load, Progress, Surprise, Setback, Inquiry, Resolve;
        }

        private float _work, _fatigue, _contact, _priority, _doubt;
        private float _orienting, _familiar, _pleasure, _welcome, _smile;
        private float _expected, _offering;
        private float _investment, _inquiry, _earned;

        public float Concentration { get; private set; }
        public float Searching { get; private set; }
        public float Concern { get; private set; }
        public float Curiosity { get; private set; }
        public float Tired { get; private set; }
        public float Startle { get; private set; }
        public float PartLips { get; private set; }
        public float Attention { get; private set; }
        public float Delight { get; private set; }
        public float Smile { get; private set; }
        public float Resolve { get; private set; }
        public float Priority => _priority;
        public float Notice { get; private set; }
        public float Offer { get; private set; }

        private static float Unit(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp01(value);

        private static float Follow(float current, float target, float dt, float rise, float fall)
        {
            float rate = target > current ? rise : fall;
            return Mathf.Lerp(target, current, Mathf.Exp(-dt * rate));
        }

        public void Step(float dt, Evidence e)
        {
            if (!(dt > 0) || float.IsInfinity(dt)) return;
            dt = Mathf.Min(dt, .1f);
            // She can look up before she lets go of what she was doing.
            float work = Mathf.Max(Unit(e.Focus), Unit(e.Load));
            float contact = Unit(e.Social);
            _work = Follow(_work, work, dt, 8f, 1.35f);
            _fatigue = Follow(_fatigue, Unit(e.Weariness), dt, 3f, 1.8f);
            _contact = Follow(_contact, contact, dt, 12f, 4.5f);
            _priority = Follow(_priority, Unit(e.Urgency), dt, 14f, 3.4f);
            // Work is immediate. Investment takes sustained attention or
            // effort and survives a brief handoff. An unresolved outcome
            // matters longer when she has spent time on it.
            _investment = Follow(_investment, work, dt, 1.15f, .62f);
            _inquiry = Follow(_inquiry, Unit(e.Inquiry), dt, 10f, 2.4f);
            _doubt = Follow(_doubt, Unit(e.Setback), dt, 9f, Mathf.Lerp(2.2f, .59f, _investment));

            // A change in priority catches the eye. Only a hand that has
            // reached its audience can turn the alert into encouragement.
            _expected = Follow(_expected, Unit(e.Urgency), dt, 1.6f, 2.5f);
            _offering = Follow(_offering, Unit(e.Presented), dt, 5f, 3.2f);
            Notice = Mathf.Clamp01(1.6f * (_priority - _expected));
            Offer = _offering * Mathf.Sqrt(_priority) * (1 - Notice);

            // The difference between recognition and familiarity is brief.
            // A held or rapidly renewed cue stops being surprising. Awareness
            // of a real deadline survives habituation to cursor movement.
            float surprise = Unit(e.Surprise);
            float cue = Mathf.Max(.72f * contact, surprise);
            _orienting = Follow(_orienting, cue, dt, 21f, 7f);
            _familiar = Follow(_familiar, cue, dt, 2.7f, .27f);
            Startle = Mathf.Clamp01(1.45f * (_orienting - _familiar)) *
                (1 - .68f * _fatigue) * (1 - .66f * _priority);
            PartLips = Mathf.Max(Startle * surprise, Notice);

            // Actual progress can soften concentration. Merely noticing a
            // visitor gets a smaller, tentative welcome and no victory smile.
            float progress = Mathf.Max(Unit(e.Ease), Unit(e.Progress));
            // Let a result outlast the exertion that earned it. A later
            // setback must retire that warmth, not just mask it temporarily.
            float credited = progress * (1 - _doubt);
            _earned = Follow(_earned, credited * _investment, dt, 5f, .51f + 9f * _doubt);
            float reward = Mathf.Max(credited, _earned);
            _pleasure = Follow(_pleasure, reward, dt, 5.4f, 1.65f + 8f * _doubt);
            float available = (1 - .94f * _work) * (1 - .82f * _fatigue);
            _welcome = Follow(_welcome, _contact * available, dt, 3.7f, 2.3f);
            float calm = (1 - Startle) * (1 - _priority);
            float receptive = calm * (1 - _doubt);
            Delight = _pleasure * receptive;
            _smile = Follow(_smile, Mathf.Max(_pleasure, .7f * _welcome), dt, 4.2f, 2f + 8f * _doubt);
            Smile = _smile * receptive;
            Concern = _doubt * calm;
            Tired = _fatigue * calm * (1 - .78f * _contact) * (1 - Delight);
            Concentration = _work * receptive * (1 - .85f * Delight) * (1 - .7f * Tired);
            Resolve = Mathf.Max(_priority, Unit(e.Resolve) * receptive * (1 - Delight));
            Attention = Mathf.Max(_priority, _contact * (1 - .74f * _work)) * (1 - Startle);
            // A fresh demand opens the eyes. Once absorbed, she can
            // narrow them. An interruption need not restart that response.
            Searching = Mathf.Clamp01(1.65f * (_work - _investment)) * receptive *
                (1 - Delight) * (1 - Tired);
            Curiosity = _inquiry * receptive * (1 - .78f * Concentration) * (1 - Delight);
        }
    }
}
#endif

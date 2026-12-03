using System;

namespace FuXuanPet.Core.Autonomy
{
    public enum CompanionActivity { PerchRest, SoloDivine, QuietWatch, Relocate, EngageUser }
    public enum CompanionExpression { Presence, Accent, Speech }

    public readonly struct CompanionDrives
    {
        public readonly float Absorption, Curiosity, SocialDrive, RestDrive;
        public CompanionDrives(float absorption, float curiosity, float social, float rest)
        {
            Absorption = absorption; Curiosity = curiosity; SocialDrive = social; RestDrive = rest;
        }
    }

    public readonly struct CompanionContext
    {
        public readonly bool InFlow, UserEngaged, ObservedNovelty, DestinationAvailable, DestinationReached;
        public readonly float Night;
        public readonly CompanionDrives MemoryBias;

        public CompanionContext(bool flow, bool engage, bool novelty, bool destination, bool reached, float night,
            CompanionDrives memoryBias = default)
        {
            InFlow = flow; UserEngaged = engage; ObservedNovelty = novelty;
            DestinationAvailable = destination; DestinationReached = reached; Night = night; MemoryBias = memoryBias;
        }
    }

    public sealed class CompanionUtility
    {
        public const double MinimumStay = 80, MaximumStay = 135, MaximumTravel = 9;
        private const float Commitment = .12f;
        private readonly Random _random;
        private readonly float[] _preferences = new float[3];
        private double _activityAge, _perchTime, _travelTime, _nextSpeech;
        private double _minimumStay = MinimumStay, _maximumStay = MaximumStay;
        private bool _presenceStarted;
        private float _absorption = .48f, _curiosity = .27f, _social = .27f, _rest = .38f;
        private double _relocationAge;
        private CompanionActivity _base = CompanionActivity.SoloDivine;

        public CompanionUtility(int? seed = null)
        {
            _random = seed.HasValue ? new Random(seed.Value) : new Random();
            ChoosePreferences();
        }

        public CompanionActivity BaseActivity => _base;
        public CompanionActivity Activity { get; private set; } = CompanionActivity.SoloDivine;
        public CompanionDrives Drives => new CompanionDrives(_absorption, _curiosity, _social, _rest);
        public LabanEffort CurrentEffort { get; private set; } = LabanEffort.FuXuanBaseline;
        public FingerSynergyId SuggestedFingerSynergy => LabanEffort.SelectFingerSynergy(Activity, false, Activity == CompanionActivity.EngageUser);
        public double RelocationShare => _perchTime + _travelTime == 0 ? 0 : _travelTime / (_perchTime + _travelTime);

        public void BeginPresence(CompanionContext context)
        {
            if (_presenceStarted) return;
            _presenceStarted = true;

            float sit = Score(CompanionActivity.PerchRest, context);
            float think = Score(CompanionActivity.SoloDivine, context);
            float watch = Score(CompanionActivity.QuietWatch, context);
            double preference = _random.NextDouble() * (sit + think + watch);
            _base = preference < sit ? CompanionActivity.PerchRest : preference < sit + think
                ? CompanionActivity.SoloDivine : CompanionActivity.QuietWatch;
            Activity = _base;
            CurrentEffort = LabanEffort.Evaluate(Activity, Drives, context.InFlow);
            _minimumStay = 15 + _random.NextDouble() * 20;
            _maximumStay = _minimumStay + 18 + _random.NextDouble() * 26;
        }

        // Fixed-sized or frame-sized increments are supported. The caller does not advance this clock
        // when the avatar is paused, airborne or owned by an explicit performance.
        public CompanionActivity Tick(double seconds, CompanionContext context)
        {
            seconds = Math.Max(0, seconds);
            if (context.UserEngaged) _social = 0;
            if (context.ObservedNovelty) _curiosity *= .25f;
            _absorption = Drift(_absorption, context.InFlow ? .95f : .38f, seconds, 165);
            _curiosity = Drift(_curiosity, context.InFlow ? .16f : .68f, seconds, 230);
            _social = Drift(_social, context.UserEngaged ? 0 : .76f, seconds, 340);
            float restTarget = (_base == CompanionActivity.PerchRest ? .23f : .68f) + .25f * context.Night;
            _rest = Drift(_rest, restTarget, seconds, 180);

            if (context.UserEngaged)
            {
                Activity = CompanionActivity.EngageUser;
                CurrentEffort = LabanEffort.Evaluate(Activity, Drives, context.InFlow);
                return Activity;
            }

            if (_base == CompanionActivity.Relocate)
            {
                double remainingBudget = Math.Max(0, _perchTime * .25 - _travelTime);
                double travelled = Math.Min(seconds, Math.Min(remainingBudget, MaximumTravel - _relocationAge));
                _relocationAge += travelled;
                _travelTime += travelled;
                if (context.DestinationReached || context.InFlow || _relocationAge >= MaximumTravel || travelled >= remainingBudget)
                    SelectPerch(allowCurrent: true, context);
                Activity = _base;
                CurrentEffort = LabanEffort.Evaluate(Activity, Drives, context.InFlow);
                return Activity;
            }

            _perchTime += seconds;
            _activityAge += seconds;
            if (_activityAge >= _minimumStay)
            {
                bool hasBudget = _perchTime * .25 - _travelTime >= MaximumTravel;
                bool dueForChange = _activityAge >= _maximumStay;
                float relocationScore = .42f + _curiosity * .60f - _rest * .12f;
                if (!context.InFlow && context.DestinationAvailable && hasBudget &&
                    (dueForChange || relocationScore > Score(_base, context) + Commitment))
                {
                    _relocationAge = 0;
                    _base = CompanionActivity.Relocate;
                }
                else SelectPerch(!dueForChange, context);
            }
            Activity = _base;
            CurrentEffort = LabanEffort.Evaluate(Activity, Drives, context.InFlow);
            return Activity;
        }

        public CompanionExpression Expression(double now, bool inFlow, bool maySpeak, double draw)
        {
            if (inFlow || draw < .90) return CompanionExpression.Presence;
            if (draw < .99 || !maySpeak || now < _nextSpeech) return CompanionExpression.Accent;
            _nextSpeech = now + 60 * (15 + 10 * _random.NextDouble());
            return CompanionExpression.Speech;
        }

        private void SelectPerch(bool allowCurrent, CompanionContext context)
        {
            CompanionActivity selected = CompanionActivity.SoloDivine;
            float score = float.NegativeInfinity;
            for (int i = 0; i < 3; i++)
            {
                var option = (CompanionActivity)i;
                if (option == _base && !allowCurrent) continue;
                float candidate = Score(option, context) + _preferences[i] + (option == _base ? Commitment : 0);
                if (candidate <= score) continue;
                selected = option;
                score = candidate;
            }
            if (selected == _base) return;
            _base = selected;
            _activityAge = 0;
            ChoosePreferences();
            if (_presenceStarted)
            {
                _minimumStay = 36 + _random.NextDouble() * 32;
                _maximumStay = _minimumStay + 24 + _random.NextDouble() * 38;
            }
        }

        private float Score(CompanionActivity activity, CompanionContext context)
        {
            CompanionDrives bias = context.MemoryBias;
            switch (activity)
            {
                case CompanionActivity.PerchRest: return .28f + .6f * (_rest + LimitBias(bias.RestDrive));
                case CompanionActivity.QuietWatch:
                    return .24f + .40f * (_curiosity + LimitBias(bias.Curiosity)) +
                        .22f * (_social + LimitBias(bias.SocialDrive)) - (context.InFlow ? .18f : 0);
                default: return .29f + .5f * (_absorption + LimitBias(bias.Absorption));
            }
        }

        private static float LimitBias(float value) => Math.Max(-.15f, Math.Min(.15f, value));
        private static float Drift(float value, float target, double dt, double timeConstant) =>
            value + (target - value) * (float)(1 - Math.Exp(-dt / timeConstant));

        private void ChoosePreferences()
        {
            for (int i = 0; i < _preferences.Length; i++) _preferences[i] = (float)_random.NextDouble() * .15f;
        }
    }
}

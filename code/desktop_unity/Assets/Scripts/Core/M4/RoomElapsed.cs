#if UNITY_EDITOR || FX_DAILY
using System;

namespace FuXuanPet.Core.M4
{
    public enum RoomElapsedState { Visible = 0, PartialOcclusion = 1, FullOcclusion = 2, Suspended = 3 }

    // One frame's policy result. ActivitySeconds is effective activity credit;
    // OccludedRestSeconds is quiet recovery time only, never a sleep command.
    public readonly struct RoomElapsedSample
    {
        public readonly RoomElapsedState State;
        public readonly RoomElapsedState PreviousState;
        public readonly double ActivitySeconds;
        public readonly double OccludedRestSeconds;
        public readonly bool Observable;
        public readonly bool Drawable;
        public readonly bool StateChanged;
        public readonly bool EnteredOcclusion;
        public readonly bool LeftOcclusion;
        public readonly bool Suspended;
        public readonly bool JustResumed;
        public readonly bool Duplicate;
        public readonly bool TimeJump;
        public readonly bool BurstSuppressed;

        internal RoomElapsedSample(RoomElapsedState state, RoomElapsedState previous,
            double activitySeconds, double occludedRestSeconds, bool observable, bool drawable,
            bool stateChanged, bool enteredOcclusion, bool leftOcclusion, bool suspended,
            bool justResumed, bool duplicate, bool timeJump, bool burstSuppressed)
        {
            State = state;
            PreviousState = previous;
            ActivitySeconds = activitySeconds;
            OccludedRestSeconds = occludedRestSeconds;
            Observable = observable;
            Drawable = drawable;
            StateChanged = stateChanged;
            EnteredOcclusion = enteredOcclusion;
            LeftOcclusion = leftOcclusion;
            Suspended = suspended;
            JustResumed = justResumed;
            Duplicate = duplicate;
            TimeJump = timeJump;
            BurstSuppressed = burstSuppressed;
        }

        public double EffectiveActivitySeconds => ActivitySeconds;
        public double QuietRecoverySeconds => OccludedRestSeconds;
        public bool Visible => State == RoomElapsedState.Visible;
        public bool Partial => State == RoomElapsedState.PartialOcclusion;
        public bool FullyOccluded => State == RoomElapsedState.FullOcclusion;
    }

    // Consumes each RoomClockSample at most once and maps the local occlusion
    // degree (0 clear .. 1 fully covered) to an update policy. No scene access,
    // no action script and no forced sleep: state decides what may update/draw.
    public sealed class RoomElapsed
    {
        public const double DefaultVisibleThreshold = .05;
        public const double DefaultFullThreshold = .95;
        public const double DefaultMaxActivityStepSeconds = 2.0;
        const double Eps = 1e-9;

        readonly double _visibleThreshold;
        readonly double _fullThreshold;
        readonly double _maxStep;
        RoomClockSample _lastSample;
        RoomElapsedState _lastState;
        bool _hasSample;
        bool _hasState;
        double _lastElapsed;

        public double VisibleThreshold => _visibleThreshold;
        public double FullThreshold => _fullThreshold;
        public double MaxActivityStepSeconds => _maxStep;
        public double TotalActivitySeconds { get; private set; }
        public double TotalOccludedRestSeconds { get; private set; }
        public double TotalVisibleSeconds { get; private set; }
        public double TotalPartialSeconds { get; private set; }
        public double TotalFullSeconds { get; private set; }
        public RoomElapsedSample Last { get; private set; }

        public RoomElapsed(double visibleThreshold = DefaultVisibleThreshold,
            double fullThreshold = DefaultFullThreshold,
            double maxActivityStepSeconds = DefaultMaxActivityStepSeconds)
        {
            if (double.IsNaN(visibleThreshold) || double.IsInfinity(visibleThreshold) ||
                double.IsNaN(fullThreshold) || double.IsInfinity(fullThreshold) ||
                !(visibleThreshold >= 0) || !(visibleThreshold < fullThreshold) ||
                !(fullThreshold <= 1))
                throw new ArgumentOutOfRangeException(nameof(fullThreshold));
            if (double.IsNaN(maxActivityStepSeconds) ||
                double.IsInfinity(maxActivityStepSeconds) || !(maxActivityStepSeconds > 0))
                throw new ArgumentOutOfRangeException(nameof(maxActivityStepSeconds));
            _visibleThreshold = visibleThreshold;
            _fullThreshold = fullThreshold;
            _maxStep = maxActivityStepSeconds;
        }

        public RoomElapsedSample Step(RoomClockSample sample, double occlusion)
        {
            bool suspendedSample = sample.Suspended || sample.JustSuspended;
            bool resuming = sample.JustResumed;
            bool recovering = suspendedSample || resuming;

            double degree;
            if (double.IsNaN(occlusion) || double.IsInfinity(occlusion)) degree = 1;
            else if (occlusion <= 0) degree = 0;
            else if (occlusion >= 1) degree = 1;
            else degree = occlusion;
            if (sample.Occluded) degree = 1;
            RoomElapsedState visibility = degree <= _visibleThreshold
                ? RoomElapsedState.Visible
                : degree >= _fullThreshold
                    ? RoomElapsedState.FullOcclusion
                    : RoomElapsedState.PartialOcclusion;
            RoomElapsedState proposed = suspendedSample
                ? RoomElapsedState.Suspended
                : visibility;

            double elapsed = sample.ElapsedSeconds;
            bool elapsedFinite = !double.IsNaN(elapsed) && !double.IsInfinity(elapsed);
            bool stale = !elapsedFinite;
            bool duplicate = false;
            double interval = 0;
            double elapsedAdvance = 0;
            if (elapsedFinite)
            {
                bool elapsedAdvanced = true;
                if (_hasSample)
                {
                    elapsedAdvance = elapsed - _lastElapsed;
                    if (elapsedAdvance < -Eps) stale = true;
                    else if (Math.Abs(elapsedAdvance) <= Eps)
                    {
                        elapsedAdvanced = false;
                        elapsedAdvance = 0;
                        if (SameSample(_lastSample, sample) && proposed == _lastState)
                            duplicate = true;
                    }
                }
                if (!stale && !duplicate && elapsedAdvanced)
                {
                    double reported = sample.DeltaSeconds;
                    interval = double.IsNaN(reported) || double.IsInfinity(reported) ||
                        reported < 0 ? 0 : reported;
                }
            }

            RoomElapsedState state = stale && _hasState ? _lastState : proposed;
            if (duplicate && _hasState) state = _lastState;
            bool currentSuspended = state == RoomElapsedState.Suspended;
            bool activeRecovery = resuming || recovering || currentSuspended;

            RoomElapsedState previous;
            if (!_hasState)
                previous = resuming && !stale && !duplicate
                    ? RoomElapsedState.Suspended : state;
            else if (resuming && !stale && !duplicate && _lastState != RoomElapsedState.Suspended)
                previous = RoomElapsedState.Suspended;
            else
                previous = _lastState;
            bool stateChanged = _hasState
                ? state != previous
                : !stale && !duplicate && resuming;
            bool previousOccluded = previous == RoomElapsedState.PartialOcclusion ||
                previous == RoomElapsedState.FullOcclusion;
            bool currentOccluded = state == RoomElapsedState.PartialOcclusion ||
                state == RoomElapsedState.FullOcclusion;
            bool enteredOcclusion = stateChanged && !previousOccluded && currentOccluded;
            bool leftOcclusion = stateChanged && previousOccluded && !currentOccluded;

            bool timeJump = stale;
            if (!stale && !duplicate)
            {
                if (sample.ClockAdjusted || sample.WallRolledBack || sample.MonotonicRegressed)
                    timeJump = true;
                double reported = sample.DeltaSeconds;
                if (double.IsNaN(reported) || double.IsInfinity(reported) || reported < 0)
                    timeJump = true;
                if (!recovering)
                {
                    if (state == RoomElapsedState.Visible && interval > _maxStep)
                        timeJump = true;
                    if (state == RoomElapsedState.Visible && sample.LongGap)
                        timeJump = true;
                    if (_hasSample && elapsedAdvance > 0 && interval > 0 &&
                        Math.Abs(elapsedAdvance - interval) > 1e-6)
                        timeJump = true;
                }
            }

            double activity = 0;
            double rest = 0;
            bool burstSuppressed = false;
            if (!stale && !duplicate && !activeRecovery && interval > 0)
            {
                if (currentOccluded)
                {
                    if (!timeJump) rest = interval;
                }
                else if (state == RoomElapsedState.Visible)
                {
                    double raw = sample.ActivitySeconds;
                    if (double.IsNaN(raw) || double.IsInfinity(raw) || raw < 0) raw = 0;
                    if (raw > _maxStep || raw > interval + 1e-6)
                    {
                        burstSuppressed = true;
                        timeJump = true;
                        raw = 0;
                    }
                    if (timeJump) raw = 0;
                    activity = raw;
                }
            }

            // No observation receipt without valid activity credit: a sample
            // spanning a short hidden edge can end visible with activity zero.
            bool observable = !stale && !duplicate && !activeRecovery &&
                !timeJump && !burstSuppressed && state == RoomElapsedState.Visible &&
                interval > 0 && activity > 0;
            bool drawable = state == RoomElapsedState.Visible ||
                state == RoomElapsedState.PartialOcclusion;

            if (!stale && !duplicate)
            {
                TotalActivitySeconds += activity;
                TotalOccludedRestSeconds += rest;
                if (!activeRecovery && !timeJump && interval > 0)
                {
                    if (state == RoomElapsedState.Visible && activity > 0)
                        TotalVisibleSeconds += interval;
                    else if (state == RoomElapsedState.PartialOcclusion)
                        TotalPartialSeconds += interval;
                    else if (state == RoomElapsedState.FullOcclusion)
                        TotalFullSeconds += interval;
                }
                if (elapsedFinite) _lastElapsed = elapsed;
                _lastSample = sample;
                _lastState = state;
                _hasSample = true;
                _hasState = true;
            }

            var result = new RoomElapsedSample(state, previous, activity, rest,
                observable, drawable, stateChanged, enteredOcclusion, leftOcclusion,
                currentSuspended, resuming && !stale && !duplicate, duplicate, timeJump,
                burstSuppressed);
            Last = result;
            return result;
        }

        static bool SameSample(RoomClockSample a, RoomClockSample b)
        {
            return a.WallTime.Ticks == b.WallTime.Ticks &&
                Near(a.Daylight, b.Daylight) && Near(a.DeltaSeconds, b.DeltaSeconds) &&
                Near(a.ActivitySeconds, b.ActivitySeconds) &&
                Near(a.ElapsedSeconds, b.ElapsedSeconds) &&
                Near(a.AwakeSeconds, b.AwakeSeconds) && Near(a.SleepSeconds, b.SleepSeconds) &&
                Near(a.TotalSleepSeconds, b.TotalSleepSeconds) &&
                Near(a.ClockAdjustmentSeconds, b.ClockAdjustmentSeconds) &&
                a.Suspended == b.Suspended && a.Occluded == b.Occluded &&
                a.JustSuspended == b.JustSuspended && a.JustResumed == b.JustResumed &&
                a.ClockAdjusted == b.ClockAdjusted && a.WallRolledBack == b.WallRolledBack &&
                a.LongGap == b.LongGap && a.MonotonicRegressed == b.MonotonicRegressed &&
                a.OcclusionChanged == b.OcclusionChanged &&
                a.OcclusionStarted == b.OcclusionStarted && a.OcclusionEnded == b.OcclusionEnded;
        }

        static bool Near(double a, double b)
        {
            return a == b || Math.Abs(a - b) <= 1e-9;
        }
    }
}
#endif

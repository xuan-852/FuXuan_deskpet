#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace FuXuanPet.Core.M4
{
    // One sample from the two clocks: local wall time for the room's day phase
    // and a monotonic clock for real elapsed time. Only monotonic deltas may
    // advance elapsed time; a wall-clock rollback is reported, never replayed.
    public readonly struct RoomClockSample
    {
        public readonly DateTime WallTime;
        public readonly double Daylight;            // 0 at night, 1 at noon
        public readonly double DeltaSeconds;        // real elapsed since the previous sample
        public readonly double ActivitySeconds;     // safe interval to credit as activity
        public readonly double ElapsedSeconds;      // total real elapsed, including detected sleep
        public readonly double AwakeSeconds;        // total non-suspended elapsed
        public readonly double SleepSeconds;        // sleep span reported by this resume
        public readonly double TotalSleepSeconds;
        public readonly double ClockAdjustmentSeconds; // signed wall minus monotonic delta
        public readonly bool Suspended;
        public readonly bool Occluded;
        public readonly bool JustSuspended;
        public readonly bool JustResumed;
        public readonly bool ClockAdjusted;
        public readonly bool WallRolledBack;
        public readonly bool LongGap;
        public readonly bool MonotonicRegressed;
        public readonly bool OcclusionChanged;
        public readonly bool OcclusionStarted;
        public readonly bool OcclusionEnded;

        internal RoomClockSample(DateTime wallTime, double daylight, double deltaSeconds,
            double activitySeconds, double elapsedSeconds, double awakeSeconds, double sleepSeconds,
            double totalSleepSeconds, double clockAdjustmentSeconds, bool suspended, bool occluded,
            bool justSuspended, bool justResumed, bool clockAdjusted, bool wallRolledBack,
            bool longGap, bool monotonicRegressed, bool occlusionChanged, bool occlusionStarted,
            bool occlusionEnded)
        {
            WallTime = wallTime;
            Daylight = daylight;
            DeltaSeconds = deltaSeconds;
            ActivitySeconds = activitySeconds;
            ElapsedSeconds = elapsedSeconds;
            AwakeSeconds = awakeSeconds;
            SleepSeconds = sleepSeconds;
            TotalSleepSeconds = totalSleepSeconds;
            ClockAdjustmentSeconds = clockAdjustmentSeconds;
            Suspended = suspended;
            Occluded = occluded;
            JustSuspended = justSuspended;
            JustResumed = justResumed;
            ClockAdjusted = clockAdjusted;
            WallRolledBack = wallRolledBack;
            LongGap = longGap;
            MonotonicRegressed = monotonicRegressed;
            OcclusionChanged = occlusionChanged;
            OcclusionStarted = occlusionStarted;
            OcclusionEnded = occlusionEnded;
        }

        public bool Recovered => JustResumed;
        public bool Abnormal => ClockAdjusted || WallRolledBack || LongGap ||
            MonotonicRegressed || Suspended || Occluded;
    }

    // The wall clock supplies DateTime.Now (or an injected local DateTime). The
    // monotonic clock supplies seconds from an independent source. Sleeping and
    // occlusion are explicit caller signals; they are never inferred from a
    // quiet desktop. This reports facts and a bounded activity credit, never an
    // action, story beat or sleep command.
    public sealed class RoomClock
    {
        public const double DefaultMaxActivityStepSeconds = 2.0;
        public const double DefaultClockAdjustmentToleranceSeconds = 1.0;
        public const double SunriseHour = 6.0;
        public const double SunsetHour = 18.0;

        readonly Func<DateTime> _wallClock;
        readonly Func<double> _monotonicSeconds;
        readonly double _maxActivityStep;
        readonly double _clockTolerance;
        struct OcclusionEdge
        {
            public double Time;
            public bool Occluded;
        }

        DateTime _lastWall;
        double _highMono;
        DateTime _suspendWall;
        double _suspendMono;
        readonly List<OcclusionEdge> _occlusionEdges = new List<OcclusionEdge>();
        bool _occlusionAtLastSample;
        bool _suspended;
        bool _occluded;
        bool _occlusionPending;
        bool _occlusionStartedPending;
        bool _occlusionEndedPending;

        public DateTime WallTime { get; private set; }
        public double Daylight { get; private set; }
        public double ElapsedSeconds { get; private set; }
        public double AwakeSeconds { get; private set; }
        public double TotalSleepSeconds { get; private set; }
        public double TotalOccludedSeconds { get; private set; }
        public bool Suspended => _suspended;
        public bool Occluded => _occluded;
        public RoomClockSample Last { get; private set; }
        public double MaxActivityStepSeconds => _maxActivityStep;
        public double ClockAdjustmentToleranceSeconds => _clockTolerance;
        public double RealElapsedSeconds => ElapsedSeconds;
        public double ActiveElapsedSeconds => AwakeSeconds;

        public RoomClock(Func<DateTime> wallClock = null, Func<double> monotonicSeconds = null,
            double maxActivityStepSeconds = DefaultMaxActivityStepSeconds,
            double clockAdjustmentToleranceSeconds = DefaultClockAdjustmentToleranceSeconds)
        {
            if (double.IsNaN(maxActivityStepSeconds) || double.IsInfinity(maxActivityStepSeconds) ||
                maxActivityStepSeconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxActivityStepSeconds));
            if (double.IsNaN(clockAdjustmentToleranceSeconds) ||
                double.IsInfinity(clockAdjustmentToleranceSeconds) || clockAdjustmentToleranceSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(clockAdjustmentToleranceSeconds));

            _wallClock = wallClock ?? (() => DateTime.Now);
            _monotonicSeconds = monotonicSeconds ?? DefaultMonotonic;
            _maxActivityStep = maxActivityStepSeconds;
            _clockTolerance = clockAdjustmentToleranceSeconds;

            DateTime wall = _wallClock();
            double mono = ReadMonotonic();
            _lastWall = wall;
            _highMono = mono;
            WallTime = wall;
            Daylight = DaylightAt(wall);
            Last = Snapshot(wall, 0, 0, 0, 0, 0, 0, 0, false, false, false, false,
                false, false, false, false, false, false, false);
        }

        // Stylised local daylight in [0, 1]. The bookroom treats 06:00 as dawn
        // and 18:00 as dusk; this is not an astronomical solar ephemeris.
        public static double DaylightAt(DateTime localTime)
        {
            double hours = localTime.TimeOfDay.TotalHours;
            if (hours <= SunriseHour || hours >= SunsetHour) return 0;
            double phase = (hours - SunriseHour) / (SunsetHour - SunriseHour);
            double wave = Math.Sin(Math.PI * phase);
            double value = wave * wave;
            if (value <= 0) return 0;
            if (value >= 1) return 1;
            return value;
        }

        public RoomClockSample Sample()
        {
            DateTime wall = _wallClock();
            double mono = ReadMonotonic();
            if (_suspended)
            {
                WallTime = wall;
                Daylight = DaylightAt(wall);
                bool changed, started, ended;
                ConsumeOcclusion(out changed, out started, out ended);
                var held = Snapshot(wall, 0, 0, ElapsedSeconds, AwakeSeconds,
                    0, TotalSleepSeconds, 0, true, _occluded, false, false, false,
                    false, false, false, changed, started, ended);
                _lastWall = wall;
                _occlusionEdges.Clear();
                _occlusionAtLastSample = _occluded;
                Last = held;
                return held;
            }
            return AdvanceAwake(wall, mono, false);
        }

        // Mark the start of system sleep. The interval since the previous
        // sample is still awake time; the sleep interval starts at this instant.
        public RoomClockSample Suspend()
        {
            if (_suspended) return Sample();
            DateTime wall = _wallClock();
            double mono = ReadMonotonic();
            var sample = AdvanceAwake(wall, mono, true);
            _suspendWall = wall;
            _suspendMono = _highMono;
            _lastWall = wall;
            _occlusionEdges.Clear();
            _occlusionAtLastSample = _occluded;
            return sample;
        }

        // Mark recovery from system sleep. Sleep duration is real elapsed time
        // (monotonic if it advanced, wall only when monotonic was frozen), but
        // it never becomes activity credit. Calling Resume while awake simply
        // samples the clock without inventing a recovery event.
        public RoomClockSample Resume()
        {
            if (!_suspended) return Sample();
            DateTime wall = _wallClock();
            double mono = ReadMonotonic();
            double wallDelta = (wall - _suspendWall).TotalSeconds;
            double rawMono = mono - _suspendMono;
            bool monoRegressed = rawMono < 0;
            double monoDelta = rawMono > 0 ? rawMono : 0;
            if (monoDelta > 0) _highMono = mono;
            double sleep = monoDelta > 0 ? monoDelta : (wallDelta > 0 ? wallDelta : 0);
            double adjustment = 0;
            bool adjusted = false;
            if (monoDelta > 0)
            {
                adjustment = wallDelta - monoDelta;
                adjusted = Math.Abs(adjustment) > _clockTolerance;
            }
            else if (wallDelta < -_clockTolerance)
            {
                adjustment = wallDelta;
                adjusted = true;
            }
            bool rolledBack = wallDelta < -_clockTolerance ||
                (adjusted && adjustment < -_clockTolerance);

            ElapsedSeconds += sleep;
            TotalSleepSeconds += sleep;
            WallTime = wall;
            Daylight = DaylightAt(wall);
            _lastWall = wall;
            _suspendWall = default;
            _suspendMono = 0;
            _suspended = false;
            _occlusionEdges.Clear();
            _occlusionAtLastSample = _occluded;
            bool changed, started, ended;
            ConsumeOcclusion(out changed, out started, out ended);
            var sample = Snapshot(wall, sleep, 0, ElapsedSeconds, AwakeSeconds,
                sleep, TotalSleepSeconds, adjustment, false, _occluded, false, true,
                adjusted, rolledBack, false, monoRegressed, changed, started, ended);
            Last = sample;
            return sample;
        }

        // Explicit occlusion signal from the visibility layer. Time still
        // advances, but occluded intervals never fabricate activity credit.
        public void SetOccluded(bool occluded)
        {
            if (_occluded == occluded) return;
            double now = ReadMonotonic();
            _occluded = occluded;
            _occlusionEdges.Add(new OcclusionEdge { Time = now, Occluded = occluded });
            _occlusionPending = true;
            if (occluded) _occlusionStartedPending = true;
            else _occlusionEndedPending = true;
        }

        RoomClockSample AdvanceAwake(DateTime wall, double mono, bool suspending)
        {
            double wallDelta = (wall - _lastWall).TotalSeconds;
            // High-water mark: a monotonic clock that steps backwards and then
            // returns to an earlier reading must not replay the same interval.
            double startMono = _highMono;
            double rawMono = mono - _highMono;
            bool monoRegressed = rawMono < 0;
            double monoDelta = rawMono > 0 ? rawMono : 0;
            double endMono = mono > startMono ? mono : startMono;
            if (monoDelta > 0) _highMono = mono;
            double adjustment = wallDelta - monoDelta;
            bool adjusted = Math.Abs(adjustment) > _clockTolerance;
            bool rolledBack = adjustment < -_clockTolerance;
            bool longGap = monoDelta > _maxActivityStep;
            bool changed, started, ended;
            ConsumeOcclusion(out changed, out started, out ended);
            double occludedSeconds = ProcessOcclusionEdges(startMono, endMono);
            bool activityAllowed = occludedSeconds <= 0 && !adjusted && !rolledBack &&
                !monoRegressed && !longGap;
            double activity = activityAllowed ? monoDelta : 0;

            ElapsedSeconds += monoDelta;
            AwakeSeconds += monoDelta;
            if (occludedSeconds > 0) TotalOccludedSeconds += occludedSeconds;
            WallTime = wall;
            Daylight = DaylightAt(wall);
            _lastWall = wall;
            if (suspending) _suspended = true;
            var sample = Snapshot(wall, monoDelta, activity, ElapsedSeconds, AwakeSeconds,
                0, TotalSleepSeconds, adjustment, _suspended, _occluded, suspending, false,
                adjusted, rolledBack, longGap, monoRegressed, changed, started, ended);
            Last = sample;
            return sample;
        }

        RoomClockSample Snapshot(DateTime wall, double delta, double activity, double elapsed,
            double awake, double sleep, double totalSleep, double adjustment, bool suspended,
            bool occluded, bool justSuspended, bool justResumed, bool adjusted, bool rolledBack,
            bool longGap, bool monoRegressed, bool occlusionChanged, bool occlusionStarted,
            bool occlusionEnded)
        {
            return new RoomClockSample(wall, DaylightAt(wall), delta, activity, elapsed, awake,
                sleep, totalSleep, adjustment, suspended, occluded, justSuspended, justResumed,
                adjusted, rolledBack, longGap, monoRegressed, occlusionChanged,
                occlusionStarted, occlusionEnded);
        }

        // An occlusion edge may start and end between two samples. Preserve
        // both edges and subtract their overlap from activity credit; the
        // interval still counts as real elapsed time.
        double ProcessOcclusionEdges(double start, double end)
        {
            double cursor = start;
            bool occluded = _occlusionAtLastSample;
            double covered = 0;
            while (_occlusionEdges.Count > 0)
            {
                var edge = _occlusionEdges[0];
                if (edge.Time > end) break;
                _occlusionEdges.RemoveAt(0);
                double at = edge.Time;
                if (at < cursor) at = cursor;
                else if (at > end) at = end;
                if (at > cursor && occluded) covered += at - cursor;
                cursor = at;
                occluded = edge.Occluded;
            }
            if (end > cursor && occluded) covered += end - cursor;
            _occlusionAtLastSample = occluded;
            return covered;
        }

        void ConsumeOcclusion(out bool changed, out bool started, out bool ended)
        {
            changed = _occlusionPending;
            started = _occlusionStartedPending;
            ended = _occlusionEndedPending;
            _occlusionPending = false;
            _occlusionStartedPending = false;
            _occlusionEndedPending = false;
        }

        double ReadMonotonic()
        {
            double value = _monotonicSeconds();
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new InvalidOperationException("Monotonic clock returned a non-finite value");
            return value;
        }

        static double DefaultMonotonic()
        {
            return (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
        }
    }
}
#endif

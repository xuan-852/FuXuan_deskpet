using System;

namespace FuXuanPet.Core.Continuum
{
    public enum FocalContinuumState
    {
        Companion = 0,
        Retreating = 1,
        InnerWorld = 2,
        Returning = 3,
    }

    /// <summary>
    /// "Dusk retreat -> solitude -> serendipitous catch" camera/light distance director.
    /// Pure state machine; does not write bones. Camera pull-back, moon halo and star
    /// convergence are read by Model3DRenderer.Continuum after BodyPoseCommit framing.
    /// Return duration is hard-clamped to [0.2, 1.2] seconds and hard interrupts while
    /// already Returning never reset the elapsed timer, so catch is always bounded.
    /// </summary>
    public sealed class FocalContinuum
    {
        public const float MinReturnSeconds = 0.2f;
        public const float MaxReturnSeconds = 1.2f;

        public FocalContinuumState State { get; private set; } = FocalContinuumState.Companion;
        public float RetreatAfterIdleSeconds { get; set; } = 60f;
        // A quiet keyboard is not an instruction to leave or return.
        // Explicit entry, finite holds and direct interruptions remain available.
        public bool FollowOsIdle { get; set; } = true;
        public float RetreatDurationSeconds { get; set; } = 4.5f;
        public float ReturnDurationSeconds { get; private set; } = 0.95f;
        public float LastReturnDurationSeconds { get; private set; } = -1f;
        public int CompletedReturnCount { get; private set; }

        /// <summary>When true, companion proactive autonomy (strolls/unrequested chores) must yield.</summary>
        public bool SuppressProactive => State != FocalContinuumState.Companion;

        /// <summary>Camera pull-back / dusk warmth weight in [0,1].</summary>
        public float RetreatAmount { get; private set; }
        /// <summary>Moonlight halo + star-mote ring weight in [0,1].</summary>
        public float MoonAmount { get; private set; }
        /// <summary>Centripetal convergence toward her heart during Returning in [0,1].</summary>
        public float ConvergeAmount { get; private set; }
        /// <summary>Brief warm catch glint in [0,1].</summary>
        public float CatchGlint { get; private set; }

        private double _stateElapsed;
        private double _activeRetreatDuration;
        private double _holdSeconds; // >0: auto-begin return after this InnerWorld hold; <=0: hold until presence.
        private bool _manualHold;    // explicit TriggerAloneNow: low OS idle must not bounce straight back.
        private double _returnElapsed;

        public FocalContinuum(float retreatAfterIdleSeconds = 60f, float returnDurationSeconds = 0.95f)
        {
            RetreatAfterIdleSeconds = Math.Max(3f, retreatAfterIdleSeconds);
            SetReturnDuration(returnDurationSeconds);
        }

        public void SetReturnDuration(float seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds)) seconds = 0.95f;
            ReturnDurationSeconds = Math.Max(MinReturnSeconds, Math.Min(MaxReturnSeconds, seconds));
        }

        public void TriggerAloneNow(float holdSeconds = 0f)
        {
            if (State == FocalContinuumState.Retreating || State == FocalContinuumState.InnerWorld) return;
            State = FocalContinuumState.Retreating;
            _stateElapsed = 0;
            _activeRetreatDuration = 1.5f; // compact dusk phase for an explicit request
            _holdSeconds = Math.Max(0f, holdSeconds);
            _manualHold = _holdSeconds > 0;
            RefreshVisuals();
        }

        public bool ForceReturn()
        {
            if (State == FocalContinuumState.Companion || State == FocalContinuumState.Returning) return false;
            BeginReturn();
            return true;
        }

        public void Step(float deltaSeconds, float osIdleSeconds, bool hardInterrupt)
        {
            float dt = float.IsNaN(deltaSeconds) || deltaSeconds <= 0f ? 0f : Math.Min(deltaSeconds, 1f);
            float idle = float.IsNaN(osIdleSeconds) ? 0f : Math.Max(0f, osIdleSeconds);
            bool presence = FollowOsIdle && idle < 2.5f;

            switch (State)
            {
                case FocalContinuumState.Companion:
                    if (FollowOsIdle && idle >= RetreatAfterIdleSeconds && !hardInterrupt)
                    {
                        State = FocalContinuumState.Retreating;
                        _stateElapsed = 0;
                        _activeRetreatDuration = Math.Max(0.2, RetreatDurationSeconds);
                        _holdSeconds = 0;
                    }
                    break;

                case FocalContinuumState.Retreating:
                    if (hardInterrupt || (presence && !_manualHold)) { BeginReturn(); break; }
                    _stateElapsed += dt;
                    if (_stateElapsed >= _activeRetreatDuration)
                    {
                        State = FocalContinuumState.InnerWorld;
                        _stateElapsed = 0;
                    }
                    break;

                case FocalContinuumState.InnerWorld:
                    if (hardInterrupt || (presence && !_manualHold) || (_holdSeconds > 0 && _stateElapsed >= _holdSeconds))
                    {
                        BeginReturn();
                        break;
                    }
                    _stateElapsed += dt;
                    break;

                case FocalContinuumState.Returning:
                    // Never reset _returnElapsed here: continuous mouse/drag input must
                    // still complete the catch inside ReturnDurationSeconds.
                    _returnElapsed += dt;
                    if (_returnElapsed >= ReturnDurationSeconds)
                    {
                        LastReturnDurationSeconds = (float)_returnElapsed;
                        CompletedReturnCount++;
                        State = FocalContinuumState.Companion;
                        _stateElapsed = 0;
                    }
                    break;
            }
            RefreshVisuals();
        }

        private void BeginReturn()
        {
            State = FocalContinuumState.Returning;
            _manualHold = false;
            _returnElapsed = 0;
            _stateElapsed = 0;
        }

        private void RefreshVisuals()
        {
            switch (State)
            {
                case FocalContinuumState.Companion:
                    RetreatAmount = 0f;
                    MoonAmount = 0f;
                    ConvergeAmount = 0f;
                    CatchGlint = 0f;
                    break;
                case FocalContinuumState.Retreating:
                {
                    float t = Clamp01((float)(_stateElapsed / Math.Max(0.01, _activeRetreatDuration)));
                    RetreatAmount = Smooth(t);
                    MoonAmount = Smooth(Clamp01((t - 0.3f) / 0.7f));
                    ConvergeAmount = 0f;
                    CatchGlint = 0f;
                    break;
                }
                case FocalContinuumState.InnerWorld:
                    RetreatAmount = 1f;
                    MoonAmount = 1f;
                    ConvergeAmount = 0f;
                    CatchGlint = 0f;
                    break;
                case FocalContinuumState.Returning:
                {
                    float u = Clamp01((float)(_returnElapsed / ReturnDurationSeconds));
                    float remain = 1f - Smooth(u);
                    RetreatAmount = remain;
                    MoonAmount = remain;
                    ConvergeAmount = Smooth(Clamp01(u / 0.85f));
                    float glintPhase = Clamp01(u / 0.6f);
                    CatchGlint = (float)Math.Sin(glintPhase * Math.PI) * remain * 2.2f;
                    CatchGlint = Math.Min(1f, CatchGlint);
                    break;
                }
            }
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Smooth(float t) => t * t * (3f - 2f * t);
    }
}

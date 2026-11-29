using UnityEngine;

namespace FuXuanPet.Core.M1
{
    [CreateAssetMenu(menuName = "Fu Xuan/M1 Micro Life Profile")]
    public sealed class MicroLifeProfile : ScriptableObject
    {
        public bool enabledByDefault = true;
        [Min(0.01f)] public float fadeInSeconds = 0.52f;
        [Min(0.01f)] public float fadeOutSeconds = 0.24f;
        [Range(0f, 1f)] public float vigorousBreathWeight = 0.28f;

        [Header("Blink")]
        public Vector2 blinkIntervalSeconds = new Vector2(2.25f, 5.4f);
        [Range(0f, 1f)] public float doubleBlinkProbability = 0.21f;
        [Min(0f)] public float doubleBlinkGapSeconds = 0.12f;
        [Min(0.01f)] public float closeSeconds = 0.065f;
        [Min(0f)] public float closedSeconds = 0.025f;
        [Min(0.01f)] public float openSeconds = 0.115f;
        public AnimationCurve closeCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        public AnimationCurve openCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);

        [Header("Breathing")]
        public Vector2 breathPeriodSeconds = new Vector2(3.6f, 5.5f);
        [Min(0f)] public float spinePitchDegrees = 1.15f;
        [Min(0f)] public float chestPitchDegrees = 2.15f;
        [Min(0f)] public float shoulderLiftDegrees = 1.75f;
        [Min(0f)] public float armFollowDegrees = 1.65f;
        [Range(0f, 0.5f)] public float armPhaseDelay = 0.10f;

        [Header("Idle sway")]
        [Min(0f)] public float swayFrequencyHz = 0.22f;
        [Min(0f)] public float pelvisRollDegrees = 1.05f;
        [Min(0f)] public float spineRollDegrees = 2.1f;

        [Header("Idle saccade")]
        public Vector2 saccadeLimitDegrees = new Vector2(3.1f, 1.35f);
        public Vector2 saccadeDwellSeconds = new Vector2(1.45f, 3.8f);
        [Min(0.1f)] public float saccadeSpeedDegreesPerSecond = 28f;
    }
}

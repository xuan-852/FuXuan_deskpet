using UnityEngine;

namespace FuXuanPet.Core.M2
{
    [CreateAssetMenu(menuName = "Fu Xuan/Screen Perception Profile")]
    public sealed class ScreenPerceptionProfile : ScriptableObject
    {
        [Min(0.03f)] public float activityPollSeconds = 0.12f;
        [Min(0f)] public float mouseMovementPixels = 6f;
        [Min(0f)] public float mouseQuietSeconds = 0.55f;
        [Range(0.1f, 2f)] public float sampleHz = 2f;
        [Range(0.01f, 1f)] public float blockDifference = 0.22f;
        [Range(0.01f, 1f)] public float hotspotStrength = 0.28f;
        [Min(0.1f)] public float targetTtlSeconds = 5f;
        [Min(0f)] public float fatigueDecayPerSecond = 0.35f;
        [Min(0f)] public float fatiguePerObservation = 0.22f;
        public Vector3 observationWeights = new Vector3(0.72f, 0.87f, 1.32f);
        [Min(0f)] public float randomTemperature = 0.10f;
        [Min(0f)] public float turnDelaySeconds = 0.28f;
        [Range(30f, 115f)] public float maxBodyYaw = 96f;
        [Range(0.10f, 1f)] public float screenDepthMeters = 0.33f;
        [Min(0f)] public float responseHoldSeconds = 1.65f;
    }
}

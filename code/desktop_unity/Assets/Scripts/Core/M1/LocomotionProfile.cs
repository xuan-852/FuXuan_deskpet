using UnityEngine;

namespace FuXuanPet.Core.M1
{
    [CreateAssetMenu(menuName = "Fu Xuan/M1 Locomotion Profile")]
    public sealed class LocomotionProfile : ScriptableObject
    {
        public AnimationClip turnLeftClip;
        public AnimationClip turnRightClip;
        public AnimationClip walkStartClip;
        public AnimationClip walkLoopClip;
        public AnimationClip walkStopClip;

        [Header("Supporting steps")]
        [Min(1f)] public float turnThreshold = 12f;
        [Range(5f, 60f)] public float turnStepAngle = 32f;
        [Range(25f, 65f)] public float travelFacing = 36f;
        [Min(0.01f)] public float shortTravelDistance = 0.27f;
        [Min(0.01f)] public float strideLength = 0.19f;
        [Min(0.05f)] public float walkSpeed = 0.36f;
        [Min(0.1f)] public float rootMotionMatch = 1f;
        [Min(0.12f)] public float turnStepSeconds = 0.39f;
        [Min(0.12f)] public float stopStepSeconds = 0.48f;
        [Range(0.05f, 0.65f)] public float stopStrideFraction = 0.29f;
        [Range(0.05f, 0.65f)] public float leadFootFraction = 0.28f;
        [Range(0.01f, 0.12f)] public float swingHeight = 0.044f;
        [Range(0f, 1f)] public float clipSwingInfluence = 0.35f;
        [Range(0f, 0.07f)] public float supportPelvisDip = 0.024f;
        [Range(0f, 0.05f)] public float supportSway = 0.015f;

        [Header("Pose transitions")]
        [Min(0.01f)] public float fadeIn = 0.14f;
        [Min(0.01f)] public float fadeOut = 0.21f;
        [Range(0f, 1f)] public float armAndTorsoWeight = 0.64f;
        [Tooltip("An explicitly replaced slot takes precedence over the locally installed mocap.")]
        public bool preferInstalledMocap = true;
    }
}

using UnityEngine;

namespace FuXuanPet.Core.M1
{
    [CreateAssetMenu(menuName = "Fu Xuan/M1 Landing Profile", fileName = "LandingProfile")]
    public sealed class M1LandingProfile : ScriptableObject
    {
        [Tooltip("A generic Fu Xuan or retargetable humanoid clip. Frame zero is the blending reference.")]
        public AnimationClip landingCushionClip;
        [Min(0.01f)] public float fadeIn = 0.07f;
        [Min(0.01f)] public float fadeOut = 0.20f;
        public AnimationCurve blendCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Header("Contact response")]
        [Min(0f)] public float quietImpact = .65f;
        [Min(.01f)] public float fullImpact = 3.45f;
        [Min(.01f)] public float fullDrop = .68f;
        [Header("Desktop grab anchors")]
        [Range(.001f, .2f)] public float grabRadiusOfHeight = .036f;
        [Range(0f, 1f)] public float shoulderTowardsChest = .24f;
        [Min(0f)] public float collarRise = .09f;
        [Min(0f)] public float collarDepth = .045f;
        [Min(0f)] public float maxMouseLift = .55f;
        [Range(0f, 90f)] public float maxMouseTilt = 38f;
    }
}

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
    }
}

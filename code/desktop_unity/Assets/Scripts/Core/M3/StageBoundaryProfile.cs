using UnityEngine;

namespace FuXuanPet.Core.M3
{
    [CreateAssetMenu(menuName = "Fu Xuan/Desktop Stage Boundary Profile")]
    public sealed class StageBoundaryProfile : ScriptableObject
    {
        [Range(0f, .45f)] public float leftEdge;
        [Range(.55f, 1f)] public float rightEdge = 1f;
        public bool allowCrossing = true;
        [Min(0)] public int maxCrossDepth = 64;
        [Min(1)] public int restDepthAtUnitScale = 36;
        [Min(1)] public int returnClearance = 74;
        [Range(0f, 1f)] public float peekDepthRatio = .22f;

        [Header("Presentation")]
        [Range(0, 255)] public int hitAlpha = 80;
        [Range(0f, 28f)] public float maxSpineLean = 28f;
        [Range(0f, 1f)] public float maxLookAtOffset = .72f;
        [Range(0f, 60f)] public float maxTurnWhileOutside = 15f;
        [Min(.02f)] public float leanDampingSeconds = .4f;
    }
}

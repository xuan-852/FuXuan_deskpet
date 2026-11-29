using UnityEngine;

namespace FuXuanPet.Core.M1
{
    public enum RigMorph { Blink }

    public enum CanonicalExpression
    {
        Blink, MouthA, MouthI, MouthU, MouthE, MouthO, BrowRaised, EyeWide, EyeSquint, Count
    }

    [CreateAssetMenu(menuName = "Fu Xuan/Character Rig Profile")]
    public sealed class CharacterRigProfile : ScriptableObject
    {
        [SerializeField] private string blink;

        [System.Serializable]
        private struct ExpressionBinding
        {
            public CanonicalExpression channel;
            public string shape;
        }

        [SerializeField] private ExpressionBinding[] expressions;

        public int ResolveExpression(SkinnedMeshRenderer skin, CanonicalExpression channel)
        {
            if (channel == CanonicalExpression.Blink) return ResolveMorph(skin, RigMorph.Blink);
            if (skin == null || skin.sharedMesh == null || expressions == null) return -1;

            foreach (var binding in expressions)
                if (binding.channel == channel && !string.IsNullOrEmpty(binding.shape))
                    return skin.sharedMesh.GetBlendShapeIndex(binding.shape);
            return -1;
        }

        public Transform ResolveBone(Animator rig, HumanBodyBones id) =>
            rig != null && rig.isHuman ? rig.GetBoneTransform(id) : null;

        public int ResolveMorph(SkinnedMeshRenderer skin, RigMorph id)
        {
            string shape = id == RigMorph.Blink ? blink : null;
            return skin != null && skin.sharedMesh != null && !string.IsNullOrEmpty(shape)
                ? skin.sharedMesh.GetBlendShapeIndex(shape) : -1;
        }
    }
}

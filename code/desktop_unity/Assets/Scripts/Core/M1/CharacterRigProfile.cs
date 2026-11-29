using UnityEngine;

namespace FuXuanPet.Core.M1
{
    public enum RigMorph { Blink }

    [CreateAssetMenu(menuName = "Fu Xuan/Character Rig Profile")]
    public sealed class CharacterRigProfile : ScriptableObject
    {
        [SerializeField] private string blink;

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

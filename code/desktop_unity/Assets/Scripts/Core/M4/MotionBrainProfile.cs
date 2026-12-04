using UnityEngine;

namespace FuXuanPet.Core.M4
{
    [CreateAssetMenu(menuName = "Fu Xuan/M4/Motion Brain Profile")]
    public sealed class MotionBrainProfile : ScriptableObject
    {
        public bool enableMotionMatching;
        [Header("Fast turn secondary motion (degrees, seconds)")]
        public float fastTurnStart, fastTurnFull;
        public int tailDepth;
        public float tailDrag, tailAngularSpeed, tailMaxSwing;
        public string databaseResource = "M4/MotionMatching";
        [Min(1)] public int searchEveryFrames = 7;
        [Range(48, 4096)] public int searchNodeBudget = 440;
        [Min(0)] public float trajectoryWeight = 1.15f;
        [Min(0)] public float poseWeight = .78f;
        [Min(0)] public float switchCost = 1.2f;
        [Min(.01f)] public float inertializationHalfLife = .095f;
        [Min(0)] public float switchCooldown = .13f;
        [Min(.04f)] public float speedAcceleration = 1.10f;
        [Min(.04f)] public float speedBraking = 1.30f;
        [Min(1)] public float turnSpeed = 105f;
        [Min(1)] public float turnAcceleration = 330f;
        [Min(.005f)] public float settledSpeed = .055f;
        [Min(.5f)] public float settledAngle = 4.5f;
        [Range(8f, 45f)] public float walkStartHeadingTolerance = 22f;
        [Range(0, 1)] public float turningTranslation = .15f;
        [Range(0, 1)] public float authoredSpeedWeight = .26f;
        [Range(0, 1)] public float authoredYawWeight = .37f;
        [Range(0, .5f)] public float doubleSupportTurn = .21f;
        public bool pinSupportFeet = true;
        [Min(.005f)] public float footPinFade = .066f;
        [Min(.01f)] public float maxFootCorrection = .092f;
        [Range(5f, 90f)] public float maxPlantedSoleTilt = 40f;
        [Range(5f, 45f)] public float maxLateralSoleTilt = 18f;
    }
}

#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.Autonomy;

namespace FuXuanPet.Core.M4
{
    public readonly struct HandDecision
    {
        public readonly bool Guided;
        public readonly FingerSynergyId Finger;

        public HandDecision(bool guided, FingerSynergyId finger)
        {
            Guided = guided;
            Finger = finger;
        }
    }

    public delegate HandDecision HandPolicy(bool available, bool flow, bool vigil,
        M18Plan plan, bool visible, FingerSynergyId finger);

    // The caller owns control and pose safety. A hand policy can only relinquish
    // guidance or select a finger synergy on the existing pose layer.
    public static class HandGuidance
    {
        public static HandDecision Legacy(bool available, bool flow, bool vigil,
            M18Plan plan, bool visible, FingerSynergyId finger)
            => new HandDecision(available && (!flow || vigil), finger);

        public static HandDecision Steady(bool available, bool flow, bool vigil,
            M18Plan plan, bool visible, FingerSynergyId finger)
        {
            if (!available || finger == FingerSynergyId.GuardedFold)
                return new HandDecision(false, finger);

            // Preserve an established chin support across typing. Visual attention
            // alone never gives the fingers a target, including a moving cursor.
            bool supporting = plan.Focus == M18Focus.Hand && plan.Brace > 0f;
            bool carrying = plan.Focus == M18Focus.Hand && plan.Carrying;
            bool contact = plan.Focus == M18Focus.Object &&
                (plan.ContactSide == 1 || plan.ContactSide == -1);
            bool reaching = plan.Reach > 0f && plan.Reach <= 1f &&
                (plan.Side == 1 || plan.Side == -1) &&
                (plan.Focus == M18Focus.Hand || plan.Focus == M18Focus.Cue ||
                 plan.Focus == M18Focus.Object && visible);
            bool guide = flow ? vigil && supporting : supporting || carrying || contact || reaching;
            return new HandDecision(guide, guide ? finger : FingerSynergyId.RelaxedCurl);
        }
    }
}
#endif

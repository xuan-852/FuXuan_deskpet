#if UNITY_EDITOR || FX_DAILY
namespace FuXuanPet.Core.M4
{
    // The renderer retains authority checks. A replacement cannot re-enable
    // perception or pass an off-stage target into the private activity.
    public readonly struct PersonalActivity
    {
        public readonly M18Input Input;
        public readonly bool Independent;

        PersonalActivity(M18Input input, bool independent)
        {
            Input = input;
            Independent = independent;
        }

        // Private activity can follow the actual wrist or survey free space.
        // It cannot reattach to the last pointer, star, or window.
        public static bool CanLook(M18Plan plan) => !plan.Desktop &&
            (plan.Look == M18Focus.Hand || plan.Look == M18Focus.Horizon);

        public static PersonalActivity Resolve(M18Input input, ILifeContinuity provider)
        {
            if (provider == null || !input.Away || input.Revoked || input.Cancel ||
                input.Activity == FuXuanPet.Core.Autonomy.CompanionActivity.EngageUser ||
                !input.Free || input.Sense.Call || provider.LocalInput(input).Away)
                return new PersonalActivity(input,false);
            input.Away = false;
            input.Desktop = default;
            input.Inquiry = default;
            input.Sense = default;
            input.CueY = input.CellX = input.CellY = 0;
            return new PersonalActivity(input,true);
        }
    }
}
#endif

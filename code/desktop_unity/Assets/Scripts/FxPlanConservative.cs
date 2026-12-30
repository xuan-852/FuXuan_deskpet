#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;

// Optional goal policy. Replacing plan.goal in the profile is its only hookup.
// Keep support, carried poses and the original wrist attribution intact.
public static class FxPlanConservative
{
    const string Id = "plan.goal.conservative";

    [FxExport(Id)]
    static FxUnit Create() => FxPlan.Goal(Id, (frame, motion) =>
    {
        var plan = motion.Plan;
        if (!plan.Carrying && plan.Brace == 0 && plan.Reach > 0)
        {
            float risk = plan.Side > 0 ? plan.LeftRisk : plan.RightRisk;
            if (risk > 0) plan.Reach *= 1 - .5f * Math.Min(risk, 1f);
        }
        return new M18Goal(plan);
    });
}
#endif

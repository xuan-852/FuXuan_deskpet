#if UNITY_EDITOR || FX_DAILY
// An opt-in visual policy for comparing planners on the same body. It cannot
// see the renderer or prescribe a hand target, pose or sequence of movements.
public sealed class AttentivePlanner : IMindPlanner
{
    [FxExport("planner.attentive")]
    static FxUnit Create() => FxMind.Planner("planner.attentive", _ => new AttentivePlanner());

    public MindProposal Decide(MindObservation s)
    {
        if (!s.CanAct || s.Pending || s.Walking) return default;
        if (s.View.Desktop && s.View.VisualId > 0 && s.View.Gain > 0)
            return new MindProposal { Look=MindTarget.Desktop, VisualId=s.View.VisualId,
                FollowWithHead=true, HoldTravel=true };
        if (s.HasCue)
            return new MindProposal { Look=MindTarget.Cue, FollowWithHead=true };
        return default;
    }
}
#endif

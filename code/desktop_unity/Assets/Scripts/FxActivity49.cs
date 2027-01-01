#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using Frame = FxRuntime.PlanFrame;
using Draft = FxRuntime.PlanDraft;
using Id = FuXuanPet.Soul.Activity47Ids;

// Opt in per resident. The real monitor observation remains unchanged. Only
// a measured stage, never a desktop target, is handed to a private activity.
public sealed class FxActivity49 : IndependentContinuity
{
    [FxExport("continuity.space49")]
    public static FxUnit Install() => FxUnit.Provide("continuity.space49",FxDomain.Startup,
        FxRuntime.ContinuityFactory, _ => () => new FxActivity49());

    // A trip belongs to the activity that actually started it. It is renewed
    // on fresh observations only. Neither a new ticket nor a stale walk can
    // turn an earlier work-area exit into a private excursion.
    public readonly struct Trip
    {
        readonly long ticket, epoch;
        readonly string id;
        readonly double at;
        public bool Active => ticket>0;
        public Trip(Activity47Choice g, long control, double now)
        { ticket=g.Ticket; id=g.Id; epoch=control; at=now; }

        public bool Owns(Activity47Choice g, Frame f) =>
            Active && g.Authoritative && g.Active && ticket==g.Ticket && id==g.Id &&
            (id==Id.Move || id==Id.Starlight) && epoch==f.Observation.Desktop.Control &&
            f.Now>=at && f.Now-at<=.8 && Clear(f);
    }

    public static bool PrivateFrame(Frame f,Trip trip,Activity47Choice grant,out Frame local) =>
        FxActivity48.PrivateFrame(f,trip.Owns(grant,f),out local);

    public static bool Clear(Frame f)
    {
        var o=f.Observation;
        var d=o.Desktop;
        return f.Personal.Independent && o.Away && o.Free && !o.Revoked && !o.Cancel &&
            !o.Sense.Call && o.Sense.Strength==0 && !f.Workspace.Valid && !f.Workspace.Busy &&
            !f.Minimal && f.Room && d.Valid && d.OnGround && !d.Declined && o.SupportSide==0 &&
            f.Stage.Right>f.Stage.Left && f.Ppm>0 && f.Ppm<float.PositiveInfinity &&
            f.Height>0 && f.Height<float.PositiveInfinity && f.Now>=0 && f.Now<double.PositiveInfinity;
    }

    // A usable exhibition side removes the urgency to clear space. The
    // underlying stiffness, fatigue, repetition and completion scores remain.
    public static float SpaceNeed(float edge, bool canExhibit) => canExhibit ? .18f*edge : edge;

    public static Draft PrivateDraft(Draft request, Activity47Choice g, bool stableOrContinuing)
    {
        var result=FxActivity48.Stationary(request);
        var p=result.Plan;
        if (!result.PersonalDrive || !g.Active || !g.Authoritative || g.Ticket<=0 ||
            g.Target!=0 || p.Reach!=0 || p.Brace!=0) return result;
        if (g.Id==Id.Move && p.Motive=="relocate" && g.Started && p.Look==M18Focus.None)
            result.Travel=request.Travel;
        if (g.Id==Id.Starlight && p.Motive=="study41" && p.Look==M18Focus.Horizon &&
            // Once the feet have stopped, settling may take another sample.
            // During that sample keep watching with no travel or turn request.
            stableOrContinuing && request.RoomFacing.HasValue)
        {
            result.RoomFacing=request.RoomFacing;
            result.Approach=request.Approach;
        }
        return result;
    }

    public static bool CanTravel(Frame f,Draft d,Activity47Choice g,bool continuing)
    {
        if (!Clear(f) || !d.PersonalDrive || !g.Active || !g.Authoritative || g.Ticket<=0 ||
            g.Target!=0 || d.Acquired || !d.Plan.HoldTravel || d.Plan.Desktop || d.Plan.Carrying ||
            d.Plan.Step!=0 || d.Plan.Turn!=0 || d.Plan.Reach!=0 || d.Plan.Brace!=0 ||
            d.Plan.Focus!=M18Focus.None || f.Observation.Walking && !continuing) return false;
        if (g.Id==Id.Move)
            return d.Plan.Motive=="relocate" && d.Plan.Look==M18Focus.None &&
                !d.RoomFacing.HasValue && d.Approach==0 &&
                (continuing ? d.Travel==0 : g.Started && d.Travel!=0 && f.Stable);
        return g.Id==Id.Starlight && d.Plan.Motive=="study41" && d.Plan.Look==M18Focus.Horizon &&
            d.Travel==0 && (continuing || f.Stable && d.RoomFacing.HasValue);
    }
}
#endif

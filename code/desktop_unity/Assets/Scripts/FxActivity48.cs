#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using UnityEngine;
using static FxActivity47;

// The same resident still arbitrates every request. These providers only
// change the value of free time and how an unavailable work surface is used.
public static class FxActivity48
{
    // Only the independent continuity provider can authorize private activity.
    // The original observation remains Away in the planner and workspace gate.
    // Skills receive the avatar's stage measurements, never a desktop target.
    public static bool PrivateFrame(FxRuntime.PlanFrame f,out FxRuntime.PlanFrame local)
        => PrivateFrame(f,false,out local);

    internal static bool PrivateFrame(FxRuntime.PlanFrame f,bool ownsWalk,out FxRuntime.PlanFrame local)
    {
        local=f;
        var o=f.Observation;
        var d=o.Desktop;
        // An off-stage input clock affects the shared desktop only. A local
        // flow or a missing host permission cannot create this capability.
        if (!f.Personal.Independent || !o.Away || (!f.Available && !o.Sense.Flow) || f.Minimal ||
            !o.Free || o.Cancel || o.Revoked || o.Sense.Call || o.Sense.Strength!=0 ||
            !d.Valid || !d.OnGround || f.Workspace.Valid || o.Walking && !ownsWalk) return false;
        var body=f.Personal.Input;
        body.Item=default;
        body.Desktop=new DesktopDecisionSample(d.Now,d.Control,ResidentView.DesktopEmpty) {
            LeftRoom=d.LeftRoom,RightRoom=d.RightRoom,Offset=d.Offset,Stature=d.Stature,
            Valid=d.Valid,OnGround=d.OnGround,Declined=d.Declined,Operation=d.Operation
        };
        local=new FxRuntime.PlanFrame(default,f.Bid,body,body,M18Focus.None,f.Personal,
            default,f.Stage,true,false,f.Stable,false,f.X,f.Ppm,f.Height,f.Yaw,f.Now);
        return true;
    }

    public static bool KeepsHands(FxRuntime.PlanDraft d,bool away,bool independent,bool privateStage,bool reserved)
    {
        return away && independent && privateStage && !reserved && d.PersonalDrive &&
            !d.Plan.Desktop && !d.Plan.Carrying && d.Plan.HoldTravel && d.Travel==0 &&
            !d.RoomFacing.HasValue && d.Approach==0 && d.Plan.Step==0 && d.Plan.Turn==0 &&
            (d.Plan.Focus==M18Focus.None || d.Plan.Focus==M18Focus.Hand) &&
            (d.Plan.Look==M18Focus.None || PersonalActivity.CanLook(d.Plan));
    }

    public static FxRuntime.PlanDraft Stationary(FxRuntime.PlanDraft request)
    {
        var p=request.Plan;
        if (p.Desktop || p.Carrying || (p.Look!=M18Focus.None && !PersonalActivity.CanLook(p)) ||
            (p.Focus!=M18Focus.Hand && p.Focus!=M18Focus.None && p.Focus!=M18Focus.Horizon))
            return default;
        // A distant point in her own artwork is a gaze direction, never a wrist target.
        if (p.Focus==M18Focus.Horizon && p.Reach<=0) p.Focus=M18Focus.None;
        if (p.Reach>0 && p.Focus!=M18Focus.Hand) return default;
        p.Step=p.Turn=0;
        p.HoldTravel=true;
        return new FxRuntime.PlanDraft { Plan=p,PersonalDrive=true };
    }

    [FxExport("ability.stars48")]
    static FxUnit Studio() => Install("ability.stars48",new Entry(new Craft(),Channel.Studio));
    [FxExport("ability.ponder48")]
    static FxUnit Reflect() => Install("ability.ponder48",new Entry(new Reflecting(),Channel.Posture));
    [FxExport("ability.room48")]
    static FxUnit Room() => Install("ability.room48",new Entry(new MakeSpace(),Channel.Posture));

    public sealed class Craft : IActivity47
    {
        public string Id => Activity47Ids.Starlight;
        public Activity47Offer Offer(Activity47Input i,Activity47State s,bool continuing)
        {
            var p=Activity47Offers.Starlight.Offer(i,s,continuing);
            // An unfinished object has value even before a new stimulus.
            // Let a salient event win a fresh bid. Flow interrupts immediately.
            p.Appeal=.43f + .12f*i.Curiosity + .11f*s.Interest + .06f*s.Energy
                - .21f*s.Fatigue - .12f*s.Sleepiness;
            if (i.WorkshopId>0) p.Appeal+=.11f;
            p.Repeat=.63f;
            return p;
        }
    }

    public sealed class Reflecting : IActivity47
    {
        public string Id => Activity47Ids.Support;
        public Activity47Offer Offer(Activity47Input i,Activity47State s,bool continuing)
        {
            var p=Activity47Offers.Support.Offer(i,s,continuing);
            // Only the measured cheek / fingertip contact can support a
            // sustained reflection. An occupied arm is never borrowed.
            p.Appeal=.22f + .21f*i.Absorption + .09f*s.Interest + .06f*s.Fatigue;
            p.Commitment=.68f;
            p.Repeat=.84f;
            return p;
        }
    }

    // All geometry here is in metres. Leave a little clearance after walking
    // and decline a corridor that cannot fit the body and the exhibit together.
    public static float Clearance(float left,float right)
    {
        if (!(right>=0 && right<=1.91f && left>0 && left<float.PositiveInfinity)) return 0;
        float step=Mathf.Clamp(2.12f-right,.42f,1.47f);
        return left-step>=.66f && left+right>=2.78f ? step : 0;
    }

    public sealed class MakeSpace : IActivity47, IWorkshopRoom
    {
        public float LeftwardMetres(float leftMetres,float rightMetres) => Clearance(leftMetres,rightMetres);
        public string Id => Activity47Ids.Move;
        public Activity47Offer Offer(Activity47Input i,Activity47State s,bool continuing)
        {
            var p=Activity47Offers.Move.Offer(i,s,continuing);
            if (!continuing && i.WorkshopStep>0 && !i.Flow && i.CanMove && i.Stable &&
                i.HandsFree && !i.Walking && !i.CanCreate && i.WorkshopId==0)
            {
                p.Available=true;
                p.Appeal=.62f+.14f*s.Interest;
            }
            return p;
        }
    }
}
#endif

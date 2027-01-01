#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using System.Linq;
using FuXuanPet.Soul;
using FuXuanPet.Core.M4;
using static FxRuntime;

namespace FuXuanPet.Core.M4
{
    // Additional facts only. Sensor permissions and measured wrists still come
    // from the validated world snapshot. No Unity references cross clocks.
    public partial struct M18Input
    {
        internal ActivityContext47 Context47;
    }
    public partial struct M18Plan
    {
        internal ActivityDecision47 Decision47;
        public Activity47Choice ActivityChoice => Decision47.Choice;
    }
}

internal struct ActivityContext47
{
    internal bool Move, Create, Hands, Blocked, Attentive, Flow, PostureBlocked, Private, PrivateMove;
    internal float SpaceNeed, Salience, WorkshopStep;
    internal long Target, WorkshopId;
    internal bool QuietClear51;
    internal Activity47Receipt Prior;
}

internal readonly struct ActivityDecision47
{
    internal readonly Activity47Input Input;
    internal readonly Activity47Choice Choice;
    internal readonly Activity47State State;
    internal readonly Activity47End End;
    internal readonly bool Spaced;
    internal ActivityDecision47(Activity47Input input, Activity47Choice choice, Activity47State state, Activity47End end)
    { Input = input; Choice = choice; State = state; End = end; Spaced = true; }
    internal ActivityDecision47(Activity47Input input, Activity47Choice choice, Activity47 mind)
    { Input = input; Choice = choice; State = mind.State; End = mind.LastEnd; Spaced = mind.Spaced; }
}

// Detached extension contract: a skill cannot touch a motor or decide when to run.
// Its receipt describes the already measured interval, not the returned request.
public interface IActivitySkill47
{
    M18Plan Execute(Activity47Choice grant, Activity47State state, M18Input world,
        out float travel, out Activity47Receipt measured);
    void Reset();
}

public interface IWorkshopRoom
{
    float LeftwardMetres(float leftMetres, float rightMetres);
}

public static class FxActivity47
{
    const string Prefix = "activity/offer/";
    internal enum Channel { Posture, Watch, Studio, External }
    internal sealed class Entry
    {
        internal string Provider { get; private set; }
        internal Entry Exported(string id)
        {
            if (Provider != null && Provider != id) throw new InvalidDataException("Capability reused across providers");
            Provider = id;
            return this;
        }
        internal readonly IActivity47 Offer;
        internal readonly Channel Kind;
        internal readonly Func<IActivitySkill47> Create;
        internal Entry(IActivity47 offer, Channel kind, Func<IActivitySkill47> create = null)
        { Offer = offer ?? throw new ArgumentNullException(nameof(offer)); Kind = kind; Create = create; }
    }

    internal static readonly FxPort<Entry[]> Catalog = new FxPort<Entry[]>("activity/abilities");
    internal static readonly FxPort<bool> Authority = new FxPort<bool>("activity/owner");
    internal static readonly FxPort<bool> Mode = new FxPort<bool>("activity/enabled");
    internal static FxUnit Install(string id, Entry capability)
    {
        if (string.IsNullOrWhiteSpace(capability.Offer.Id)) throw new ArgumentException("Missing activity ID");
        var port = new FxPort<Entry>(Prefix + capability.Offer.Id);
        return FxUnit.Provide(id,FxDomain.Startup,port,_ => capability.Exported(id));
    }
    public static FxUnit Ability(string id, IActivity47 offer, Func<IActivitySkill47> create) =>
        Install(id,new Entry(offer,Channel.External,create ?? throw new ArgumentNullException(nameof(create))));

    [FxExport("ability.quiet47")] static FxUnit Quiet() =>
        Install("ability.quiet47",new Entry(Activity47Offers.Quiet,Channel.Posture));
    [FxExport("ability.rest47")] static FxUnit Rest() =>
        Install("ability.rest47",new Entry(Activity47Offers.Rest,Channel.Posture));
    [FxExport("ability.observe47")] static FxUnit Observe() =>
        Install("ability.observe47",new Entry(Activity47Offers.Observe,Channel.Watch));
    [FxExport("ability.move47")] static FxUnit Move() =>
        Install("ability.move47",new Entry(Activity47Offers.Move,Channel.Posture));
    [FxExport("ability.stars47")] static FxUnit Stars() =>
        Install("ability.stars47",new Entry(Activity47Offers.Starlight,Channel.Studio));
    [FxExport("ability.stretch47")] static FxUnit Stretch() =>
        Install("ability.stretch47",new Entry(Activity47Offers.Stretch,Channel.Posture));
    [FxExport("ability.cover47")] static FxUnit Cover() =>
        Install("ability.cover47",new Entry(Activity47Offers.Cover,Channel.Posture));
    [FxExport("ability.support47")] static FxUnit Support() =>
        Install("ability.support47",new Entry(Activity47Offers.Support,Channel.Posture));

    [FxExport("opportunity.collect47")] static FxUnit Assemble() =>
        FxUnit.Collect<Entry>("opportunity.collect47",FxDomain.Startup,Prefix,Catalog);
    [FxExport("planner.soul47")] static FxUnit Plan() => Controller("planner.soul47",true);
    [FxExport("planner.spaced47")] static FxUnit Spaced() => Controller("planner.spaced47",true,true);
    [FxExport("planner.continuous51")] static FxUnit Continuous() => Controller("planner.continuous51",true,true,true);
    [FxExport("planner.silent47")] static FxUnit None() => Controller("planner.silent47",false);

    static FxUnit Controller(string id, bool active, bool spaced=false, bool continuous=false) =>
        FxUnit.Define(id,FxDomain.Startup,new FxPort[]{Catalog},
            new FxPort[]{Brain,FxMind.SoulOwner,Authority,Mode},(data,publish) =>
        {
            var choices = active ? data.Read(Catalog).Select(e => e.Offer).ToArray() : Array.Empty<IActivity47>();
            publish.Write(Brain,new ResidentStrategy(ResidentPolicy.A, resident =>
            {
                var self = new Activity47(resident.Seed,choices,spaced,continuous);
                return input => Decide(self,input);
            }));
            publish.Write(FxMind.SoulOwner,true);
            publish.Write(Authority,true);
            publish.Write(Mode,active);
        });

    internal static M18Plan Decide(Activity47 self, M18Input s)
    {
        var d = s.Desktop;
        var c = s.Context47;
        bool invalid = s.Revoked || !d.Valid || !d.OnGround;
        bool permitted = !invalid && s.Free && !s.Cancel && (!s.Away || c.Private) && !s.Sense.Call && !c.Blocked;
        bool shared = permitted && !s.Away;
        bool flow = (s.Sense.Flow && !(s.Away && c.Private)) || c.Flow;
        var i = new Activity47Input {
            Now=d.Now, Epoch=d.Control, Allowed=permitted && !flow, Revoked=invalid,
            QuietClear51=self.Continuous && shared && flow && c.QuietClear51 && !s.GoalPending &&
                s.Stable && !s.Walking && c.Target==0 && !c.Attentive,
            Stable=s.Stable, HandsFree=permitted && c.Hands, Walking=s.Walking, PostureBlocked=c.PostureBlocked,
            CanMove=permitted && c.Move && (shared || c.PrivateMove && c.Private), CanCreate=permitted && c.Create, WorkshopId=c.WorkshopId,
            CanObserve=shared && c.Attentive && c.Target>0, Flow=flow,
            Target=shared ? c.Target : 0, Salience=shared ? c.Salience : 0,
            Curiosity=s.Drives.Curiosity, Absorption=s.Drives.Absorption,
            RestDrive=s.Drives.RestDrive, SpaceNeed=c.SpaceNeed, WorkshopStep=c.WorkshopStep,
            Load=UnityEngine.Mathf.Clamp01(Math.Max(s.LeftProgress,s.RightProgress))
        };
        var receipt = c.Prior;
        if (self.Continuous && s.GoalPending && receipt.Status == Activity47Status.Measured && !receipt.Failed)
            receipt = new Activity47Receipt { Ticket=receipt.Ticket, Status=Activity47Status.Pending };
        var choice = self.Step(i,receipt);
        return new M18Plan { Motive="activity", Result="none",
            Decision47=new ActivityDecision47(i,choice,self) };
    }

    internal static void Validate(FxGraph graph)
    {
        bool owner=graph.HasPort(Authority);
        if (!owner && !graph.HasPort(Catalog) && !graph.Units.Any(u =>
                u.Outputs.Any(p => p.Name.StartsWith(Prefix,StringComparison.Ordinal)))) return;
        if (!owner || graph.Schema!=3) throw new InvalidDataException("Activity capabilities require an owner");
        graph.RequirePath(Catalog,Brain);
        graph.RequirePath(Authority,LifePlan);
        graph.RequirePath(Brain,PlanOutput);
        foreach(var p in new[]{AttentionPlan,ReflectedPlan,InquiryPlan,DesktopPlan,RoomPlan,ResidentPlan})
            if (graph.HasPort(p)) throw new InvalidDataException("Conflicting automatic proposal: "+p.Name);
        if (graph.HasPort(new FxPort<Entry>(Prefix+Activity47Ids.Starlight)))
        {
            graph.RequireDomain(Ink41,FxDomain.Startup);
            graph.RequireDomain(Think41,FxDomain.Startup);
        }
    }
}

internal interface IActivityBody47
{
    PlanDraft Execute47(PlanFrame frame);
}

public static partial class FxPlan
{
    [FxExport("plan.activity47")]
    static FxUnit Execute47() => FxUnit.Ingress("plan.activity47",FxDomain.Resolve,LifePlan,data =>
    {
        var frame = data.Read(PlanSnapshot);
        if (frame.Minimal) return frame.Initial;
        if (!data.Read(FxActivity47.Authority) || !frame.Bid.Decision47.Choice.Authoritative ||
            !(data.Source<Pass>().Boundary is IActivityBody47 host)) return default;
        var d = host.Execute47(frame);
        Validate(d,frame.Height);
        return d;
    },PlanSnapshot,FxActivity47.Authority);
}
#endif

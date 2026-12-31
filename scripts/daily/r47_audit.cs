// Compile alongside the real Soul/Activity47*.cs. No Unity, ports, renderer or mock decision policy.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using FuXuanPet.Soul;
using static FuXuanPet.Soul.Activity47Ids;
using Bank = FuXuanPet.Soul.Activity47Offers;

internal static class Activity47Audit
{
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static readonly IActivity47[] All = {
        Bank.Quiet, Bank.Rest, Bank.Observe, Bank.Move, Bank.Starlight, Bank.Stretch, Bank.Cover, Bank.Support
    };
    static readonly Dictionary<string,int> Anomalies = new Dictionary<string,int>();
    static readonly List<string> Examples = new List<string>();
    static readonly Dictionary<string,int> Cases = new Dictionary<string,int>();
    static string context;
    const double Dt = .25;

    static void Count(Dictionary<string,int> table, string key)
    {
        int n;
        table[key] = table.TryGetValue(key, out n) ? n + 1 : 1;
    }

    static void Check(bool ok, string rule)
    {
        if (ok) return;
        if (!Anomalies.ContainsKey(rule) && Examples.Count < 30) Examples.Add(context + ": " + rule);
        Count(Anomalies,rule);
    }

    static Activity47Input Scene(double time = 0) => new Activity47Input {
        Now = time, Epoch = 1, Allowed = true, Stable = true, HandsFree = true,
        CanMove = true, CanCreate = true, CanObserve = true, Curiosity = .96f,
        RestDrive = .05f, Absorption = .85f, Salience = .97f, SpaceNeed = .78f
    };

    static Activity47State Fresh => new Activity47State { Energy = .94f, Interest = .98f, Stiffness = .08f };
    static Activity47State Tired => new Activity47State {
        Energy = .06f, Fatigue = .89f, Sleepiness = .92f, Interest = .08f, Stiffness = .69f
    };

    static bool Unit(float v) => v >= 0 && v <= 1.00001f;
    static bool ValidState(Activity47State s) => Unit(s.Energy) && Unit(s.Sleepiness) &&
        Unit(s.Stiffness) && Unit(s.Interest) && Unit(s.Engagement) && Unit(s.Fatigue);
    static bool SameState(Activity47State a, Activity47State b) => a.Equals(b);
    static string Label(Activity47Choice c) => c.Active ? c.Id : "(none)";

    static Activity47Choice Tick(Activity47 engine, Activity47Input input, Activity47Receipt receipt = default)
    {
        var prior = engine.Current;
        var c = engine.Step(input,receipt);
        var end = engine.LastEnd;
        Check(c.Authoritative,"empty or active decision lost authority");
        Check(ValidState(engine.State) && Unit(c.Progress) && Unit(c.Engagement) &&
            !float.IsNaN(c.Score) && !float.IsInfinity(c.Score),"invalid numerical output");
        Check(!c.Active || c.Ticket > 0 && !string.IsNullOrEmpty(c.Id), "anonymous active choice");
        Check(c.Active || !c.Started && !c.Resumed,"inactive choice started or resumed");
        Check(!input.Revoked || !c.Active,"active during revocation");
        Check(!c.Active || c.Id != Observe || input.CanObserve && input.Target > 0 &&
            c.Target == input.Target, "observation without current target");
        if (prior.Active && c.Active && c.Ticket == prior.Ticket)
        {
            Check(c.Id == prior.Id && c.Target == prior.Target && !c.Resumed && !c.Started, "ticket reused");
            Check(c.Progress + 1e-5f >= prior.Progress, "progress regressed");
        }
        if (end.Ticket > 0)
        {
            Check(prior.Active && end.Ticket == prior.Ticket && end.Id == prior.Id &&
                end.Target == prior.Target,"terminal event not paired with prior choice");
            Check(!c.Active || c.Ticket != end.Ticket,"terminated ticket remained live");
            Check(end.Reason != "finished" ||
                receipt.Finished && !receipt.Failed && receipt.Ticket == end.Ticket,"finished without matching receipt");
        }
        if (prior.Active && (!c.Active || c.Ticket != prior.Ticket))
            Check(end.Ticket == prior.Ticket, "ticket disappeared with no terminal event");
        return c;
    }

    static Activity47Receipt Success(long ticket) => new Activity47Receipt {
        Ticket = ticket, Finished = true, Progress = 1, Information = .1f, Recovery = .1f, Relief = .1f
    };

    static void Focused(int seed)
    {
        context = "authority seed " + seed;
        var input = Scene();
        var empty = new Activity47(seed,Array.Empty<IActivity47>());
        var absent = new Activity47(seed,new[]{Bank.Observe},Fresh);
        for (int j=0; j<80; ++j)
        {
            input.Now = j * Dt;
            input.Target = j < 40 ? 0 : -1;
            Check(!Tick(empty,input).Active,"empty registry invented fallback");
            Check(!Tick(absent,input).Active,"absent identity accepted");
        }
        Count(Cases,"empty_and_absent");

        foreach (var mutation in new[]{"lost","replaced","epoch","revoke","permission","expired_receipt","failed","finish"})
        {
            context = mutation + " seed " + seed;
            input = Scene();
            input.Target = 47;
            var engine = new Activity47(seed,new[]{Bank.Observe},Fresh);
            var seen = Tick(engine,input);
            Check(seen.Active && seen.Id == Observe,"observe fixture not exercised");
            if (!seen.Active) continue;
            input.Now = Dt;
            var receipt = Success(seen.Ticket);
            switch (mutation)
            {
                case "lost": input.Target=0; break;
                case "replaced": input.Target=48; break;
                case "epoch": ++input.Epoch; break;
                case "revoke": input.Revoked=true; break;
                case "permission": input.CanObserve=false; break;
                case "expired_receipt": receipt.Ticket+=100; break;
                case "failed": receipt = new Activity47Receipt { Ticket=seen.Ticket, Failed=true }; break;
            }
            var next = Tick(engine,input,receipt);
            var terminal = engine.LastEnd;
            if (mutation == "expired_receipt")
            {
                Check(terminal.Ticket == 0 && next.Ticket == seen.Ticket && next.Progress == 0,
                    "foreign ticket advanced current choice");
            }
            else if (mutation == "failed" || mutation == "finish")
            {
                Check(terminal.Ticket == seen.Ticket && terminal.Reason == (mutation=="finish"?"finished":"failed"),
                    mutation + " did not close matching ticket");
            }
            else
            {
                Check(terminal.Ticket == seen.Ticket && terminal.Reason != "finished" && terminal.Information == 0,
                    mutation + " credited stale observation");
                for (int j=2;j<=24;++j)
                {
                    input.Now = j * Dt;
                    next = Tick(engine,input,Success(seen.Ticket));
                    Check(!next.Resumed && (!next.Active || next.Ticket != seen.Ticket),
                        mutation + " resurrected stale ticket");
                }
            }
            Count(Cases,mutation);
        }

        foreach (var offer in All)
        {
            context = "silence " + offer.Id + " seed " + seed;
            input = Scene();
            input.Target = 47;
            bool tired = offer.Id == Rest || offer.Id == Support || offer.Id == Cover;
            if (tired) input.RestDrive = .94f;
            var initial = tired ? Tired : Fresh;
            if (offer.Id == Stretch || offer.Id == Move) initial.Stiffness = .96f;
            var engine = new Activity47(seed,new[]{offer},initial);
            var idle = new Activity47(seed,Array.Empty<IActivity47>(),initial);
            bool started = false, ended = false;
            for (int j=0;j<240;j++)
            {
                input.Now = j*Dt;
                var c = Tick(engine,input);
                idle.Step(input);
                var state=engine.State;
                var reference=idle.State;
                Check(state.Energy<=reference.Energy+1e-5f && state.Fatigue+1e-5f>=reference.Fatigue &&
                    state.Sleepiness+1e-5f>=reference.Sleepiness && state.Stiffness+1e-5f>=reference.Stiffness,
                    offer.Id+" benefited without an effect receipt");
                started |= c.Active;
                var end = engine.LastEnd;
                ended |= end.Ticket > 0;
                Check(c.Progress==0 && end.Progress==0 && end.Relief==0 && end.Recovery==0 &&
                    end.Information==0 && end.Reason!="finished",offer.Id + " credited silence");
            }
            if (started) Count(Cases,"no_feedback:"+offer.Id);
            Check(started,offer.Id+" no-feedback case never entered");
            if (offer.Id != Quiet && started) Check(ended,offer.Id+" stalled indefinitely");
        }

        context = "finish without benefit seed " + seed;
        input=Scene();
        var work = new Activity47(seed,new[]{Bank.Starlight},Fresh);
        var control = new Activity47(seed,Array.Empty<IActivity47>(),Fresh);
        var task = Tick(work,input);
        control.Step(input);
        input.Now = Dt;
        Tick(work,input,new Activity47Receipt { Ticket=task.Ticket, Progress=1, Finished=true,
            Recovery=1, Relief=1 });
        control.Step(input);
        Check(work.LastEnd.Reason=="finished" && work.LastEnd.Recovery==0 && work.LastEnd.Relief==0 &&
            work.LastEnd.Information==0 && work.State.Interest==control.State.Interest &&
            work.State.Energy==control.State.Energy && work.State.Stiffness==control.State.Stiffness,
            "motor completion or wrong benefit was mistaken for success");
        Count(Cases,"finish_without_matching_benefit");

        context="flow seed " + seed;
        input=Scene();
        input.Allowed=false;
        input.Flow=true;
        var focus=new Activity47(seed,All,Fresh);
        Check(!Tick(focus,input).Active,"silent focus displaced by unrelated action");
        input.Now=Dt;
        input.Target=92;
        var glance=Tick(focus,input);
        Check(glance.Active && glance.Id==Observe && glance.Target==92,"flow failed to admit permitted glance");
        input.Now=Dt*2;
        input.CanObserve=false;
        Check(!Tick(focus,input,Success(glance.Ticket)).Active && focus.LastEnd.Information==0,
            "glance survived permission loss in flow");
        Count(Cases,"flow_glance_only");

        context = "suspended observation seed " + seed;
        input=Scene();
        input.Target=25;
        var look = new Activity47(seed,new[]{Bank.Observe},Fresh);
        var original = Tick(look,input);
        input.Now=Dt;
        Tick(look,input,new Activity47Receipt { Ticket=original.Ticket, Progress=.2f });
        input.Now=Dt*2;
        input.Allowed=false;
        var paused=Tick(look,input);
        Check(original.Active && !paused.Active && look.LastEnd.Reason=="interrupted","missing observation pause");
        input.Now=Dt*3;
        input.Target=0;
        Tick(look,input);
        input.Now=Dt*4;
        input.Target=25;
        input.Allowed=true;
        var again=Tick(look,input,Success(original.Ticket));
        Check(!again.Resumed && again.Ticket!=original.Ticket && again.Progress==0,
            "lost target resumed after reappearance");
        Count(Cases,"lost_while_paused");

        context="duplicate clock seed " + seed;
        var clock=new Activity47(seed,new[]{Bank.Observe},Fresh);
        input=Scene();
        input.Target=26;
        var current=Tick(clock,input);
        var repeat=Tick(clock,input,Success(current.Ticket));
        Check(repeat.Active && current.Ticket==repeat.Ticket && repeat.Progress==0 &&
            clock.LastEnd.Ticket==0,"duplicate sample counted twice");
        input.Revoked=true;
        Check(!Tick(clock,input,Success(current.Ticket)).Active && clock.LastEnd.Reason=="revoked",
            "duplicate clock hid revocation");
        Count(Cases,"duplicate_then_revoke");

        foreach (var mode in new[]{"progress","none","revoked","epoch","discarded","replaced"})
        {
            context = "interrupt " + mode + " seed " + seed;
            input = Scene();
            var engine = new Activity47(seed,new[]{Bank.Starlight},Fresh);
            var first = Tick(engine,input);
            Check(first.Active && first.Id==Starlight,"starlight fixture not exercised");
            if (!first.Active) continue;
            input.WorkshopId = first.Ticket;
            input.Now = Dt;
            Tick(engine,input,new Activity47Receipt { Ticket=first.Ticket, Progress=mode=="none"?0:.2f });
            input.Now = Dt*2;
            input.Allowed = false;
            input.Revoked = mode=="revoked";
            if (mode=="epoch") ++input.Epoch;
            Check(!Tick(engine,input).Active, "failed to yield");
            input.Allowed = true;
            input.Revoked = false;
            if (mode=="discarded") input.WorkshopId=0;
            if (mode=="replaced") input.WorkshopId=first.Ticket+123;
            bool resumed = false;
            for (int j=3;j<=26;++j)
            {
                input.Now = j*Dt;
                var c = Tick(engine,input,Success(first.Ticket));
                Check(engine.LastEnd.Reason!="finished" && (!c.Active || c.Ticket!=first.Ticket),
                    "old ticket regained control after yield");
                resumed |= c.Resumed;
            }
            Check(resumed == (mode=="progress"), mode+" incorrect recovery");
            Count(Cases,"interrupt:"+mode);
        }
    }

    // The world changes without prescribing choices. Synthetic receipts are controlled
    // stimuli, never evidence that a motor, camera or installed Player did anything.
    static Activity47Input World(int n, bool quiet, bool irregular=false)
    {
        var input = Scene(n*Dt);
        input.SpaceNeed = 0;
        input.Curiosity = .65f;
        input.RestDrive = .32f;
        input.Salience = 0;
        if (quiet) return input;
        int phase = n % 997, eventAge = n % 119;
        if (irregular)
        {
            int t = n % 1217;
            eventAge = t - (t>=1116?1116:t>=655?655:t>=339?339:t>=27?27:0);
        }
        input.Epoch = 1 + n / 997;
        input.Revoked = phase >= 985;
        input.Allowed = !input.Revoked && phase % 183 > 2;
        input.Flow = phase >= 180 && phase < 460;
        input.Load = input.Flow ? .8f : .15f;
        input.CanObserve = !input.Revoked;
        input.CanCreate = phase < 600 || phase > 760;
        input.CanMove = !input.Flow && phase < 820;
        input.HandsFree = phase < 680 || phase > 730;
        input.SpaceNeed = phase > 615 && phase < 650 ? .88f : 0;
        if (eventAge < 14 && !input.Revoked)
        {
            input.Target = n - eventAge + 1;
            input.Salience = .98f - eventAge * .048f;
        }
        if (irregular)
        {
            // FxActivity47 distinguishes flow (glance allowed) from a blocked body.
            if (!input.Allowed) { input.Target = 0; input.Salience = 0; }
            input.CanObserve = input.Target>0;
            input.CanMove &= input.Allowed;
            input.CanCreate &= input.Allowed;
            input.HandsFree &= input.Allowed;
            input.Allowed &= !input.Flow;
        }
        return input;
    }

    static Activity47Receipt Synthetic(Activity47Choice prev, int age, float capacity=0)
    {
        if (!prev.Active || prev.Id == Quiet) return default;
        var r = new Activity47Receipt { Ticket=prev.Ticket };
        int duration;
        switch (prev.Id)
        {
            case Observe: duration=4; r.Information=.075f; break;
            case Starlight: duration=108; r.Information=.007f; break;
            case Rest:
                r.Recovery=.0045f;
                if (capacity>0)
                {
                    r.Progress=Math.Min(1,age*r.Recovery/capacity);
                    r.Finished=r.Progress>=1;
                    return r;
                }
                duration=80;
                break;
            case Support: duration=36; r.Recovery=.00175f; break;
            case Move: duration=13; if(age==duration) r.Relief=.12f; break;
            case Stretch: duration=20; if(age==duration) r.Relief=.35f; break;
            case Cover: duration=12; break;
            default: throw new InvalidDataException("Unrecognised synthetic receipt");
        }
        r.Progress = Math.Min(1,age/(float)duration);
        r.Finished = age>=duration;
        return r;
    }

    sealed class Stats
    {
        public Dictionary<string,int> first = new Dictionary<string,int>();
        public Dictionary<string,int> starts = new Dictionary<string,int>();
        public Dictionary<string,int> ticks = new Dictionary<string,int>();
        public Dictionary<string,int> transitions = new Dictionary<string,int>();
        public Dictionary<string,int> ends = new Dictionary<string,int>();
        public Dictionary<string,int> repeated = new Dictionary<string,int>();
        public Dictionary<string,int> resumes = new Dictionary<string,int>();
        public Dictionary<string,int> shortCycles = new Dictionary<string,int>();
        public Dictionary<string,int> firstActive = new Dictionary<string,int>();
        public int maxConsecutive, resumed, decisions, unfinishedAtCut, distinctSequences;
        public double longestSeconds;
    }

    static Stats LongRun(int seeds,int minutes,bool quiet,bool capacityBased=false,bool progressOnly=false)
    {
        var stats = new Stats();
        var paths = new HashSet<string>();
        for (int seed=1;seed<=seeds;++seed)
        {
            string group=(quiet?"steady":"varying")+(capacityBased?"-capacity":"-20s");
            context=group+" seed "+seed;
            float capacity=0;
            var engine = new Activity47(seed,All,spacedRun);
            int age=0, run=0;
            long work=0;
            string last=null;
            var order = new List<string>();
            var at = new List<int>();
            for (int j=0;j<minutes*240;++j)
            {
                var prior = engine.Current;
                var input = World(j,quiet,capacityBased);
                input.WorkshopId = work;
                var receipt = Synthetic(prior,age,capacity);
                // A real Studio may return only progress, never an information gain.
                if (progressOnly && prior.Id==Starlight) receipt.Information=0;
                var c = Tick(engine,input,receipt);
                var end = engine.LastEnd;
                if (input.Revoked || end.Id==Starlight && end.Reason!="interrupted") work=0;
                if (c.Id==Starlight && c.Started && !c.Resumed) work=c.Ticket;
                if (j==0) Count(stats.first,Label(c));
                ++stats.decisions;
                Count(stats.ticks,Label(c));
                if (end.Ticket!=0) Count(stats.ends,end.Id+"->"+end.Reason);
                if (c.Active && (!prior.Active || c.Ticket!=prior.Ticket))
                {
                    age=0;
                    // Skill47.Rest's capacity under ideal stable, unloaded arms.
                    // This is a stimulus, not execution of Skill47 or an observed gain.
                    if (capacityBased && c.Id==Rest)
                        capacity=.07f+.21f*Math.Max(engine.State.Fatigue,1-engine.State.Energy);
                    if(c.Resumed) { ++stats.resumed; Count(stats.resumes,c.Id); }
                    else Count(stats.starts,c.Id);
                    if (last==null) Count(stats.firstActive,c.Id);
                    else Count(stats.transitions,last+"->"+c.Id);
                    if (last==c.Id && !c.Resumed) Count(stats.repeated,c.Id);
                    run=last==c.Id ? run+1 : 1;
                    stats.maxConsecutive=Math.Max(stats.maxConsecutive,run);
                    last=c.Id;
                    order.Add(last);
                    at.Add(j);
                    // A-B-A-B-A-B entered within eight seconds. Only steady
                    // runs gate this. It is an audit threshold, never a control input.
                    int b=order.Count-6;
                    if (b>=0 && j-at[b]<=32 && order[b]!=order[b+1] &&
                        order[b]==order[b+2] && order[b]==order[b+4] &&
                        order[b+1]==order[b+3] && order[b+1]==order[b+5])
                    {
                        string cycle=order[b]+"<->"+order[b+1];
                        Count(stats.shortCycles,cycle);
                        if (quiet)
                        {
                            context=group+" seed "+seed+" t="+j*Dt;
                            Check(false,"six rapid alternating tickets "+cycle);
                        }
                    }
                }
                age=c.Active?age+1:0;
                stats.longestSeconds=Math.Max(stats.longestSeconds,age*Dt);
            }
            if (engine.Current.Active) ++stats.unfinishedAtCut;
            paths.Add(string.Join(",",order));
        }
        stats.distinctSequences=paths.Count;
        return stats;
    }

    static object Pairs(int seeds)
    {
        var states = new Dictionary<string,int>();
        var environments = new Dictionary<string,int>();
        int stateChanges=0,environmentChanges=0;
        for (int seed=1;seed<=seeds;++seed)
        {
            context = "paired seed " + seed;
            var i = Scene();
            i.SpaceNeed=.01f;
            i.RestDrive=.5f;
            i.Salience=0;
            var fresh = Tick(new Activity47(seed,All,Fresh),i);
            var tired = Tick(new Activity47(seed,All,Tired),i);
            Count(states,Label(fresh)+"->"+Label(tired));
            if (Label(fresh)!=Label(tired)) ++stateChanges;
            i.Target=29;
            i.Salience=.99f;
            var visible = Tick(new Activity47(seed,All,Fresh),i);
            Count(environments,Label(fresh)+"->"+Label(visible));
            if (Label(fresh)!=Label(visible)) ++environmentChanges;

            var baseline = new Activity47(seed,All,Fresh);
            var noise = new Activity47(seed,All,Fresh);
            var reverse = new Activity47(seed,All.Reverse(),Fresh);
            for(int n=0;n<80;++n)
            {
                i.Now=n*Dt;
                var plain=Tick(baseline,i);
                var bogus=Tick(noise,i,Success(long.MaxValue));
                var reversePick=Tick(reverse,i);
                Check(plain.Equals(reversePick) && SameState(baseline.State,reverse.State) &&
                    baseline.LastEnd.Equals(reverse.LastEnd),"registration order changed trajectory");
                Check(plain.Equals(bogus) && SameState(baseline.State,noise.State) &&
                    baseline.LastEnd.Equals(noise.LastEnd),"foreign feedback changed selection or state");
            }
        }
        Check(stateChanges>0,"same scene ignores all initial-state changes");
        Check(environmentChanges>0,"same needs ignore all environmental changes");
        return new { freshToTired=states, absentToVisible=environments, stateChanges,environmentChanges };
    }

    static bool spacedRun;

    public class Row
    {
        public bool Spaced { get; set; }
        public int Seed { get; set; }
        public string[] Candidates { get; set; }
        public Activity47State? Initial { get; set; }
        public Activity47Input Input { get; set; }
        public Activity47Receipt Receipt { get; set; }
    }

    // Only the first observation constructs the engine. Never reset it from
    // the recorded choices or feed recorded state back into future decisions.
    static void Replay()
    {
        Activity47 engine = null;
        string line;
        while ((line=Console.ReadLine())!=null)
        {
            var row=Json.Deserialize<Row>(line);
            if (engine==null)
            {
                var bank=row.Candidates==null ? All : row.Candidates.Select(id=>All.Single(x=>x.Id==id)).ToArray();
                engine=row.Initial.HasValue ? new Activity47(row.Seed,bank,row.Initial.Value,row.Spaced) :
                    new Activity47(row.Seed,bank,row.Spaced);
            }
            var choice=engine.Step(row.Input,row.Receipt);
            Console.WriteLine(Json.Serialize(new { choice,state=engine.State,end=engine.LastEnd }));
        }
    }

    static void Fixture()
    {
        const int seed=473;
        var engine = new Activity47(seed,All);
        int age=0;
        for(int seq=0;seq<256;++seq)
        {
            var input=World(seq,false);
            var prior=engine.Current;
            var receipt=Synthetic(prior,age);
            var choice=engine.Step(input,receipt);
            age=choice.Active?(choice.Ticket==prior.Ticket?age+1:1):0;
            Console.WriteLine(Json.Serialize(new { seed,seq,candidates=All.Select(x=>x.Id).ToArray(),
                input,receipt,choice,state=engine.State,end=engine.LastEnd }));
        }
    }

    static int Main(string[] args)
    {
        if (args[0]=="replay") { Replay(); return 0; }
        if (args[0]=="fixture") { Fixture(); return 0; }
        int seeds=int.Parse(args[0]),minutes=int.Parse(args[1]);
        for(int seed=1;seed<=seeds;++seed) Focused(seed);
        var paired=Pairs(seeds);
        spacedRun = args.Length > 2 && args[2] == "spaced";
        var steady=LongRun(seeds,minutes,true);
        var varying=LongRun(seeds,minutes,false);
        var steadyCapacity=LongRun(seeds,minutes,true,true);
        var irregularCapacity=LongRun(seeds,minutes,false,true);
        var noStarlightInformation=LongRun(seeds,minutes,true,true,true);
        Console.WriteLine(Json.Serialize(new { seeds,minutes,spacedRun,dt=Dt,cases=Cases,paired,steady,varying,
            steadyCapacity,irregularCapacity,noStarlightInformation,
            anomalies=Anomalies,examples=Examples }));
        return Anomalies.Count==0?0:1;
    }
}

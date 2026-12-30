using System;
using System.IO;
using System.Linq;
using System.Reflection;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class R36BrainTests
{
    static string Daily() => FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),"daily");

    static FxGraph Build(string yaml, params FxUnit[] extra)
    {
        void Register(FxCatalog c) { foreach (var unit in extra) c.Register(unit); }
        FxRuntime.RegisterComponents += Register;
        try
        {
            // Exercise the shipped YAML parser and validation. Omit the Unity
            // side effects when running the resulting decision graph in EditMode.
            var compiled = FxRuntime.Compile(yaml,true);
            var graph = new FxGraph(compiled.Units.Where(u =>
                !u.Output.Name.StartsWith("unity/",StringComparison.Ordinal)),3);
            graph.Run(FxDomain.Startup,null);
            return graph;
        }
        finally { FxRuntime.RegisterComponents -= Register; }
    }

    static CompanionRuntime Resident(FxGraph graph, int seed = 89)
    {
        var resident = new CompanionRuntime(seed,graph.Read(FxRuntime.Brain),11,
            graph.Read(FxRuntime.Observer),graph.Read(FxRuntime.ContinuityFactory)());
        resident.EnterSpace(0);
        return resident;
    }

    static M18Input Sample(double at) => new M18Input {
        Free=true, ActorX=.1f, LeftProgress=.6f, Stable=true, CueY=.25f,
        Sense=new M14Sense(false,-.5f,.7f),
        Desktop=new DesktopDecisionSample(at,42,ResidentView.DesktopEmpty) {
            Valid=true, OnGround=true, GazeX=.2f, Stature=1.4f
        }
    };

    [Test]
    public void NewFileAndOneYamlChangeActuallyReplaceThePolicyAndKeepTheObserver()
    {
        using var graph = Build(Daily().Replace("planner.m18","planner.attentive"));
        using var resident = Resident(graph);
        var result = FxRuntime.DecideMachine(graph,Sample(1),resident);
        Assert.AreEqual(M18Focus.Cue,result.Look);
        Assert.AreEqual(.75f,result.X);
        Assert.AreEqual(.25f,result.Y);
        Assert.IsTrue(result.FollowWithHead);
        Assert.AreEqual("planner.attentive",graph.Provider(FxRuntime.Brain));
        Assert.AreEqual("motion.m17",graph.Provider(FxRuntime.Worker));
        Assert.AreEqual(1,resident.Ticks);
        Assert.AreEqual(0,resident.M18Ticks);
        Assert.AreEqual(1,resident.ShadowTicks);
        Assert.Throws<InvalidOperationException>(() => FxRuntime.DecideMachine(graph,Sample(1),resident));
        Assert.AreEqual(1,resident.ShadowTicks);
        var next = Sample(2);
        next.Sense=default;
        Assert.AreEqual(M18Focus.None,FxRuntime.DecideMachine(graph,next,resident).Look);
        Assert.AreEqual(2,resident.ShadowTicks);
    }

    [Test]
    public void ARealTrackedWindowReachesTheDesktopLookAdapterAsAWatchOffer()
    {
        using var graph=Build(Daily().Replace("planner.m18","planner.attentive"));
        using var resident=Resident(graph);
        var tracker=new DesktopAttention();
        var sample=new DesktopAttention.Sample {
            Position=new Vector2(.12f,.67f), Size=new Vector2(.24f,.3f),
            Change=.8f, Visible=true, Fresh=true
        };
        var view=tracker.Track(ref sample,42,1);
        var input=Sample(1);
        input.Desktop=new DesktopDecisionSample(1,42,view) {Valid=true};
        var plan=FxRuntime.DecideMachine(graph,input,resident);
        Assert.AreEqual(M18Focus.Horizon,plan.Look);
        Assert.IsTrue(plan.Desktop);
        Assert.AreEqual("watch",plan.Motive);
        Assert.AreEqual(.12f,plan.X);
        Assert.AreEqual(.67f,plan.Y);
        Assert.AreEqual(0,plan.Reach);
    }

    sealed class ExamplePlanner : IMindPlanner, IDisposable
    {
        public int Calls, Disposals;
        public MindObservation Last;
        public MindProposal Result;
        public MindProposal Decide(MindObservation sample) { ++Calls; Last=sample; return Result; }
        public void Dispose() => ++Disposals;
    }

    sealed class ExampleObserver : IMindObserver, IDisposable
    {
        public bool Fail;
        public int Calls, Disposals;
        public MindObservation Last;
        public void Observe(MindObservation sample)
        {
            ++Calls;
            Last=sample;
            if (Fail) throw new InvalidOperationException();
        }
        public void Dispose() => ++Disposals;
    }

    [Test]
    public void PlannerAndObserverAreResidentScopedAndReadTheSameMeasurements()
    {
        ExamplePlanner planner=null;
        ExampleObserver observer=null;
        using var g = Build(Daily().Replace("planner.m18","fresh.policy").Replace("observer.soul","fresh.shadow"),
            FxMind.Planner("fresh.policy",s => planner=new ExamplePlanner()),
            FxMind.Observer("fresh.shadow",s => observer=new ExampleObserver()));
        var a = Resident(g);
        var first=planner;
        var watcher=observer;
        using var b = Resident(g,20);
        FxRuntime.DecideMachine(g,Sample(1),a);
        Assert.AreEqual(1,first.Calls);
        Assert.AreEqual(0,planner.Calls);
        Assert.AreEqual(0,observer.Calls);
        Assert.AreEqual(1,watcher.Calls);
        Assert.AreEqual(first.Last,watcher.Last);
        Assert.AreEqual(42,first.Last.Control);
        Assert.AreEqual(.6f,first.Last.LeftProgress);
        Assert.AreEqual(.2f,first.Last.GazeX);
        a.Dispose(); a.Dispose();
        Assert.AreEqual(1,watcher.Disposals);
        Assert.AreEqual(1,first.Disposals);
        Assert.Throws<ObjectDisposedException>(()=>FxRuntime.DecideMachine(g,Sample(2),a));
        FxRuntime.DecideMachine(g,Sample(2),b);
        Assert.AreEqual(1,observer.Calls);
        Assert.AreEqual(1,planner.Calls);
    }

    [Test]
    public void AFailingObserverCannotOwnTheBodyOrRetryEveryFrame()
    {
        var observer = new ExampleObserver {Fail=true};
        using var graph=Build(Daily().Replace("planner.m18","planner.attentive").Replace("observer.soul","fault"),
            FxMind.Observer("fault",_ => observer));
        using var resident=Resident(graph);
        for(int i=1;i<=2;i++)
            Assert.AreEqual(M18Focus.Cue,FxRuntime.DecideMachine(graph,Sample(i),resident).Look);
        Assert.IsTrue(resident.ObserverFailed);
        Assert.AreEqual(1,observer.Calls);
        Assert.AreEqual(0,resident.ShadowTicks);
    }

    [Test]
    public void ForbiddenAndExpiredTargetsCannotReachTheBody()
    {
        var planner = new ExamplePlanner();
        using var graph=Build(Daily().Replace("planner.m18","new.policy"),FxMind.Planner("new.policy",_=>planner));
        using var resident=Resident(graph);
        planner.Result=new MindProposal { Look=MindTarget.Desktop, VisualId=2 };
        Assert.AreEqual(M18Focus.None,FxRuntime.DecideMachine(graph,Sample(1),resident).Look);
        planner.Result=new MindProposal { Look=MindTarget.Cue, Step=1, Turn=30 };
        var denied=Sample(2);
        denied.Revoked=true;
        var result=FxRuntime.DecideMachine(graph,denied,resident);
        Assert.AreEqual(default(M18Plan),result);
        Assert.IsFalse(planner.Last.HasCue);
        Assert.AreEqual(0,planner.Last.CueX);
        planner.Result=new MindProposal { Arm=MindTarget.Desktop, Side=1, Reach=.5f };
        Assert.Throws<InvalidOperationException>(()=>FxRuntime.DecideMachine(graph,Sample(3),resident));
        planner.Result=new MindProposal { Arm=MindTarget.Hand, Side=1, Reach=.5f };
        Assert.AreEqual(.5f,FxRuntime.DecideMachine(graph,Sample(4),resident).Reach);
    }

    [Test]
    public void AReplacementSamplingBoundaryCanRedactTheDesktopButCannotChangeTheClock()
    {
        using var graph=Build(Daily().Replace("planner.m18","planner.attentive")
                .Replace("resident.sample","limited.sampling"),
            FxRuntime.SampleNode("limited.sampling",_=>false));
        using var resident=Resident(graph);
        Assert.AreEqual(M18Focus.None,FxRuntime.DecideMachine(graph,Sample(1),resident).Look);
        var world=graph.Read(FxRuntime.World);
        Assert.AreEqual(0,world.Sense.Strength);
        Assert.AreEqual(42,world.Desktop.Control);
        Assert.AreEqual(1,world.Desktop.Now);
    }

    [Test]
    public void DetachedPlannerCanRequestTravelOnlyInClearQuietSpace()
    {
        var planner=new ExamplePlanner {Result=new MindProposal {Step=.4f}};
        using var graph=Build(Daily().Replace("planner.m18","travel.policy"),
            FxMind.Planner("travel.policy",_=>planner));
        using var resident=Resident(graph);
        var quiet=Sample(1);
        quiet.Sense=default;
        var bid=FxRuntime.DecideMachine(graph,quiet,resident);
        Assert.AreEqual(.4f,bid.Step);
        Assert.IsTrue(resident.CanRelocate(quiet,bid,bid,true,default));
        Assert.IsFalse(resident.CanRelocate(Sample(1),bid,bid,true,default));
        Assert.IsFalse(resident.CanRelocate(quiet,bid,bid,false,default));
        Assert.IsFalse(resident.CanRelocate(quiet,bid,bid,true,new R32Workspace.Decision(true)));
        Assert.IsFalse(resident.CanRelocate(quiet,bid,bid,true,new R32Workspace.Decision(false,true)));
        Assert.IsFalse(resident.CanRelocate(quiet,bid,new M18Plan {Step=-.4f},true,default));
        quiet.Cancel=true;
        Assert.IsFalse(resident.CanRelocate(quiet,bid,bid,true,default));
    }

    [Test]
    public void AllSenseAndThinkBoundariesTakeNamedReplacements()
    {
        float speed=-1;
        bool accepted=false;
        var yaml=Daily().Replace("sensor.m15","observe.off").Replace("sense.desktop","observe.channel")
            .Replace("resident.sample","observe.snapshot").Replace("body.feedback","observe.feedback")
            .Replace("world.local","observe.world").Replace("resident.decide","observe.decide")
            .Replace("planner.m18","planner.attentive");
        using var graph=Build(yaml,
            FxPerception.Sensor("observe.off",DesktopSensors.Off),
            FxPerception.Sense("observe.channel",_=>throw new Exception("disabled sensor")),
            FxRuntime.SampleNode("observe.snapshot"),
            FxRuntime.FeedbackNode("observe.feedback",s=>speed=s.Speed),
            FxRuntime.WorldNode("observe.world",s=> { s.Speed=100; return s; }),
            FxRuntime.DecisionNode("observe.decide",_=>accepted));
        using var sensor=graph.Read(FxRuntime.SensorFactory)();
        graph.Run(FxDomain.Observe,sensor);
        Assert.IsTrue(graph.Read(FxRuntime.Sense).Flow);
        using var resident=Resident(graph);
        Assert.AreEqual(M18Focus.None,FxRuntime.DecideMachine(graph,Sample(1),resident).Look);
        accepted=true;
        Assert.AreEqual(M18Focus.Cue,FxRuntime.DecideMachine(graph,Sample(2),resident).Look);
        Assert.AreEqual(0,speed);
        Assert.AreEqual(0,graph.Read(FxRuntime.World).Speed);
        Assert.AreEqual(2,graph.Count("observe.decide"));
    }

    [Test]
    public void TheSameSoulCannotOwnTwoRoles()
    {
        Assert.Throws<InvalidOperationException>(() =>
            FxRuntime.Compile(Daily().Replace("planner.m18","planner.soul"),true));
    }

    [Test]
    public void AReplacementCannotFakeSuccessWithAnOutputNameAndMatchingDependencies()
    {
        var spoof = FxUnit.Provide("spoof",FxDomain.Command,FxRuntime.Sent,
            _=>true,FxRuntime.Goal,FxRuntime.Worker);
        Assert.Throws<InvalidDataException>(()=>Build(Daily().Replace("body.submit","spoof"),spoof));
    }

    sealed class Motor : IBodyMotor
    {
        public ArmCommand Last;
        public bool Disposed;
        public bool Warmup() => true;
        public void Suspend() => Suspended=true;
        public bool TryResume(float facing) { Suspended=false; return true; }
        public void Listen(long epoch,float visibleYaw) {}
        public void SetGoal(ArmCommand goal) { Last=goal; RequestedGeneration++; }
        public bool Suspended { get; private set; }
        public bool Carrying => false;
        public bool Declined => false;
        public bool SuppressFootLock { get; set; }
        public int RequestedGeneration { get; private set; }
        public int PublishedGeneration => 0;
        public float RequestedHeading => 0;
        public double SourceSeconds => 0;
        public double InferenceMs => 0;
        public MotionCapabilities Capabilities => MotionCapabilities.RootPosition | MotionCapabilities.LinearVelocity;
        public BackendStatus Status => BackendStatus.Ready;
        public MotionBodyState BodyState => new MotionBodyState(MotionBodyState.Now,1,MotionSpace.Locomotion,Vector3.zero,Vector3.zero);
        public LocomotionPhase Phase => LocomotionPhase.Settled;
        public ActionChunk Current { get; }
        public bool Settled => true;
        public Motor(MotorLayout layout)
        {
            Current=new ActionChunk(layout.Channels);
            for (var i=0;i<layout.Channels.Length;i++) Current.Rotations[i]=Quaternion.identity;
        }
        public void Seed(ActionChunk outgoing,float facing)
        {
            outgoing.Bones[0]=HumanBodyBones.Chest;
            outgoing.Rotations[0]=default;
        }
        public bool Submit(LocomotionIntent intent) => true;
        public void ObserveControl(ControlToken token) {}
        public void Advance(float dt) {}
        public void Dispose() => Disposed=true;
    }

    [Test]
    public void ForeignMotorAndAllDispatchAdaptersCanBeReplacedTogether()
    {
        Motor motor=null;
        FxRuntime.DispatchReceipt last=default;
        using var g=Build(Daily().Replace("motion.m17","motor.new").Replace("control.goal","goal.new")
            .Replace("body.submit","send.new").Replace("body.receipt","receipt.new"),
            FxMotion.Motor("motor.new",layout => motor=new Motor(layout)),
            FxMotion.Command("goal.new",arm => arm.Reach < .8f),
            FxMotion.Submit("send.new",arm => arm.Side==1),
            FxMotion.Receipt("receipt.new",receipt => last=receipt));
        // Exercise the same private host ingress without exposing motor ownership
        // or fabrication of command receipts to the normal component API.
        var create=typeof(FxRuntime.MotorBinding).GetMethod("Create",BindingFlags.Instance|BindingFlags.NonPublic);
        var channels=new[]{HumanBodyBones.Hips};
        var worker=(IMotionBackend)create.Invoke(g.Read(FxRuntime.Worker),new object[]{null,0f,channels,null,null});
        var request=typeof(FxRuntime).GetNestedType("Request",BindingFlags.NonPublic);
        void Send(int side,float reach,long sequence)
        {
            var goal=new M18Goal(new M18Plan { Focus=M18Focus.Hand, Side=side, Reach=reach });
            g.Run(FxDomain.Command,Activator.CreateInstance(request,goal,worker,sequence));
            Assert.AreEqual(sequence,last.Sequence);
        }
        using ((IDisposable)worker)
        {
            Send(1,.5f,1);
            Assert.AreEqual(0,motor.Last.Reach);
            Assert.IsFalse(last.Submitted);
            var original=new ActionChunk(channels);
            original.Rotations[0]=Quaternion.identity;
            worker.Seed(original,0);
            Assert.AreEqual(HumanBodyBones.Hips,original.Bones[0]);
            Assert.AreEqual(Quaternion.identity,original.Rotations[0]);
            worker.ObserveControl(default);
            worker.Advance(.016f);
            Assert.AreNotSame(channels,motor.Current.Bones);
            Send(1,.5f,2);
            Assert.AreEqual(.5f,motor.Last.Reach);
            Assert.IsTrue(last.Submitted);
            Assert.AreEqual(2,last.Requested);
            Assert.AreEqual(0,last.Published);
            Send(-1,.5f,3);
            Assert.AreEqual(0,motor.Last.Reach);
            Assert.IsFalse(last.Submitted);
            Send(1,.9f,4);
            Assert.AreEqual(0,motor.Last.Reach);
            Assert.IsTrue(last.Declined);
            Send(0,0,5);
            Assert.IsTrue(last.Submitted);
            Assert.AreEqual(5,motor.RequestedGeneration);
            Assert.AreEqual(5,g.Count("receipt.new"));
            Assert.Throws<InvalidOperationException>(()=>worker.Advance(.016f),"Repeated feedback sequence");
            motor.Current.Rotations[0]=default;
            Assert.Throws<InvalidOperationException>(()=>worker.Advance(.016f),"Zero quaternion");
            Assert.AreEqual(Quaternion.identity,worker.Current.Rotations[0]);
            var control=new BodyControl();
            Assert.IsTrue(control.TryTakeControl(ControlAuthority.UserDirectCall));
            worker.ObserveControl(control.Current);
            Assert.IsFalse(worker.Submit(new LocomotionIntent(Vector3.zero,0,control.Current.Epoch)));
            Send(1,.5f,6);
            Assert.IsFalse(last.Submitted);
        }
        Assert.IsTrue(motor.Disposed);
    }
}

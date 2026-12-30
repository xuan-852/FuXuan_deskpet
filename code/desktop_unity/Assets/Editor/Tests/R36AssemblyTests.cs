using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using static FxRuntime;
using static FxServicePolicies;

// The matrix checks contract coverage, not the quality of every replacement.
// Adding a new default component requires an example of how it can be replaced.
public sealed class R36AssemblyTests
{
    static string Daily => FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),"daily");
    static readonly BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    static int installed;

    static FxUnit Mount<T>(string id) where T : MonoBehaviour =>
        FxUnity.Replace<T,T>(id, (_,component) => { Assert.IsNotNull(component); installed++; });

    static FxUnit Part<T>(string id) where T : MonoBehaviour => FxAvatar.Part<T,T>(id);

    static FxUnit Specialize(string method,Type contract,string id) =>
        (FxUnit)typeof(R36AssemblyTests).GetMethod(method,Static).MakeGenericMethod(contract)
            .Invoke(null,new object[]{id});

    sealed class Quiet : IMindPlanner, IMindObserver
    {
        public MindProposal Decide(MindObservation input) => default;
        public void Observe(MindObservation input) { }
    }

    sealed class ReplacementLayer : IPoseLayer
    {
        public int Order => 4;
        public void ApplyPose(PoseFrame frame) { }
    }

    static FxUnit Replacement(FxUnit original,string id)
    {
        var output=original.Output;
        if (output.Name.StartsWith("unity/",StringComparison.Ordinal))
            return Specialize("Mount",output.Type,id);
        if (output.Name.StartsWith("avatar/",StringComparison.Ordinal) && output != FxAvatar.Cerebellum)
            return Specialize("Part",output.Type.GetGenericArguments().Last(),id);
        foreach (FxPose.Role role in Enum.GetValues(typeof(FxPose.Role)))
            if (FxPose.Port(role).Name == output.Name)
                return FxPose.Layer(id,role,_ => frame => { });
        if (output.Name.StartsWith("pose/extra/",StringComparison.Ordinal))
            return FxPose.Extra(id,output.Name.Substring("pose/extra/".Length),() => new ReplacementLayer());
        if (output == R37AttentionPort) return FxUnit.Provide(id,FxDomain.Startup,R37AttentionPort,_ => () => new R37Attention());
        if (output == Extension37) return FxUnit.Provide(id,FxDomain.Startup,Extension37,_ => () => new R37Extension());
        if (output == BearingPort) return FxUnit.Provide(id,FxDomain.Startup,BearingPort,_ => () => new R37Bearing());
        if (output == FxAvatar.Cerebellum)
            return FxUnit.Provide(id,FxDomain.Startup,FxAvatar.Cerebellum,_ =>
                (body,idle,motion,forward,yaw,gaze) => new MotionCerebellum(body,idle,motion,forward,yaw,gaze));
        if (output == FxPose.SourcePort) return FxPose.Source(id,(frame,source) => source?.WritePose(frame));
        if (output.Name == Chat.Name) return Provide<ContextFilter>(id,Chat,_ => false);
        if (output.Name == Memory.Name) return Provide<MemoryScore>(id,Memory,m => m.Confidence);
        if (output.Name == Tools.Name) return Provide<ToolFilter>(id,Tools,(_,risk) => false);
        if (output.Name == Tasks.Name) return Provide<TaskScore>(id,Tasks,m => m.Succeeded ? 1 : 0);
        if (output.Name == Bridge.Name) return FxServicePolicies.Component<BridgeRuntime,BridgeRuntime>(id,Bridge);
        if (output.Name == Readiness.Name) return FxServicePolicies.Component<RuntimeReadinessService,RuntimeReadinessService>(id,Readiness);
        if (output == FxRuntime.Pose) return Presentation(id);
        if (output == ServiceFeed) return ServiceInput(id);
        if (output == ServiceEvent) return FxUnit.Provide(id,FxDomain.ServiceResult,ServiceEvent,x => x.Read(ServiceFeed).Service,ServiceFeed);
        if (output == SensorFactory) return FxPerception.Sensor(id,DesktopSensors.Off);
        if (output == ContinuityFactory) return FxUnit.Provide(id,FxDomain.Startup,ContinuityFactory,_ => ContinuityProviders.Independent);
        if (output == Hands) return FxUnit.Provide(id,FxDomain.Startup,Hands,_ => HandGuidance.Steady);
        if (output == Sense) return FxPerception.Sense(id,_ => .5f);
        if (output == SampledInput) return SampleNode(id,_ => false);
        if (output == MeasuredBody) return FeedbackNode(id);
        if (output == World) return WorldNode(id);
        if (output == Clearance) return FxUnit.Provide(id,FxDomain.Startup,Clearance,_ => new WorkspaceBinding(WorkspaceProviders.Verified));
        if (output == PlanOutput) return DecisionNode(id);
        if (output == PlanSnapshot) return FxPlan.Snapshot(id,frame => frame.Initial);
        if (output == CheckedPlan) return FxPlan.Workspace(id,(f,d) => d);
        if (output == MovedPlan) return FxPlan.Locomotion(id,(f,w) => FxPlan.Steering.Full);
        if (output == ResolvedPlan) return FxPlan.Goal(id,(frame,m) => default);
        if (output is FxPort<PlanDraft> draft)
            return FxPlan.Stage(id,original.Inputs.OfType<FxPort<PlanDraft>>().SingleOrDefault(),draft,(f,d) => d);
        if (output == Goal) return FxMotion.Command(id,g => false);
        if (output == Brain) return FxMind.Planner(id,_ => new Quiet());
        if (output == Observer) return FxMind.Observer(id,_ => new Quiet());
        if (output == Worker) return FxUnit.Provide(id,FxDomain.Startup,Worker,_ => default(MotorBinding));
        if (output == MotorRecovery) return FxUnit.Provide(id,FxDomain.Startup,MotorRecovery,_ => ResidentRecovery.Legacy);
        if (output == Sent) return FxMotion.Submit(id,g => false);
        if (output == Dispatched) return FxMotion.Receipt(id);
        throw new InvalidOperationException("No replacement test for " + output.Name);
    }

    [Test]
    public void EveryDailyEntryCanBeReplacedAloneAndAllTogetherInReverseOrder()
    {
        var text=Daily.Replace("\r","");
        using var baseline=Compile(text,true);
        var entries=baseline.Units.ToArray();
        var replacements=entries.Select((u,n) => Replacement(u,"new_component."+n)).ToArray();
        void Register(FxCatalog catalog)
        {
            foreach (var unit in replacements) catalog.Register(unit);
        }
        RegisterComponents += Register;
        var host = new GameObject("R36 matrix");
        host.SetActive(false);
        try
        {
            for (int i=0;i<entries.Length;i++)
            {
                var previous=entries[i];
                var next=replacements[i];
                var modified=text.Replace("  - "+previous.Id+"\n","  - "+next.Id+"\n");
                using var single=Compile(modified,true);
                Assert.IsFalse(single.Contains(previous.Id),previous.Id);
                Assert.AreEqual(next.Id,single.Provider(previous.Output),previous.Id);
            }
            var reverse="schema: 3\ncomponents:\n"+string.Join("\n",replacements.Reverse().Select(u=>"  - "+u.Id));
            using var graph=Compile(reverse,true);
            installed=0;
            foreach (var domain in new[]{FxDomain.Startup,FxDomain.Window,FxDomain.Services})
                graph.Run(domain,host);
            Assert.AreEqual(entries.Count(e => e.Output.Name.StartsWith("unity/",StringComparison.Ordinal)),installed);
            Assert.AreSame(graph.Read(FxUnity.Port<ToolCallInvoker>()),graph.Read(FxUnity.Port<ChatManager>()).toolInvoker);
            Assert.IsFalse(graph.Read(Worker).Enabled);
            Assert.IsFalse(graph.Read(Chat)(Section.Knowledge));
            graph.Run(FxDomain.Present,"source");
            graph.Run(FxDomain.ServiceResult,new ServiceReceipt("chat","received",1));
            Assert.AreEqual("source",graph.Read(FxRuntime.Pose));
            Assert.AreEqual("chat",graph.Read(ServiceEvent));
            TestContext.WriteLine("Replaced individually and together: "+entries.Length);
        }
        finally
        {
            RegisterComponents -= Register;
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void ExportChangesTheMountedClassAndPreservesItsDependency()
    {
        using var graph=Compile(Daily.Replace("  - AutoChat","  - chat.quiet-click"),true);
        var host=new GameObject("R36 explicit replacement");
        host.SetActive(false);
        try
        {
            graph.Run(FxDomain.Startup,host);
            graph.Run(FxDomain.Window,host);
            graph.Run(FxDomain.Services,host);
            var quiet=graph.Read(FxUnity.Port<AutoChat>());
            Assert.IsInstanceOf<QuietAutoChat>(quiet);
            Assert.IsFalse(quiet.clickLightResponseEnabled);
            Assert.AreEqual(1,host.GetComponents<AutoChat>().Length);
            graph.RequirePath(FxUnity.Port<ChatManager>(),FxUnity.Port<AutoChat>());
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    [Test]
    public void CannotMasqueradeAsAnInstalledServiceOrUseAnIncompletePolicySet()
    {
        Assert.Throws<InvalidOperationException>(() => FxUnity.Add<QuietAutoChat>("rogue",FxDomain.Services));
        Assert.Throws<InvalidOperationException>(() => Compile(Daily.Replace("  - tools.selection",""),true));
        Assert.Throws<InvalidOperationException>(() => Compile(Daily.Replace("  - pose.stance",""),true));
        Assert.Throws<InvalidOperationException>(() => Compile(Daily.Replace("  - avatar.look",""),true));
        var palm=FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),"palm");
        Assert.Throws<InvalidOperationException>(() => Compile(palm+"\n  - chat.context",false,true));
    }

    [Test]
    public void UnusedLayerFactoryDoesNotCountAsAVisibleChange()
    {
        using var graph=new FxGraph(new[]{
            FxPose.Source("source",(frame,source) => source?.WritePose(frame)),
            FxPose.Layer("gaze",FxPose.Role.Gaze,original => frame => frame.YawDelta=18)
        },3);
        graph.Run(FxDomain.Startup,null);
        bool legacy=false;
        var apply=FxPose.Bind(graph,FxPose.Role.Gaze,frame => legacy=true);
        Assert.Zero(graph.Applied("gaze"));
        var pose=new PoseFrame();
        apply(pose);
        Assert.AreEqual(18,pose.YawDelta);
        Assert.IsFalse(legacy);
        Assert.AreEqual(1,graph.Applied("gaze"));
    }
}

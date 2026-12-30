using System;
using UnityEngine;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;

// Avatar components are created when an actual rig or surface exists, never
// while the YAML is being compiled. Do not retain a previous resident's rig.
public static class FxAvatar
{
    public delegate MotionCerebellum MotionFactory(BodyPoseCommit body, IPoseSource idle,
        ActionChunkBridge motion, Vector3 forward, float yaw, FuXuanLookAtController gaze);
    public static readonly FxPort<MotionFactory> Cerebellum = new FxPort<MotionFactory>("avatar/cerebellum");

    public static FxPort<Func<GameObject,T>> Port<T>() where T : MonoBehaviour =>
        new FxPort<Func<GameObject,T>>("avatar/" + typeof(T).Name);

    public static FxUnit Part<T,TNew>(string id, Action<TNew> configure = null)
        where T : MonoBehaviour where TNew : T
    {
        if (typeof(TNew).IsAbstract) throw new ArgumentException("Abstract avatar component");
        var port=Port<T>();
        return FxUnit.Provide(id,FxDomain.Startup,port,_ => host =>
        {
            var part = host.AddComponent<TNew>();
            if (part == null) throw new InvalidOperationException("Missing " + id);
            configure?.Invoke(part);
            return part;
        }).WithBoundary(port, typeof(TNew));
    }

    static readonly FxUnit[] defaults = {
        Part<FuXuanExpressionController,FuXuanExpressionController>("avatar.expression"),
        Part<FuXuanLookAtController,FuXuanLookAtController>("avatar.look"),
        Part<FuXuanProceduralMotion,FuXuanProceduralMotion>("avatar.procedural"),
        Part<FuXuanMotionDirector,FuXuanMotionDirector>("avatar.director"),
        Part<FuXuanSpringBone,FuXuanSpringBone>("avatar.cloth"),
        Part<MicroLifeLayer,MicroLifeLayer>("avatar.micro"),
        Part<MotionSynergyLayer,MotionSynergyLayer>("avatar.synergy"),
        Part<DialogueFace,DialogueFace>("avatar.dialogue"),
        Part<ObservationFootSupport,ObservationFootSupport>("avatar.support"),
        Part<BoundaryLean,BoundaryLean>("avatar.boundary"),
        Part<SoulBodyLayer,SoulBodyLayer>("avatar.soul"),
        Part<NativeLive2DOverlay,NativeLive2DOverlay>("avatar.overlay"),
        FxUnit.Provide("avatar.cerebellum",FxDomain.Startup,Cerebellum,_ => CreateDefault)
    };

    static MotionCerebellum CreateDefault(BodyPoseCommit body, IPoseSource idle, ActionChunkBridge motion,
        Vector3 forward, float yaw, FuXuanLookAtController gaze) =>
        new MotionCerebellum(body,idle,motion,forward,yaw,gaze);

    internal static void Register(FxCatalog catalog)
    {
        foreach (var unit in defaults) catalog.Register(unit);
    }

    internal static void Validate(FxGraph graph)
    {
        bool found = false;
        foreach (var unit in graph.Units)
        foreach (var port in unit.Outputs)
        {
            if (!port.Name.StartsWith("avatar/",StringComparison.Ordinal)) continue;
            if (!Array.Exists(defaults, x => x.Output.Name == port.Name))
                throw new InvalidOperationException("Unknown avatar slot " + port.Name);
            found = true;
        }
        if (!found) return;
        foreach (var unit in defaults)
        {
            graph.RequireDomain(unit.Output,FxDomain.Startup);
            if (unit.Output != Cerebellum) graph.RequireBoundary(unit.Output);
        }
    }

    internal static T Add<T>(GameObject host) where T : MonoBehaviour
    {
        var graph = FxRuntime.Current;
        if (graph == null || !graph.HasPort(Cerebellum)) return host.AddComponent<T>();
        var port = Port<T>();
        var component = graph.Read(port)(host);
        graph.Usage(port)();
        return component;
    }

    internal static MotionCerebellum Create(BodyPoseCommit body, IPoseSource idle, ActionChunkBridge motion,
        Vector3 forward, float yaw, FuXuanLookAtController gaze)
    {
        var graph=FxRuntime.Current;
        if (graph == null || !graph.HasPort(Cerebellum)) return CreateDefault(body,idle,motion,forward,yaw,gaze);
        var executor=graph.Read(Cerebellum)(body,idle,motion,forward,yaw,gaze)
            ?? throw new InvalidOperationException("Missing motion executor");
        graph.Usage(Cerebellum)();
        return executor;
    }
}

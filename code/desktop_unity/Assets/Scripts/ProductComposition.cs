using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

// The boot phases stay separated by DesktopPet's physics and window setup.
// Every dependency is validated before the first AddComponent (and Awake).
public static class ProductComposition
{
    public static void AttachStartupFoundation(GameObject host) => FxRuntime.Mount(host,FxDomain.Startup);
    public static void AttachWindowFoundation(GameObject host) => FxRuntime.Mount(host,FxDomain.Window);
    public static void AttachFeatures(GameObject host) => FxRuntime.Mount(host,FxDomain.Services);

    internal static bool PalmOnly
    {
        get
        {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            return LifeReview.Empty && System.Environment.GetEnvironmentVariable("FX_STAR_MEMORY") == "1" &&
                System.Environment.GetEnvironmentVariable("FX_STAR_ARRAY") == "1" &&
                string.Equals(System.Environment.GetEnvironmentVariable("FX_STAR_ARRAY_DIR"),
                    DataPathConfig.DataRoot, System.StringComparison.OrdinalIgnoreCase);
#else
            return false;
#endif
        }
    }

    // The contract owns its clock, location, dependencies and mandatory wiring.
    // Replacing an implementation never drops its approval or policy inputs.
    static readonly Dictionary<Type, FxUnity.ISlot> slots = DefineSlots();

    static Dictionary<Type, FxUnity.ISlot> DefineSlots()
    {
        var all = new Dictionary<Type, FxUnity.ISlot>();
        void Add<T>(FxDomain phase = FxDomain.Services, bool child = false, Func<FxInputs,T> current = null,
            Action<FxInputs,T> bind = null, FxPort[] inputs = null, Action before = null) where T : Component =>
            all.Add(typeof(T), new FxUnity.Slot<T>(phase, child, current, bind, inputs, before));

        Add<PerformanceMonitor>(FxDomain.Startup);
        Add<MotionMemoryManager>(FxDomain.Startup, current: _ => MotionMemoryManager.Instance);
        // Preserve the click-through setting previously serialized by SampleScene.
        Add<WindowOverlay>(FxDomain.Window, bind: (_, w) => w.clickThrough = false);
        Add<MainThreadDispatcher>(FxDomain.Window);
        Add<SystemTrayManager>(FxDomain.Window);
        Add<DragHandler>();
        Add<AttentionReactionAdapter>();
        Add<Live2DRenderer>(bind: (_,r) => FxSurface.Prepare(r));
        Add<Model3DRenderer>(inputs: new FxPort[]{FxServiceAuthority51.Port}, bind: (i,r) =>
        {
            r.ServiceAuthority = FxServiceAuthority51.Read(i);
            FxSurface.Prepare(r);
        });
        Add<HybridRenderer>(inputs: new FxPort[]{Port<DragHandler>(), Port<AttentionReactionAdapter>(),
            new FxPort<Live2DRenderer>(Port<Live2DRenderer>().Name,true),
            new FxPort<Model3DRenderer>(Port<Model3DRenderer>().Name,true)},
            bind: (i, hybrid) =>
            {
                if (i.TryRead(Port<Live2DRenderer>(),out _)) FxSurface.Bind(i,hybrid);
                if (!PalmOnly && !DailyMotion.ArrivalReview) return;
                var fallback = hybrid.GetComponent<Live2DRenderer>();
                if (fallback != null) fallback.enabled = false;
            });
        Add<RightPanel>(inputs: new FxPort[]{Port<HybridRenderer>(), FxServicePolicies.Readiness},
            bind: (i,m) => FxServicePolicies.Bind(i,m));
        Add<TimeWeatherController>();
        Add<ReminderManager>(inputs: new FxPort[]{FxServiceAuthority51.Port},
            bind: (i,m) => m.ServiceAuthority = FxServiceAuthority51.Read(i));
        Add<PreferencesManager>(current: _ => PreferencesManager.Instance);
        Add<TaskTemplateManager>(current: _ => TaskTemplateManager.Instance);
        Add<ServerPollService>(inputs: new FxPort[]{FxServiceAuthority51.Port},
            bind: (i,m) => m.ServiceAuthority = FxServiceAuthority51.Read(i));
        Add<ChatBubble>();
        Add<IdleChatGenerator>(inputs: new FxPort[]{Port<ChatBubble>(),FxServiceAuthority51.Port},
            bind: (i,m) => m.ServiceAuthority = FxServiceAuthority51.Read(i));
        Add<ActivityTracker>(child: true, current: _ => ActivityTracker.Instance);
        Add<PetConfig>(child: true, current: _ => PetConfig.Instance);
        Add<PetMemory>(child: true, current: _ => PetMemory.Instance,
            inputs: new FxPort[]{FxServicePolicies.Memory}, bind: (i,m) => FxServicePolicies.Bind(i,m));
        Add<PersonalityManager>(child: true, current: _ => PersonalityManager.Instance);
        Add<KnowledgeBaseManager>(child: true, current: _ => KnowledgeBaseManager.Instance);
        Add<LocalLLMAgentService>(child: true, current: _ => LocalLLMAgentService.Instance);
        Add<TaskTrajectoryManager>(current: _ => TaskTrajectoryManager.Instance,
            inputs: new FxPort[]{Port<PetMemory>(),FxServicePolicies.Tasks},bind: (i,m) => FxServicePolicies.Bind(i,m));
        Add<ChatManager>(inputs: new FxPort[]{Port<ActivityTracker>(),Port<PetConfig>(),Port<PetMemory>(),
            Port<PersonalityManager>(),Port<KnowledgeBaseManager>(),Port<LocalLLMAgentService>(),
            Port<ChatBubble>(),Port<TaskTrajectoryManager>(),FxServicePolicies.Chat,
            Port<HybridRenderer>(),Port<PreferencesManager>(),Port<TaskTemplateManager>(),
            Port<MotionMemoryManager>(),Port<MotionAgent>(),FxServicePolicies.Bridge,FxServiceAuthority51.Port},
            bind: (i,m) =>
            {
                m.ServiceAuthority = FxServiceAuthority51.Read(i);
                FxServicePolicies.Bind(i,m);
            }, before: () =>
            {
                foreach (var panel in Object.FindObjectsOfType<BallPanel>())
                {
                    panel.Close();
                    panel.enabled = false;
                }
            });
        Add<ToolCallInvoker>(current: i => i.Read(Port<ChatManager>()).toolInvoker,
            inputs: new FxPort[]{Port<ChatManager>(),FxServicePolicies.Tools},
            bind: (i,m) => i.Read(Port<ChatManager>()).toolInvoker = FxServicePolicies.Bind(i,m));
        Add<MotionAgent>(inputs: new FxPort[]{Port<HybridRenderer>(), Port<PersonalityManager>()});
        Add<GpuLoadMonitor>();
        Add<DualModelValidator>();
        Add<AutoChat>(inputs: new FxPort[]{Port<ChatManager>()});
        Add<ProactiveMessageScheduler>(inputs: new FxPort[]{Port<ChatManager>()});
        Add<VisualHeartbeat>(inputs: new FxPort[]{Port<ChatManager>()});
        return all;
    }

    static FxPort<T> Port<T>() where T : Component => FxUnity.Port<T>();
    internal static bool Known(Type contract)
    {
        foreach (var type in slots.Keys)
            if (type.IsAssignableFrom(contract)) return true;
        return false;
    }
    internal static FxUnity.Slot<T> Slot<T>() where T : Component =>
        slots.TryGetValue(typeof(T), out var slot) ? (FxUnity.Slot<T>)slot :
            throw new InvalidOperationException("Unknown Unity contract " + typeof(T).Name);

    internal static void Register(FxCatalog cat)
    {
        foreach (var slot in slots.Values) cat.Register(slot.Default());
    }

    static readonly HashSet<string> reviewUnits = new HashSet<string>(StringComparer.Ordinal)
    {
        "PerformanceMonitor", "MotionMemoryManager", "WindowOverlay", "MainThreadDispatcher",
        "SystemTrayManager", "DragHandler", "AttentionReactionAdapter", "HybridRenderer",
        "Live2DRenderer", "Model3DRenderer", "PetMemory", "body.commit", "services.feed", "services.results"
    };

    internal static void Validate(FxGraph graph,bool review)
    {
        // A partial R36 policy group must not reactivate the legacy defaults.
        var policies = new FxPort[]{FxServicePolicies.Chat,FxServicePolicies.Memory,FxServicePolicies.Tools,
            FxServicePolicies.Tasks,FxServicePolicies.Readiness,FxServicePolicies.Bridge};
        if (Array.Exists(policies, graph.HasPort))
            foreach (var policy in policies) graph.RequireDomain(policy,FxDomain.Startup);
        if (graph.HasPort(FxServiceAuthority51.Port))
        {
            graph.RequireDomain(FxServiceAuthority51.Port, FxDomain.Startup);
            graph.RequirePath(FxServicePolicies.Tools, FxServiceAuthority51.Port);
            graph.RequirePath(FxServicePolicies.Chat, FxServiceAuthority51.Port);
        }
        foreach (var unit in graph.Units)
        {
            if (review && !reviewUnits.Contains(unit.Id))
                throw new InvalidOperationException("Review cannot load " + unit.Id);
            foreach (var port in unit.Outputs)
                if (port.Name.StartsWith("unity/", StringComparison.Ordinal))
                    graph.RequireBoundary(port);
        }
        bool surfaces = graph.HasPort(Port<Live2DRenderer>()) || graph.HasPort(Port<Model3DRenderer>());
        foreach (var slot in slots.Values)
        {
            if (!surfaces && (slot.Port.Type == typeof(Live2DRenderer) || slot.Port.Type == typeof(Model3DRenderer))) continue;
            if (review && !reviewUnits.Contains(slot.Port.Type.Name)) continue;
            if (!graph.HasPort(slot.Port) && !review && !Required(slot.Port.Type)) continue;
            graph.RequireDomain(slot.Port, slot.Phase);
        }
    }

    static bool Required(Type t) =>
        t == typeof(PerformanceMonitor) || t == typeof(MotionMemoryManager) ||
        t == typeof(WindowOverlay) || t == typeof(MainThreadDispatcher) || t == typeof(SystemTrayManager) ||
        t == typeof(HybridRenderer) || t == typeof(PetMemory) || t == typeof(RightPanel) ||
        t == typeof(ReminderManager) || t == typeof(PreferencesManager) || t == typeof(TaskTemplateManager) ||
        t == typeof(ToolCallInvoker) || t == typeof(Model3DRenderer) || t == typeof(Live2DRenderer);

    // The small standalone chat host never starts the desktop profile.
    public static void AttachChatServices(GameObject host)
    {
        if (ActivityTracker.Instance == null) EnsureChild<ActivityTracker>(host);
        if (PetConfig.Instance == null) EnsureChild<PetConfig>(host);
        if (PetMemory.Instance == null) EnsureChild<PetMemory>(host);
        if (PersonalityManager.Instance == null) EnsureChild<PersonalityManager>(host);
        if (KnowledgeBaseManager.Instance == null) EnsureChild<KnowledgeBaseManager>(host);
        if (LocalLLMAgentService.Instance == null) EnsureChild<LocalLLMAgentService>(host);
    }

    private static T EnsureChild<T>(GameObject host) where T : Component =>
        FxUnity.Install<T>(host, typeof(T), true);
}

using UnityEngine;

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

    static FxPort<T> Port<T>() => new FxPort<T>("unity/" + typeof(T).Name);

    static void Add<T>(FxCatalog catalog, FxDomain domain, System.Func<GameObject,T> create,
        params FxPort[] dependencies) where T : Component
    {
        catalog.Register(FxUnit.Ingress(typeof(T).Name,domain,Port<T>(),
            context => create(context.Source<GameObject>()),dependencies));
    }

    static void Service<T>(FxCatalog catalog,params FxPort[] inputs) where T : Component =>
        Add<T>(catalog,FxDomain.Services,Ensure<T>,inputs);

    static void RegisterChat(FxCatalog cat)
    {
        Add(cat,FxDomain.Services,h => ActivityTracker.Instance != null ? ActivityTracker.Instance : EnsureChild<ActivityTracker>(h));
        Add(cat,FxDomain.Services,h => PetConfig.Instance != null ? PetConfig.Instance : EnsureChild<PetConfig>(h));
        Add(cat,FxDomain.Services,h => PetMemory.Instance != null ? PetMemory.Instance : EnsureChild<PetMemory>(h));
        Add(cat,FxDomain.Services,h => PersonalityManager.Instance != null ? PersonalityManager.Instance : EnsureChild<PersonalityManager>(h));
        Add(cat,FxDomain.Services,h => KnowledgeBaseManager.Instance != null ? KnowledgeBaseManager.Instance : EnsureChild<KnowledgeBaseManager>(h));
        Add(cat,FxDomain.Services,h => LocalLLMAgentService.Instance != null ? LocalLLMAgentService.Instance : EnsureChild<LocalLLMAgentService>(h));
    }

    internal static void Register(FxCatalog cat)
    {
        Add<PerformanceMonitor>(cat,FxDomain.Startup,Ensure<PerformanceMonitor>);
        Add(cat,FxDomain.Startup,h => MotionMemoryManager.Instance != null ? MotionMemoryManager.Instance : Ensure<MotionMemoryManager>(h));
        Add<WindowOverlay>(cat,FxDomain.Window,Ensure<WindowOverlay>);
        Add<MainThreadDispatcher>(cat,FxDomain.Window,Ensure<MainThreadDispatcher>);
        Add<SystemTrayManager>(cat,FxDomain.Window,Ensure<SystemTrayManager>);
        Service<DragHandler>(cat);
        Service<AttentionReactionAdapter>(cat);
        Add(cat,FxDomain.Services,h =>
        {
            var hybrid = Ensure<HybridRenderer>(h);
            if (PalmOnly || DailyMotion.ArrivalReview)
            {
                var fallback = h.GetComponent<Live2DRenderer>();
                if (fallback != null) fallback.enabled = false;
            }
            return hybrid;
        },Port<DragHandler>(),Port<AttentionReactionAdapter>());
        Service<RightPanel>(cat,Port<HybridRenderer>());
        Service<TimeWeatherController>(cat);
        Service<ReminderManager>(cat);
        Add(cat,FxDomain.Services,h => PreferencesManager.Instance != null ? PreferencesManager.Instance : Ensure<PreferencesManager>(h));
        Add(cat,FxDomain.Services,h => TaskTemplateManager.Instance != null ? TaskTemplateManager.Instance : Ensure<TaskTemplateManager>(h));
        Service<ServerPollService>(cat);
        Service<ChatBubble>(cat);
        Service<IdleChatGenerator>(cat,Port<ChatBubble>());
        RegisterChat(cat);
        Add(cat,FxDomain.Services,h => TaskTrajectoryManager.Instance != null ? TaskTrajectoryManager.Instance : Ensure<TaskTrajectoryManager>(h),Port<PetMemory>());
        Add(cat,FxDomain.Services,h =>
        {
            foreach (var panel in Object.FindObjectsOfType<BallPanel>())
            {
                panel.Close();
                panel.enabled = false;
            }
            return Ensure<ChatManager>(h);
        },Port<ActivityTracker>(),Port<PetConfig>(),Port<PetMemory>(),Port<PersonalityManager>(),
            Port<KnowledgeBaseManager>(),Port<LocalLLMAgentService>(),Port<ChatBubble>(),Port<TaskTrajectoryManager>());
        cat.Register(FxUnit.Ingress("ToolCallInvoker",FxDomain.Services,Port<ToolCallInvoker>(),ctx =>
        {
            var chat = ctx.Read(Port<ChatManager>());
            var tools = Ensure<ToolCallInvoker>(ctx.Source<GameObject>());
            if (chat.toolInvoker == null) chat.toolInvoker = tools;
            return tools;
        },Port<ChatManager>()));
        Service<MotionAgent>(cat,Port<HybridRenderer>());
        Service<GpuLoadMonitor>(cat);
        Service<DualModelValidator>(cat);
        Service<AutoChat>(cat,Port<ChatManager>());
        Service<ProactiveMessageScheduler>(cat,Port<ChatManager>());
        Service<VisualHeartbeat>(cat,Port<ChatManager>());
    }

    internal static void Validate(FxGraph graph,bool review)
    {
        foreach (var unit in graph.Units)
            foreach (var port in unit.Outputs)
            {
                if (!port.Name.StartsWith("unity/",System.StringComparison.Ordinal)) continue;
                var expected = port.Name == Port<PerformanceMonitor>().Name || port.Name == Port<MotionMemoryManager>().Name
                    ? FxDomain.Startup : port.Name == Port<WindowOverlay>().Name || port.Name == Port<MainThreadDispatcher>().Name ||
                    port.Name == Port<SystemTrayManager>().Name ? FxDomain.Window : FxDomain.Services;
                graph.RequireDomain(port,expected);
            }
        graph.Provider(Port<PerformanceMonitor>());
        graph.Provider(Port<MotionMemoryManager>());
        graph.Provider(Port<WindowOverlay>());
        graph.Provider(Port<MainThreadDispatcher>());
        graph.Provider(Port<SystemTrayManager>());
        graph.Provider(Port<HybridRenderer>());
        graph.Provider(Port<PetMemory>());
        if (review)
        {
            foreach (var item in graph.Units)
                if (item.Domain == FxDomain.Services && item.Id != "HybridRenderer" && item.Id != "PetMemory" &&
                    item.Id != "DragHandler" && item.Id != "AttentionReactionAdapter")
                    throw new System.InvalidOperationException("Review cannot load " + item.Id);
            return;
        }
        graph.Provider(Port<RightPanel>());
        graph.Provider(Port<ReminderManager>());
        graph.Provider(Port<PreferencesManager>());
        graph.Provider(Port<TaskTemplateManager>());
        graph.Provider(Port<ToolCallInvoker>());
    }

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

    private static T Ensure<T>(GameObject host) where T : Component
    {
        var component = host.GetComponent<T>();
        if (component != null) return component;
        component = host.AddComponent<T>();
        Debug.Log($"[DesktopPet] 自动添加了 {typeof(T).Name} 组件");
        return component;
    }

    private static T EnsureChild<T>(GameObject host) where T : Component
    {
        var current = host.GetComponentInChildren<T>(true);
        if (current != null) return current;
        var child = new GameObject(typeof(T).Name);
        // Preserve the old Awake-before-parenting behavior for persistent services.
        // An inactive test host must also keep its children inactive before AddComponent.
        if (!host.activeInHierarchy) child.SetActive(false);
        var instance = child.AddComponent<T>();
        child.transform.SetParent(host.transform);
        // Parent is still inactive, so Awake remains deferred, but the service
        // must become active when a caller later enables the host.
        child.SetActive(true);
        return instance;
    }
}

using System;

// Policies are per-assembly-graph values. They never receive a Unity object,
// a transcript, a tool's arguments, a memory entry or an approval capability.
public static class FxServicePolicies
{
    public enum Section
    {
        Summary, Memory, Personality, Preferences, Knowledge, Motion, Templates,
        LocalMemory, LocalAddress
    }

    public readonly struct MemoryCandidate
    {
        public readonly float Relevance, Overlap, Confidence;
        public readonly int Importance, Evidence;
        public MemoryCandidate(float relevance, float overlap, float confidence, int importance, int evidence)
        {
            Relevance = relevance;
            Overlap = overlap;
            Confidence = confidence;
            Importance = importance;
            Evidence = evidence;
        }
    }

    public readonly struct TaskCandidate
    {
        public readonly float Similarity;
        public readonly bool Succeeded;
        public readonly int Steps, DurationSeconds, References;
        public TaskCandidate(float similarity, bool succeeded, int steps, int durationSeconds, int references)
        {
            Similarity = similarity;
            Succeeded = succeeded;
            Steps = steps;
            DurationSeconds = durationSeconds;
            References = references;
        }
    }

    public delegate bool ContextFilter(Section section);
    public delegate float MemoryScore(MemoryCandidate candidate);
    public delegate bool ToolFilter(string name, ToolRegistry.RiskTier risk);
    public delegate float TaskScore(TaskCandidate candidate);

    // Older manifests do not request these policies. Providers still publish
    // required ports and an invalid provider never falls back to another one.
    public static readonly FxPort<ContextFilter> Chat = new FxPort<ContextFilter>("chat/context", true);
    public static readonly FxPort<MemoryScore> Memory = new FxPort<MemoryScore>("memory/rank", true);
    public static readonly FxPort<ToolFilter> Tools = new FxPort<ToolFilter>("tools/selection", true);
    public static readonly FxPort<TaskScore> Tasks = new FxPort<TaskScore>("tasks/rank", true);

    public sealed class Implementation<T> where T : UnityEngine.MonoBehaviour
    {
        internal readonly Type Type;
        private Implementation(Type type) { Type = type; }

        public static Implementation<T> Of<TNew>() where TNew : T
        {
            if (typeof(TNew).IsAbstract || typeof(TNew).ContainsGenericParameters)
                throw new ArgumentException("Invalid service implementation " + typeof(TNew).Name);
            return new Implementation<T>(typeof(TNew));
        }
    }

    // Conditional components stay dormant without a connection or panel. Only a
    // compiled subclass can change the implementation, no endpoint comes from YAML.
    public static readonly FxPort<Implementation<BridgeRuntime>> Bridge =
        new FxPort<Implementation<BridgeRuntime>>("bridge/transport", true);
    public static readonly FxPort<Implementation<RuntimeReadinessService>> Readiness =
        new FxPort<Implementation<RuntimeReadinessService>>("runtime/readiness", true);

    public static FxUnit Component<T, TNew>(string id, FxPort<Implementation<T>> port)
        where T : UnityEngine.MonoBehaviour where TNew : T =>
        FxUnit.Provide(id, FxDomain.Startup, new FxPort<Implementation<T>>(port.Name),
            _ => Implementation<T>.Of<TNew>());

    [FxExport("bridge.transport")]
    static FxUnit Transport() => Component<BridgeRuntime, BridgeRuntime>("bridge.transport", Bridge);

    [FxExport("runtime.readiness")]
    static FxUnit RuntimeStatus() =>
        Component<RuntimeReadinessService, RuntimeReadinessService>("runtime.readiness", Readiness);

    public static FxUnit Provide<T>(string id, FxPort<T> port, T policy) where T : Delegate =>
        FxUnit.Provide(id, FxDomain.Startup, new FxPort<T>(port.Name), _ => policy);

    internal static bool Include(Section _) => true;
    internal static float Relevance(MemoryCandidate c) => c.Relevance;
    internal static bool Registered(string name, ToolRegistry.RiskTier risk) => true;
    internal static float Similarity(TaskCandidate c) => c.Similarity;

    [FxExport("chat.context")]
    static FxUnit FullContext() => Provide<ContextFilter>("chat.context", Chat, Include);
    [FxExport("memory.rank")]
    static FxUnit Relevant() => Provide<MemoryScore>("memory.rank", Memory, Relevance);
    [FxExport("tools.selection")]
    static FxUnit Catalog() => Provide<ToolFilter>("tools.selection", Tools, Registered);
    [FxExport("tasks.rank")]
    static FxUnit Similar() => Provide<TaskScore>("tasks.rank", Tasks, Similarity);

    public static ChatManager Bind(FxInputs inputs, ChatManager target)
    {
        BindContext(inputs, target);
        target.BindInstalledServices(inputs);
        BridgeRuntime.Attach(target, inputs.TryRead(Bridge, out var bridge)
            ? bridge.Type : typeof(BridgeRuntime));
        return target;
    }

    public static void BindContext(FxInputs inputs, ChatManager target) =>
        target.ContextFilter = inputs.TryRead(Chat, out var filter) ? filter : (ContextFilter)Include;

    public static RightPanel Bind(FxInputs inputs, RightPanel target)
    {
        target.ReadinessType = inputs.TryRead(Readiness, out var service)
            ? service.Type : typeof(RuntimeReadinessService);
        return target;
    }

    public static PetMemory Bind(FxInputs inputs, PetMemory target)
    {
        target.MemoryScore = inputs.TryRead(Memory, out var score) ? score : (MemoryScore)Relevance;
        return target;
    }

    public static ToolCallInvoker Bind(FxInputs inputs, ToolCallInvoker target)
    {
        target.ToolFilter = inputs.TryRead(Tools, out var filter) ? filter : (ToolFilter)Registered;
        return target;
    }

    public static TaskTrajectoryManager Bind(FxInputs inputs, TaskTrajectoryManager target)
    {
        target.TaskScore = inputs.TryRead(Tasks, out var score) ? score : (TaskScore)Similarity;
        return target;
    }

    // Invalid scores suppress only that candidate. Filters fail closed, leaving
    // the mandatory role, intent, approval, and permission checks untouched.
    internal static float? Valid(float score) =>
        float.IsInfinity(score) || float.IsNaN(score) ? (float?)null : score;
}

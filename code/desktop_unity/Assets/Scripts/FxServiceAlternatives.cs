using static FxServicePolicies;

// Compiled alternatives require no edits to ProductComposition or FxRuntime.
static class FxServiceAlternatives
{
    [FxExport("chat.minimal")]
    static FxUnit Minimal() => Provide<ContextFilter>("chat.minimal", Chat, _ => false);

    [FxExport("memory.confirmed")]
    static FxUnit Confirmed() => Provide<MemoryScore>("memory.confirmed", Memory,
        c => c.Relevance + (c.Evidence > 1 ? .12f : 0f));

    [FxExport("tools.readonly")]
    static FxUnit ReadOnly() => Provide<ToolFilter>("tools.readonly", Tools,
        (name, risk) => risk == ToolRegistry.RiskTier.ReadOnly);

    [FxExport("tasks.success")]
    static FxUnit Successful() => Provide<TaskScore>("tasks.success", Tasks,
        c => c.Similarity + (c.Succeeded ? .1f : 0f));
}

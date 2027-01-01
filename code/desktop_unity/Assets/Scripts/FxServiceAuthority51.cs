using System;
using static FxServicePolicies;

// The startup graph supplies the same filters to chat, background prompts and
// scheduled actions. No prompt, stored value, tool argument or approval crosses
// this port. Older profiles omit the port and retain their existing behaviour.
public sealed class FxServiceAuthority51
{
    public static readonly FxPort<FxServiceAuthority51> Port =
        new FxPort<FxServiceAuthority51>("services/authority", true);

    [FxExport("services.authority51")]
    static FxUnit Authority() => FxUnit.Provide("services.authority51", FxDomain.Startup,
        new FxPort<FxServiceAuthority51>(Port.Name),
        i => new FxServiceAuthority51(i.Read(Chat), i.Read(Tools)),
        new FxPort<ContextFilter>(Chat.Name), new FxPort<ToolFilter>(Tools.Name));

    internal static FxServiceAuthority51 Read(FxInputs inputs) =>
        inputs.TryRead(Port, out var value) ? value : null;

    readonly ContextFilter context;
    readonly ToolFilter tools;

    public FxServiceAuthority51(ContextFilter context, ToolFilter tools)
    {
        this.context = context ?? throw new ArgumentNullException(nameof(context));
        this.tools = tools ?? throw new ArgumentNullException(nameof(tools));
    }

    // A configured "local" model can still point to another machine. Only the
    // verified companion endpoint may receive the local memory/address sections.
    public bool AllowsContext(Section section, string endpoint)
    {
        if ((section != Section.LocalMemory && section != Section.LocalAddress) ||
            !R32Talk.IsCompanionEndpoint(endpoint)) return false;
        try { return context(section); }
        catch (Exception) { return false; }
    }

    public bool AllowsCloudReflection => false;
    public bool RemoteNotificationsOnly => true;

    // Approval is a separate, mandatory step. A positive selection cannot grant it.
    public bool SelectsReminder(string name) =>
        !ToolRegistry.IsDisabled(name) && ToolCallInvoker.IsSelected(tools, name);

    // A normal tap can redirect local attention. Only a deliberate, accepted
    // shortcut may request the cross-client interruption that also cancels jobs.
    public bool InterruptsSession(string source, bool accepted) =>
        accepted && source == "local shortcut";
}

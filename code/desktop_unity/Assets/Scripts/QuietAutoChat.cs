// A compiled service alternative. Inherits the normal event and permission
// handling. A click no longer opens a phrase bubble in this profile.
public sealed class QuietAutoChat : AutoChat
{
    [FxExport("chat.quiet-click")]
    static FxUnit Create() => FxUnity.Replace<AutoChat,QuietAutoChat>(
        "chat.quiet-click", (_, chat) => chat.clickLightResponseEnabled = false);
}

#if UNITY_EDITOR || FX_DAILY
namespace FuXuanPet.Core.M4
{
    // The renderer owns movement. Policies only evaluate one sample at a time,
    // and receive Accepted after locomotion actually takes the request.
    public interface IWorkspacePolicy
    {
        R32Workspace.ExitState State { get; }
        int Attempts { get; }
        void Reset();
        void Interrupt(ResidentAttention focus, bool controlLost);
        void Accepted(bool hasCaret);
        R32Workspace.Decision Evaluate(double now, long epoch, R32Workspace.Sample sample,
            R32Workspace.Layout body, bool allowed, bool ready, int walkingDirection,
            int proposedPixels, bool? settled = null);
    }

    public static class WorkspaceProviders
    {
        // One mutable policy per resident. Never share an input lease across hosts.
        public static IWorkspacePolicy Verified() => new R32Workspace();
        public static IWorkspacePolicy Original() => new R32Workspace.OriginalPolicy();
    }
}
#endif

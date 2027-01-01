#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
using System;
using Next.Contracts;
using Next.Runtime;
using Next.WorkHost;

namespace FuXuanPet.Core.M4
{
    // One policy instance and therefore one workspace graph per resident.
    // Unity owns the actual walker and confirms only a successful Approach.
    public sealed class FxNextWorkspace : IWorkspacePolicy, IWorkspacePriority37, IDisposable
    {
        [FxExport("workspace.next")]
        static FxUnit Register() => FxUnit.Provide("workspace.next", FxDomain.Startup,
            FxRuntime.Clearance, _ => new FxRuntime.WorkspaceBinding(() => new FxNextWorkspace()));

        readonly Adapter workspace = new Adapter(typeof(RuntimeGraph).Assembly);

        public long Steps => workspace.Steps;
        public bool Fallback => workspace.Latest.Fallback;
        public int Attempts => workspace.Latest.Attempts;
        public R32Workspace.ExitState State => workspace.Latest.State switch
        {
            ExitState.Idle => R32Workspace.ExitState.Idle,
            ExitState.Moving => R32Workspace.ExitState.Moving,
            ExitState.Settling => R32Workspace.ExitState.Settling,
            ExitState.Cleared => R32Workspace.ExitState.Cleared,
            ExitState.Recheck => R32Workspace.ExitState.Recheck,
            ExitState.Blocked => R32Workspace.ExitState.Blocked,
            _ => R32Workspace.ExitState.Lost
        };

        public bool Reserve(double now, long epoch, R32Workspace.Sample sample, R32Workspace.Layout body,
            bool allowed) => workspace.Reserve(Request(now, epoch, sample, body, allowed, false, 0, 0, false)).Reserved;

        public R32Workspace.Decision Evaluate(double now, long epoch, R32Workspace.Sample sample,
            R32Workspace.Layout body, bool allowed, bool ready, int walkingDirection,
            int proposedPixels, bool? settled = null)
        {
            var result = workspace.Evaluate(Request(now, epoch, sample, body, allowed,
                ready, walkingDirection, proposedPixels, settled ?? ready));
            return new R32Workspace.Decision(result.Brake, result.Clearing, result.RequestPixels);
        }

        public void Accepted(bool hasCaret) => workspace.Accepted(hasCaret);
        public void Reset() => workspace.Reset();
        public void Interrupt(ResidentAttention focus, bool controlLost)
        {
            Reset();
            if (controlLost) focus?.Reset();
        }
        public void Dispose() => workspace.Dispose();

        static WorkRequest Request(double now, long epoch, R32Workspace.Sample s, R32Workspace.Layout b,
            bool allowed, bool ready, int direction, int proposedPixels, bool settled)
        {
            // A default Sample means no local work evidence (e.g. another monitor).
            // Reconstructing it from zero fields would invent a valid point at (0, 0).
            var sample = s.Valid ? new WorkSample(s.X, s.Y, s.StillMs, s.Keys, s.Moves, s.Flow,
                s.CaretX, s.CaretY, s.FreshInput) : default;
            // Layout and travel are stage pixels. Keep the renderer's real walk limits.
            var body = new StageLayout(b.Width, b.Height, b.Center, b.MinCenter, b.MaxCenter,
                b.Top, b.Bottom, b.HalfWidth, b.PixelsPerMetre);
            long goal = (long)b.Center + proposedPixels;
            allowed &= direction >= -1 && direction <= 1 && goal >= b.MinCenter && goal <= b.MaxCenter;
            // Resident and seed are local to this private graph. Control epoch and
            // actual measurement seconds come directly from the host.
            return new WorkRequest(new ObservationKey(1, 0, epoch, now), sample, body, allowed,
                ready, direction, proposedPixels, settled, false);
        }
    }
}
#endif

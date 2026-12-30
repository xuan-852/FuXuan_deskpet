#if UNITY_EDITOR || FX_DAILY
using System;

namespace FuXuanPet.Core.M4
{
    // A sensor belongs to one resident. No handles, titles, OS coordinates or
    // raw input cross this boundary. Grid size is part of the observation.
    public interface IDesktopSense : IDisposable
    {
        M14Sense Read();
        string Status { get; }
        string Gate { get; }
        float CellX { get; }
        float CellY { get; }
        float CueY { get; }
        bool IsAway { get; }
        bool IsSuppressed { get; }
        bool WorkspaceEnabled { set; }
        R32Workspace.Sample TakeWorkspace();
        bool ObserveWindows { get; set; }
        LifeWindowPulse Window { get; }
        LifeWindowPulse ContinueWindow(float x,float y,float width,float height);
        bool ContainsWindow(float x,float y,float width,float height);
        void ClearObservation();
        void RevokeObservation();
        void ResumeAfterAuthorization();
    }

    public static class DesktopSensors
    {
        public static IDesktopSense M15() => new M15DesktopSense { ActivityOutsideStage = true };
        public static IDesktopSense Off() => new Disconnected(false);
        // Accessible only to the isolated no-input review. The sole external
        // condition is a busy second display. No posture or intent is provided.
        internal static IDesktopSense RemoteFixture()
        {
            if (!LifeReview.Empty) throw new InvalidOperationException("Isolated review required");
            return new Disconnected(true);
        }

        // A deliberately disconnected sensor never opens a native reader,
        // including after a permission change elsewhere in the app.
        sealed class Disconnected : IDesktopSense
        {
            readonly bool remote;
            bool revoked, disposed;
            public Disconnected(bool remote) { this.remote=remote; }
            public M14Sense Read() => new M14Sense(true,0,0);
            public string Status => IsAway ? "away-busy" : "disabled";
            public string Gate => "disabled";
            public float CellX => 0;
            public float CellY => 0;
            public float CueY => .5f;
            public bool IsAway => remote && !revoked && !disposed;
            public bool IsSuppressed => !IsAway;
            public bool WorkspaceEnabled { set {} }
            public R32Workspace.Sample TakeWorkspace() => default;
            public bool ObserveWindows { get => false; set {} }
            public LifeWindowPulse Window => default;
            public LifeWindowPulse ContinueWindow(float x,float y,float width,float height) => default;
            public bool ContainsWindow(float x,float y,float width,float height) => false;
            public void ClearObservation() {}
            public void RevokeObservation() => revoked=true;
            public void ResumeAfterAuthorization() => revoked=false;
            public void Dispose() => disposed=true;
        }
    }
}
#endif

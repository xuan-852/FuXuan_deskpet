#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.M0;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    public sealed partial class R32Workspace
    {
        // Share the verified exit geometry. Do not broaden the native caret.
        internal static bool InWorkingZone(Layout body, Sample s) =>
            body.Valid && s.Valid && (s.HasCaret ? new Zone(body,s.CaretX,s.CaretY) :
                new Zone(body,s.X,s.Y)).Covers(body.Center);
    }

    // A preflight decision can withdraw a low-priority hand occupation, never
    // issue a step. The existing verified policy remains the only exit writer.
    public interface IWorkspacePriority37
    {
        bool Reserve(double now, long epoch, R32Workspace.Sample s, R32Workspace.Layout body, bool allowed);
        bool Fallback { get; }
    }

    public sealed class R37Workspace : IWorkspacePolicy, IWorkspacePriority37
    {
        readonly R32Workspace gate = new R32Workspace();
        double last = -1;
        long owner;
        int fresh;
        bool caret;
        public bool Fallback { get; private set; }
        public R32Workspace.ExitState State => gate.State;
        public int Attempts => gate.Attempts;

        [FxExport("workspace.priority37")]
        static FxUnit Register() => FxUnit.Provide("workspace.priority37",FxDomain.Startup,
            FxRuntime.Clearance, _ => new FxRuntime.WorkspaceBinding(() => new R37Workspace()));

        void Forget()
        {
            fresh = 0;
            last = -1;
            Fallback = false;
        }
        public void Reset() { Forget(); gate.Reset(); }
        public void Interrupt(ResidentAttention focus, bool lost) { Forget(); gate.Interrupt(focus,lost); }
        public void Accepted(bool native) => gate.Accepted(native);

        public bool Reserve(double now, long epoch, R32Workspace.Sample s, R32Workspace.Layout body, bool allowed)
        {
            if (!allowed || !s.Valid || !body.Valid || !(now>=0 && now<double.MaxValue))
            { Reset(); return false; }
            if (owner != epoch || now <= last || now-last > .8 || s.HasCaret != caret) Forget();
            owner=epoch; last=now; caret=s.HasCaret;
            // A parked pointer by itself is not evidence. A new keyboard burst,
            // no mouse moves, sustained flow, and overlap can renew its use.
            bool covered=R32Workspace.InWorkingZone(body,s);
            bool fallback=!caret && s.Flow && s.StillMs>12000 && s.Moves==0 && s.Keys>=2;
            if (!covered || !(s.Typing || fallback)) fresh=0;
            else if (s.FreshInput) fresh=Math.Min(5,fresh+1);
            Fallback=fallback && fresh>=3;
            return (s.Typing && fresh>=2 || Fallback) &&
                (State==R32Workspace.ExitState.Idle || State==R32Workspace.ExitState.Recheck);
        }
        public R32Workspace.Decision Evaluate(double now, long epoch, R32Workspace.Sample sample,
            R32Workspace.Layout body, bool allowed, bool ready, int walkingDirection,
            int proposedPixels, bool? settled = null)
        {
            // An inferred area is local to this decision, never a native caret.
            return gate.EvaluateSample(now,epoch,sample,body,allowed,ready,walkingDirection,proposedPixels,
                settled, Fallback && last==now && owner==epoch);
        }
    }
}

public partial class Model3DRenderer
{
    bool _reserved37;

    void YieldWorkspace37(double now, R32Workspace.Sample s,R32Workspace.Layout body,
        bool allowed, ref M18Plan plan,ref float travel)
    {
        _reserved37 = _workspace is IWorkspacePriority37 priority &&
            priority.Reserve(now,_screenAttention.CurrentControl.Epoch,s,body,allowed);
        if (!_reserved37) return;
        // Hard interactions and real approach/landing remain authoritative.
        if (_life.Responding || _m17Drive.Recall || _lifeWing.Flying || _lifeQuiet) return;
        if (_vigil.Active) _vigil.Leave(false);
        if (_repose.Active) _repose.Release();
        _repose.ReleaseGather();
        if (_life.Pending || _life.Active) _life.Pause(false);
        if (ViewingDesktop) ClearDesktopLook();
        bool hands = plan.Reach>0 || plan.Carrying || plan.Brace>0;
        if (hands || plan.Focus==M18Focus.Hand)
            plan=new M18Plan{Motive="yield",Result="none",HoldTravel=true};
        plan.Step=plan.Turn=travel=0;
        plan.HoldTravel=true;
        FxRuntime.Report("workspace-priority",s.HasCaret?"caret":prioritySource());
        string prioritySource() => (_workspace as IWorkspacePriority37)?.Fallback==true ? "renewed" : "pointer";
    }
}
#endif

#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;
using Frame47 = FxRuntime.PlanFrame;
using Draft47 = FxRuntime.PlanDraft;
using Id47 = FuXuanPet.Soul.Activity47Ids;
using Channel47 = FxActivity47.Channel;

public partial class Model3DRenderer : IActivityBody47
{
    // One execution record per resident. No scheduler, animation timeline or
    // shared mutable candidate state in the renderer. Only a selected capability
    // can issue an autonomous proposal, then workspace and motor have vetoes.
    sealed class Actor47
    {
        internal readonly Skill47 Skill = new Skill47();
        internal readonly Dictionary<string,FxActivity47.Entry> Entries;
        internal readonly Dictionary<string,IActivitySkill47> Extensions = new Dictionary<string,IActivitySkill47>();
        internal readonly int Seed;
        internal readonly IWorkshopRoom Room;
        internal readonly string[] Candidates;
        internal Activity47Receipt Receipt;
        internal Activity47Choice Last;
        internal FxActivity49.Trip Trip;
        internal IActivitySkill47 Extension;
        internal Studio47Status Studio;
        internal bool Gaze, Grant, DidMove, Vetoed;
        internal long Episode, Epoch = -1, GlanceTicket;
        internal float GazeSalience;
        internal string ReceiptSource = "none", GazeSource = "none";
        internal double LastPulse = -1;
        internal int Source;
        internal StreamWriter Trace;
#if FX_NEXT
        internal FxMachineTrace Machine;
        internal R32Workspace.Decision Work;
#endif
        internal int Sequence;
        internal string Status;
        internal Actor47(int seed,FxActivity47.Entry[] all,bool enabled)
        {
            Entries=all.ToDictionary(e => e.Offer.Id,StringComparer.Ordinal);
            Seed=seed;
            if (enabled && Entries.ContainsKey(Id47.Starlight) && Entries.TryGetValue(Id47.Move,out var move))
                Room=move.Offer as IWorkshopRoom;
            Candidates=enabled ? all.Select(e => e.Offer.Id).ToArray() : Array.Empty<string>();
            foreach (var e in all)
                if (e.Create!=null)
                    Extensions.Add(e.Offer.Id, e.Create() ?? throw new InvalidOperationException("Missing skill "+e.Offer.Id));
        }

        internal void Stop()
        {
            Skill.Reset();
            Extension?.Reset();
            Extension=null;
            Last=default;
            Trip=default;
            Receipt=default;
            LastPulse=-1;
            GlanceTicket=0;
            ReceiptSource=GazeSource="none";
            GazeSalience=0;
            Gaze=Grant=DidMove=Vetoed=false;
        }
    }
    Actor47 _actor47;

    void BindActivity47(int seed)
    {
        var graph=FxRuntime.Current;
        if (graph==null || !graph.HasPort(FxActivity47.Authority)) return;
        var a=_actor47=new Actor47(seed,graph.Read(FxActivity47.Catalog),graph.Read(FxActivity47.Mode));
        if (_extensionAssist!=null) a.Skill.Extension=_repose.Extension;
#if FX_NEXT
        a.Machine = FxMachineTrace.Start(seed);
        if (_bodyPoseCommit != null) _bodyPoseCommit.Machine = a.Machine;
#endif
        if (CeilingMode=="C" && DataPathConfig.IsTestMode)
        {
            string path=Path.Combine(DataPathConfig.DataRoot,"r47-activity.jsonl");
            try { a.Trace=new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)); }
            catch (IOException) { FxRuntime.Report("audit47","unavailable"); }
            catch (UnauthorizedAccessException) { FxRuntime.Report("audit47","unavailable"); }
        }
    }

    void CloseActivity47()
    {
        var a=_actor47;
        if(a==null) return;
        _actor47=null;
        a.Stop();
#if FX_NEXT
        if (_bodyPoseCommit != null && _bodyPoseCommit.Machine == a.Machine) _bodyPoseCommit.Machine = null;
        a.Machine?.Dispose();
#endif
        a.Trace?.Dispose();
        foreach (var e in a.Extensions.Values) (e as IDisposable)?.Dispose();
    }

    void CancelActivity47(bool declined=false)
    {
        if (_actor47==null) return;
        var old=_actor47.Last;
#if FX_NEXT
        var t = _actor47.Machine;
        if (t != null && t.Active)
        {
            t.Write(new { kind="release",seq=t.Sequence,time=Time.realtimeSinceStartupAsDouble,
                frame=Time.frameCount,ticket=old.Ticket,declined });
            t.Owner = "";
            t.Ticket = 0;
        }
#endif
        _execution51=default;
        _presented51=false;
        var prior=_actor47.Receipt;
        _actor47.Stop();
        if (old.Active) _actor47.Receipt=ActivityExecution51.Stop(old,true,declined);
        else if (prior.Status!=Activity47Status.Measured) _actor47.Receipt=prior;
        if (_stage46!=null) DropStudio47();
    }

    void PrepareActivity47(ref M18Input input)
    {
        if (!_lifeEnabled) return;
        SyncDailyField();
        _lifeQuiet=LifeReminder.Progress>=0 || LifeReminder.PanelOpen || LifeReminder.Due;
        input.FamiliarHands=true;
        input.Item=default;
        // No PrepareLife here. Its legacy producers can reserve the hands and
        // cancel the resident before it is even consulted.
    }

    ActivityContext47 SenseActivity47(Frame47 f)
    {
        var a=_actor47;
        var o=f.Observation;
        var d=o.Desktop;
        var view=d.View;
        var prev=a.Studio;
        var trip=_continuity is FxActivity49 && a.Grant ? a.Trip : default;
        bool independent=FxActivity49.PrivateFrame(f,trip,a.Last,out var local);
        var studio=a.Studio=InspectStudio47(local);
        var receipt=a.Receipt;
        a.Receipt=default;
        bool pending=a.Last.Continuous && a.Last.Active && a.Grant && o.GoalPending;
        if (pending)
            receipt=new Activity47Receipt { Ticket=a.Last.Ticket, Status=Activity47Status.Pending };
        else if (a.Last.Active && a.Last.Id==Id47.Starlight && a.Grant && studio.Active)
        {
            receipt=new Activity47Receipt {
                Ticket=a.Last.Ticket, Progress=studio.Progress,
                Information=Mathf.Clamp01(.08f*Mathf.Max(0,studio.Seen-prev.Seen)),
                Finished=studio.Finished, Failed=studio.Failed || studio.HardStop || !studio.Space
            };
        }
        var exit=_workspace?.State ?? R32Workspace.ExitState.Idle;
        bool clearing=_reserved37 || exit==R32Workspace.ExitState.Moving ||
            exit==R32Workspace.ExitState.Recheck || exit==R32Workspace.ExitState.Settling;
        bool blocked=!_lifeEnabled || _lifeQuiet || clearing || _screenAttention.Busy ||
            _screenAttention.Observing || _m17.Suspended || M17Degraded || _seatModeActive ||
            _motion.HasPhysicalControl || _motionDirector.IsPlayingAction || DialogueActive;
        var ws=f.Workspace;
        bool flow=(!independent && o.Sense.Flow) || ws.Busy;
        bool pointer=o.Sense.Strength>.02f && !ws.MutePointer && !flow;
        bool locus=ws.Valid && ws.HasCaret && ws.Busy && LifeReminder.CanObserveWindows &&
            _m17Sense!=null && _m17Sense.ObserveWindows;
        bool sameEpoch=a.Epoch==d.Control;
        bool quietClear=false;
        int source;
        float salience;
        if (_r37Attention is IFocusSelection51 selector)
        {
            bool shared=!blocked && !o.Revoked && !o.Cancel && !o.Away && !o.Sense.Call &&
                o.Free && d.Valid && d.OnGround && !o.Walking;
            if (shared && flow && R32CanSample)
            {
                var body=new R32Workspace.Layout(f.Stage,StageCenter,M19Clearance) {
                    Width=Screen.width, Height=Screen.height, Top=_inputBounds.yMin, Bottom=_inputBounds.yMax,
                    HalfWidth=_inputBounds.width*.5f, PixelsPerMetre=f.Ppm
                };
                quietClear=ActivityExecution51.ClearForWork(body,ws,exit);
            }
            bool readyToLook=shared && (!flow || quietClear);
            bool sameCaret=sameEpoch && a.Source==3 && f.Now-a.LastPulse<=.65;
            long caret=readyToLook && locus ? (1L<<32)+a.Episode+(sameCaret ? 0 : 1) : 0;
            var context=CaptureDesktopContext(o,f.Yaw);
            source=(int)selector.Select(in context,readyToLook ? view : ResidentView.DesktopEmpty,
                _desktopSample.Visual && !_desktopAmbient,_desktopSample.Visual && _desktopAmbient,
                flow,readyToLook && pointer ? o.Sense.Strength : 0,caret,out salience);
        }
        else
        {
            source=view.VisualId>0 ? 1 : pointer ? 2 : locus ? 3 : 0;
            salience=source==1 ? Mathf.Max(view.Strength,view.Gain) :
                pointer ? o.Sense.Strength : locus ? .25f : 0;
        }
        // Private episode handles for pointer and work-locus pulses. Never
        // reconstruct a lost screen identity out of a spatial coincidence.
        if (a.Epoch!=d.Control || source!=a.Source || source!=0 && f.Now-a.LastPulse>.65)
        {
            a.Epoch=d.Control;
            a.Source=source;
            ++a.Episode;
        }
        if(source!=0) a.LastPulse=f.Now;
        long target=source==1 ? view.VisualId : source!=0 ? (1L<<32)+a.Episode : 0;
        bool pixel=source==1 && _desktopSample.Visual && !_desktopAmbient;
        a.GazeSource=source==1 ? pixel ? "pixel" : _desktopSample.Visual ? "ambient" : "window" :
            source==2 ? "pointer" : source==3 ? "caret" : "none";
        bool attentive=source!=0 && !blocked;
        bool permitted=attentive && !o.Revoked && !o.Cancel && !o.Away && !o.Sense.Call &&
            o.Free && d.Valid && d.OnGround && (!pixel || ScreenRegionAuthorized && !_pixelCapturePaused);
        // Consume only committed observations of the same, still-authorized ticket.
        // A peripheral glance is not point acquisition. Bound both by the actual
        // salience measured when the motor plan was admitted.
        a.ReceiptSource="none";
        if (!pending && permitted && sameEpoch && a.Gaze && a.Grant && a.Last.Active && a.Last.Target==target &&
            _m18Plan.Look!=M18Focus.None)
        {
            if (_m18Plan.Motive=="glimpse")
            {
                if (a.GlanceTicket==a.Last.Ticket) a.ReceiptSource="glance";
            }
            else if (f.Receipt==_m18Plan.Look) a.ReceiptSource="focus";
            else if (_m18Plan.Desktop && _desktopLook?.ConsumeAcquisition(f.Now)==true) a.ReceiptSource="desktop";
            if (a.ReceiptSource!="none")
                receipt=new Activity47Receipt { Ticket=a.Last.Ticket, Finished=true, Progress=1,
                    Information=Mathf.Clamp01(a.GazeSalience)*(a.ReceiptSource=="glance" ? .10f : .38f) };
        }
        a.GlanceTicket=0;
        if (_r37Attention is IActivityAttention47 attention && !(attention is IFocusSelection51))
        {
            // One context update per decision, even without a candidate. A
            // preview never issues gaze or consumes a cooldown by itself.
            var context=CaptureDesktopContext(o,f.Yaw);
            bool useContext=permitted && source!=2 && !(source==1 && _desktopAmbient && _desktopSample.Visual);
            bool offered=attention.Preview47(in context,useContext ? target : 0,pixel,source==3);
            // Non-Flow window geometry retains its existing body-turn path.
            if (pixel || source==3 || source==1 && o.Sense.Flow)
                attentive=permitted && (offered || a.ReceiptSource!="none");
        }
        bool ready=!_m17.Carrying && !o.GoalPending && !o.Walking && !_m17Drive.Engaged &&
            !ViewingDesktop && _m17Drive.Command==null && !pointer && !flow;
        float margin=Mathf.Min(d.LeftRoom,d.RightRoom);
        float spaceNeed=Mathf.InverseLerp(.90f,.38f,margin);
        bool privateMove=independent && _continuity is FxActivity49 && !blocked && !flow &&
            !LifeReminder.StayNearby && R32CanSample && !ViewingDesktop &&
            !_m17.Carrying && !_m17Drive.Recall && !_m17Drive.HasSuspendedTravel && FxActivity49.Clear(f);
        if (_continuity is FxActivity49)
            spaceNeed=FxActivity49.SpaceNeed(spaceNeed,studio.Available && !LifeReminder.HideLight);
        return new ActivityContext47 {
            QuietClear51=quietClear,
            PrivateMove=privateMove, Private=independent, Prior=receipt, WorkshopId=StudioId47, Blocked=blocked, Flow=flow, Hands=ready && o.SupportSide==0,
            PostureBlocked=Mathf.Abs(o.Facing)>=.62f || Mathf.Max(o.LeftProgress,o.RightProgress)>.43f, Attentive=attentive,
            Create=studio.Available && !LifeReminder.HideLight, Move=f.Room && ready && !LifeReminder.StayNearby &&
                Mathf.Max(d.LeftRoom,d.RightRoom)>.70f, Target=target, Salience=Mathf.Clamp01(salience),
            WorkshopStep=(!independent || privateMove) && studio.Clearance && ready && f.Room && !blocked && !LifeReminder.HideLight &&
                a.Room!=null && f.Ppm>0 && o.SupportSide==0 ?
                a.Room.LeftwardMetres((StageCenter-f.Stage.Left)/f.Ppm,(f.Stage.Right-StageCenter)/f.Ppm) : 0,
            SpaceNeed=spaceNeed
        };
    }

    Draft47 IActivityBody47.Execute47(Frame47 f)
    {
        if (!f.Input.Context47.Private) return Perform47(f);
        var g=f.Bid.Decision47.Choice;
        bool privateMove=f.Input.Context47.PrivateMove;
        var trip=privateMove && _actor47.Grant ? _actor47.Trip : default;
        if (!FxActivity49.PrivateFrame(f,trip,g,out var local) ||
            g.Active && (g.Id==Id47.Move && !privateMove || g.Id==null ||
                !_actor47.Entries.TryGetValue(g.Id,out var entry) ||
                entry.Kind==Channel47.Watch || entry.Kind==Channel47.External))
        {
            // Retire a previously granted shared ticket. A default body
            // submission must never be credited as a private continuation.
            CancelActivity47();
            if (g.Active) _actor47.Receipt=ActivityExecution51.Stop(g,!g.Started,false);
            return default;
        }
        var draft=Perform47(local);
        if (!g.Active) return draft;
        var result=privateMove
            ? FxActivity49.PrivateDraft(draft,g,f.Stable || trip.Owns(g,f))
            : FxActivity48.Stationary(draft);
        if (!result.PersonalDrive)
            _actor47.Receipt=ActivityExecution51.Stop(g,!g.Started,false);
        return result;
    }

    Draft47 Perform47(Frame47 f)
    {
        var a=_actor47;
        var b=f.Bid.Decision47;
        var g=b.Choice;
        bool granted=g.Active && g.Ticket>0 && g.Id!=null && a.Entries.ContainsKey(g.Id);
        var kind=granted ? a.Entries[g.Id].Kind : Channel47.Posture;
        bool studio=granted && kind==Channel47.Studio;
        bool gaze=granted && kind==Channel47.Watch;
        if (!studio && a.Studio.Active)
        {
            bool retain=b.End.Id==Id47.Starlight && b.End.Reason=="interrupted" ||
                a.Studio.Paused && !a.Studio.Failed;
            ReleaseStudio47(f,a.Studio.HardStop || b.Input.Revoked, retain);
        }
        if (a.Gaze && (!gaze || g.Target!=a.Last.Target))
        {
            _desktopLook?.SuspendActuation();
            if (_r37Attention is IActivityAttention47 attention)
            {
                // A replacement target already retired the prior lease in Preview47.
                if (!gaze) attention.Release47();
            }
            else _r37Attention?.Reset();
        }
        if (a.Last.Ticket!=g.Ticket || !granted)
        {
            a.Skill.Reset();
            a.Extension?.Reset();
            a.Extension=null;
        }
        a.Last=g;
        a.Gaze=gaze;
        a.Vetoed=false;
        a.DidMove=false;
        // The sampler uses the preceding admission until FinishActivity47.
        _lifeWeariness=Mathf.Max(b.State.Fatigue,b.State.Sleepiness);
        _lifeFocus=b.State.Engagement;
        _lifeEase=Mathf.MoveTowards(_lifeEase,0,.03f);
        _lifeSocial=_lifeUrgency=0;
        if (!granted) return default;
        var d=f.Observation.Desktop;
        if (gaze) return Look47(f,g);
        if (studio)
        {
            if (TryStepStudio47(f,out var draft)) return draft;
            a.Receipt=ActivityExecution51.Stop(g,!g.Started,_fault47 || a.Studio.Failed);
            return default;
        }
        if (kind==Channel47.External)
        {
            a.Extension=a.Extensions[g.Id];
            var p=a.Extension.Execute(g,b.State,f.Observation,out var travel,out a.Receipt);
            if (a.Receipt.Ticket!=g.Ticket) a.Receipt=default;
            return new Draft47 { Plan=p, Travel=travel };
        }
        if (a.Skill.Ticket==g.Ticket && (!g.Continuous || _presented51))
            SampleSkill47(a.Skill,g.Id,f.Height);
        // Skill47 uses projected body heights, while the exhibit uses metres.
        float leftward = g.Started && g.Id==Id47.Move && a.Room!=null && f.Height>0
            ? b.Input.WorkshopStep*f.Ppm/f.Height : 0;
        var observed=f.Observation;
        if (g.Continuous && !g.Started && !_presented51) observed.GoalPending=true;
        var skill=a.Skill.Step(g,observed,d.LeftRoom,d.RightRoom,b.Input.CanMove,b.State,leftward);
        a.Receipt=skill.Receipt;
        // A fresh cue may take the body away from a rest or a trip. An
        // actual rejection by the motor remains a failure.
        if (g.Continuous && a.Receipt.Failed && !d.Declined &&
            (observed.Sense.Flow || observed.Sense.Strength>.02f || observed.Sense.Call ||
             observed.Cancel || !observed.Free))
            a.Receipt=ActivityExecution51.Stop(g,!g.Started,false);
        if (!g.Continuous && skill.Receipt.Recovery>0) _lifeEase=Mathf.Clamp01(_lifeEase+.05f);
        return new Draft47 { Plan=skill.Plan, Travel=skill.Travel };
    }

    Draft47 Look47(Frame47 f,Activity47Choice g)
    {
        var o=f.Observation;
        var view=o.Desktop.View;
        var p=new M18Plan { Motive="watch", Result="none", HoldTravel=true };
        // The outgoing gaze must be unclaimed when the context policy
        // evaluates its offer. Only the matching track can then request a turn.
        long track=g.Target==view.VisualId ? g.Target : 0;
        if (_r37Attention is IFocusSelection51 selector && (_actor47.Source==3 || f.Input.Context47.Flow))
        {
            // No fallback from a work glance to an unrelated desktop turn.
            if (g.Target==f.Input.Context47.Target && selector.Commit47(ref p,g.Target,f.Now))
                FxRuntime.Report("context-look","offered");
        }
        else if (_actor47.Source!=2) ObserveDesktop(ref p,o,f.Available,f.Yaw,f.Now,track);
        if (p.Look==M18Focus.None && _actor47.Source==2 && o.Sense.Strength>.02f && !o.Sense.Flow)
        {
            p.X=Mathf.Clamp01((1-o.Sense.Cue)*.5f);
            p.Y=Mathf.Clamp01(o.CueY);
            p.Focus=p.Look=M18Focus.Cue;
            p.FollowWithHead=o.Sense.Strength>.38f;
        }
        // Looking never acquires a hand. DesktopAttention may have suggested support.
        p.Reach=p.Brace=p.Pair=p.Step=0;
        p.Carrying=false;
        if(p.Focus==M18Focus.Hand) p.Focus=M18Focus.None;
        return new Draft47 { Plan=p, Acquired=f.Input.Context47.Prior.Information>0 };
    }
}
#endif

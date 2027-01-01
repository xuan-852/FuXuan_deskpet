#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using UnityEngine;
using Draft47 = FxRuntime.PlanDraft;
using Frame47 = FxRuntime.PlanFrame;

// Geometry and receipts only. The activity owner decides when and whether to work.
public static class Studio47Light
{
    // A fresh grant may build a new field. A resumed or continuing grant
    // must still refer to exactly the one seen by the decision maker.
    public static bool CanUseField(bool started, bool resumed, bool paused, long sampled, long live)
    {
        if (started && !resumed) return live == 0;
        return live > 0 && live == sampled && paused == resumed && (!resumed || started);
    }

    public static bool Fits(DesktopStageSpace stage, float anchor, float actor, float ppm, float height)
    {
        // Same exhibit as Studio41.World: 1.12 m to the right, .505 m radius,
        // plus glow and room for small departures. Recheck after repositioning.
        return ppm > 0 && height > 0 && height < float.PositiveInfinity &&
            anchor >= stage.Left && anchor + 1.91f * ppm < stage.Right &&
            actor >= stage.Left && actor < stage.Right && Mathf.Abs(actor - anchor) < 2.2f * ppm;
    }

    // The motor can still be turning after its trip request has cleared.
    // This permission owns only the existing object. It never bypasses safe,
    // which checks user activity, clearance, authority and the actual rig.
    public static float RemainingRadius(float opacity)
    {
        // Retract early, then let the compact lights dim. The physical field
        // remains at its actual scale and accepts no touches while yielding.
        return Mathf.Lerp(.12f, 1f, Mathf.SmoothStep(0,1,Mathf.InverseLerp(.19f,1f,opacity)));
    }

    public static bool KeepsField(bool sameLease, bool open, bool paused, bool safe)
        => safe && sameLease && open && !paused;

    public static bool Surveyed(int seen, int features, float curiosity, float fatigue)
    {
        if (features <= 0 || seen < 1 || seen > features) return false;
        float fraction = .63f + .27f * Mathf.Clamp01(curiosity) - .15f * Mathf.Clamp01(fatigue);
        return seen >= Mathf.CeilToInt(features * fraction);
    }

    public static bool Occupied(R32Workspace.Sample workspace, R32Workspace.ExitState exit,
        bool reserved, bool flow)
    {
        return reserved || flow || workspace.Busy ||
            (workspace.Valid && workspace.FreshInput && workspace.StillMs < 900) ||
            exit == R32Workspace.ExitState.Moving || exit == R32Workspace.ExitState.Settling ||
            exit == R32Workspace.ExitState.Recheck;
    }

    public static float Coverage(int points, int total) =>
        total > 0 ? Mathf.Clamp01((float)points / total) : 0;

    // Upper bound on retaining hidden render resources. Only the owner of
    // the new ticket can authorize a resume, including within this window.
    public static bool Retain(double now, double pausedAt) =>
        pausedAt >= 0 && now >= pausedAt && now - pausedAt < 14;

    // A cast can revisit an earlier sub-goal. Keep the high-water mark so a
    // failed retry earns no second credit. No clock or proposed pose is input.
    public static float Advance(float prior, float coverage, float sweep, float spread,
        bool released, float expansion, int receipts)
    {
        float progress = released
            ? .76f + .10f * Mathf.Clamp01(expansion) + .13f * receipts / (receipts + 4f)
            : .56f * coverage + .10f * Mathf.Clamp01(sweep / 1.42f) + .10f * Mathf.Clamp01(spread);
        return Mathf.Max(prior, progress);
    }

    // Measure41 already fades opacity on every pose receipt. Never run a second
    // clock in the camera callback, or feed a release back as a fresh hand contact.
    public static float Afterglow(float opacity, bool fresh, bool revoked, long epoch, long owner) =>
        fresh && !revoked && epoch == owner && opacity > .001f && opacity <= 1 ? opacity : 0;
}

// Lives with a single exhibit. A nearby moving pointer is evidence of a
// possible audience, never a claim that we observed the user's eyes.
public sealed class Studio47Attention
{
    GazeDwell glance;
    bool consumed;
    readonly System.Collections.Generic.HashSet<int> witnessed = new System.Collections.Generic.HashSet<int>();
    internal int Seen => witnessed.Count;
    public float Progress { get; private set; }
    public bool Viewer { get; private set; }
    public bool Detached { get; private set; }

    internal void Measure(R40Orbit art, R41Notice mind, R44Follow follow)
    {
        if (mind.Confirmed >= 0 && mind.Confirmed == mind.Id) witnessed.Add(mind.Confirmed);
        Progress = Studio47Light.Advance(Progress, Studio47Light.Coverage(art.Count, art.Total),
            art.Angle, art.Opened, art.State == R40Orbit.Task.Show,
            Mathf.InverseLerp(.22f, .50f, art.Radius),
            Seen + mind.Revisited + mind.Corrections + follow.Landings);
    }

    public static bool Near(R32Workspace.Sample sample, M18Input observation, Vector2 centre)
    {
        if (!sample.Valid || sample.Busy || sample.StillMs >= 1000 || observation.Sense.Flow ||
            observation.Revoked || observation.Away || observation.Cancel || observation.Sense.Call ||
            !(observation.Sense.Strength > .02f && observation.Height > 0 && observation.Aspect > 0))
            return false;
        var delta = new Vector2((sample.X - centre.x) * observation.Aspect, sample.Y - centre.y);
        return delta.sqrMagnitude <= .16f * observation.Height * observation.Height;
    }

    public void Decide(double now, bool complete, float separation, float radius, bool near, bool occupied)
    {
        // Lower the presenting hand as the field leaves reach. A later
        // glance must never summon it back or start a second presentation.
        Detached |= complete && separation > .42f && radius > .26f;
        if (!near) consumed = false;
        if (!complete || !near || occupied || !(now >= 0 && now < double.PositiveInfinity))
        {
            Viewer = false;
            glance = default;
            return;
        }
        if (Viewer && glance.TryConsume(now)) Viewer = false;
        if (consumed) return;
        consumed = Viewer = true;
        glance = default;
    }

    public void Witness(double now, Vector2 aim, Vector2 eyes, Vector2 head)
    {
        if (Viewer) glance.Commit(now, aim, eyes, head, true);
    }

    public void Interrupt()
    {
        consumed = true;
        Viewer = false;
        glance = default;
    }
}

internal sealed partial class R41Bloom
{
    // Present starts with the measured field scale every frame. Apply the
    // release envelope once, after world-space fireflies have been projected.
    internal bool Presented49 => root && root.activeSelf && mesh && count > 0;

    internal void Retract47(float radius,float ratio)
    {
        if (root) root.transform.localScale = Vector3.one * (radius * ratio);
    }
}

public partial class Model3DRenderer
{
    internal readonly struct Studio47Status
    {
        internal readonly bool Clearance, Space, Available, Active, Paused, Finished, Blocked, HardStop, Failed;
        internal readonly float Progress, Opacity, ShowTime;
        internal readonly int Points, Total, Landings, Seen, Side;
        internal readonly string Shape;

        internal Studio47Status(bool space, bool available, bool active, bool paused, bool finished,
            bool blocked, bool hardStop, bool failed, float progress, int points, int total, int landings, int seen,
            float opacity, float showTime, string shape, bool clearance = false, int side = 0)
        {
            Clearance = clearance;
            Side = side;
            Space = space;
            Available = available;
            Active = active;
            Paused = paused;
            Finished = finished;
            Blocked = blocked;
            HardStop = hardStop;
            Failed = failed;
            Points = points;
            Total = total;
            Progress = finished ? 1 : progress;
            Landings = landings;
            Seen = seen;
            Opacity = opacity;
            ShowTime = showTime;
            Shape = shape ?? string.Empty;
        }
    }

    Func<R41Bloom> _stars47;
    Func<float,float,int,int> _selectSide49;
    Action _placed49;
    string _exhibitStatus49;

    // A submitted mesh and its lit stage-space centre provide rendering
    // evidence. This cannot verify OS composition or pixel-level occlusion.
    void ReportExhibit49(Studio41 studio, Camera camera, float opacity)
    {
        if (_selectSide49 == null) return;
        string next = "dim";
        if (studio != null && studio.Bilateral && camera && opacity > .04f &&
            studio.Art.Count > 0 && studio.Ink.Presented49)
        {
            var centre = studio.Art.Centre;
            var view = camera.WorldToViewportPoint(centre - Offset41);
            if (view.z > 0 && view.x > 0 && view.x < 1 && view.y > 0 && view.y < 1)
                next = studio.Open && (centre.x - studio.Origin.x) * studio.Side > .42f ?
                    (studio.Side < 0 ? "left-visible" : "right-visible") : "forming";
        }
        if (next == _exhibitStatus49) return;
        _exhibitStatus49 = next;
        FxRuntime.Report("exhibit", next);
    }
    bool _paused47, _retiring47, _fault47;
    double _pausedAt47;
    long _fieldTicket47;
    long StudioId47 => _study41 == null || _stars47 == null ? 0 : _fieldTicket47;

    void OfferViewer47(Studio41 l, Frame47 f)
    {
        if (_stars47 == null || !l.Integrated) return;
        var attention = l.Attention47 ??= new Studio47Attention();
        if (!l.Open) return;
        var g = l.Art;
        var m = l.Mind;
        bool engaged = m.Reaching >= 0 || l.Pursuit.State.Following || l.Request ||
            m.Interrupted?.Pending == true || (m.Attending && m.Id >= 0 && m.Id != m.Confirmed);
        bool near = !(l.Bilateral && f.Personal.Independent) &&
            Studio47Attention.Near(f.Workspace, f.Observation, Screen38(g.Centre - Offset41));
        bool prior = attention.Viewer;
        attention.Decide(Time.realtimeSinceStartupAsDouble, g.Count == g.Total && l.Opacity > .5f,
            (g.Centre - g.Hub).magnitude, g.Radius, near, engaged || !l.Stable);
        if (attention.Viewer && !prior)
        {
            m.Yield();
            l.Tracking = false;
        }
    }

    void WitnessStudio47(Studio41 l, int frame, bool valid)
    {
        if (!valid || l.Attention47 == null) return;
        l.Attention47.Measure(l.Art, l.Mind, l.Pursuit.State);
        if (!l.Attention47.Viewer || _m22AimFrame != frame ||
            _m22AimEpoch != l.Epoch || _m22Focus != M18Focus.Viewer || !_m18Gaze ||
            !_lookAtController || !_lookAtController.isActiveAndEnabled ||
            !_lookAtController.HasExternalTarget || _lookAtController.BenchmarkEyeOwned) return;
        l.Attention47.Witness(Time.realtimeSinceStartupAsDouble, _m22Aim,
            _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg);
    }

    void BindStudio47()
    {
        var graph = FxRuntime.Current;
        if (graph == null || !graph.HasPort(FxActivity47.Authority) || !graph.Read(FxActivity47.Authority) ||
            !graph.HasPort(FxRuntime.Ink41) || !graph.HasPort(FxRuntime.Think41)) return;

        // Read the factories only at startup. A grant creates exactly one field
        // in RunStudy41. Inspecting, pausing and resuming never sample a new one.
        _stars47 = graph.Read(FxRuntime.Ink41);
        _selectSide49 = graph.HasPort(FxExhibit49.Layout) ? graph.Read(FxExhibit49.Layout) : null;
        _placed49 = _selectSide49 != null ? graph.Usage(FxExhibit49.Layout) : null;
        _exhibitStatus49 = null;
        ReportExhibit49(null, null, 0);
        _think41 = graph.Read(FxRuntime.Think41);
        _ink41 = null;
        _fault47 = _paused47 = _retiring47 = false;
    }

    void CloseStudio47()
    {
        if (_stars47 == null) return;
        DropStudio47();
        _stars47 = null;
        _selectSide49 = null;
        _placed49 = null;
        _think41 = null;
    }

    bool _surveyed47, _exhausted47;
    void DropStudio47()
    {
        var l = _study41;
        if (l != null && _stage46 != null)
            R41Bloom.Conclude47(_stars47, l.Ink, l.Attention47?.Progress ?? 0,
                _surveyed47, _exhausted47 || _fault47 || !l.Brush.Valid);
        ReportExhibit49(null, null, 0);
        _fieldTicket47 = 0;
        _surveyed47 = _exhausted47 = false;
        _paused47 = _retiring47 = false;
        bool brake = _brake46;
        Release46();
        _brake46 |= brake;
    }

    bool RevokedStudio47(Studio41 studio) =>
        _screenAttention == null || _screenAttention.CurrentControl.Authority != ControlAuthority.Autonomous ||
        (studio != null && studio.Epoch != _screenAttention.CurrentControl.Epoch) ||
        _m17Sense?.IsSuppressed == true || _m18Cancel || _desktopGrab ||
        _pet == null || _pet.isDragging || _pet.isPaused || SystemTrayManager.LifeHidden ||
        LifeReminder.HideLight;

    internal Studio47Status InspectStudio47(Frame47 f)
    {
        var l = _stars47 == null ? null : _study41;
        bool active = l != null;
        var o = f.Observation;
        float anchor = active ? _stage46.RootX : StageCenter;
        int side = active ? l.Side : _selectSide49 == null ? 1 : f.Ppm > 0 ?
            _selectSide49((anchor-f.Stage.Left)/f.Ppm, (f.Stage.Right-anchor)/f.Ppm, 0) : 0;
        bool space = _selectSide49 == null
            ? Studio47Light.Fits(f.Stage, anchor, StageCenter, f.Ppm, f.Height)
            : FxExhibit49.Fits(f.Stage, anchor, StageCenter, f.Ppm, f.Height, side);
        bool hard = o.Revoked || o.Cancel || RevokedStudio47(l);
        bool exhausted = active && (!l.Brush.Valid || l.Art.State == R40Orbit.Task.Rest);
        // A failed cast is never a completed exhibit. Conclude after a real
        // return to a detail, a landing or a complete survey, once both hands are free.
        bool finished = active && l.Open && !exhausted && !_paused47 && !hard &&
            l.Attention47?.Detached == true && !l.Attention47.Viewer && !l.Request &&
            !l.Pursuit.State.Following && l.Mind.Reaching < 0 && l.Rotation?.Contact != true &&
            (l.Mind.Revisited > 0 || l.Pursuit.State.Landings > 0 || Studio47Light.Surveyed(
                l.Attention47.Seen, l.Ink.Details.Length, o.Drives.Curiosity, _lifeWeariness));
        bool occupied = Studio47Light.Occupied(f.Workspace, _workspace?.State ?? R32Workspace.ExitState.Idle,
            _reserved37, o.Sense.Flow);
        bool safe = !hard && !occupied && !o.Away && !o.Sense.Call && f.Available && o.Free &&
            _stars47 != null && _think41 != null && !_fault47 && !_retiring47 && !exhausted &&
            _bodyPoseCommit && _animator && _overlayCamera && _meshRenderer &&
            _r32Left && _r32Right && _r32Blink >= 0 && _r42HeadAxis.sqrMagnitude >= .5f &&
            _lifeEnabled && _observer == null && !_lifeQuiet && !_seatModeActive && _pet.onGround &&
            !_pet.IsActionMovementLocked && _m17 != null && !_m17.Suspended && !M17Degraded &&
            !_m17.Carrying && !_m17Call && !DailyUserActive && !ScreenOwnsPose &&
            !_motion.HasPhysicalControl && !_motionDirector.IsPlayingAction &&
            !StageReturnInProgress && _stageSide == StageSide.Inside &&
            !_screenAttention.Busy && !_screenAttention.Observing && !ViewingDesktop &&
            !DynamicGlanceActive && !_m17Drive.Recall;
        // Space is the only gate a voluntary relocation can solve. It must
        // never turn a hidden/disabled workshop into an excuse to patrol.
        bool clearance = safe && !active && !space && !LifeReminder.StayNearby &&
            f.Stable && !o.Walking && _m17.Settled && !_m17Drive.Engaged && _m17Drive.Command == null;
        safe &= space;
        bool leased = active && _actor47 != null && _actor47.Grant &&
            _actor47.Last.Id == FuXuanPet.Soul.Activity47Ids.Starlight && _m18Plan.Motive == "study41";
        bool available = !finished && (safe && f.Stable && !o.Walking && _m17.Settled &&
                !_m17Drive.Walking && !_m17Drive.Engaged && _m17Drive.Command == null ||
            Studio47Light.KeepsField(leased, active && l.Open, _paused47, safe));
        return new Studio47Status(space, available, active, _paused47, finished,
            !available && !finished && !hard, hard, exhausted || _fault47, l?.Attention47?.Progress ?? 0,
            l?.Art.Count ?? 0, l?.Art.Total ?? 0,
            l?.Pursuit?.State.Landings ?? 0, l?.Attention47?.Seen ?? 0,
            l?.Opacity ?? 0, l?.ShowTime ?? 0, l?.Ink.StarKey47, clearance, side);
    }

    internal bool TryStepStudio47(Frame47 f, out Draft47 proposal)
    {
        proposal = default;
        var grant = f.Bid.Decision47.Choice;
        if (_paused47 && grant.Started && !grant.Resumed) DropStudio47();
        var state = InspectStudio47(f);
        if (!Studio47Light.CanUseField(grant.Started, grant.Resumed, _paused47,
                f.Bid.Decision47.Input.WorkshopId, StudioId47))
        {
            ReleaseStudio47(f, state.HardStop, false);
            return false;
        }
        if (!state.Available)
        {
            ReleaseStudio47(f, state.HardStop, !state.Finished && !state.Failed);
            return false;
        }
        try
        {
            if (!state.Active)
            {
                if (!CanBuild46()) return false;
                _began46 = Time.realtimeSinceStartup;
                _stage46 = new Trial38(Joint38(HumanBodyBones.Chest), _overlayCamera, StageCenter, null);
                float extent = state.Side < 0 ? StageCenter - f.Stage.Left : f.Stage.Right - StageCenter;
                var space = Mathf.InverseLerp(FxExhibit49.Clearance, 3.25f, extent / f.Ppm);
                R41Bloom.Prepare47(_stars47, _actor47.Seed, grant, f.Bid.Decision47.State, space);
                _ink41 = _stars47;
            }
            var candidate = RunStudy41(f, _stage46, true, true, _selectSide49 == null ? 0 : state.Side);
            if (!state.Active && _study41 != null)
            {
                _fieldTicket47 = grant.Ticket;
                if (_study41.Bilateral && _study41.Brush.Valid) _placed49?.Invoke();
            }
            if (_study41.Permit && _study41.Brush.Valid)
            {
                _paused47 = false;
                proposal = candidate;
                return true;
            }
            ReleaseStudio47(f, false, _study41.Brush.Valid);
        }
        catch (Exception e)
        {
            _fault47 = true;
            DropStudio47();
            Debug.LogWarning("[R47] Starlight unavailable: " + e.GetType().Name);
        }
        return false;
    }

    internal void ReleaseStudio47(Frame47 f, bool hard = false, bool retain = true)
    {
        if (_stars47 == null || _study41 == null) return;
        var l = _study41;
        _surveyed47 |= _actor47 != null && _actor47.Studio.Finished;
        _exhausted47 |= _actor47 != null && _actor47.Studio.Failed;
        if (hard || f.Observation.Revoked || f.Observation.Cancel || RevokedStudio47(l))
        {
            DropStudio47();
            return;
        }
        // Yield the trip, gaze and both hands immediately. Only the same
        // exhibit's unfinished question may be reconsidered after re-observation.
        if (!_paused47) _pausedAt47 = f.Now;
        _retiring47 |= !retain || !Studio47Light.Retain(f.Now, _pausedAt47) ||
            !l.Brush.Valid || l.Art.State == R40Orbit.Task.Rest;
        if (!_paused47 || l.Permit)
        {
            Reconsider44(l, l.Epoch, false, _retiring47);
            _brake46 |= Reposition46;
            l.StopTrip = l.Request = false;
            l.Permit = false;
            l.Attention47?.Interrupt();
            l.Mind.Yield();
            l.Pursuit?.State.Cancel();
            l.Tracking = false;
            l.Rotation?.ResetContact();
            _paused47 = true;
        }
        if (_retiring47 && l.Opacity <= .001f) DropStudio47();
    }

    bool DrawRelease47(Camera camera, Studio41 l)
    {
        if (_stars47 == null || l == null || !l.Integrated) return false;
        if (RevokedStudio47(l))
        {
            DropStudio47();
            return true;
        }
        if (l.Permit) return false;
        float opacity = Studio47Light.Afterglow(l.Opacity, l.Last == Time.frameCount,
            false, _screenAttention.CurrentControl.Epoch, l.Epoch);
        if (opacity <= 0)
        {
            l.Ink.Hide();
            l.Light.Hide();
            ReportExhibit49(null, null, 0);
            if (_retiring47 && l.Opacity <= .001f) DropStudio47();
            return true;
        }

        var g = l.Art;
        var centre = g.Centre - Offset41;
        var glow = centre + l.Q * new Vector3(-.15f * l.Side, .15f, -.12f) * g.Radius;
        var tint = Color.Lerp(new Color(.76f, .54f, 1), new Color(1, .58f, .29f), .35f + .56f * l.Heat);
        float remaining = Studio47Light.RemainingRadius(opacity);
        l.Light.Present(Vector3.Lerp(centre,glow,remaining), g.Radius * remaining, tint, l.Intensity);
        l.Ink.Present(camera, centre, g.Radius, l.Q, g.Lit, l.Tip, false,
            Mathf.Clamp01(g.Energy + .17f * l.Heat), opacity, Time.unscaledDeltaTime);
        l.Ink.Retract47(g.Radius,remaining);
        ReportExhibit49(l, camera, opacity);
        return true;
    }
}
#endif

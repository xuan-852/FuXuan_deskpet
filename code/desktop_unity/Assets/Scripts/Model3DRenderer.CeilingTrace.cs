#if UNITY_EDITOR || FX_DAILY
using System;
using System.Globalization;
using System.IO;
using System.Text;
using FuXuanPet.Core.M4;
using UnityEngine;
using PlanDraft = FxRuntime.PlanDraft;
using PlanFrame = FxRuntime.PlanFrame;

public partial class Model3DRenderer
{
    // In renderer order, before/after each R36 legacy adapter. Test diagnostics
    // never read graph ports (even a diagnostic Read would inflate reader counts).
    enum CeilingStep { Bid, Attention, Reflect, Inquiry, Desktop, Room, Resident, Life, Gate, Workspace, Admit, Move }
    partial void CeilingBegin(M14Sense raw, R32Workspace.Sample workspace, double now);
    partial void CeilingStage(CeilingStep step, PlanDraft draft);
    partial void CeilingWorkspace(bool allowed, bool ready, bool settled, R32Workspace.Decision decision, R32Workspace.Layout body);
    partial void CeilingMove(PlanFrame frame, FxRuntime.LocomotionPlan motion);
    partial void CeilingEnd(M18Goal goal, bool submitted);

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
    sealed class CeilingRecord
    {
        readonly StringBuilder values = new StringBuilder(2304);
        readonly StringBuilder header;
        public readonly PlanDraft?[] Steps = new PlanDraft?[(int)CeilingStep.Move+1];
        public bool Resolved, Evaluated;
        public CeilingRecord(bool initial) { if (initial) header = new StringBuilder(6400); }

        public void Add(string key, object value)
        {
            if (values.Length != 0) { header?.Append(','); values.Append(','); }
            header?.Append(key);
            if (value is bool bit) values.Append(bit ? '1' : '0');
            else if (value is float number) values.Append(number.ToString("R",CultureInfo.InvariantCulture));
            else if (value is string token)
            {
                // Only fixed engine state tags are accepted. No text, key
                // codes, cursor positions, title, window identity or pixels.
                if (token.Length > 144) { values.Append("invalid"); return; }
                foreach (char c in token)
                    if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' ||
                        c >= '0' && c <= '9' || c == '-' || c == '_'))
                    { values.Append("invalid"); return; }
                values.Append(token);
            }
            else values.Append(Convert.ToString(value,CultureInfo.InvariantCulture));
        }

        public void Plan(CeilingStep step)
        {
            var d = Steps[(int)step];
            var p = d?.Plan;
            string prefix = step.ToString().ToLowerInvariant() + "_";
            Add(prefix+"present", d.HasValue);
            Add(prefix+"motive", p?.Motive);
            Add(prefix+"result", p?.Result);
            Add(prefix+"look", p?.Look);
            Add(prefix+"focus", p?.Focus);
            Add(prefix+"head", p?.FollowWithHead);
            Add(prefix+"desktop", p?.Desktop);
            Add(prefix+"carry", p?.Carrying);
            Add(prefix+"side", p?.Side);
            Add(prefix+"reach", p?.Reach);
            Add(prefix+"lift", p?.Lift);
            Add(prefix+"spread", p?.Spread);
            Add(prefix+"pair", p?.Pair);
            Add(prefix+"offset", p?.Offset);
            Add(prefix+"depth", p?.Depth);
            Add(prefix+"bend", p?.Bend);
            Add(prefix+"incline", p?.Incline);
            Add(prefix+"brace", p?.Brace);
            Add(prefix+"step", p?.Step);
            Add(prefix+"turn", p?.Turn);
            Add(prefix+"hold", p?.HoldTravel);
            if (step == CeilingStep.Move) return; // Travel has been consumed.
            Add(prefix+"travel", d?.Travel);
            Add(prefix+"approach", d?.Approach);
            Add(prefix+"facing", d?.RoomFacing);
            Add(prefix+"acquired", d?.Acquired);
            Add(prefix+"personal", d?.PersonalDrive);
        }

        public void Write(string path)
        {
            using (var file = new FileStream(path,header != null ? FileMode.CreateNew : FileMode.Append,
                       FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(file,new UTF8Encoding(false)))
            {
                if (header != null) writer.WriteLine(header.ToString());
                writer.WriteLine(values.ToString());
            }
        }
    }

    CeilingRecord _ceilingRecord;
    int _ceilingTick;
    bool _ceilingFailed;
    R32Workspace.Sample _ceilingSample;

    partial void CeilingBegin(M14Sense raw, R32Workspace.Sample workspace, double now)
    {
        _ceilingRecord = null;
        if (_ceilingFailed || string.IsNullOrEmpty(CeilingMode) || !DataPathConfig.IsTestMode ||
            !DailyMotion.Profile.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase)) return;
        var row = new CeilingRecord(_ceilingTick == 0);
        _ceilingRecord = row;
        _ceilingSample = workspace;
        row.Add("tick",++_ceilingTick);
        row.Add("elapsed",CeilingElapsed);
        row.Add("frame",Time.frameCount);
        row.Add("now",now);
        row.Add("mode",CeilingMode);
        row.Add("flow",raw.Flow);
        row.Add("rawStrength",raw.Strength);
        row.Add("sensor",_m17Sense.Status);
        row.Add("window",_m17Sense.Window.Strength);
        row.Add("gone",_m17Sense.Window.Gone);
        row.Add("priorShared37",R37Glancing);
        row.Add("priorExtend37",_repose?.Extension?.Status);
        row.Add("priorCredit37",_repose?.Extension?.Credit ?? 0);
        row.Add("priorPoise37",_bodyPoseCommit.Frame.PoiseWeight37);
        row.Add("wsActive",R32WorkspaceActive);
        row.Add("wsValid",workspace.Valid);
        row.Add("wsCaret",workspace.HasCaret);
        row.Add("wsTyping",workspace.Typing);
        row.Add("wsFresh",workspace.FreshInput);
        row.Add("wsBusy",workspace.Busy);
        row.Add("wsMuted",R32WorkspaceActive && workspace.MutePointer);
        row.Add("wasViewing",ViewingDesktop);
        row.Add("wasVigil",_vigil?.Active ?? false);
        row.Add("wasRepose",_repose?.Active ?? false);
        row.Add("lastLeft",_m18Left);
        row.Add("lastRight",_m18Right);
        row.Add("priorRequested",_m17.RequestedGeneration);
        row.Add("priorPublished",_m17.PublishedGeneration);
        row.Add("priorCommand",_m17Drive.Command != null);
        row.Add("eyeYaw",_lookAtController != null ? _lookAtController.CurrentEyeAnglesDeg.x : 0f);
        row.Add("eyePitch",_lookAtController != null ? _lookAtController.CurrentEyeAnglesDeg.y : 0f);
        row.Add("headYaw",_lookAtController != null ? _lookAtController.CurrentHeadAnglesDeg.x : 0f);
        row.Add("headPitch",_lookAtController != null ? _lookAtController.CurrentHeadAnglesDeg.y : 0f);
        row.Add("chestYaw",_lookAtController != null ? _lookAtController.CurrentChestAnglesDeg.x : 0f);
        row.Add("aimX",_m22Aim.x);
        row.Add("aimY",_m22Aim.y);
        row.Add("residual",_desktopResidual);
        var headBone = _animator != null ? _animator.GetBoneTransform(HumanBodyBones.Head) : null;
        Vector2 headScreen = headBone != null ? M0AnchorScreenPoint(headBone.position) : Vector2.zero;
        row.Add("headX",Screen.width>0 ? headScreen.x/Screen.width : .5f);
        row.Add("headY",Screen.height>0 ? headScreen.y/Screen.height : .5f);
        row.Add("wsX",workspace.X);
        row.Add("wsY",workspace.Y);
        row.Add("wsCaretX",workspace.CaretX);
        row.Add("wsCaretY",workspace.CaretY);
        var wp = _m17Sense.Window;
        row.Add("winX",wp.X);
        row.Add("winY",wp.Y);
        row.Add("winW",wp.Width);
        row.Add("winH",wp.Height);
        row.Add("winDX",wp.DX);
        row.Add("winDY",wp.DY);
        row.Add("winKind",ContextObservation.ClassifyWindow(wp).ToString());
    }

    partial void CeilingStage(CeilingStep step, PlanDraft draft)
    {
        if (_ceilingRecord != null) _ceilingRecord.Steps[(int)step] = draft;
    }

    partial void CeilingWorkspace(bool allowed, bool ready, bool settled, R32Workspace.Decision decision, R32Workspace.Layout body)
    {
        var row = _ceilingRecord;
        if (row == null) return;
        row.Evaluated = true;
        row.Add("wsPriority37",_reserved37);
        row.Add("wsRenewed37",(_workspace as IWorkspacePriority37)?.Fallback==true);
        row.Add("wsAllowed",allowed);
        row.Add("wsReady",ready);
        row.Add("wsSettled",settled);
        row.Add("wsBody",body.Valid);
        row.Add("wsCovered",R32Workspace.CeilingCovered(body,_ceilingSample));
        row.Add("wsBrake",decision.Brake);
        row.Add("wsClearing",decision.Clearing);
        row.Add("wsRequest",decision.RequestPixels);
        row.Add("wsAtEvaluation",_workspace.State);
        // Snapshot the real pre-move conditions. Do not emulate acceptance
        // logic or treat geometric overlap alone as an exit request.
        var flags = new StringBuilder();
        void Block(bool value,string text)
        {
            if (!value) return;
            if (flags.Length > 0) flags.Append('_');
            flags.Append(text);
        }
        var plan = row.Steps[(int)CeilingStep.Gate]?.Plan ?? default;
        Block(!allowed,"policy");
        Block(!settled,"settling");
        Block(_m17.RequestedGeneration != _m17.PublishedGeneration,"pending");
        Block(_m17Drive.Engaged,"drive");
        Block(_m17Drive.HasSuspendedTravel,"suspended");
        Block(_m17Drive.Recall,"recall");
        Block(_life.Active || _life.Pending || _life.Responding,"life");
        Block(_vigil.Active,"vigil");
        Block(_repose.Active,"repose");
        Block(_lifeWing.Flying,"wing");
        Block(ViewingDesktop,"view");
        Block(plan.Reach > 0,"reach");
        Block(plan.Carrying,"carry");
        Block(plan.Brace > 0,"brace");
        row.Add("wsBlockers",flags.Length == 0 ? "none" : flags.ToString());
    }

    partial void CeilingMove(PlanFrame frame, FxRuntime.LocomotionPlan motion)
    {
        var row = _ceilingRecord;
        if (row == null) return;
        if (!row.Evaluated)
        {
            foreach (string name in new[] { "wsPriority37","wsRenewed37","wsAllowed","wsReady","wsSettled","wsBody","wsCovered","wsBrake",
                                            "wsClearing","wsRequest","wsAtEvaluation","wsBlockers" })
                row.Add(name,null);
        }
        row.Resolved = true;
        row.Steps[(int)CeilingStep.Bid] = new PlanDraft { Plan = frame.Bid };
        row.Steps[(int)CeilingStep.Move] = new PlanDraft { Plan = motion.Plan };
        var s = frame.Observation;
        row.Add("strength",s.Sense.Strength);
        row.Add("visual",s.Desktop.View.VisualId > 0);
        row.Add("valid",s.Desktop.Valid);
        row.Add("free",s.Free);
        row.Add("revoked",s.Revoked);
        row.Add("away",s.Away);
        row.Add("available",frame.Available);
        row.Add("stable",s.Stable);
        row.Add("walking",s.Walking);
        row.Add("call",s.Sense.Call);
        row.Add("cancel",s.Cancel);
        row.Add("preparedCancel",frame.Input.Cancel);
        row.Add("pending",s.GoalPending);
        row.Add("receipt",frame.Receipt);
        row.Add("speed",s.Speed);
        row.Add("yaw",frame.Yaw);
        row.Add("canMove",frame.Room);
        row.Add("holding",motion.Holding);
        row.Add("seated",motion.Seated);
        row.Add("personal",motion.PersonalDrive);
        row.Add("allowGoal",FxPlan.AllowsGoal(frame,motion));
    }

    partial void CeilingEnd(M18Goal goal, bool submitted)
    {
        var row = _ceilingRecord;
        _ceilingRecord = null;
        _ceilingSample = default;
        if (row == null) return;
        if (!row.Resolved) return; // Isolation-only custom plans are reported separately.
        row.Add("resolved",row.Resolved);
        row.Add("wsEvaluated",row.Evaluated);
        row.Add("wsState",_workspace?.State);
        row.Add("wsAttempts",_workspace?.Attempts);
        row.Add("vigil",_vigil?.Active ?? false);
        row.Add("repose",_repose?.Active ?? false);
        row.Add("unwind",_repose?.Unwind);
        row.Add("recovered",_repose?.Recovered);
        row.Add("lifeQuiet",_lifeQuiet);
        row.Add("viewing",ViewingDesktop);
        row.Add("inquiry",_inquiry?.Handling ?? false);
        row.Add("target",_companionRuntime.Focus.TargetId >= 0);
        row.Add("confirmed",_companionRuntime.Focus.ConfirmedId >= 0);
        row.Add("shadow",_companionRuntime.ShadowIntent);
        row.Add("operation",_m17.Operation);
        row.Add("command",_m17Drive.Command != null);
        row.Add("driveWalking",_m17Drive.Walking);
        row.Add("driveEngaged",_m17Drive.Engaged);
        row.Add("goalSide",goal.Side);
        row.Add("goalPortable",goal.Portable);
        row.Add("goalReach",goal.Reach);
        row.Add("goalLift",goal.Lift);
        row.Add("goalSpread",goal.Spread);
        row.Add("goalPair",goal.Pair);
        row.Add("goalOffset",goal.Offset);
        row.Add("goalDepth",goal.Depth);
        row.Add("goalBend",goal.Bend);
        row.Add("goalIncline",goal.Incline);
        row.Add("goalBrace",goal.Brace);
        row.Add("submitted",submitted);
        row.Add("declined",_m17.Declined);
        row.Add("requested",_m17.RequestedGeneration);
        row.Add("published",_m17.PublishedGeneration);
        row.Add("planId",_m17.PlanId);
        row.Add("finalX",_m18Plan.X);
        row.Add("finalY",_m18Plan.Y);
        row.Add("finalLook",_m18Plan.Look.ToString());
        row.Add("finalDesktop",_m18Plan.Desktop);
        if (_r37Attention is IContextAttention37 cp)
        {
            row.Add("ctxActive",cp.IsPresenting);
            row.Add("ctxKind",cp.ActiveKind.ToString());
            row.Add("ctxReason",cp.Reason ?? "none");
            row.Add("ctxWeight",_r37Attention.Weight);
            row.Add("ctxWitnessed",cp.WitnessCount);
            row.Add("ctxUnc",cp.AimUncertainty);
        }
        else
        {
            row.Add("ctxActive",false);
            row.Add("ctxKind","None");
            row.Add("ctxReason","na");
            row.Add("ctxWeight",0f);
            row.Add("ctxWitnessed",0);
            row.Add("ctxUnc",0f);
        }
        row.Add("pixAuth",ScreenRegionAuthorized);
        row.Add("pixDet",_screenChanges is global::FuXuanPet.Core.M2.RegionChangeDetector ? "region" : "legacy");
        row.Add("pixAvgMs",_screenChanges != null ? _screenChanges.AvgSubmitMs : 0f);
        row.Add("pixMaxMs",_screenChanges != null ? _screenChanges.MaxSubmitMs : 0f);
        row.Add("pixHitX",_lastPixHitX);
        row.Add("pixHitY",_lastPixHitY);
        row.Add("pixPaused",_pixelCapturePaused);
        row.Add("pixProduced",_screenChanges != null ? _screenChanges.ProducedCount : 0);
        row.Add("pixHits",_pixelHitAccepted);
        row.Add("pixDrained",_pixFormalDrained);
        row.Add("pixSamples",_ceilingPixelSamples);
        row.Add("mouseQuiet",_screenInput != null && _screenInput.MouseQuiet);
        row.Add("visSample",_desktopSample.Visual);
        row.Add("visFresh",_desktopSample.Fresh);
        float faceFwdX = 0, eyeMidDx = 0;
        var hbTrace = _animator != null ? _animator.GetBoneTransform(HumanBodyBones.Head) : null;
        if (hbTrace != null && _overlayCamera != null)
        {
            Vector2 hs = M0AnchorScreenPoint(hbTrace.position);
            var el = _animator.GetBoneTransform(HumanBodyBones.LeftEye);
            var er = _animator.GetBoneTransform(HumanBodyBones.RightEye);
            if (el != null && er != null)
            {
                // Anatomical left-handed frame: up x (leftEye - rightEye) = outward face normal.
                // No camera flip: continuous through side-on angles, never sign-flips.
                Vector3 n = Vector3.Cross(hbTrace.up, el.position - er.position).normalized;
                Vector2 pf = M0AnchorScreenPoint(hbTrace.position + n * .2f);
                faceFwdX = pf.x - hs.x; // pixels of nose direction to screen-right (+right, -left)
                Vector2 em = M0AnchorScreenPoint((el.position + er.position) * .5f);
                eyeMidDx = Screen.width > 0 ? (em.x - hs.x) / Screen.width : 0;
            }
        }
        Record38(row);
        row.Add("faceFwdX",faceFwdX);
        row.Add("eyeMidX",eyeMidDx);
        for (int i=0;i<row.Steps.Length;i++) row.Plan((CeilingStep)i);
        try { row.Write(Path.Combine(DailyMotion.Profile,"trace.csv")); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            _ceilingFailed = true;
            Debug.LogWarning("[CeilingTrace] disabled " + e.GetType().Name);
        }
    }
#endif
}

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
namespace FuXuanPet.Core.M4
{
    public sealed partial class R32Workspace
    {
        internal static bool? CeilingCovered(Layout body, Sample sample)
        {
            if (!body.Valid || !sample.Valid) return null;
            return (sample.HasCaret ? new Zone(body,sample.CaretX,sample.CaretY) :
                new Zone(body,sample.X,sample.Y)).Covers(body.Center);
        }
    }
}
#endif
#endif

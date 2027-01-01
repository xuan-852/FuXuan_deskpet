#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;
using Id47 = FuXuanPet.Soul.Activity47Ids;

public partial class Model3DRenderer
{
    ActivityExecution51 _execution51;
    bool _presented51, _available51;

    // This runs after the pose source has committed, including the first
    // frame of a newly published generation. No late result can reopen a ticket.
    void ObserveActivity51(bool current)
    {
        var a = _actor47;
        if (a == null || !a.Last.Continuous || !a.Grant) return;
        if (!current || M17Degraded || _m17.Declined || _m17.Suspended || _m18Cancel ||
            _screenAttention.CurrentControl.Authority != FuXuanPet.Core.M0.ControlAuthority.Autonomous)
        {
            _execution51 = default;
            _m18Plan = default;
            return;
        }
        bool first = _execution51.Witness(a.Last.Ticket, _m17.ControlEpoch,
            _m17.RequestedGeneration, _m17.PublishedGeneration);
        _m18Plan = _execution51.Presented;
        if (!first) return;
        _m19?.Assess(_m18Plan, _available51);
        AppraiseM18(_m18Plan);
    }

    void CheckReceipt51(ref M18Input input)
    {
        var a = _actor47;
        _presented51 = false;
        if (!a.Last.Continuous || !a.Last.Active || !a.Grant) return;
        _presented51 = _execution51.CanMeasure(a.Last.Ticket, input.Desktop.Control,
            _m17.RequestedGeneration, _m17.PublishedGeneration);
        if (_presented51) return;
        a.ReceiptSource = "none";
        input.Context47.Prior = new Activity47Receipt {
            Ticket = a.Last.Ticket, Status = Activity47Status.Pending
        };
    }

#if FX_NEXT
    void CaptureNextMotor(ref M18Input input)
    {
        var a = _actor47;
        var r = input.Context47.Prior;
        input.NextMotor = new Next.Contracts.MotorObservation {
            Ticket = a.Last.Ticket, Target = a.Last.Target, Workshop = input.Context47.WorkshopId,
            Epoch = _m17.ControlEpoch, Admitted = a.Grant, Witnessed = _presented51,
            Requested = _m17.RequestedGeneration, Published = _m17.PublishedGeneration,
            Result = new Next.Contracts.ActivityReceipt {
                Ticket = r.Ticket, Progress = r.Progress, Recovery = r.Recovery, Relief = r.Relief,
                Information = r.Information, Finished = r.Finished, Failed = r.Failed,
                Status = (Next.Contracts.ReceiptStatus)(int)r.Status
            }
        };
    }
#endif

    // Read the previous committed pose, never the requested endpoint.
    void SampleSkill47(Skill47 skill, string id, float height)
    {
        if (!_animator || !_actor47.Grant) return;
        Transform Bone(H h) => _animator.GetBoneTransform(h);
        if (id == Id47.Stretch)
        {
            var spine = Bone(H.Spine);
            var neck = Bone(H.Neck);
            bool Arm(H shoulder, H elbow, H hand, out float rise, out float opening)
            {
                rise = opening = 0;
                var a = Bone(shoulder);
                var b = Bone(elbow);
                var c = Bone(hand);
                if (!a || !b || !c) return false;
                var u = b.position - a.position;
                var v = c.position - b.position;
                if (u.sqrMagnitude < .00001f || v.sqrMagnitude < .00001f) return false;
                rise = (u.y + v.y) / (u.magnitude + v.magnitude);
                opening = Vector3.Angle(-u,v);
                return true;
            }
            if (spine && neck && Arm(H.LeftUpperArm,H.LeftLowerArm,H.LeftHand,out float l,out float la) &&
                Arm(H.RightUpperArm,H.RightLowerArm,H.RightHand,out float r,out float ra))
                skill.ObserveExtension(l,r,la,ra,(neck.position-spine.position).normalized.y);
            return;
        }
        if ((id != Id47.Cover && id != Id47.Support) || !_overlayCamera || !(height > 0)) return;
        var left = Bone(H.LeftEye);
        var right = Bone(H.RightEye);
        if (!left || !right) return;
        var missing = new Vector2(float.NaN,float.NaN);
        Vector2 Delta(bool lhs)
        {
            if (id == Id47.Support)
            {
                var tip = Bone(lhs ? H.LeftIndexDistal : H.RightIndexDistal);
                if (!tip) return missing;
                Vector2 cheek = M0AnchorScreenPoint((lhs ? left : right).position) +
                    new Vector2(lhs ? .011f : -.011f,.046f) * height;
                return (M0AnchorScreenPoint(tip.position) - cheek) / height;
            }
            var joint = Bone(lhs ? H.LeftMiddleProximal : H.RightMiddleProximal);
            var end = Bone(lhs ? H.LeftMiddleDistal : H.RightMiddleDistal);
            if (!joint || !end) return missing;
            Vector2 mouth = M0AnchorScreenPoint(.5f*(left.position + right.position)) + Vector2.up*(.046f*height);
            return (M0AnchorScreenPoint(Vector3.Lerp(joint.position,end.position,.47f)) - mouth) / height;
        }
        skill.ObserveFace(Delta(true),Delta(false));
    }

    void FinishActivity47(M18Input input, M18Plan bid, FxRuntime.BodyPlan resolved, bool submitted)
    {
        var a = _actor47;
        if (a == null) return;
        var b = bid.Decision47;
        var g = b.Choice;
        var p = resolved.Motion.Plan;
        bool committed = submitted && !_m17.Declined && !resolved.Motion.Seated && !a.Vetoed;
        bool gazeRequested = g.Active && a.Gaze && a.Last.Ticket == g.Ticket;
        // M17 may silently release a planted goal on a turn. A portable
        // request must already be carried by the worker to survive the step.
        bool released = g.Continuous && resolved.Goal.Reach > 0 && _m17.Operation != "hold" &&
            !(resolved.Goal.Portable && _m17.Carrying);
        bool denied = released || gazeRequested && p.Look == M18Focus.None ||
                      g.Id == Id47.Move && g.Started && !a.DidMove ||
                      p.Reach > 0 && (!(resolved.Goal.Reach > 0) || resolved.Goal.Side != p.Side);
        bool refused = g.Continuous && (a.Receipt.Status == Activity47Status.Interrupted ||
            a.Receipt.Status == Activity47Status.Withheld);
        a.Grant = g.Active && a.Last.Ticket == g.Ticket && committed && !denied && !a.Receipt.Failed && !refused;
        a.GazeSalience = gazeRequested && a.Grant ? b.Input.Salience : 0;
        if (gazeRequested && !a.Grant && _r37Attention is IActivityAttention47 attention)
            attention.Release47();
        if (g.Active && !a.Grant)
        {
            // A release of authority or an unavailable route carries no
            // negative motor evidence. Only an actual decline or skill failure does.
            bool failed = !a.Vetoed && !resolved.Motion.Seated && a.Last.Ticket == g.Ticket &&
                (_m17.Declined || (a.Receipt.Failed && a.Receipt.Ticket == g.Ticket && !denied));
            a.Receipt = ActivityExecution51.Stop(g, !g.Started, failed);
        }
        if (g.Continuous)
        {
            _available51 = input.Free && !input.Sense.Flow && !input.Revoked;
            // A renewal of the same visible goal can keep the last committed
            // expression until the next pose callback. Its evidence still expires.
            bool renew = a.Grant && _presented51 && !g.Started &&
                _execution51.Matches(g.Ticket, input.Desktop.Control, _m17.RequestedGeneration,
                    _m17.PublishedGeneration) && p.Motive == _m18Plan.Motive &&
                p.Look == _m18Plan.Look && p.Side == _m18Plan.Side;
            _execution51 = a.Grant ? new ActivityExecution51(g.Ticket, input.Desktop.Control,
                _m17.RequestedGeneration, resolved) : default;
            if (!renew) _m18Plan = _execution51.Presented;
            if (!a.Grant)
            {
                ClearHandGuide();
                _m19?.Clear();
            }
        }
        string status = a.Grant ? g.Id : g.Active ? "withheld" : "none";
        if (status != a.Status)
        {
            a.Status = status;
            FxRuntime.Report("activity", status);
        }
#if FX_NEXT
        TraceDecision(input,bid,resolved,submitted,committed,denied,refused);
#endif
        if (a.Trace == null) return;
        var art = a.Studio;
        // Test-only facts for deterministic replay. No titles, window handles,
        // images, screen contents or personal memory are included.
        var row = new {
            seq=++a.Sequence, seed=a.Seed, candidates=a.Candidates, spaced=b.Spaced,
            input=b.Input, receipt=input.Context47.Prior, receiptSource=a.ReceiptSource, choice=g, state=b.State, end=b.End,
            applied=new {
                ticket=g.Ticket, WorkshopId=StudioId47, consumer=p.Motive, committed, admitted=a.Grant,
                presented51=_presented51,
                pending51=g.Continuous && a.Grant && _m17.RequestedGeneration!=_m17.PublishedGeneration,
                gazeRequested, gazeDeferred=gazeRequested && !a.Grant, gazeEligible=b.Input.CanObserve,
                gazeSource=a.GazeSource, gazeWitnessed=a.ReceiptSource!="none",
                gazeWitnessTicket=a.ReceiptSource!="none" ? input.Context47.Prior.Ticket : 0L,
                gaze=p.Look.ToString(), reach=resolved.Goal.Reach, move=a.DidMove,
                firm=input.Stable, walking=input.Walking, veto=a.Vetoed,
                extension=a.Skill.Extension?.Status, unwind=a.Skill.Unwind, credit=a.Skill.Extension?.Credit,
                visible=art.Opacity>.001f, finishing=art.Finished, smile=_lifeExpression.Smile,
                art.Shape, art.Points, art.Total, art.Seen, art.Landings, art.Progress, art.Paused, art.Failed,
                art.Space, art.Available, art.Opacity, art.ShowTime, exhibitSide=art.Side,
                headYaw=_animator && _animator.GetBoneTransform(H.Head) ?
                    _animator.GetBoneTransform(H.Head).eulerAngles.y : 0
            }
        };
        a.Trace.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(row));
        if ((a.Sequence & 15)==0) a.Trace.Flush();
    }
}
#endif

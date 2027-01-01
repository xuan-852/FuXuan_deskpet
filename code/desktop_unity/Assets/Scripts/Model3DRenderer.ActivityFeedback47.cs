#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;
using Id47 = FuXuanPet.Soul.Activity47Ids;

public partial class Model3DRenderer
{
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
        bool denied = gazeRequested && p.Look == M18Focus.None ||
                      g.Id == Id47.Move && g.Started && !a.DidMove ||
                      p.Reach > 0 && (!(resolved.Goal.Reach > 0) || resolved.Goal.Side != p.Side);
        a.Grant = g.Active && a.Last.Ticket == g.Ticket && committed && !denied && !a.Receipt.Failed;
        a.GazeSalience = gazeRequested && a.Grant ? b.Input.Salience : 0;
        if (gazeRequested && !a.Grant && _r37Attention is IActivityAttention47 attention)
            attention.Release47();
        if (g.Active && !a.Grant)
            a.Receipt = new Activity47Receipt { Ticket=g.Ticket, Failed=true };
        string status = a.Grant ? g.Id : g.Active ? "withheld" : "none";
        if (status != a.Status)
        {
            a.Status = status;
            FxRuntime.Report("activity", status);
        }
        if (a.Trace == null) return;
        var art = a.Studio;
        // Test-only facts for deterministic replay. No titles, window handles,
        // images, screen contents or personal memory are included.
        var row = new {
            seq=++a.Sequence, seed=a.Seed, candidates=a.Candidates, spaced=b.Spaced,
            input=b.Input, receipt=input.Context47.Prior, receiptSource=a.ReceiptSource, choice=g, state=b.State, end=b.End,
            applied=new {
                ticket=g.Ticket, WorkshopId=StudioId47, consumer=p.Motive, committed, admitted=a.Grant,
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

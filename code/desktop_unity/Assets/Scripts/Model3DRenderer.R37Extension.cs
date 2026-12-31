#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.M0;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public static partial class FxRuntime
{
    public static readonly FxPort<Func<IExtensionPolicy>> Extension37 =
        new FxPort<Func<IExtensionPolicy>>("life/extension-policy");

    [FxExport("life.extension37")]
    static FxUnit ExtensionProvider() => FxUnit.Provide("life.extension37", FxDomain.Startup,
        Extension37, _ => () => new R37Extension());

    internal static IExtensionPolicy CreateExtension37() =>
        DailyGraph && graph.HasPort(Extension37) ? graph.Read(Extension37)() : null;
}

namespace FuXuanPet.Core.M4
{
    public interface IExtensionPolicy
    {
        string Status { get; }
        float Drive { get; }
        float Preparation { get; }
        float Progress { get; }
        float Credit { get; }
        bool Finished { get; }
        bool Fulfilled { get; }
        void Observe(float left, float right, float leftElbow, float rightElbow, float spineUp);
        void Advance(float dt, bool pending, float strain);
        void Shape(ref M18Plan plan, float space, float strain);
        void Reset();
    }

    // A resident-local effort controller. The old pressure model still decides
    // when to offer, which side has space, and when to cancel. The controller
    // receives one observation per decision from the PREVIOUS visible pose.
    public sealed class R37Extension : IExtensionPolicy
    {
        public enum Stage { Gather, Rise, Lengthen, Ease, Settle }
        public string Status => Phase.ToString();
        public Stage Phase { get; private set; }
        public float Progress { get; private set; }
        public float Preparation { get; private set; }
        public float Drive { get; private set; }
        public float Credit { get; private set; }
        public bool Finished { get; private set; }
        public bool Fulfilled { get; private set; }

        float time, total, readiness;
        bool fresh, lowered;

        public void Reset()
        {
            Phase = Stage.Gather;
            Progress = Preparation = Drive = Credit = time = total = readiness = 0;
            fresh = lowered = Finished = Fulfilled = false;
        }

        // Signed shoulder-to-wrist height in arm lengths, not the legacy
        // shoulder-saturating progress signal. Use the weaker arm on both tests.
        public void Observe(float left, float right, float leftElbow, float rightElbow, float spineUp)
        {
            fresh = left >= -1.01f && left <= 1.01f && right >= -1.01f && right <= 1.01f &&
                leftElbow >= 0 && leftElbow <= 180 && rightElbow >= 0 && rightElbow <= 180 &&
                spineUp >= -1.01f && spineUp <= 1.01f;
            if (!fresh) return;
            lowered = Mathf.Max(left,right) < -.4f;
            readiness = Mathf.Min(
                Mathf.InverseLerp(.48f,.78f,Mathf.Min(left,right)),
                Mathf.Min(Mathf.InverseLerp(120,149,Mathf.Min(leftElbow,rightElbow)),
                          Mathf.InverseLerp(.77f,.93f,spineUp)));
        }

        void Enter(Stage next) { Phase=next; time=0; }

        public void Advance(float dt, bool pending, float strain)
        {
            if (Finished || !(dt>0 && dt<=.5f)) return;
            float pace = Mathf.Lerp(1.12f,.93f,strain);
            time += dt*pace;
            total += dt;
            Progress = fresh ? readiness : 0;
            switch (Phase)
            {
                case Stage.Gather:
                    Preparation = Mathf.SmoothStep(0,1,time/.82f);
                    if (time>=.82f) Enter(Stage.Rise);
                    break;
                case Stage.Rise:
                    Drive = Mathf.SmoothStep(0,1,time/1.85f);
                    Preparation = Mathf.Max(0,1-2*Drive);
                    if (Drive>=1) Enter(Stage.Lengthen);
                    break;
                case Stage.Lengthen:
                    if (fresh && !pending && readiness>.55f) Credit += dt*readiness;
                    if (Credit>=1.35f || time>=2.85f) Enter(Stage.Ease);
                    break;
                case Stage.Ease:
                    Drive = 1-Mathf.SmoothStep(0,1,time/1.8f);
                    Preparation = 1.25f*Drive*(1-Drive);
                    if (Drive<=0) Enter(Stage.Settle);
                    break;
                case Stage.Settle:
                    if (fresh && !pending && lowered)
                    {
                        Finished = true;
                        Fulfilled = Credit>=1.35f;
                    }
                    break;
            }
            if (total>=10.0f) Finished = true;
            fresh = false;
        }

        public void Shape(ref M18Plan p, float space, float strain)
        {
            float effort = .08f + .10f*Preparation;
            p.Reach = Phase==Stage.Settle ? 0 : Mathf.Lerp(effort,1,Drive);
            p.Lift = Mathf.Lerp(-.53f,1,Drive);
            p.Pair = 1-.025f*strain;
            p.Spread = Mathf.Lerp(.28f,.92f+.08f*space,Drive);
            p.Offset = -(.045f+.045f*strain)*p.Side;
            p.Depth = -.98f;
            p.Bend = .22f*Preparation;
            p.Incline = .055f+.34f*Preparation;
        }
    }
}

public partial class Model3DRenderer
{
    R37UpperAssist _extensionAssist;

    void BindR37Extension()
    {
        UnbindR37Extension();
        var controller = FxRuntime.CreateExtension37();
        if (controller == null || !_bodyPoseCommit || !_bodyPoseCommit.Rig) return;
        _repose.Extension = controller;
        _extensionAssist = new R37UpperAssist(this,_bodyPoseCommit,controller);
        _bodyPoseCommit.RegisterLayer(_extensionAssist);
    }

    void UnbindR37Extension()
    {
        if (_extensionAssist == null) return;
        if (_extensionAssist.Commit) _extensionAssist.Commit.UnregisterLayer(_extensionAssist);
        _extensionAssist = null;
    }

    void SampleR37Extension()
    {
        if (_extensionAssist != null && _repose.Active && _repose.CoverSide==0 &&
            _m18Plan.Motive=="stretch" && _animator)
            _extensionAssist.Observe(_animator);
    }

    sealed class R37UpperAssist : IPoseLayer
    {
        readonly Model3DRenderer owner;
        readonly IExtensionPolicy control;
        public readonly BodyPoseCommit Commit;
        public int Order => 2;
        float reach, gather;
        public R37UpperAssist(Model3DRenderer owner, BodyPoseCommit body, IExtensionPolicy control)
        { this.owner=owner; Commit=body; this.control=control; }

        public void Observe(Animator rig)
        {
            Transform spine=rig.GetBoneTransform(H.Spine), neck=rig.GetBoneTransform(H.Neck);
            if (!spine || !neck) return;
            bool Arm(H top, H elbow, H hand, out float rise, out float opening)
            {
                rise=opening=0;
                Transform a=rig.GetBoneTransform(top), b=rig.GetBoneTransform(elbow), c=rig.GetBoneTransform(hand);
                if (!a || !b || !c) return false;
                var u=b.position-a.position;
                var v=c.position-b.position;
                if (u.sqrMagnitude<.00001f || v.sqrMagnitude<.00001f) return false;
                rise=(u.y+v.y)/(u.magnitude+v.magnitude);
                opening=Vector3.Angle(-u,v);
                return true;
            }
            if (!Arm(H.LeftUpperArm,H.LeftLowerArm,H.LeftHand,out float l,out float la) ||
                !Arm(H.RightUpperArm,H.RightLowerArm,H.RightHand,out float r,out float ra)) return;
            control.Observe(l,r,la,ra,(neck.position-spine.position).normalized.y);
            FxRuntime.Report("extension",control.Status);
        }

        static Vector3 At(PoseFrame f,H bone) => f.WorldMatrix(bone).GetColumn(3);

        public void ApplyPose(PoseFrame f)
        {
            if (!owner || owner._bodyPoseCommit!=Commit || !owner.M17Active || owner.M17Walking ||
                owner.M17Degraded || owner._seatModeActive || owner._screenAttention==null ||
                owner._screenAttention.CurrentControl.Authority!=ControlAuthority.Autonomous ||
                owner._screenAttention.CurrentControl.Epoch!=owner._m17.Current.ControlEpoch ||
                owner._pet==null || !owner._pet.onGround || owner._pet.isDragging || owner._pet.isPaused ||
                owner.DailyUserActive || owner.ScreenOwnsPose || owner._m17Call || owner._m18Cancel ||
                !owner._lifeEnabled || owner._m18Flow || owner._desktopGrab ||
                owner._repose==null || owner._repose.Extension!=control ||
                owner._m18Plan.Motive!="stretch" ||
                (owner._actor47 == null ? !owner._repose.Active :
                    !owner._actor47.Grant || owner._actor47.Last.Id != FuXuanPet.Soul.Activity47Ids.Stretch ||
                    owner._actor47.Skill.Extension != control) ||
                f.LeftHandSupport.Weight>0 || f.RightHandSupport.Weight>0)
            { reach=gather=0; return; }
            if (!f.HasBone(H.LeftUpperArm) || !f.HasBone(H.RightUpperArm)) return;
            var across=Vector3.ProjectOnPlane(At(f,H.LeftUpperArm)-At(f,H.RightUpperArm),Vector3.up).normalized;
            if (across.sqrMagnitude<.5f) return;
            var back=Vector3.Cross(across,Vector3.up);
            float dt=Mathf.Clamp(Time.unscaledDeltaTime,0,.08f);
            reach=Mathf.MoveTowards(reach,control.Drive,dt*1.25f);
            gather=Mathf.MoveTowards(gather,control.Preparation,dt*1.85f);
            float lift=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.25f,.96f,reach));
            float pitch=6.2f*lift - 5.3f*gather;
            f.AddWorldRotation(H.Spine,across,pitch*.46f);
            f.AddWorldRotation(H.Chest,across,pitch*.54f);
            f.AddWorldRotation(H.Chest,back,3.5f*owner._m18Plan.Side*lift);
            f.AddWorldRotation(H.Neck,across,pitch*.42f);
            if (lift<=0) return;
            Lengthen(f,H.LeftUpperArm,H.LeftLowerArm,H.LeftHand,across,back,lift);
            Lengthen(f,H.RightUpperArm,H.RightLowerArm,H.RightHand,-across,back,lift);
        }

        static void Lengthen(PoseFrame f,H arm,H elbow,H hand,Vector3 outward,Vector3 back,float effort)
        {
            if (!f.HasBone(elbow) || !f.HasBone(hand)) return;
            var upper=At(f,elbow)-At(f,arm);
            var lower=At(f,hand)-At(f,elbow);
            if (upper.sqrMagnitude<.00001f || lower.sqrMagnitude<.00001f) return;
            // Do not manufacture an arm raise if the motor has not started.
            float height=(upper.y+lower.y)/(upper.magnitude+lower.magnitude);
            float weight=effort*Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.15f,.5f,height));
            if (weight<=0) return;
            // Unfold about the measured reach direction. Retain side, wrist twist
            // and slight elbow flexion, limit the correction on both segments.
            var axis=Vector3.Slerp((upper+lower).normalized,
                (Vector3.up+outward*.25f-back*.12f).normalized,.72f);
            Correct(f,arm,upper,axis+outward*.22f,weight,54);
            Correct(f,elbow,At(f,hand)-At(f,elbow),axis-outward*.14f,weight,86);
        }

        static void Correct(PoseFrame f,H bone,Vector3 from,Vector3 to,float weight,float limit)
        {
            float angle=Vector3.Angle(from,to);
            if (angle<.1f) return;
            var axis=Vector3.Cross(from,to);
            if (axis.sqrMagnitude<1e-10f) return;
            f.AddWorldRotation(bone,axis.normalized,Mathf.Min(limit,angle)*weight);
        }
    }
}
#endif

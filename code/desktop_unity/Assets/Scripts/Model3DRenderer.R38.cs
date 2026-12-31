#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using FuXuanPet.Core.M4;
using Draft = FxRuntime.PlanDraft;
using Frame = FxRuntime.PlanFrame;
using Bone = UnityEngine.HumanBodyBones;

// Runs only in the isolated review player. Each YAML selects ONE proposal source.
// No recording clock or fixture type passes through the light policy's interface.
public static partial class FxRuntime
{
    internal delegate int Field38(float t, out Flight38.Light a, out Flight38.Light b);
    internal static readonly FxPort<Field38> FieldPort38 = new FxPort<Field38>("trial/field38");
    static FxUnit FieldUnit38(string name, int variant) => FxUnit.Provide(name, FxDomain.Startup,
        FieldPort38, _ => (float t, out Flight38.Light a, out Flight38.Light b) =>
            Flight38.Sample(t,variant,out a,out b));

    [FxExport("field.flight38")]
    static FxUnit FlightStream() => FieldUnit38("field.flight38",0);
    [FxExport("field.fork38")]
    static FxUnit ForkStream() => FieldUnit38("field.fork38",1);
    [FxExport("field.empty38")]
    static FxUnit NullStream() => FieldUnit38("field.empty38",2);

    [FxExport("plan.light38")]
    static FxUnit LightProbe() => FxPlan.Legacy("plan.light38", null, LifePlan,
        (host,f,d) => ((Model3DRenderer)host).LightProposal38(f));
    [FxExport("plan.quiet38")]
    static FxUnit RestProbe() => FxPlan.Legacy("plan.quiet38", null, LifePlan,
        (host,f,d) => ((Model3DRenderer)host).RestProposal38(f));
    [FxExport("plan.craft38")]
    static FxUnit CraftProbe() => FxPlan.Legacy("plan.craft38", null, LifePlan,
        (host,f,d) => ((Model3DRenderer)host).CraftProposal38(f));
}

public partial class Model3DRenderer
{
    sealed class Trial38 : IDisposable
    {
        internal readonly Vector3 Origin;
        internal readonly float RootX;
        internal readonly Camera Camera;
        internal readonly FxRuntime.Field38 Field;
        internal readonly R38LightPolicy Eyes = new R38LightPolicy();
        internal readonly R38Workshop Art = new R38Workshop();
        internal R38LampView Lamps;
        internal R38CraftView Lantern;
        internal Flight38.Light A,B;
        internal int Count;
        internal bool Craft;
        internal Vector3 Centre;
        internal bool Formed;
        internal Trial38(Vector3 origin, Camera camera, float rootX, FxRuntime.Field38 field)
        {
            Origin = origin;
            Camera = camera;
            RootX = rootX;
            Field = field;
        }
        public void Dispose() { Lamps?.Dispose(); Lantern?.Dispose(); }
    }

    FxRuntime.Field38 _field38;
    Trial38 _trial38;

    // Bind startup providers outside the resolve transaction. A proposal can
    // never reach back into its graph to obtain an undeclared input.
    void Bind38()
    {
        var graph = FxRuntime.Current;
        Bind41(graph);
        _ink40 = CeilingMode == "C" && graph != null && graph.HasPort(FxRuntime.InkPort40)
            ? graph.Read(FxRuntime.InkPort40) : null;
        _ink39 = CeilingMode == "C" && graph != null && graph.HasPort(FxRuntime.InkPort39)
            ? graph.Read(FxRuntime.InkPort39) : null;
        _field38 = CeilingMode == "C" && graph != null && graph.HasPort(FxRuntime.FieldPort38)
            ? graph.Read(FxRuntime.FieldPort38) : null;
    }
    Vector3 Joint38(Bone bone) => _animator.GetBoneTransform(bone).position;
    Vector2 Screen38(Vector3 point)
    {
        var s = M0AnchorScreenPoint(point);
        return new Vector2(s.x / Screen.width,s.y / Screen.height);
    }
    // The resident is translated in desktop pixels, not by moving the stage mesh.
    float Shift38 => (StageCenter - _trial38.RootX) * _modelHeightMeters /
        Mathf.Max(1,FuXuan3DDefaults.BasePixelHeight*modelScale);
    Vector3 Local38(Vector3 world)
    {
        var d = world-_trial38.Origin;
        return new Vector3(d.x+Shift38,d.y,-d.z);
    }
    Vector3 World38(Vector3 local) => _trial38.Origin + new Vector3(local.x-Shift38,local.y,-local.z);
    Trial38 Review38()
    {
        if (CeilingMode != "C" || CeilingProbe.Scenario != "quiet")
            throw new InvalidOperationException("R38 requires an isolated quiet control");
        if (_trial38 == null)
        {
            _trial38 = new Trial38(Joint38(Bone.Chest),_overlayCamera,StageCenter,_field38);
            Camera.onPreCull += Present38;
            _bodyPoseCommit.BeforeLayers37 += OnPose38;
        }
        return _trial38;
    }
    void Close38()
    {
        Close41();
        Close40();
        Close39();
        _field38 = null;
        if (_trial38 == null) return;
        if (_bodyPoseCommit) _bodyPoseCommit.BeforeLayers37 -= OnPose38;
        Camera.onPreCull -= Present38;
        _trial38.Dispose();
        _trial38 = null;
    }
    static Draft Rest38 => new Draft { Plan = new M18Plan { HoldTravel = true, Motive = "rest38" } };
    Draft Publish38(Draft proposal)
    {
        CeilingStage(CeilingStep.Life,proposal);
        return proposal;
    }
    internal Draft RestProposal38(Frame frame)
    {
        Review38();
        return Publish38(Rest38);
    }
    internal Draft LightProposal38(Frame frame)
    {
        var r = Review38();
        if (r.Field == null) throw new InvalidOperationException("Missing R38 light field");
        r.Count = r.Field(CeilingElapsed,out r.A,out r.B);
        var d = r.Eyes.Decide(frame,Rest38,r.Count,r.A,r.B,
            Screen38(World38(r.A.Position)),Screen38(World38(r.B.Position)),
            Local38(Joint38(Bone.Chest)),Local38(Joint38(Bone.LeftHand)),Local38(Joint38(Bone.RightHand)));
        return Publish38(d);
    }
    internal Draft CraftProposal38(Frame frame)
    {
        var r = Review38();
        r.Craft = true;
        var d = Rest38;
        r.Art.Propose(frame,ref d,Screen38(r.Formed ? r.Centre : Palm38(true)));
        return Publish38(d);
    }
    bool Aim38(out Vector3 focus)
    {
        focus = default;
        var r = _trial38;
        if (r == null) return false;
        if (_study41 != null) { focus = Focus41(); return _study41.Permit; }
        if (_orbit40 != null) { focus = _orbit40.Field.Goal; return _orbit40.Permit; }
        if (_touch39 != null) { focus = _touch39.Aim; return _touch39.Permitted; }
        if (r.Craft)
        {
            focus = r.Formed ? r.Centre : Palm38(true);
            return r.Art.Active;
        }
        if (r.Field == null || r.Eyes.TargetId < 0) return false;
        int n = r.Field(CeilingElapsed,out var a,out var b);
        if (n > 0 && a.Id == r.Eyes.TargetId) { focus = World38(a.Position); return true; }
        if (n > 1 && b.Id == r.Eyes.TargetId) { focus = World38(b.Position); return true; }
        return false;
    }
    Vector3 Palm38(bool left)
    {
        var wrist = Joint38(left ? Bone.LeftHand : Bone.RightHand);
        var knuckle = _animator.GetBoneTransform(left ? Bone.LeftMiddleProximal : Bone.RightMiddleProximal);
        return knuckle == null ? wrist : Vector3.Lerp(wrist,knuckle.position,.70f);
    }
    void OnPose38(PoseFrame f)
    {
        var r = _trial38;
        if (r == null || !r.Craft) return;
        f.StudioTick38 = Time.frameCount;
        f.StudioHold38 = r.Art.Active && _m18Plan.Motive == "shape38" && _m18Plan.Reach > 0;
        f.StudioEdit38 = f.StudioHold38 && r.Art.Sculpt;
        f.StudioTurn38 = r.Art.Turn;
    }
    void Present38(Camera cam)
    {
        var r = _trial38;
        if (r == null || cam != r.Camera || _animator == null) return;
        if (r.Field != null)
        {
            int n = r.Field(CeilingElapsed,out var a,out var b);
            if (n > 0 && r.Lamps == null) r.Lamps = new R38LampView(FuXuan3DDefaults.ModelLayer);
            r.Lamps?.Present(n,World38(a.Position),World38(b.Position),CeilingElapsed);
        }
        if (!r.Craft) return;
        var lead = Palm38(true);
        var other = Palm38(false);
        var centre = lead + new Vector3(.101f,.233f,-.035f);
        centre.x = Mathf.Max(centre.x,Joint38(Bone.Head).x+.453f);
        float dt = Mathf.Min(.1f,Time.unscaledDeltaTime);
        r.Centre = r.Formed ? Vector3.Lerp(r.Centre,centre,1-Mathf.Exp(-dt*4)) : centre;
        r.Formed = true;
        r.Art.Observe(lead-Joint38(Bone.Chest),other-Joint38(Bone.Chest),dt);
        if (r.Art.Bloom <= .001f) { r.Lantern?.Hide(); return; }
        if (r.Lantern == null) r.Lantern = new R38CraftView();
        r.Lantern.Present(cam,r.Centre,lead,other,r.Art.Bloom,r.Art.Turn,r.Art.Revise,dt,Joint38(Bone.Head),Joint38(Bone.Chest));
    }

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
    void Record38(CeilingRecord row)
    {
        var r = _trial38;
        if (r == null) return;
        row.Add("lights",r.Count);
        row.Add("primary",r.A.Id);
        row.Add("secondary",r.B.Id);
        row.Add("pursuit",r.Eyes.TargetId);
        row.Add("bloom",r.Art.Bloom);
        row.Add("revise",r.Art.Revise);
        row.Add("turn38",r.Art.Turn);
        row.Add("artState",r.Art.State);
        row.Add("stageX",StageCenter);
        row.Add("gazeVisible",Aim38(out var target));
        void Point(string key,Vector3 value)
        {
            row.Add(key+"X",value.x); row.Add(key+"Y",value.y); row.Add(key+"Z",value.z);
        }
        Point("a38",r.A.Position); Point("b38",r.B.Position);
        Point("centre38",r.Formed ? Local38(r.Centre) : Vector3.zero);
        Point("lead38",Local38(Palm38(true))); Point("other38",Local38(Palm38(false)));
        Point("chest38",Local38(Joint38(Bone.Chest))); Point("head38",Local38(Joint38(Bone.Head)));
        Point("lf38",Local38(Joint38(Bone.LeftFoot))); Point("rf38",Local38(Joint38(Bone.RightFoot)));
        Point("wristL38",Local38(Joint38(Bone.LeftHand))); Point("wristR38",Local38(Joint38(Bone.RightHand)));
    }
#endif
}
#endif

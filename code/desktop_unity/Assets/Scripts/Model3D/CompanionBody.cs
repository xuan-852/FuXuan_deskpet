using System;
using UnityEngine;

// One binding per visible model. Scene owners choose the pose source, scale,
// placement, and light. Only this binding installs post-commit cloth correction.
// EditMode tools also bind real prefab instances. Opt into edit-time destruction
// so DestroyImmediate detaches the listener even without entering Play mode.
// This component has no frame or startup callbacks and only binds on request.
[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class CompanionBody : MonoBehaviour
{
    public BodyPoseCommit Commit { get; private set; }
    public FuXuanProceduralMotion Motion { get; private set; }
    public FuXuanSpringBone Cloth { get; private set; }
    public CharacterRigAdaptation Adaptation { get; private set; }
    internal CharacterBodyAssets Assets { get; private set; } = CharacterBodyAssets.Default;
    bool draping;
    Transform face;
    Vector3 localFaceAxis;

    // Imported bones can point along any local axis. Calibrate against the
    // character's measured forward in the bind pose, not the body heading
    // during a glance over the shoulder. A zero w retains unbound materials.
    public Vector4 FaceFront
    {
        get
        {
            if (!face) return Vector4.zero;
            var v = face.rotation * localFaceAxis;
            return new Vector4(v.x, v.y, v.z, 1f);
        }
    }

    public static bool Requested(string[] args) =>
        args != null && Array.IndexOf(args, "-h42resident") >= 0 && Array.IndexOf(args, "-h42legacy") < 0;
    internal static bool ResidentRequested => Requested(Environment.GetCommandLineArgs()) || R32Daily.Enabled;

    public static CompanionBody Bind(GameObject model, Animator rig, CharacterRigAdaptation adaptation = null)
    {
        return Bind(model, rig, adaptation, CharacterBodyAssets.Default);
    }

    internal static CompanionBody Bind(GameObject model, Animator rig, CharacterRigAdaptation adaptation,
        CharacterBodyAssets assets)
    {
        if (!model) throw new ArgumentNullException(nameof(model));
        if (model.TryGetComponent<CompanionBody>(out var previous)) return previous;
        var body = model.AddComponent<CompanionBody>();
        body.Assets = assets ?? throw new ArgumentNullException(nameof(assets));
        body.ApplyAdaptation(adaptation);
        if (rig && rig.isHuman)
        {
            body.Commit = model.GetComponent<BodyPoseCommit>() ?? model.AddComponent<BodyPoseCommit>();
            if (!body.Commit.Rig) body.Commit.Initialize(rig);
        }
        body.Motion = model.GetComponent<FuXuanProceduralMotion>() ?? model.AddComponent<FuXuanProceduralMotion>();
        body.Motion.Initialize(model);
        if (rig && rig.isHuman)
        {
            body.face = rig.GetBoneTransform(HumanBodyBones.Head);
            if (body.face)
                body.localFaceAxis = Quaternion.Inverse(body.face.rotation) *
                    model.transform.TransformDirection(body.Motion.LocalCharacterForward).normalized;
        }
        return body;
    }

    internal void ApplyAdaptation(CharacterRigAdaptation adaptation) =>
        Adaptation = adaptation ?? CharacterRigAdaptation.FromEntry(null);

    // Bind after the scene has set the final actor scale. Do not apply the
    // character-pack scale a second time to world-space capsule endpoints.
    public FuXuanSpringBone InstallPhysics(bool calibrate)
    {
        if (!Cloth) Cloth = H34Cloth.Bind(gameObject, calibrate);
        return Cloth;
    }

    internal void InstallDrape()
    {
        if (draping || !Commit || !Cloth || !Cloth.HasDrapeAnchors) return;
        var rig = Commit.Rig;
        if (!rig || !rig.isHuman || !rig.GetBoneTransform(HumanBodyBones.LeftUpperArm) ||
            !rig.GetBoneTransform(HumanBodyBones.RightUpperArm)) return;
        Commit.PoseCommitted += FitCloth;
        draping = true;
    }

    public void EnableResidentPhysics(bool useV2)
    {
        InstallPhysics(true);
        InstallDrape();
        Cloth.TryBindCollar(true, useV2);
    }

    internal void EnableResidentPhysics()
    {
        if (!ResidentRequested) throw new InvalidOperationException("Resident physics requires -h42resident.");
        EnableResidentPhysics(Array.IndexOf(Environment.GetCommandLineArgs(), "-h42collar1") < 0);
    }

    public string ResidentPhysics =>
        $"spec={(Cloth && Cloth.HasOfficialPhysicsSpec ? 1 : 0)}|H35={(draping && Commit && Cloth && Cloth.HasDrapeAnchors ? 1 : 0)}" +
        $"|H38={(Cloth ? Cloth.CollarVersion : "off")}|locks={(Cloth ? Cloth.CollarCount : 0)}";

    void FitCloth(IPoseSource source)
    {
        if (Cloth && source != null && source == Commit.Source && !Commit.PresentingSeed)
            Cloth.DrapeRaisedArms(Commit.Rig, Time.unscaledDeltaTime);
    }

    void OnDestroy()
    {
        if (draping && Commit) Commit.PoseCommitted -= FitCloth;
    }
}

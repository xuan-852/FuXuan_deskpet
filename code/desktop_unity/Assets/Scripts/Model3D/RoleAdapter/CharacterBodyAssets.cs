using System;
using System.IO;
using UnityEngine;

// One immutable source for both the visible rig and the motion calibration
// rig. Only prepared Unity assets are accepted here, never loose user code.
internal sealed class CharacterBodyAssets
{
    [Serializable] internal sealed class Slots
    {
        public int schema;
        public string roleId, sourceKind, sourceSha256, packId, manifestSha256;
        public bool localOnly;
        public float heightMeters;
        public string[] palmSlots, bodySlots, clothSlots, trimSlots, frontLocks;
        public Expression[] expressions;

        internal bool Palm(string name) => Array.IndexOf(palmSlots, name) >= 0;
        internal bool FrontLock(string name) => Array.IndexOf(frontLocks, name) >= 0;
        internal bool Valid => !string.IsNullOrWhiteSpace(roleId) && heightMeters >= .9f && heightMeters <= 2.1f &&
            palmSlots != null && palmSlots.Length > 0 && bodySlots != null && bodySlots.Length > 0 &&
            clothSlots != null && trimSlots != null && frontLocks != null;
    }
    [Serializable] internal sealed class Expression { public string slot, morph; }

    public static readonly CharacterBodyAssets Default =
        new CharacterBodyAssets(Model3DRenderer.OfficialPrefabResourceName, null, null);
    public readonly Slots Mapping;
    public readonly TextAsset Physics;
    public readonly string PrefabName;
    readonly CharacterPackEntry pack;
    public bool Prepared => Mapping != null;
    public string Id => Mapping?.roleId ?? "FuXuan";

    CharacterBodyAssets(string prefab, Slots mapping, TextAsset physics, CharacterPackEntry source = null)
    {
        PrefabName = prefab;
        Mapping = mapping;
        Physics = physics;
        pack = source;
    }

    public GameObject Prefab()
    {
        var obj = Resources.Load<GameObject>(PrefabName);
        if (!obj) throw new InvalidDataException("Missing prepared humanoid: " + PrefabName);
        return obj;
    }

    public CharacterRigAdaptation Adaptation()
    {
        if (!Prepared) return CharacterRigAdaptation.FromEntry(null);
        var fit = pack != null ? CharacterRigAdaptation.FromEntry(pack) : new CharacterRigAdaptation();
        // Trust the measured bind pose and the actual morph slots. The template
        // may have a different height and placeholder expression aliases.
        fit.PackId = Id;
        fit.HeightMeters = Mapping.heightMeters;
        fit.HeightScaleRatio = Mapping.heightMeters / CharacterRigAdaptation.BaselineReferenceHeightMeters;
        fit.ExpressionBackend = "mmd_blendshape";
        fit.ExpressionSlots.Clear();
        if (Mapping.expressions != null)
            foreach (var e in Mapping.expressions)
                if (e != null && !string.IsNullOrWhiteSpace(e.slot) && !string.IsNullOrWhiteSpace(e.morph))
                    fit.ExpressionSlots[e.slot] = e.morph;
        return fit;
    }

    // Match both the bytes of the original PMX and the identity/persona that
    // requested it. Reading a local test pack never changes the live session.
    internal static bool Matches(Slots slots, CharacterPackEntry entry, string digest)
    {
        var model = entry?.Manifest?.Model;
        return entry != null && entry.IsValid && !entry.IsBuiltinFallback &&
            !string.IsNullOrEmpty(entry.PackId) && entry.PackId != CharacterPackLoader.DefaultPackId &&
            model != null && !model.AssetlessTemplate && model.Format == "pmx_imported" &&
            entry.Manifest.PackId == entry.PackId && slots != null && slots.schema == 1 &&
            slots.localOnly && slots.sourceKind == "character-pack" &&
            slots.packId == entry.PackId && slots.roleId == entry.PackId &&
            model.Sha256?.Length == 64 && model.Sha256 == slots.sourceSha256 &&
            digest?.Length == 64 && slots.manifestSha256 == digest;
    }

    internal static CharacterBodyAssets FromPack(string manifestPath)
    {
        if (string.IsNullOrWhiteSpace(manifestPath) || !Path.IsPathRooted(manifestPath) ||
            Path.GetFileName(manifestPath) != "character.json" || !File.Exists(manifestPath) ||
            new FileInfo(manifestPath).Length > 1024 * 1024)
            throw new InvalidDataException("Missing local character manifest.");
        string digest = CharacterPackLoader.ComputeSha256Hex(manifestPath);
        var entry = CharacterPackLoader.ValidateManifestFile(manifestPath, strictAssets: true);
        if (!entry.IsValid || entry.IsBuiltinFallback || entry.PackId == CharacterPackLoader.DefaultPackId ||
            entry.Manifest?.Model?.Format != "pmx_imported" || entry.Manifest.Model.AssetlessTemplate)
            throw new InvalidDataException("Expected a verified local PMX character pack. " +
                string.Join(" ", entry.Errors));
        var local = PreparedLocal("H45/" + entry.PackId);
        if (!Matches(local.Mapping, entry, digest) || CharacterPackLoader.ComputeSha256Hex(manifestPath) != digest)
            throw new InvalidDataException("Local preview does not match this character pack. Prepare it again.");
        return new CharacterBodyAssets(local.PrefabName, local.Mapping, local.Physics, entry);
    }

    // The verified resource exists only in an isolated development build.
    public static CharacterBodyAssets PreparedLocal(string name)
    {
        var physics = Resources.Load<TextAsset>(name + "_Physics");
        var profile = Resources.Load<TextAsset>(name + "_Profile");
        var slots = profile ? JsonUtility.FromJson<Slots>(profile.text) : null;
        if (!physics || slots == null || !slots.Valid || !slots.localOnly ||
            !string.Equals(slots.roleId, Path.GetFileName(name), StringComparison.Ordinal))
            throw new InvalidDataException("Incomplete or mismatched local character profile.");
        return new CharacterBodyAssets(name, slots, physics);
    }
}

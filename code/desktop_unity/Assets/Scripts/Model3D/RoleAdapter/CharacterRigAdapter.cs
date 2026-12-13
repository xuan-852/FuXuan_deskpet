using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Normalized body, sole, expression, and SpringBone adaptation descriptor computed from any CharacterPackManifest.
/// Decouples multi-role proportions from FuXuan's 1.48 m baseline so any Humanoid-21 character can share
/// the same locomotion / expression / SpringBone runtime without hardcoding per-character branches.
/// </summary>
public sealed class CharacterRigAdaptation
{
    public const float BaselineReferenceHeightMeters = 1.48f;

    public string PackId { get; set; } = CharacterPackLoader.DefaultPackId;
    public float HeightMeters { get; set; } = BaselineReferenceHeightMeters;
    public float HeightScaleRatio { get; set; } = 1.0f;
    public float SoleLiftMeters { get; set; }
    public float ModelScale { get; set; } = 1.0f;
    public float VerticalOffset { get; set; }
    public float CameraFov { get; set; } = 18.0f;
    public int MsaaLevel { get; set; } = 4;
    public float OutlineWidthScale { get; set; } = 1.0f;
    public float CameraLightBlend { get; set; } = 0.65f;
    public float[] HeadScale { get; set; } = new float[] { 1.0f, 1.0f, 1.0f };
    public float LegHeightScale { get; set; } = 1.0f;
    public float ArmIdleSpreadOffsetDeg { get; set; }
    public string ExpressionBackend { get; set; } = "vrm_expression";
    public Dictionary<string, string> ExpressionSlots { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public string PhysicsSpecFullPath { get; set; } = "";
    public bool HasExternalPhysicsSpec { get; set; }

    public static CharacterRigAdaptation FromEntry(CharacterPackEntry entry)
    {
        CharacterPackManifest m = entry?.Manifest ?? CharacterPackLoader.CreateBuiltinFuXuanEntry().Manifest;
        float h = Clamp(m.Model?.HeightMeters ?? BaselineReferenceHeightMeters, 0.9f, 2.1f);
        var adapt = new CharacterRigAdaptation
        {
            PackId = m.PackId ?? CharacterPackLoader.DefaultPackId,
            HeightMeters = h,
            HeightScaleRatio = h / BaselineReferenceHeightMeters,
            SoleLiftMeters = Clamp(m.Model?.SoleLiftMeters ?? 0f, -0.05f, 0.05f),
            ModelScale = Clamp(m.Visual?.ModelScale ?? 1.0f, 0.4f, 3.0f),
            VerticalOffset = Clamp(m.Visual?.VerticalOffset ?? 0f, -400f, 400f),
            CameraFov = Clamp(m.Visual?.CameraFov ?? 18.0f, 10f, 40f),
            MsaaLevel = (m.Visual?.MsaaLevel ?? 4) >= 4 ? 4 : ((m.Visual?.MsaaLevel ?? 4) >= 2 ? 2 : 1),
            OutlineWidthScale = Clamp(m.Visual?.OutlineWidthScale ?? 1.0f, 0.25f, 2.5f),
            CameraLightBlend = Clamp(m.Visual?.CameraLightBlend ?? 0.65f, 0f, 1f),
            LegHeightScale = Clamp(m.Visual?.LegHeightScale ?? 1.0f, 0.78f, 1.10f),
            ArmIdleSpreadOffsetDeg = Clamp(m.Visual?.ArmIdleSpreadOffsetDeg ?? 0f, -14f, 14f),
            ExpressionBackend = m.Expressions?.Backend ?? "vrm_expression",
        };

        if (m.Visual?.HeadScale != null && m.Visual.HeadScale.Length == 3)
        {
            adapt.HeadScale = new float[]
            {
                Clamp(m.Visual.HeadScale[0], 0.85f, 1.45f),
                Clamp(m.Visual.HeadScale[1], 0.85f, 1.55f),
                Clamp(m.Visual.HeadScale[2], 0.85f, 1.45f),
            };
        }

        if (m.Expressions?.Slots != null)
        {
            foreach (var kv in m.Expressions.Slots)
                adapt.ExpressionSlots[kv.Key] = kv.Value;
        }

        if (!string.IsNullOrWhiteSpace(m.Model?.PhysicsSpecPath) && !string.IsNullOrWhiteSpace(entry?.PackRootDir))
        {
            string full = Path.GetFullPath(Path.Combine(entry.PackRootDir, m.Model.PhysicsSpecPath));
            adapt.PhysicsSpecFullPath = full;
            adapt.HasExternalPhysicsSpec = File.Exists(full);
        }

        return adapt;
    }

    public string ResolveExpressionTarget(string canonicalSlot)
    {
        if (string.IsNullOrWhiteSpace(canonicalSlot)) return null;
        return ExpressionSlots.TryGetValue(canonicalSlot, out string mapped) ? mapped : null;
    }

    public static List<string> FindMissingCoreBones(IEnumerable<string> availableHumanBoneNames)
    {
        var present = new HashSet<string>(availableHumanBoneNames ?? Array.Empty<string>(), StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (string required in CharacterPackLoader.CoreBones21)
        {
            if (!present.Contains(required)) missing.Add(required);
        }
        return missing;
    }

    private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
}

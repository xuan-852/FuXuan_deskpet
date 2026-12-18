using System;
using System.Collections.Generic;
using Newtonsoft.Json;

/// <summary>
/// External character pack manifest models (Spring North Star System 6, schema v1).
/// Strictly aligned with schemas/character-pack.v1.json and FuXuanVisualProfile safe bounds.
/// </summary>
[Serializable]
public sealed class CharacterPackManifest
{
    [JsonProperty("schemaVersion")] public int SchemaVersion = 1;
    [JsonProperty("packId")] public string PackId = "";
    [JsonProperty("displayName")] public string DisplayName = "";
    [JsonProperty("englishName")] public string EnglishName = "";
    [JsonProperty("packVersion")] public string PackVersion = "0.1.0";
    [JsonProperty("sourceWork")] public string SourceWork = "";
    [JsonProperty("author")] public string Author = "";
    [JsonProperty("license")] public CharacterLicenseConfig License = new CharacterLicenseConfig();
    [JsonProperty("model")] public CharacterModelConfig Model = new CharacterModelConfig();
    [JsonProperty("visual")] public CharacterVisualConfig Visual = new CharacterVisualConfig();
    [JsonProperty("expressions")] public CharacterExpressionsConfig Expressions = new CharacterExpressionsConfig();
    [JsonProperty("persona")] public CharacterPersonaConfig Persona = new CharacterPersonaConfig();
    [JsonProperty("memory")] public CharacterMemoryConfig Memory = new CharacterMemoryConfig();
    [JsonProperty("capabilities")] public CharacterCapabilitiesConfig Capabilities = new CharacterCapabilitiesConfig();
}

[Serializable]
public sealed class CharacterLicenseConfig
{
    [JsonProperty("spdx")] public string Spdx = "USER-SUPPLIED-LOCAL-ONLY";
    [JsonProperty("redistributionAllowed")] public bool RedistributionAllowed;
    [JsonProperty("modelProvenance")] public string ModelProvenance = "template_placeholder";
    [JsonProperty("noEmbeddedThirdPartyModel")] public bool NoEmbeddedThirdPartyModel = true;
    [JsonProperty("notes")] public string Notes = "";
}

[Serializable]
public sealed class CharacterModelConfig
{
    [JsonProperty("format")] public string Format = "vrm1";
    [JsonProperty("assetlessTemplate")] public bool AssetlessTemplate = true;
    [JsonProperty("relativePath")] public string RelativePath = "";
    [JsonProperty("sha256")] public string Sha256;
    [JsonProperty("maxSizeMb")] public float MaxSizeMb = 80f;
    [JsonProperty("physicsSpecPath")] public string PhysicsSpecPath;
    [JsonProperty("heightMeters")] public float HeightMeters = 1.55f;
    [JsonProperty("soleLiftMeters")] public float SoleLiftMeters;
    [JsonProperty("skeleton")] public CharacterSkeletonConfig Skeleton = new CharacterSkeletonConfig();
}

[Serializable]
public sealed class CharacterSkeletonConfig
{
    [JsonProperty("standard")] public string Standard = "humanoid-21-core";
    [JsonProperty("requiredBones")] public List<string> RequiredBones = new List<string>();
    [JsonProperty("optionalFingerBones")] public bool OptionalFingerBones = true;
    [JsonProperty("boneAliases")] public Dictionary<string, string> BoneAliases = new Dictionary<string, string>();
}

[Serializable]
public sealed class CharacterVisualConfig
{
    [JsonProperty("modelScale")] public float ModelScale = 1.0f;
    [JsonProperty("verticalOffset")] public float VerticalOffset;
    [JsonProperty("cameraFov")] public float CameraFov = 18.0f;
    [JsonProperty("msaaLevel")] public int MsaaLevel = 4;
    [JsonProperty("outlineWidthScale")] public float OutlineWidthScale = 1.0f;
    [JsonProperty("cameraLightBlend")] public float CameraLightBlend = 0.65f;
    [JsonProperty("headScale")] public float[] HeadScale = new float[] { 1.0f, 1.0f, 1.0f };
    [JsonProperty("legHeightScale")] public float LegHeightScale = 1.0f;
    [JsonProperty("armIdleSpreadOffsetDeg")] public float ArmIdleSpreadOffsetDeg;
    [JsonProperty("theme")] public CharacterThemeConfig Theme = new CharacterThemeConfig();
}

[Serializable]
public sealed class CharacterThemeConfig
{
    [JsonProperty("accentHex")] public string AccentHex = "#8b5cf6";
    [JsonProperty("secondaryHex")] public string SecondaryHex = "#f472b6";
    [JsonProperty("defaultSkinId")] public string DefaultSkinId = "starlight";
    [JsonProperty("avatarPath")] public string AvatarPath;
    [JsonProperty("bubbleBadgeText")] public string BubbleBadgeText = "";
}

[Serializable]
public sealed class CharacterExpressionsConfig
{
    [JsonProperty("backend")] public string Backend = "vrm_expression";
    [JsonProperty("slots")] public Dictionary<string, string> Slots = new Dictionary<string, string>();
}

[Serializable]
public sealed class CharacterPersonaConfig
{
    [JsonProperty("cardVersion")] public string CardVersion = "card_v1";
    [JsonProperty("selfPronoun")] public string SelfPronoun = "我";
    [JsonProperty("userAddress")] public string UserAddress = "你";
    [JsonProperty("corePrompt")] public string CorePrompt = "";
    [JsonProperty("postHistoryPrompt")] public string PostHistoryPrompt = "";
    [JsonProperty("examples")] public List<CharacterDialogueExample> Examples = new List<CharacterDialogueExample>();
    [JsonProperty("lorebook")] public List<CharacterLoreEntry> Lorebook = new List<CharacterLoreEntry>();
    [JsonProperty("safetyBoundary")] public CharacterSafetyBoundary SafetyBoundary = new CharacterSafetyBoundary();
}

[Serializable]
public sealed class CharacterDialogueExample
{
    [JsonProperty("intent")] public string Intent = "general";
    [JsonProperty("user")] public string User = "";
    [JsonProperty("assistant")] public string Assistant = "";
}

[Serializable]
public sealed class CharacterLoreEntry
{
    [JsonProperty("keywords")] public List<string> Keywords = new List<string>();
    [JsonProperty("entry")] public string Entry = "";
}

[Serializable]
public sealed class CharacterSafetyBoundary
{
    [JsonProperty("preserveFactualHonesty")] public bool PreserveFactualHonesty = true;
    [JsonProperty("forbidPromptLeakage")] public bool ForbidPromptLeakage = true;
    [JsonProperty("forbidFabricatedToolClaims")] public bool ForbidFabricatedToolClaims = true;
}

[Serializable]
public sealed class CharacterMemoryConfig
{
    [JsonProperty("namespace")] public string Namespace = "";
    [JsonProperty("rootRelativeDir")] public string RootRelativeDir = "";
    [JsonProperty("schemaMigrationPolicy")] public string SchemaMigrationPolicy = "isolate_by_role_id";
    [JsonProperty("sharedUserFactsOptIn")] public bool SharedUserFactsOptIn;
    [JsonProperty("files")] public CharacterMemoryFilesConfig Files = new CharacterMemoryFilesConfig();
}

[Serializable]
public sealed class CharacterMemoryFilesConfig
{
    [JsonProperty("petMemory")] public string PetMemory = "pet_memory.json";
    [JsonProperty("personality")] public string Personality = "pet_personality.json";
    [JsonProperty("motionMemory")] public string MotionMemory = "motion_memory.json";
    [JsonProperty("activityLog")] public string ActivityLog = "activity_log.jsonl";
}

[Serializable]
public sealed class CharacterCapabilitiesConfig
{
    [JsonProperty("motionCerebellum")] public List<string> MotionCerebellum = new List<string>();
    [JsonProperty("supportsFestivalSkins")] public bool SupportsFestivalSkins = true;
    [JsonProperty("minClientVersion")] public string MinClientVersion = "2.0.0";
}

public sealed class CharacterPackEntry
{
    public string PackId { get; set; } = "";
    public string ManifestPath { get; set; } = "";
    public string PackRootDir { get; set; } = "";
    public bool IsValid { get; set; }
    public bool IsBuiltinFallback { get; set; }
    public CharacterPackManifest Manifest { get; set; }
    public List<string> Errors { get; } = new List<string>();
    public List<string> Warnings { get; } = new List<string>();
}

public sealed class CharacterSwitchEventArgs : EventArgs
{
    public string PreviousPackId { get; set; } = "";
    public string ActivePackId { get; set; } = "";
    public int CharacterEpoch { get; set; }
    public bool UsedFallback { get; set; }
    public string Reason { get; set; } = "";
    public CharacterPackEntry ActiveEntry { get; set; }
}

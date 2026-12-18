using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Pluggable external 3D character model loader contract (System 6 Priority 2).
/// Supports VRM 0.x / 1.0 (GLB header probe + UniVRM drop-in slot) and pre-imported Humanoid FBX/Prefab packs,
/// with deterministic fallback when a runtime package or local binary asset is absent.
/// </summary>
public enum ExternalModelLoadStatus
{
    Loaded = 0,
    AssetlessTemplate = 1,
    MissingAssetFile = 2,
    InvalidBinaryHeader = 3,
    MissingRuntimePackage = 4,
    UnsupportedFormat = 5,
    FallbackToBuiltin = 6,
}

public sealed class ExternalModelLoadResult
{
    public ExternalModelLoadStatus Status { get; set; }
    public string PackId { get; set; } = "";
    public string ResolvedAssetPath { get; set; } = "";
    public string RequiredPackage { get; set; } = "";
    public string Message { get; set; } = "";
    public bool CanUseBuiltinFallback { get; set; } = true;
}

public interface IExternalCharacterModelLoader
{
    string LoaderId { get; }
    bool CanLoad(string modelFormat);
    ExternalModelLoadResult ProbeAndPrepare(CharacterPackEntry entry);
}

/// <summary>
/// Validates GLB/VRM binary magic ("glTF", version 2) without requiring UniVRM at compile time.
/// When UniVRM (com.vrmc.univrm) is added to Packages/manifest.json, a concrete Vrm10Loader can
/// replace or wrap this adapter with zero changes to callers.
/// </summary>
public sealed class VrmModelLoaderAdapter : IExternalCharacterModelLoader
{
    public const uint GlbMagic = 0x46546C67; // "glTF" little-endian
    public const string UniVrmPackageId = "com.vrmc.univrm";

    public string LoaderId => "vrm-runtime-adapter";

    public bool CanLoad(string modelFormat) =>
        string.Equals(modelFormat, "vrm1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(modelFormat, "vrm0", StringComparison.OrdinalIgnoreCase);

    public ExternalModelLoadResult ProbeAndPrepare(CharacterPackEntry entry)
    {
        if (entry?.Manifest?.Model == null)
        {
            return new ExternalModelLoadResult
            {
                Status = ExternalModelLoadStatus.FallbackToBuiltin,
                Message = "Missing character manifest or model config.",
            };
        }

        string packId = entry.PackId;
        CharacterModelConfig model = entry.Manifest.Model;
        if (model.AssetlessTemplate)
        {
            return new ExternalModelLoadResult
            {
                Status = ExternalModelLoadStatus.AssetlessTemplate,
                PackId = packId,
                Message = "Assetless template pack: drop a local legal .vrm and set assetlessTemplate=false.",
            };
        }

        string fullPath = string.IsNullOrWhiteSpace(entry.PackRootDir)
            ? model.RelativePath
            : Path.Combine(entry.PackRootDir, model.RelativePath);

        if (!File.Exists(fullPath))
        {
            return new ExternalModelLoadResult
            {
                Status = ExternalModelLoadStatus.MissingAssetFile,
                PackId = packId,
                ResolvedAssetPath = fullPath,
                Message = "VRM asset file not found: " + model.RelativePath,
            };
        }

        if (!TryValidateGlbHeader(fullPath, out string headerErr))
        {
            return new ExternalModelLoadResult
            {
                Status = ExternalModelLoadStatus.InvalidBinaryHeader,
                PackId = packId,
                ResolvedAssetPath = fullPath,
                Message = headerErr,
            };
        }

        return new ExternalModelLoadResult
        {
            Status = ExternalModelLoadStatus.MissingRuntimePackage,
            PackId = packId,
            ResolvedAssetPath = fullPath,
            RequiredPackage = UniVrmPackageId,
            Message = "Valid GLB/VRM header verified; install UniVRM (com.vrmc.univrm) for live runtime VRM mesh instantiation.",
        };
    }

    public static bool TryValidateGlbHeader(string filePath, out string error)
    {
        error = null;
        try
        {
            using (var fs = File.OpenRead(filePath))
            using (var br = new BinaryReader(fs))
            {
                if (fs.Length < 12)
                {
                    error = "VRM/GLB file too small (< 12 bytes).";
                    return false;
                }
                uint magic = br.ReadUInt32();
                uint version = br.ReadUInt32();
                uint length = br.ReadUInt32();
                if (magic != GlbMagic)
                {
                    error = $"Invalid GLB/VRM magic 0x{magic:X8} (expected 0x{GlbMagic:X8} 'glTF').";
                    return false;
                }
                if (version != 2)
                {
                    error = $"Unsupported GLB version {version} (expected 2).";
                    return false;
                }
                if (length < 12)
                {
                    error = "Corrupted GLB header length.";
                    return false;
                }
                return true;
            }
        }
        catch (Exception ex)
        {
            error = "Failed reading GLB header: " + ex.Message;
            return false;
        }
    }
}

/// <summary>
/// Loader adapter for pre-imported Humanoid FBX / PMX packs (compatible with existing FuXuanOfficialImporter pipeline).
/// </summary>
public sealed class HumanoidPrefabLoaderAdapter : IExternalCharacterModelLoader
{
    public string LoaderId => "humanoid-prefab-adapter";

    public bool CanLoad(string modelFormat) =>
        string.Equals(modelFormat, "fbx_humanoid", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(modelFormat, "pmx_imported", StringComparison.OrdinalIgnoreCase);

    public ExternalModelLoadResult ProbeAndPrepare(CharacterPackEntry entry)
    {
        if (entry?.Manifest?.Model == null)
        {
            return new ExternalModelLoadResult
            {
                Status = ExternalModelLoadStatus.FallbackToBuiltin,
                Message = "Missing manifest.",
            };
        }
        if (entry.Manifest.Model.AssetlessTemplate)
        {
            return new ExternalModelLoadResult
            {
                Status = ExternalModelLoadStatus.AssetlessTemplate,
                PackId = entry.PackId,
                Message = "Template uses built-in Humanoid prefab fallback.",
            };
        }
        string fullPath = string.IsNullOrWhiteSpace(entry.PackRootDir)
            ? entry.Manifest.Model.RelativePath
            : Path.Combine(entry.PackRootDir, entry.Manifest.Model.RelativePath);
        if (!File.Exists(fullPath))
        {
            return new ExternalModelLoadResult
            {
                Status = ExternalModelLoadStatus.MissingAssetFile,
                PackId = entry.PackId,
                ResolvedAssetPath = fullPath,
                Message = "Humanoid model file missing: " + entry.Manifest.Model.RelativePath,
            };
        }
        return new ExternalModelLoadResult
        {
            Status = ExternalModelLoadStatus.Loaded,
            PackId = entry.PackId,
            ResolvedAssetPath = fullPath,
            Message = "Humanoid model asset verified and ready for rig binding.",
        };
    }
}

public sealed class ExternalCharacterModelRegistry
{
    private readonly List<IExternalCharacterModelLoader> _loaders = new List<IExternalCharacterModelLoader>();

    public ExternalCharacterModelRegistry()
    {
        _loaders.Add(new VrmModelLoaderAdapter());
        _loaders.Add(new HumanoidPrefabLoaderAdapter());
    }

    public void RegisterLoader(IExternalCharacterModelLoader loader)
    {
        if (loader != null) _loaders.Insert(0, loader);
    }

    public ExternalModelLoadResult ResolveModel(CharacterPackEntry entry)
    {
        if (entry == null || !entry.IsValid || entry.Manifest?.Model == null)
        {
            return new ExternalModelLoadResult
            {
                Status = ExternalModelLoadStatus.FallbackToBuiltin,
                PackId = CharacterPackLoader.DefaultPackId,
                Message = "Invalid or missing pack; falling back to built-in FuXuan model.",
            };
        }

        string fmt = entry.Manifest.Model.Format ?? "";
        foreach (IExternalCharacterModelLoader loader in _loaders)
        {
            if (loader.CanLoad(fmt))
                return loader.ProbeAndPrepare(entry);
        }

        return new ExternalModelLoadResult
        {
            Status = ExternalModelLoadStatus.UnsupportedFormat,
            PackId = entry.PackId,
            Message = "No registered model loader for format: " + fmt,
        };
    }
}

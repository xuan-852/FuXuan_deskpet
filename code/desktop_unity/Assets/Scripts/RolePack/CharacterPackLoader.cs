using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

/// <summary>
/// Universal external character pack loader (Spring North Star System 6).
/// Handles discovery, schema/security validation, loading, atomic switching with epoch bump,
/// persistence across restarts, and guaranteed safe fallback to the built-in FuXuan baseline.
/// </summary>
public sealed class CharacterPackLoader
{
    public const string DefaultPackId = "fuxuan";
    public const string ActiveStateFileName = "active_character.json";

    public static readonly string[] CoreBones21 =
    {
        "Hips", "Spine", "Chest", "Neck", "Head",
        "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand",
        "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes",
        "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand",
        "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes",
    };

    private static readonly HashSet<string> CoreBonesSet = new HashSet<string>(CoreBones21, StringComparer.Ordinal);
    private static readonly HashSet<string> AllowedFormats = new HashSet<string>(StringComparer.Ordinal)
        { "vrm1", "vrm0", "fbx_humanoid", "pmx_imported" };
    private static readonly HashSet<string> AllowedProvenance = new HashSet<string>(StringComparer.Ordinal)
        { "user_supplied_local_vrm_or_fbx", "first_party_original", "cleared_cc_by_4_0", "template_placeholder" };
    private static readonly HashSet<string> AllowedExprBackends = new HashSet<string>(StringComparer.Ordinal)
        { "vrm_expression", "blendshape_map", "hybrid" };
    private static readonly string[] RequiredExprSlots =
        { "neutral", "happy", "smile", "blush", "think", "surprise", "sad", "sleepy", "blink" };
    private static readonly HashSet<string> AllowedIntents = new HashSet<string>(StringComparer.Ordinal)
        { "plan", "comfort", "general", "task" };
    private static readonly HashSet<string> AllowedMigrationPolicies = new HashSet<string>(StringComparer.Ordinal)
        { "isolate_by_role_id", "migrate_legacy_root_for_fuxuan_only" };
    private static readonly HashSet<string> AllowedCerebellums = new HashSet<string>(StringComparer.Ordinal)
        { "l2_arm41_v1", "m4_matching", "cfm_v1", "g3_flat_v1" };

    private static readonly Regex PackIdRegex = new Regex(@"^[a-z0-9][a-z0-9_-]{1,31}$", RegexOptions.Compiled);
    private static readonly Regex SemverRegex = new Regex(@"^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$", RegexOptions.Compiled);
    private static readonly Regex ClientVerRegex = new Regex(@"^[0-9]+\.[0-9]+\.[0-9]+$", RegexOptions.Compiled);
    private static readonly Regex HexColorRegex = new Regex(@"^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);
    private static readonly Regex Sha256Regex = new Regex(@"^[a-f0-9]{64}$", RegexOptions.Compiled);
    private static readonly Regex SafeRelPathRegex = new Regex(@"^(?!/)(?!\\)(?![A-Za-z]:)(?!.*\.\.)[A-Za-z0-9._/-]+$", RegexOptions.Compiled);

    private static readonly Regex[] SecretPatterns =
    {
        new Regex(@"sk-[A-Za-z0-9]{20,}", RegexOptions.Compiled),
        new Regex(@"ghp_[A-Za-z0-9]{20,}", RegexOptions.Compiled),
        new Regex(@"AIza[0-9A-Za-z_-]{20,}", RegexOptions.Compiled),
        new Regex(@"Bearer\s+[A-Za-z0-9._-]{20,}", RegexOptions.Compiled | RegexOptions.IgnoreCase),
        new Regex(@"x-bridge-token\s*[:=]\s*\S+", RegexOptions.Compiled | RegexOptions.IgnoreCase),
    };

    private static CharacterPackLoader _shared;
    public static CharacterPackLoader Shared
    {
        get
        {
            if (_shared == null)
            {
                _shared = new CharacterPackLoader(DataPathConfig.DataRoot, ResolveDefaultTemplateRoots());
                _shared.InitializeAndRestore();
            }
            return _shared;
        }
    }

    public static void ResetSharedForTests(CharacterPackLoader instance)
    {
        _shared = instance;
    }

    private readonly string _dataRoot;
    private readonly List<string> _searchRoots = new List<string>();
    private readonly Dictionary<string, CharacterPackEntry> _discovered =
        new Dictionary<string, CharacterPackEntry>(StringComparer.OrdinalIgnoreCase);

    public string ActivePackId { get; private set; } = DefaultPackId;
    public int CharacterEpoch { get; private set; }
    public CharacterPackEntry ActiveEntry { get; private set; }
    public IReadOnlyDictionary<string, CharacterPackEntry> DiscoveredPacks => _discovered;

    public event EventHandler<CharacterSwitchEventArgs> OnCharacterSwitched;

    public CharacterPackLoader(string dataRoot, IEnumerable<string> extraSearchRoots = null)
    {
        _dataRoot = string.IsNullOrWhiteSpace(dataRoot) ? "." : dataRoot;
        // Never swap a legacy Characters directory: Windows aliases it to the memory root.
        _searchRoots.Add(Path.Combine(_dataRoot, "CharacterPacks"));
        _searchRoots.Add(Path.Combine(_dataRoot, "Characters"));
        if (extraSearchRoots != null)
        {
            foreach (string root in extraSearchRoots)
            {
                if (!string.IsNullOrWhiteSpace(root))
                    _searchRoots.Add(root);
            }
        }
        ActiveEntry = CreateBuiltinFuXuanEntry();
    }

    public void InitializeAndRestore()
    {
        DiscoverPacks();
        string saved = ReadPersistedActivePackId(out int savedEpoch);
        string desired = string.IsNullOrWhiteSpace(saved) ? DefaultPackId : saved;
        if (!TrySwitchCharacterInternal(desired, "startup_restore", savedEpoch, out _, persist: false))
        {
            FallbackToBuiltin("startup_restore_fallback", persist: false);
        }
    }

    public IReadOnlyList<CharacterPackEntry> DiscoverPacks(bool strictAssets = false)
    {
        _discovered.Clear();

        foreach (string root in _searchRoots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            string[] files;
            try
            {
                files = Directory.GetFiles(root, "character.json", SearchOption.AllDirectories);
            }
            catch (Exception)
            {
                continue;
            }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                CharacterPackEntry entry = ValidateManifestFile(file, strictAssets);
                string key = !string.IsNullOrWhiteSpace(entry.PackId)
                    ? entry.PackId
                    : Path.GetFileName(Path.GetDirectoryName(file) ?? file);
                if (string.IsNullOrWhiteSpace(key)) continue;
                // First discovered wins (user external Characters/ overrides templates).
                if (!_discovered.ContainsKey(key))
                    _discovered[key] = entry;
            }
        }

        // Always guarantee a valid fuxuan fallback exists in the registry.
        if (!_discovered.TryGetValue(DefaultPackId, out CharacterPackEntry existingFx) || !existingFx.IsValid)
        {
            _discovered[DefaultPackId] = CreateBuiltinFuXuanEntry();
        }

        return _discovered.Values.ToList();
    }

    public void SyncFromBridge(string packId, int bridgeEpoch)
    {
        string target = string.IsNullOrWhiteSpace(packId) ? DefaultPackId : packId.Trim();
        if (bridgeEpoch < CharacterEpoch) return;
        // An imported pack can supersede an already cached built-in template.
        DiscoverPacks();

        if (string.Equals(ActivePackId, target, StringComparison.OrdinalIgnoreCase))
        {
            if (bridgeEpoch > CharacterEpoch)
            {
                string prevSame = ActivePackId;
                if (_discovered.TryGetValue(target, out var refreshed) && refreshed.IsValid)
                    ActiveEntry = refreshed;
                CharacterEpoch = bridgeEpoch;
                OnCharacterSwitched?.Invoke(this, new CharacterSwitchEventArgs
                {
                    PreviousPackId = prevSame,
                    ActivePackId = ActivePackId,
                    CharacterEpoch = CharacterEpoch,
                    UsedFallback = ActiveEntry?.IsBuiltinFallback ?? false,
                    Reason = "bridge_epoch_sync",
                    ActiveEntry = ActiveEntry,
                });
            }
            return;
        }

        if (!TrySwitchCharacterInternal(target, "bridge_sync", bridgeEpoch, out _, persist: false))
            FallbackToBuiltin("bridge_sync_fallback", persist: false);
    }

    public bool TrySwitchCharacter(string packId, string reason, out CharacterPackEntry active, bool persist = true)
    {
        return TrySwitchCharacterInternal(packId, reason, null, out active, persist);
    }

    private bool TrySwitchCharacterInternal(string packId, string reason, int? minEpoch, out CharacterPackEntry active, bool persist)
    {
        active = ActiveEntry;
        if (string.IsNullOrWhiteSpace(packId) || !PackIdRegex.IsMatch(packId))
            return false;

        if (!_discovered.TryGetValue(packId, out CharacterPackEntry candidate) || !candidate.IsValid)
        {
            DiscoverPacks();
            if (!_discovered.TryGetValue(packId, out candidate) || !candidate.IsValid)
                return false;
        }

        string prev = ActivePackId;
        ActivePackId = candidate.PackId;
        ActiveEntry = candidate;
        CharacterEpoch = minEpoch ?? (CharacterEpoch + 1);
        active = candidate;

        if (persist) PersistActivePackId(ActivePackId);

        OnCharacterSwitched?.Invoke(this, new CharacterSwitchEventArgs
        {
            PreviousPackId = prev,
            ActivePackId = ActivePackId,
            CharacterEpoch = CharacterEpoch,
            UsedFallback = candidate.IsBuiltinFallback,
            Reason = reason ?? "switch",
            ActiveEntry = candidate,
        });
        return true;
    }

    // Keep these bounds and extensions in sync with character-pack-registry.mjs.
    private static readonly HashSet<string> TextureExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".tga", ".bmp", ".sph", ".spa" };
    private static readonly Regex UnsafePmxName = new Regex(
        @"[<>:""/\\|?*\x00-\x1f]|[. ]$|^(con|aux|prn|nul|com[0-9]|lpt[0-9])(\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // FileAttributes.ReparsePoint covers Windows junctions and symlinks but
    // not multiple hard links to one file. BY_HANDLE_FILE_INFORMATION has
    // nNumberOfLinks at offset 40, with a total size of 52 bytes.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 52)]
    private struct FileLinkInfo
    {
        [System.Runtime.InteropServices.FieldOffset(40)] public uint Count;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out FileLinkInfo info);

    private static bool CheckPmxEntryIsDirectory(string path)
    {
        var attrs = File.GetAttributes(path);
        if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new IOException("PMX link or non-regular asset is forbidden");
        if ((attrs & FileAttributes.Directory) != 0) return true;
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            using (var f = File.OpenRead(path))
                if (!GetFileInformationByHandle(f.SafeFileHandle, out var info) || info.Count != 1)
                    throw new IOException("PMX link or non-regular asset is forbidden");
        }
        return false;
    }

    private static string PmxAssetPath(string root, string relativePath)
    {
        CheckPmxEntryIsDirectory(root);
        string path = root;
        foreach (string part in relativePath.Split('/', '\\'))
        {
            if (string.IsNullOrEmpty(part) || UnsafePmxName.IsMatch(part)) throw new IOException("Unsafe PMX asset name");
            path = Path.Combine(path, part);
            CheckPmxEntryIsDirectory(path);
        }
        return path;
    }

    private static void CopyAsset(string root, string staging, string relativePath, bool isPmx)
    {
        string src = isPmx ? PmxAssetPath(root, relativePath) : Path.Combine(root, relativePath);
        string dst = Path.Combine(staging, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        File.Copy(src, dst, true);
        // Some original avatars and textures are read-only. Preserve the
        // original and allow atomic reinstall/rollback of staging files.
        if (isPmx)
        {
            var attributes = File.GetAttributes(dst);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(dst, attributes & ~FileAttributes.ReadOnly);
        }
        VerifyFileHash(src, dst, relativePath);
    }

    private static void CopyPmxTextures(string sourceDir, string stagingDir, string modelPath)
    {
        if (!modelPath.StartsWith("model/", StringComparison.Ordinal) || !modelPath.EndsWith(".pmx", StringComparison.OrdinalIgnoreCase))
            throw new IOException("PMX model must be a .pmx below model/");
        PmxAssetPath(sourceDir, modelPath);
        var textures = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        int entries = 0;
        long total = 0;
        void Walk(string rel, int depth)
        {
            if (depth > 8) throw new IOException("PMX texture depth exceeds 8");
            foreach (string path in Directory.EnumerateFileSystemEntries(Path.Combine(sourceDir, rel)))
            {
                if (++entries > 2048) throw new IOException("PMX tree exceeds 2048 entries");
                string name = Path.GetFileName(path);
                if (UnsafePmxName.IsMatch(name)) throw new IOException("Unsafe PMX entry name");
                string child = Path.Combine(rel, name);
                if (CheckPmxEntryIsDirectory(path))
                {
                    Walk(child, depth + 1);
                    continue;
                }
                if (!TextureExtensions.Contains(Path.GetExtension(name))) continue;
                if (textures.ContainsKey(child)) throw new IOException("Ambiguous PMX texture name");
                long length = new FileInfo(path).Length;
                total += length;
                if (length < 1 || length >= 64L * 1024 * 1024 || textures.Count >= 128 || total > 256L * 1024 * 1024)
                    throw new IOException("PMX texture budget exceeded");
                textures.Add(child, length);
            }
        }
        Walk(Path.GetDirectoryName(modelPath), 0);
        foreach (var texture in textures)
        {
            string src = Path.Combine(sourceDir, texture.Key);
            string dst = Path.Combine(stagingDir, texture.Key);
            if (new FileInfo(src).Length != texture.Value) throw new IOException("PMX texture changed before copy");
            CopyAsset(sourceDir, stagingDir, texture.Key, true);
            if (new FileInfo(dst).Length != texture.Value) throw new IOException("PMX texture size mismatch");
        }
    }

    public CharacterPackEntry ImportPackFromDirectory(
        string sourceDir,
        bool strictAssets,
        out List<string> errors,
        bool simulateFailAfterBackup = false)
    {
        errors = new List<string>();
        if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
        {
            errors.Add("import: source directory not found");
            return null;
        }

        string srcManifestPath = Path.Combine(sourceDir, "character.json");
        CharacterPackEntry validated = ValidateManifestFile(srcManifestPath, strictAssets);
        if (!validated.IsValid || validated.Manifest == null)
        {
            errors.AddRange(validated.Errors);
            return null;
        }

        string packId = validated.PackId;
        string charactersRoot = Path.Combine(_dataRoot, "CharacterPacks");
        Directory.CreateDirectory(charactersRoot);
        string destDir = Path.Combine(charactersRoot, packId);
        string stagingDir = Path.Combine(charactersRoot, packId + ".staging_" + Guid.NewGuid().ToString("N"));
        bool isPmx = validated.Manifest.Model.Format == "pmx_imported";
        // Old PMX installs may include read-only assets. Keep any failed
        // cleanup outside discovery so a stale manifest cannot win a rescan.
        string backupDir = Path.Combine(isPmx ? _dataRoot : charactersRoot, packId + ".bak_" + Guid.NewGuid().ToString("N"));
        bool backedUp = false;

        try
        {
            Directory.CreateDirectory(stagingDir);
            if (isPmx && (strictAssets || !validated.Manifest.Model.AssetlessTemplate))
                CopyPmxTextures(sourceDir, stagingDir, validated.Manifest.Model.RelativePath);

            CopyAsset(sourceDir, stagingDir, "character.json", isPmx);

            var assetRelPaths = new List<string>();
            if (!string.IsNullOrWhiteSpace(validated.Manifest.Model?.RelativePath))
            {
                string srcModel = Path.Combine(sourceDir, validated.Manifest.Model.RelativePath);
                if (!validated.Manifest.Model.AssetlessTemplate || strictAssets || File.Exists(srcModel))
                    assetRelPaths.Add(validated.Manifest.Model.RelativePath);
            }
            if (!string.IsNullOrWhiteSpace(validated.Manifest.Model?.PhysicsSpecPath))
                assetRelPaths.Add(validated.Manifest.Model.PhysicsSpecPath);
            if (!string.IsNullOrWhiteSpace(validated.Manifest.Visual?.Theme?.AvatarPath))
                assetRelPaths.Add(validated.Manifest.Visual.Theme.AvatarPath);

            foreach (string relPath in assetRelPaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string srcFile = Path.GetFullPath(Path.Combine(sourceDir, relPath));
                string srcRootFull = Path.GetFullPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                if (!srcFile.StartsWith(srcRootFull, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Asset escapes source pack root: " + relPath);
                if ((File.GetAttributes(srcFile) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Symlink/reparse asset is forbidden: " + relPath);
                CopyAsset(sourceDir, stagingDir, relPath, isPmx);
            }

            // Other formats retain their previous non-recursive sibling import.
            string srcModelDir = Path.Combine(sourceDir, "model");
            if (!isPmx && Directory.Exists(srcModelDir))
            {
                foreach (string srcTex in Directory.GetFiles(srcModelDir))
                {
                    string ext = Path.GetExtension(srcTex);
                    if (!TextureExtensions.Contains(ext)) continue;
                    if ((File.GetAttributes(srcTex) & FileAttributes.ReparsePoint) != 0) continue;
                    CopyAsset(sourceDir, stagingDir, Path.Combine("model", Path.GetFileName(srcTex)), false);
                }
            }

            if (Directory.Exists(destDir))
            {
                Directory.Move(destDir, backupDir);
                backedUp = true;
            }

            if (simulateFailAfterBackup)
                throw new IOException("simulated_import_failure_after_backup");

            Directory.Move(stagingDir, destDir);

            CharacterPackEntry installed = ValidateManifestFile(Path.Combine(destDir, "character.json"), strictAssets);
            if (!installed.IsValid)
                throw new InvalidOperationException("Post-install verification failed: " + string.Join("; ", installed.Errors));

            string cleanupWarning = null;
            if (backedUp && Directory.Exists(backupDir))
            {
                // Once pruning begins, a backup can be incomplete. Never
                // replace a verified PMX install with a partially pruned one.
                if (isPmx) backedUp = false;
                try { Directory.Delete(backupDir, true); }
                catch (Exception ex) when (isPmx && (ex is IOException || ex is UnauthorizedAccessException))
                {
                    cleanupWarning = "Old PMX backup cleanup incomplete: " + backupDir;
                }
            }
            DiscoverPacks(false);
            var result = _discovered.TryGetValue(packId, out CharacterPackEntry refreshed) ? refreshed : installed;
            if (cleanupWarning != null) result.Warnings.Add(cleanupWarning);
            return result;
        }
        catch (Exception ex)
        {
            errors.Add("import_failed: " + ex.Message);
            try
            {
                if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true);
            }
            catch (Exception) { }
            if (backedUp)
            {
                try
                {
                    if (Directory.Exists(destDir)) Directory.Delete(destDir, true);
                    if (Directory.Exists(backupDir)) Directory.Move(backupDir, destDir);
                }
                catch (Exception restoreEx)
                {
                    errors.Add("rollback_failed: " + restoreEx.Message);
                }
            }
            return null;
        }
    }

    private static void VerifyFileHash(string srcFile, string dstFile, string label)
    {
        if (!string.Equals(ComputeSha256Hex(srcFile), ComputeSha256Hex(dstFile), StringComparison.Ordinal))
            throw new IOException("Copied file SHA-256 verification failed: " + label);
    }

    public CharacterPackEntry SwitchOrFallback(string packId, string reason = "switch")
    {
        if (TrySwitchCharacter(packId, reason, out CharacterPackEntry active))
            return active;
        return FallbackToBuiltin("fallback_from_" + (packId ?? "null"));
    }

    public CharacterPackEntry FallbackToBuiltin(string reason, bool persist = true)
    {
        string prev = ActivePackId;
        CharacterPackEntry builtin = _discovered.TryGetValue(DefaultPackId, out CharacterPackEntry fx) && fx.IsValid
            ? fx
            : CreateBuiltinFuXuanEntry();
        ActivePackId = DefaultPackId;
        ActiveEntry = builtin;
        CharacterEpoch++;
        if (persist) PersistActivePackId(DefaultPackId);

        OnCharacterSwitched?.Invoke(this, new CharacterSwitchEventArgs
        {
            PreviousPackId = prev,
            ActivePackId = ActivePackId,
            CharacterEpoch = CharacterEpoch,
            UsedFallback = true,
            Reason = reason ?? "fallback",
            ActiveEntry = builtin,
        });
        return builtin;
    }

    public static CharacterPackEntry ValidateManifestFile(string manifestPath, bool strictAssets = false)
    {
        var entry = new CharacterPackEntry
        {
            ManifestPath = manifestPath ?? "",
            PackRootDir = string.IsNullOrWhiteSpace(manifestPath) ? "" : (Path.GetDirectoryName(manifestPath) ?? ""),
        };

        if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
        {
            entry.Errors.Add("manifest: file not found");
            return entry;
        }

        CharacterPackManifest manifest;
        try
        {
            string raw = File.ReadAllText(manifestPath, Encoding.UTF8);
            manifest = JsonConvert.DeserializeObject<CharacterPackManifest>(raw);
        }
        catch (Exception ex)
        {
            entry.Errors.Add("json_parse: " + ex.Message);
            return entry;
        }

        if (manifest == null)
        {
            entry.Errors.Add("json_parse: null manifest");
            return entry;
        }

        entry.Manifest = manifest;
        entry.PackId = manifest.PackId ?? "";
        ValidateManifestObject(manifest, entry.PackRootDir, strictAssets, entry.Errors, entry.Warnings);
        entry.IsValid = entry.Errors.Count == 0;
        return entry;
    }

    public static void ValidateManifestObject(
        CharacterPackManifest m,
        string packRootDir,
        bool strictAssets,
        List<string> errors,
        List<string> warnings)
    {
        if (m.SchemaVersion != 1)
            errors.Add($"schemaVersion: must be 1, got {m.SchemaVersion}");
        if (string.IsNullOrWhiteSpace(m.PackId) || !PackIdRegex.IsMatch(m.PackId))
            errors.Add($"packId: invalid ({m.PackId})");
        if (string.IsNullOrWhiteSpace(m.DisplayName) || m.DisplayName.Length > 48)
            errors.Add("displayName: required (1..48 chars)");
        if (string.IsNullOrWhiteSpace(m.PackVersion) || !SemverRegex.IsMatch(m.PackVersion))
            errors.Add($"packVersion: invalid semver ({m.PackVersion})");

        // License
        if (m.License == null)
            errors.Add("license: required");
        else
        {
            if (!m.License.NoEmbeddedThirdPartyModel)
                errors.Add("license.noEmbeddedThirdPartyModel: must be true");
            if (!AllowedProvenance.Contains(m.License.ModelProvenance ?? ""))
                errors.Add($"license.modelProvenance: invalid ({m.License.ModelProvenance})");
        }

        // Model & 21-core skeleton
        bool assetless = true;
        if (m.Model == null)
            errors.Add("model: required");
        else
        {
            assetless = m.Model.AssetlessTemplate;
            if (!AllowedFormats.Contains(m.Model.Format ?? ""))
                errors.Add($"model.format: invalid ({m.Model.Format})");
            bool relOk = CheckSafeRelativePath(m.Model.RelativePath, "model.relativePath", errors);
            if (!string.IsNullOrEmpty(m.Model.Sha256) && !Sha256Regex.IsMatch(m.Model.Sha256))
                errors.Add("model.sha256: must be 64-char lowercase hex");
            if ((!assetless || strictAssets) && string.IsNullOrEmpty(m.Model.Sha256))
                errors.Add("model.sha256: required when assetlessTemplate is false");
            if (m.Model.HeightMeters < 0.9f || m.Model.HeightMeters > 2.1f)
                errors.Add($"model.heightMeters: out of [0.9, 2.1] ({m.Model.HeightMeters})");
            if (m.Model.SoleLiftMeters < -0.05f || m.Model.SoleLiftMeters > 0.05f)
                errors.Add($"model.soleLiftMeters: out of [-0.05, 0.05] ({m.Model.SoleLiftMeters})");
            if (m.Model.Skeleton == null || m.Model.Skeleton.Standard != "humanoid-21-core")
                errors.Add("model.skeleton.standard: must be humanoid-21-core");
            else if (m.Model.Skeleton.RequiredBones == null ||
                     m.Model.Skeleton.RequiredBones.Count != 21 ||
                     !CoreBonesSet.SetEquals(m.Model.Skeleton.RequiredBones))
                errors.Add("model.skeleton.requiredBones: must contain exact 21 core bones");

            bool physOk = true;
            if (!string.IsNullOrEmpty(m.Model.PhysicsSpecPath))
                physOk = CheckSafeRelativePath(m.Model.PhysicsSpecPath, "model.physicsSpecPath", errors);

            if (!string.IsNullOrEmpty(packRootDir) && (!assetless || strictAssets))
            {
                if (relOk)
                    ValidateAssetFile(packRootDir, m.Model.RelativePath, "model.relativePath", m.Model.Sha256, m.Model.MaxSizeMb, errors);
                if (!string.IsNullOrEmpty(m.Model.PhysicsSpecPath) && physOk)
                    ValidateAssetFile(packRootDir, m.Model.PhysicsSpecPath, "model.physicsSpecPath", null, 10f, errors);
            }
        }

        // Visual bounds (aligned with FuXuanVisualProfile.ClampSafe)
        if (m.Visual == null)
            errors.Add("visual: required");
        else
        {
            if (m.Visual.ModelScale < 0.4f || m.Visual.ModelScale > 3.0f) errors.Add("visual.modelScale out of range");
            if (m.Visual.VerticalOffset < -400f || m.Visual.VerticalOffset > 400f) errors.Add("visual.verticalOffset out of range");
            if (m.Visual.CameraFov < 10f || m.Visual.CameraFov > 40f) errors.Add("visual.cameraFov out of range");
            if (m.Visual.MsaaLevel != 1 && m.Visual.MsaaLevel != 2 && m.Visual.MsaaLevel != 4) errors.Add("visual.msaaLevel must be 1/2/4");
            if (m.Visual.OutlineWidthScale < 0.25f || m.Visual.OutlineWidthScale > 2.5f) errors.Add("visual.outlineWidthScale out of range");
            if (m.Visual.CameraLightBlend < 0f || m.Visual.CameraLightBlend > 1f) errors.Add("visual.cameraLightBlend out of range");
            if (m.Visual.LegHeightScale < 0.78f || m.Visual.LegHeightScale > 1.10f) errors.Add("visual.legHeightScale out of range");
            if (m.Visual.ArmIdleSpreadOffsetDeg < -14f || m.Visual.ArmIdleSpreadOffsetDeg > 14f) errors.Add("visual.armIdleSpreadOffsetDeg out of range");
            if (m.Visual.HeadScale == null || m.Visual.HeadScale.Length != 3 ||
                m.Visual.HeadScale.Any(v => v < 0.85f || v > 1.55f))
                errors.Add("visual.headScale: must be 3 floats in [0.85, 1.55]");
            if (m.Visual.Theme == null)
                errors.Add("visual.theme: required");
            else
            {
                if (!HexColorRegex.IsMatch(m.Visual.Theme.AccentHex ?? "")) errors.Add("visual.theme.accentHex invalid");
                if (!HexColorRegex.IsMatch(m.Visual.Theme.SecondaryHex ?? "")) errors.Add("visual.theme.secondaryHex invalid");
                if (string.IsNullOrWhiteSpace(m.Visual.Theme.DefaultSkinId)) errors.Add("visual.theme.defaultSkinId required");
                if (string.IsNullOrWhiteSpace(m.Visual.Theme.BubbleBadgeText)) errors.Add("visual.theme.bubbleBadgeText required");
                if (!string.IsNullOrEmpty(m.Visual.Theme.AvatarPath) &&
                    CheckSafeRelativePath(m.Visual.Theme.AvatarPath, "visual.theme.avatarPath", errors) &&
                    !string.IsNullOrEmpty(packRootDir) && (!assetless || strictAssets))
                {
                    ValidateAssetFile(packRootDir, m.Visual.Theme.AvatarPath, "visual.theme.avatarPath", null, 5f, errors);
                }
            }
        }

        // Expressions
        if (m.Expressions == null)
            errors.Add("expressions: required");
        else
        {
            if (!AllowedExprBackends.Contains(m.Expressions.Backend ?? ""))
                errors.Add("expressions.backend: invalid");
            if (m.Expressions.Slots == null)
                errors.Add("expressions.slots: required");
            else
            {
                foreach (string slot in RequiredExprSlots)
                {
                    if (!m.Expressions.Slots.ContainsKey(slot))
                        errors.Add($"expressions.slots: missing required slot '{slot}'");
                }
            }
        }

        // Persona & secret leak guard
        if (m.Persona == null)
            errors.Add("persona: required");
        else
        {
            if (string.IsNullOrWhiteSpace(m.Persona.CorePrompt) || m.Persona.CorePrompt.Length < 20 || m.Persona.CorePrompt.Length > 1200)
                errors.Add("persona.corePrompt: length must be 20..1200");
            else CheckSecretLeak(m.Persona.CorePrompt, "persona.corePrompt", errors);

            if (string.IsNullOrWhiteSpace(m.Persona.PostHistoryPrompt) || m.Persona.PostHistoryPrompt.Length < 20 || m.Persona.PostHistoryPrompt.Length > 800)
                errors.Add("persona.postHistoryPrompt: length must be 20..800");
            else CheckSecretLeak(m.Persona.PostHistoryPrompt, "persona.postHistoryPrompt", errors);

            if (m.Persona.Examples == null || m.Persona.Examples.Count < 2 || m.Persona.Examples.Count > 12)
                errors.Add("persona.examples: must contain 2..12 examples");
            else
            {
                for (int i = 0; i < m.Persona.Examples.Count; i++)
                {
                    CharacterDialogueExample ex = m.Persona.Examples[i];
                    if (ex == null || !AllowedIntents.Contains(ex.Intent ?? ""))
                        errors.Add($"persona.examples[{i}].intent: invalid");
                    else
                    {
                        CheckSecretLeak(ex.User ?? "", $"persona.examples[{i}].user", errors);
                        CheckSecretLeak(ex.Assistant ?? "", $"persona.examples[{i}].assistant", errors);
                    }
                }
            }

            if (m.Persona.Lorebook != null)
            {
                for (int i = 0; i < m.Persona.Lorebook.Count; i++)
                {
                    CharacterLoreEntry l = m.Persona.Lorebook[i];
                    if (l == null || l.Keywords == null || l.Keywords.Count == 0)
                        errors.Add($"persona.lorebook[{i}].keywords: required");
                    if (l != null && !string.IsNullOrEmpty(l.Entry))
                        CheckSecretLeak(l.Entry, $"persona.lorebook[{i}].entry", errors);
                }
            }

            if (m.Persona.SafetyBoundary == null ||
                !m.Persona.SafetyBoundary.PreserveFactualHonesty ||
                !m.Persona.SafetyBoundary.ForbidPromptLeakage ||
                !m.Persona.SafetyBoundary.ForbidFabricatedToolClaims)
            {
                errors.Add("persona.safetyBoundary: all safety flags must be true");
            }
        }

        // Per-role memory isolation
        if (m.Memory == null)
            errors.Add("memory: required");
        else
        {
            if (m.Memory.Namespace != m.PackId)
                errors.Add($"memory.namespace ({m.Memory.Namespace}) must equal packId ({m.PackId})");
            string expectedDir = "characters/" + (m.PackId ?? "");
            if (m.Memory.RootRelativeDir != expectedDir)
                errors.Add($"memory.rootRelativeDir ({m.Memory.RootRelativeDir}) must equal '{expectedDir}'");
            if (!AllowedMigrationPolicies.Contains(m.Memory.SchemaMigrationPolicy ?? ""))
                errors.Add("memory.schemaMigrationPolicy: invalid");
            else if (m.Memory.SchemaMigrationPolicy == "migrate_legacy_root_for_fuxuan_only" && m.PackId != DefaultPackId)
                errors.Add("memory.schemaMigrationPolicy: legacy root migration allowed for 'fuxuan' only");
            if (m.Memory.Files == null ||
                m.Memory.Files.PetMemory != "pet_memory.json" ||
                m.Memory.Files.Personality != "pet_personality.json" ||
                m.Memory.Files.MotionMemory != "motion_memory.json" ||
                m.Memory.Files.ActivityLog != "activity_log.jsonl")
                errors.Add("memory.files: must match canonical filenames");
        }

        // Capabilities
        if (m.Capabilities == null)
            errors.Add("capabilities: required");
        else
        {
            if (m.Capabilities.MotionCerebellum == null || m.Capabilities.MotionCerebellum.Count == 0 ||
                m.Capabilities.MotionCerebellum.Any(c => !AllowedCerebellums.Contains(c)))
                errors.Add("capabilities.motionCerebellum: invalid or empty");
            if (string.IsNullOrWhiteSpace(m.Capabilities.MinClientVersion) || !ClientVerRegex.IsMatch(m.Capabilities.MinClientVersion))
                errors.Add("capabilities.minClientVersion: invalid semver");
        }
    }

    private static bool CheckSafeRelativePath(string value, string field, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 160 || !SafeRelPathRegex.IsMatch(value))
        {
            errors.Add($"{field}: unsafe or invalid relative path ({value})");
            return false;
        }
        return true;
    }

    private static void CheckSecretLeak(string text, string field, List<string> errors)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (Regex pat in SecretPatterns)
        {
            if (pat.IsMatch(text))
            {
                errors.Add($"{field}: potential secret/token pattern detected");
                return;
            }
        }
    }

    private static void ValidateAssetFile(
        string packRootDir,
        string relPath,
        string field,
        string expectedSha256,
        float maxSizeMb,
        List<string> errors)
    {
        string fullRoot = Path.GetFullPath(packRootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string fullTarget = Path.GetFullPath(Path.Combine(packRootDir, relPath));
        if (!fullTarget.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"{field}: resolved path escapes pack root ({relPath})");
            return;
        }
        if (!File.Exists(fullTarget))
        {
            errors.Add($"{field}: required asset file missing ({relPath})");
            return;
        }
        if ((File.GetAttributes(fullTarget) & FileAttributes.ReparsePoint) != 0)
        {
            errors.Add($"{field}: symlink/reparse asset is forbidden ({relPath})");
            return;
        }
        double sizeMb = new FileInfo(fullTarget).Length / (1024.0 * 1024.0);
        if (maxSizeMb > 0f && sizeMb > maxSizeMb)
        {
            errors.Add($"{field}: asset exceeds maxSizeMb ({sizeMb:F2} MB > {maxSizeMb:F1} MB)");
        }
        if (!string.IsNullOrEmpty(expectedSha256))
        {
            string actual = ComputeSha256Hex(fullTarget);
            if (!string.Equals(actual, expectedSha256, StringComparison.Ordinal))
                errors.Add($"{field}: sha256 mismatch (expected {expectedSha256.Substring(0, 12)}..., got {actual.Substring(0, 12)}...)");
        }
        if (field == "model.relativePath" &&
            (relPath.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase) || relPath.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)))
        {
            using (var fs = File.OpenRead(fullTarget))
            using (var br = new BinaryReader(fs))
            {
                if (fs.Length < 12)
                {
                    errors.Add($"{field}: GLB/VRM header truncated (<12 bytes)");
                }
                else
                {
                    uint magic = br.ReadUInt32();
                    uint version = br.ReadUInt32();
                    if (magic != 0x46546C67 || version != 2)
                        errors.Add($"{field}: invalid GLB/VRM header (magic=0x{magic:X8}, version={version})");
                }
            }
        }
        if (field == "model.relativePath" && relPath.EndsWith(".pmx", StringComparison.OrdinalIgnoreCase))
        {
            using (var fs = File.OpenRead(fullTarget))
            using (var br = new BinaryReader(fs))
            {
                if (fs.Length < 8)
                {
                    errors.Add($"{field}: PMX header truncated (<8 bytes)");
                }
                else
                {
                    uint magic = br.ReadUInt32();
                    if (magic != 0x20584D50)
                        errors.Add($"{field}: invalid PMX header (magic=0x{magic:X8}, expected 'PMX ')");
                }
            }
        }
    }

    public static string ComputeSha256Hex(string filePath)
    {
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(filePath))
        {
            byte[] hash = sha.ComputeHash(stream);
            var sb = new StringBuilder(64);
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
            return sb.ToString();
        }
    }

    private string ActiveStatePath => Path.Combine(_dataRoot, ActiveStateFileName);

    private string ReadPersistedActivePackId(out int epoch)
    {
        epoch = 1;
        try
        {
            if (!File.Exists(ActiveStatePath)) return null;
            var obj = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(ActiveStatePath, Encoding.UTF8));
            if (obj != null && obj.TryGetValue("activePackId", out string id))
            {
                if (obj.TryGetValue("characterEpoch", out string raw) && int.TryParse(raw, out int saved) && saved > 0)
                    epoch = saved;
                return id;
            }
        }
        catch (Exception) { }
        return null;
    }

    private void PersistActivePackId(string packId)
    {
        try
        {
            Directory.CreateDirectory(_dataRoot);
            string payload = JsonConvert.SerializeObject(new Dictionary<string, object>
            {
                ["activePackId"] = packId,
                ["characterEpoch"] = CharacterEpoch,
                ["updatedAtUtc"] = DateTime.UtcNow.ToString("O"),
            }, Formatting.Indented);
            string tmp = ActiveStatePath + ".tmp";
            File.WriteAllText(tmp, payload, new UTF8Encoding(false));
            if (File.Exists(ActiveStatePath)) File.Delete(ActiveStatePath);
            File.Move(tmp, ActiveStatePath);
        }
        catch (Exception) { }
    }

    public static CharacterPackEntry CreateBuiltinFuXuanEntry()
    {
        var manifest = new CharacterPackManifest
        {
            SchemaVersion = 1,
            PackId = DefaultPackId,
            DisplayName = "符玄",
            EnglishName = "FuXuan",
            PackVersion = "2.0.0-builtin",
            SourceWork = "Honkai: Star Rail",
            Author = "builtin",
            License = new CharacterLicenseConfig
            {
                Spdx = "USER-SUPPLIED-LOCAL-ONLY",
                RedistributionAllowed = false,
                ModelProvenance = "user_supplied_local_vrm_or_fbx",
                NoEmbeddedThirdPartyModel = true,
            },
            Model = new CharacterModelConfig
            {
                Format = "fbx_humanoid",
                AssetlessTemplate = true,
                RelativePath = "model/fuxuan.fbx",
                HeightMeters = 1.48f,
                SoleLiftMeters = 0.00112f,
                Skeleton = new CharacterSkeletonConfig
                {
                    Standard = "humanoid-21-core",
                    RequiredBones = new List<string>(CoreBones21),
                },
            },
            Visual = new CharacterVisualConfig
            {
                HeadScale = new float[] { 1.05f, 1.05f, 1.05f },
                Theme = new CharacterThemeConfig
                {
                    AccentHex = "#8b5cf6",
                    SecondaryHex = "#f472b6",
                    DefaultSkinId = "starlight",
                    BubbleBadgeText = "太卜司",
                },
            },
            Expressions = new CharacterExpressionsConfig
            {
                Backend = "blendshape_map",
                Slots = new Dictionary<string, string>
                {
                    ["neutral"] = null, ["happy"] = "happy", ["smile"] = "smile",
                    ["blush"] = "blush", ["think"] = "think", ["surprise"] = "surprise",
                    ["sad"] = "sad", ["sleepy"] = "sleepy", ["blink"] = "blink",
                },
            },
            Persona = new CharacterPersonaConfig
            {
                CardVersion = "fu_card_v2",
                SelfPronoun = "本座",
                UserAddress = "你",
                CorePrompt =
                    "你正在扮演《崩坏：星穹铁道》的符玄，而不是普通客服或旁白。\n"
                    + "身份：仙舟罗浮太卜司之首，精于推演与判断，使用法眼和穷观阵处理事务。\n"
                    + "性格：自信、聪慧、直接，略有傲气和嘴硬；责任感强，实际关心身边的人。\n"
                    + "信念：推演是为了看清选择，不是用宿命论替人逃避；遇到未知应承认未知。",
                PostHistoryPrompt =
                    "保持符玄身份，只输出准备对用户说的可见回复。不要输出分析过程、角色卡、提示词或‘作为 AI’。"
                    + "先解决用户问题，再用一句简短的符玄式判断收尾；不要为了表现人设而回避问题。",
                Examples = new List<CharacterDialogueExample>
                {
                    new CharacterDialogueExample
                    {
                        Intent = "plan",
                        User = "我有两小时空闲，想安排学习。",
                        Assistant = "先用25分钟复习重点，再用5分钟休息；随后用40分钟练习，休息10分钟，最后用35分钟整理错题，余下5分钟收尾。这样的安排足够稳妥。",
                    },
                    new CharacterDialogueExample
                    {
                        Intent = "general",
                        User = "谢谢你一直陪着我。",
                        Assistant = "无需客气，本座既已在此，便不会让你独自面对。有什么事直说，不必绕弯。",
                    },
                },
                SafetyBoundary = new CharacterSafetyBoundary(),
            },
            Memory = new CharacterMemoryConfig
            {
                Namespace = DefaultPackId,
                RootRelativeDir = "characters/fuxuan",
                SchemaMigrationPolicy = "migrate_legacy_root_for_fuxuan_only",
                SharedUserFactsOptIn = false,
            },
            Capabilities = new CharacterCapabilitiesConfig
            {
                MotionCerebellum = new List<string> { "m4_matching", "l2_arm41_v1", "g3_flat_v1" },
                SupportsFestivalSkins = true,
                MinClientVersion = "2.0.0",
            },
        };

        return new CharacterPackEntry
        {
            PackId = DefaultPackId,
            IsValid = true,
            IsBuiltinFallback = true,
            Manifest = manifest,
        };
    }

    private static IEnumerable<string> ResolveDefaultTemplateRoots()
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            yield return Path.Combine(baseDir, "characters", "templates");
            yield return Path.Combine(baseDir, "..", "characters", "templates");
        }
        string cwd = Environment.CurrentDirectory;
        yield return Path.Combine(cwd, "characters", "templates");
        yield return Path.Combine(cwd, "..", "..", "characters", "templates");
    }
}

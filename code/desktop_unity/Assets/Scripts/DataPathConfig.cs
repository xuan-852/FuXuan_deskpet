/// <summary>
/// 统一数据存储路径配置（唯一事实源）
/// 所有持久化数据（知识库、忆境、人格、运动记忆、便签、活动日志、日志镜像等）
/// 优先使用安装器写入的 FU_XUAN_DATA；新安装默认存储在当前用户可写目录。
/// 各模块禁止自行硬编码路径，一律从这里取值（AGENTS.md 铁律）。
/// </summary>
public static class DataPathConfig
{
    /// <summary>默认数据根目录。安装器和运行时共享这一事实源。</summary>
    public static string DefaultDataRoot => System.IO.Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
        "FuXuan", "DesktopPetData");

    /// <summary>
    /// 数据根目录。
    /// 既有配置优先；没有配置时扫描旧版 C/D 目录，避免重装产生第二份数据。
    /// 两者都不存在时使用当前用户目录，首次启动再创建。
    /// </summary>
    public static string DataRoot => ResolveDataRoot();

    /// <summary>当前是否存在有效的用户自定义数据目录。</summary>
    public static bool HasConfiguredDataRoot
    {
        get
        {
            var configured = Normalize(System.Environment.GetEnvironmentVariable("FU_XUAN_DATA"));
            return !string.IsNullOrEmpty(configured) &&
                   System.IO.Directory.Exists(configured);
        }
    }

    /// <summary>确保唯一数据根目录存在；失败只返回错误，不阻断桌宠主流程。</summary>
    public static bool EnsureDataRoot(out string error)
    {
        error = null;
        try
        {
            var root = DataRoot;
            if (!System.IO.Directory.Exists(root))
                System.IO.Directory.CreateDirectory(root);
            return true;
        }
        catch (System.Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string ResolveDataRoot()
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        return DailyMotion.Profile;
#else
        var configured = Normalize(System.Environment.GetEnvironmentVariable("FU_XUAN_DATA"));
        if (!string.IsNullOrEmpty(configured) && System.IO.Directory.Exists(configured))
            return configured;

        var legacyC = Normalize(@"C:\DesktopPetData");
        if (System.IO.Directory.Exists(legacyC))
            return legacyC;
        var legacyD = Normalize(@"D:\DesktopPetData");
        if (System.IO.Directory.Exists(legacyD))
            return legacyD;

        return string.IsNullOrEmpty(configured) ? Normalize(DefaultDataRoot) : configured;
#endif
    }

    private static string Normalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var result = value.Trim().Trim('"');
        if (result.Length > 3)
            result = result.TrimEnd('\\', '/');
        return result;
    }

    /// <summary>统一日志目录（崩溃日志 / player_log 镜像）</summary>
    public static string LogsDir => System.IO.Path.Combine(DataRoot, "logs");

    /// <summary>办公文档 / LaTeX 输出目录</summary>
    public static string DocumentsDir => System.IO.Path.Combine(DataRoot, "Documents");

    /// <summary>测试模式标记文件（存在 = IsTestMode）</summary>
    public static string TestModeFile => System.IO.Path.Combine(DataRoot, ".test_mode");

    /// <summary>当前是否运行于隔离测试数据目录。</summary>
    public static bool IsTestMode => System.IO.File.Exists(TestModeFile);

    /// <summary>测试收件箱（终端链路 UI 测试注入）</summary>
    public static string InboxFile => System.IO.Path.Combine(DataRoot, "inbox.txt");

    /// <summary>
    /// 用户界面体验状态（首启引导是否完成等）。
    /// 此文件位于数据目录，安装程序更新只替换程序目录时不会覆盖它。
    /// </summary>
    public static string UserExperienceStateFile => System.IO.Path.Combine(DataRoot, "ui_experience_state.json");

    /// <summary>可原子替换的角色资产，与 Windows 下的 characters 记忆目录分开。</summary>
    public static string CharactersRootDir => System.IO.Path.Combine(DataRoot, "CharacterPacks");

    /// <summary>当前激活角色 ID（默认 fuxuan，与 CharacterPackLoader 保持一致）。</summary>
    public static string ActiveCharacterId =>
        CharacterPackLoader.Shared?.ActivePackId ?? CharacterPackLoader.DefaultPackId;

    /// <summary>指定角色的隔离记忆目录（{DataRoot}/characters/{packId}）。</summary>
    public static string GetCharacterMemoryDir(string packId = null)
    {
        string id = string.IsNullOrWhiteSpace(packId) ? ActiveCharacterId : packId.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(id)) id = CharacterPackLoader.DefaultPackId;
        return System.IO.Path.Combine(DataRoot, "characters", id);
    }

    /// <summary>
    /// 解析分角色持久化文件路径：
    /// - 非 fuxuan 角色严格隔离在 {DataRoot}/characters/{packId}/{fileName}；
    /// - fuxuan 的长期记忆与 Bridge 共用根目录，其余文件兼容旧根目录。
    /// </summary>
    public static string ResolveCharacterDataFile(string fileName, string packId = null, bool forWrite = false)
    {
        string id = string.IsNullOrWhiteSpace(packId) ? ActiveCharacterId : packId.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(id)) id = CharacterPackLoader.DefaultPackId;
        if (id == CharacterPackLoader.DefaultPackId && fileName == "pet_memory.json")
            return System.IO.Path.Combine(DataRoot, fileName);
        string isolatedDir = GetCharacterMemoryDir(id);
        string isolatedPath = System.IO.Path.Combine(isolatedDir, fileName);

        if (forWrite)
        {
            if (!System.IO.Directory.Exists(isolatedDir))
                System.IO.Directory.CreateDirectory(isolatedDir);
            return isolatedPath;
        }

        if (System.IO.File.Exists(isolatedPath))
            return isolatedPath;

        if (string.Equals(id, CharacterPackLoader.DefaultPackId, System.StringComparison.OrdinalIgnoreCase))
        {
            string legacyPath = System.IO.Path.Combine(DataRoot, fileName);
            if (System.IO.File.Exists(legacyPath))
                return legacyPath;
        }

        return isolatedPath;
    }
}

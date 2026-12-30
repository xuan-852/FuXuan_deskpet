using System;
using System.IO;
using UnityEngine;

/// <summary>The installed daily build has its own persistent account. Never inherit another product's store.</summary>
public static class DailyMotion
{
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
    public static bool Enabled => true;
    public static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Motion"));
    public static readonly string Profile = ChooseProfile(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("FU_XUAN_DATA"));

    // Never infer consent to access a Bridge from test mode alone.
    internal static bool ArrivalReview { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Initialize()
    {
        Environment.SetEnvironmentVariable("FU_XUAN_DATA", Profile);
        Directory.CreateDirectory(Profile);
        if (Environment.GetEnvironmentVariable("FX_FIRST_STAR_ARRIVAL") == "1" &&
            Environment.GetEnvironmentVariable("FX_R26_EMPTY") != "1" &&
            Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD") == "1" &&
            Profile.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(Path.Combine(Profile, ".test_mode")) &&
            File.Exists(Path.Combine(Profile, "MANIFEST.json")) &&
            Guid.TryParseExact(Environment.GetEnvironmentVariable("BRIDGE_TOKEN"), "N", out _))
        {
            int port = WebChatLaunch.ResolvePort(true, true, true, Profile,
                Environment.GetEnvironmentVariable("FU_XUAN_PHASE2_TEST_URL"));
            if (port > 0 && port != 18789)
            {
                ArrivalReview = true;
                // Before PreferencesManager.Awake creates an empty file.
                UserExperienceState.Load();
                Debug.Log("[Daily] isolated arrival ready");
            }
        }
        Debug.Log("[Daily] account initialized, local chat and assistant enabled");
    }
#else
    public static bool Enabled => false;
    internal static bool ArrivalReview => false;
    public static string Root => "";
#endif

    public static string ChooseProfile(string local, string requested)
    {
        // An explicitly isolated test process must never fall back to the user account.
        if (!string.IsNullOrWhiteSpace(requested) &&
            requested.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase))
        {
            var dir = new DirectoryInfo(requested);
            if (!dir.FullName.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(dir.FullName, ".test_mode")))
                throw new InvalidDataException("Missing isolated daily profile");
            for (var d=dir;d!=null;d=d.Parent)
                if ((d.Attributes & FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Redirected daily profile");
            return dir.FullName;
        }
        if (string.IsNullOrEmpty(local) || !Path.IsPathRooted(local))
            throw new InvalidDataException("Missing local application data");
        var daily = new DirectoryInfo(Path.Combine(local, "FuXuan", "DailyData"));
        for (var d=daily;d!=null;d=d.Parent)
            if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Redirected daily account");
        return daily.FullName;
    }

    // Session choices, independent of normal animation and application preferences.
    public static int Field { get; private set; }
    public static void SelectField(int index)
    {
        if ((uint)index > 3u) throw new ArgumentOutOfRangeException(nameof(index));
        Field = index;
    }
}

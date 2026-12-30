using System;

// The daily shell is an explicit product choice. Other builds, experiments
// and legacy launchers keep their original behaviour, even in this binary.
public static class R32Daily
{
    public static bool Requested(bool daily, string[] args)
    {
        return daily && args != null && Array.IndexOf(args, "-r32legacy") < 0 &&
            Array.IndexOf(args,"-h42legacy") < 0 && (ProfileRequested(args) ||
            (Array.IndexOf(args, "-r32daily") >= 0 && CompanionBody.Requested(args)));
    }

    internal static bool ProfileRequested(string[] args)
    {
        int n = args == null ? -1 : Array.IndexOf(args,"-fx-profile");
        return n >= 0 && n+1 < args.Length && args[n+1] != "standard" && args[n+1] != "palm";
    }

    public static readonly bool Enabled = Requested(DailyMotion.Enabled, Environment.GetCommandLineArgs());
    public static readonly bool QuietPhrases = Enabled &&
        Environment.GetEnvironmentVariable("FX_R32_LEGACY_PHRASES") != "1";
}

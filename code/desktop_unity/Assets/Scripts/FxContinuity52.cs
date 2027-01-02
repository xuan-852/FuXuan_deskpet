#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

public static class Presentation52
{
    internal static readonly FxPort<bool> RetainWindow = new FxPort<bool>("presentation/retain-actor-window");

    [FxExport("surface.retained52")]
    static FxUnit Install() => FxUnit.Provide("surface.retained52", FxDomain.Startup, RetainWindow, _ => true);

    public static bool Enabled(FxGraph graph) =>
        graph != null && graph.HasPort(RetainWindow) && graph.Read(RetainWindow);

    public static bool Reuse(bool selected, bool character, bool shaped, bool hasWindow,
        bool reset, bool revealing) => selected && character && shaped && hasWindow && !reset && !revealing;
}

// A field has its own inertial state. A late wrist sample conveys no contact,
// impulse, observation credit or authority to advance an activity.
internal sealed partial class R41Bloom
{
    internal bool Inertial52 { get; private set; }

    [FxExport("ink.inertia52")]
    static FxUnit Stars52() => FxUnit.Provide("ink.inertia52", FxDomain.Startup, FxRuntime.Ink41,
        _ => GalleryFactory52(() => Packet47("local")));

    // Prepare47 and Conclude47 dispatch on the target gallery. Keeping this
    // delegate on the gallery preserves its seed, grant, history and room.
    static System.Func<R41Bloom> GalleryFactory52(System.Func<byte[]> local) =>
        new Gallery47(local, Orrery48).NextInertial;

    sealed partial class Gallery47
    {
        internal R41Bloom NextInertial()
        {
            var item = Next();
            item.Inertial52 = true;
            return item;
        }
    }
}

public static class ExhibitClock52
{
    // When a rendered frame spans several integration steps, integrate the
    // remainder without hands. Never catch up across suspend/resume.
    public static bool Coast(R41Swivel rotor, float seconds)
    {
        if (rotor == null) return false;
        rotor.ResetContact();
        if (!(seconds > 0 && seconds <= .25f)) return false;
        int steps = Mathf.CeilToInt(60f * seconds);
        for (int i = 0; i < steps; i++)
            rotor.Advance(seconds / steps, -1, 0, default, default, default, default, false);
        return true;
    }
}
#endif

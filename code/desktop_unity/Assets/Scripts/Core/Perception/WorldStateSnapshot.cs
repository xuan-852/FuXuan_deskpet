using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FuXuanPet.Core.Perception
{
    public readonly struct ForegroundApp
    {
        public readonly string Process, Title, Category;
        public ForegroundApp(string process, string title)
        {
            Process = WorldStateSnapshot.Bound(process, 32);
            Title = WorldStateSnapshot.Bound(title, 96);
            Category = PerceptionPrivacy.Category(Process);
        }
    }

    public readonly struct VisibleDesktopWindow
    {
        public readonly DesktopRect Physical, Stage;
        public VisibleDesktopWindow(DesktopRect physical, DesktopGeometry geometry)
        {
            Physical = physical;
            Stage = geometry.ToStage(physical);
        }
    }

    public sealed class WorldStateSnapshot
    {
        public const int SchemaVersion = 1;
        public const int MaxWindows = 5;
        public const int MaxWireBytes = 500; // Also a conservative 500-token bound for byte-based tokenizers.
        public DateTime TimestampUtc { get; }
        public bool PrivacyProtected { get; }
        public ApertureMode ApertureMode { get; }
        public ForegroundApp? ForegroundApp { get; }
        public IReadOnlyList<VisibleDesktopWindow> VisibleWindows { get; }
        public DesktopRect TaskbarRect { get; }
        public InputRhythm InputRhythm { get; }
        public IReadOnlyList<RadarHotspot> RadarHotspots { get; }
        public string FocusRoiSummary { get; }
        internal DesktopGeometry Geometry { get; }
        internal bool RadarPaused { get; }
        internal IntPtr ForegroundWindow { get; }

        public WorldStateSnapshot(DateTime timestampUtc, bool privacyProtected, ApertureMode mode,
            ForegroundApp? foregroundApp, VisibleDesktopWindow[] windows, DesktopRect taskbar, InputRhythm input,
            RadarHotspot[] hotspots, DesktopGeometry geometry, bool radarPaused, string focusRoiSummary = null,
            IntPtr foregroundWindow = default)
        {
            TimestampUtc = timestampUtc;
            PrivacyProtected = privacyProtected;
            ApertureMode = privacyProtected ? ApertureMode.Companion : mode;
            ForegroundApp = privacyProtected ? null : foregroundApp;
            VisibleWindows = CopyLimit(privacyProtected ? null : windows, MaxWindows);
            TaskbarRect = privacyProtected ? default : taskbar;
            InputRhythm = privacyProtected ? default : input;
            RadarHotspots = CopyLimit(privacyProtected || radarPaused ? null : hotspots, 3);
            Geometry = privacyProtected ? default : geometry;
            RadarPaused = radarPaused || privacyProtected;
            FocusRoiSummary = privacyProtected || string.IsNullOrEmpty(focusRoiSummary) ? null :
                Bound(focusRoiSummary, FocusRoiAuthorization.MaxSummaryLength);
            ForegroundWindow = privacyProtected ? IntPtr.Zero : foregroundWindow;
        }

        private WorldStateSnapshot(WorldStateSnapshot other)
        {
            TimestampUtc = other.TimestampUtc; PrivacyProtected = other.PrivacyProtected; ApertureMode = other.ApertureMode;
            ForegroundApp = other.ForegroundApp; VisibleWindows = other.VisibleWindows; TaskbarRect = other.TaskbarRect;
            InputRhythm = other.InputRhythm; RadarHotspots = other.RadarHotspots; Geometry = other.Geometry;
            RadarPaused = other.RadarPaused; ForegroundWindow = other.ForegroundWindow;
        }

        public WorldStateSnapshot WithoutFocusSummary() => FocusRoiSummary == null ? this : new WorldStateSnapshot(this);

        public string Serialize()
        {
            var json = new JObject
            {
                ["schemaVersion"] = SchemaVersion,
                ["timestampUtc"] = TimestampUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                ["privacyProtected"] = PrivacyProtected
            };
            if (PrivacyProtected) return json.ToString(Formatting.None);
            json["apertureMode"] = ApertureMode.ToString();
            ForegroundApp? app = ForegroundApp;
            JArray foreground = app.HasValue ? new JArray(app.Value.Process, app.Value.Title, app.Value.Category) : null;
            json["foregroundApp"] = foreground;
            var windows = new JArray();
            foreach (var window in VisibleWindows) windows.Add(new JArray(Rect(window.Physical), Rect(window.Stage)));
            json["visibleWindows"] = windows;
            json["taskbarRect"] = TaskbarRect.Valid ? Rect(TaskbarRect) : null;
            json["inputRhythm"] = new JArray(InputRhythm.CursorX, InputRhythm.CursorY, InputRhythm.DwellMs,
                InputRhythm.MousePerSecond, InputRhythm.KeyboardPerSecond, InputRhythm.ClipboardChanged, InputRhythm.InFlow);
            var hotspots = new JArray();
            foreach (var hotspot in RadarHotspots)
                hotspots.Add(new JArray(hotspot.Id, Rect(hotspot.Region), Math.Round(hotspot.AreaRatio, 3), hotspot.Transition.ToString()));
            json["radarHotspots"] = hotspots;
            json["focusRoiSummary"] = FocusRoiSummary;

            while (true)
            {
                string result = json.ToString(Formatting.None);
                if (Encoding.UTF8.GetByteCount(result) <= MaxWireBytes) return result;
                string title = foreground?[1].Value<string>();
                if (!string.IsNullOrEmpty(title)) foreground[1] = Bound(title, title.Length / 2);
                else if (hotspots.Count > 1) hotspots.RemoveAt(hotspots.Count - 1);
                else if (windows.Count > 0) windows.RemoveAt(windows.Count - 1);
                else if (hotspots.Count > 0) hotspots.RemoveAt(0);
                else if (json.Value<string>("focusRoiSummary") is string summary)
                    json["focusRoiSummary"] = summary.Length > 1 ? Bound(summary, summary.Length / 2) : null;
                else json["foregroundApp"] = null;
            }
        }

        internal static string Bound(string text, int length)
        {
            if (text == null || length <= 0) return string.Empty;
            if (text.Length <= length) return text;
            return text.Substring(0, char.IsHighSurrogate(text[length - 1]) ? length - 1 : length);
        }

        private static JArray Rect(DesktopRect rect) => new JArray(rect.Left, rect.Top, rect.Right, rect.Bottom);

        private static IReadOnlyList<T> CopyLimit<T>(T[] items, int limit)
        {
            if (items == null || items.Length == 0) return Array.Empty<T>();
            var copy = new T[Math.Min(limit, items.Length)];
            Array.Copy(items, copy, copy.Length);
            return Array.AsReadOnly(copy);
        }
    }
}

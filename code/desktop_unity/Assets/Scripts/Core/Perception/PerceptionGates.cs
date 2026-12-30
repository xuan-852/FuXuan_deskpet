using System;
using System.Collections.Generic;

namespace FuXuanPet.Core.Perception
{
    public enum ApertureMode { Companion, Curious, Assistant }

    public sealed class AttentionAperture
    {
        public ApertureMode Mode { get; private set; }
        private double _expiresAt;

        public void RequestCuriosity(double now, double duration)
        {
            Advance(now);
            if (Mode == ApertureMode.Assistant) return;
            Mode = ApertureMode.Curious;
            _expiresAt = now + duration;
        }

        public void RequestAssistant(double now, double duration)
        {
            Mode = ApertureMode.Assistant;
            _expiresAt = now + duration;
        }

        public void Advance(double now)
        {
            if (now >= _expiresAt) Close();
        }

        public void Close()
        {
            Mode = ApertureMode.Companion;
            _expiresAt = 0;
        }

        public bool AllowsRadar(bool consent, bool privacyProtected, bool hostPaused) =>
            consent && !privacyProtected && !hostPaused && Mode != ApertureMode.Assistant;
    }

    public static class PerceptionPrivacy
    {
        private static readonly string[] SensitiveApps =
        {
            "1password", "bitwarden", "keepass", "keepassxc", "lastpass", "dashlane", "protonpass", "proton pass",
            "enpass", "nordpass", "wechat", "weixin", "qq", "tim", "telegram", "signal", "whatsapp",
            "discord", "dingtalk", "lark", "feishu", "slack", "messenger", "line", "teams", "ms-teams"
        };

        private static readonly string[] SensitiveTitles =
        {
            "incognito", "inprivate", "private browsing", "private window", "private tab", "private chat", "direct message",
            "private message", "banking", "bank login", "online bank", "bank of", "payment", "checkout", "credit card",
            "paypal", "alipay", "password manager", "password vault", "stripe checkout", "secure payment",
            "无痕", "隐身", "隐私浏览", "私人浏览", "私聊", "私信", "密码管理", "密码库", "网银", "银行", "支付", "结账",
            "シークレット", "プライベートブラウズ", "비공개 브라우징"
        };

        public static bool IsSensitive(string process, string title)
        {
            if (!string.IsNullOrEmpty(process))
            {
                string name = process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? process.Substring(0, process.Length - 4) : process;
                foreach (string app in SensitiveApps)
                    if (name.Equals(app, StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith(app + "-", StringComparison.OrdinalIgnoreCase)) return true;
            }
            if (!string.IsNullOrEmpty(title))
                foreach (string term in SensitiveTitles)
                    if (title.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static string Category(string process)
        {
            switch (process?.ToLowerInvariant())
            {
                case "chrome": case "msedge": case "firefox": case "brave": case "opera": return "browser";
                case "code": case "devenv": case "rider64": case "idea64": case "tuanjie": case "unity": return "development";
                case "winword": case "excel": case "powerpnt": case "soffice": return "office";
                case "explorer": case "searchhost": return "system";
                default: return "other";
            }
        }
    }

    public readonly struct InputRhythm
    {
        public readonly int CursorX, CursorY, DwellMs, MousePerSecond, KeyboardPerSecond;
        public readonly bool ClipboardChanged, InFlow;

        public InputRhythm(int x, int y, int dwellMs, int mouse, int keyboard, bool clipboardChanged, bool inFlow)
        {
            CursorX = x; CursorY = y; DwellMs = dwellMs; MousePerSecond = mouse; KeyboardPerSecond = keyboard;
            ClipboardChanged = clipboardChanged; InFlow = inFlow;
        }
    }

    public sealed class InputRhythmMeter
    {
        private readonly Queue<double> _mouse = new Queue<double>(), _keyboard = new Queue<double>();
        private double _lastMotion, _flowUntil;
        private int _x, _y;
        private uint _lastInput, _clipboard;
        private bool _started;

        // The Windows last-input timestamp carries no key codes. Keyboard density is a lower bound
        // inferred from changed input timestamps with no observed mouse movement or button change.
        public InputRhythm Update(double now, int x, int y, bool mouseButtonsChanged, uint lastInput, uint clipboard)
        {
            if (!_started) _lastMotion = now;
            bool moved = _started && (Math.Abs(x - _x) >= 3 || Math.Abs(y - _y) >= 3);
            bool mouse = moved || mouseButtonsChanged;
            if (mouse) _mouse.Enqueue(now);
            if (moved || mouseButtonsChanged) _lastMotion = now;
            if (_started && lastInput != _lastInput && !mouse) _keyboard.Enqueue(now);
            bool clipboardChanged = _started && clipboard != _clipboard;
            _started = true;
            _x = x; _y = y; _lastInput = lastInput; _clipboard = clipboard;
            Trim(_mouse, now);
            Trim(_keyboard, now);
            // Only treat sustained keyboard activity (typing/coding) or intense mixed bursts as flow,
            // so casually moving the mouse toward Fu Xuan does not silence her gaze.
            if (_keyboard.Count >= 3 || (_keyboard.Count >= 1 && _mouse.Count + _keyboard.Count >= 6))
                _flowUntil = now + 1.25;
            return new InputRhythm(x, y, (int)Math.Min(600_000, (now - _lastMotion) * 1000),
                _mouse.Count, _keyboard.Count, clipboardChanged, now < _flowUntil);
        }

        private static void Trim(Queue<double> window, double now)
        {
            while (window.Count > 0 && now - window.Peek() >= 1) window.Dequeue();
        }
    }

    [Flags]
    public enum HostPauseCause : byte
    {
        None = 0, Inactive = 1, Notification = 2, Load = 4, Fullscreen = 8
    }

    public static class HostRadarGate
    {
        // SHQueryUserNotificationState reports lock/saver, busy, exclusive D3D and presentation as 1–4.
        public static bool ShouldPause(bool interactiveDesktop, int notificationState, double cpuLoad, bool fullscreen)
            => Causes(interactiveDesktop, notificationState, cpuLoad, fullscreen) != HostPauseCause.None;

        // Same observation, no native queries or application identifiers.
        public static HostPauseCause Causes(bool interactiveDesktop, int notificationState, double cpuLoad, bool fullscreen)
        {
            var flags = HostPauseCause.None;
            if (!interactiveDesktop) flags |= HostPauseCause.Inactive;
            if (notificationState >= 1 && notificationState <= 4) flags |= HostPauseCause.Notification;
            if (cpuLoad >= .85) flags |= HostPauseCause.Load;
            if (fullscreen) flags |= HostPauseCause.Fullscreen;
            return flags;
        }
    }
}

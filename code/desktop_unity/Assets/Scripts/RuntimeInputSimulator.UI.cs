using System;
using System.Globalization;
using UnityEngine;

public static partial class RuntimeInputSimulator
{
    private static bool TryHandleHoliday(string body)
    {
        // 节日主题是像素符玄/UI 的本地状态，不依赖 DragHandler；必须在查找拖拽组件前处理。
        if (body.StartsWith("holiday:", StringComparison.OrdinalIgnoreCase))
        {
            string theme = body.Substring("holiday:".Length).Trim();
            string result;
            bool ok = HolidayThemeRuntime.TrySetTheme(theme, out result);
            if (ok) Debug.Log("[TestInbox] " + result);
            else Debug.LogWarning("[TestInbox] " + result);
            return true;
        }

        if (body.Equals("holidays", StringComparison.OrdinalIgnoreCase))
        {
            string result;
            HolidayThemeRuntime.TrySetTheme("list", out result);
            Debug.Log("[TestInbox] " + result);
            return true;
        }

        if (body.StartsWith("bubble:", StringComparison.OrdinalIgnoreCase))
        {
            string text = body.Substring("bubble:".Length).Trim();
            ChatBubble bubble = UnityEngine.Object.FindObjectOfType<ChatBubble>();
            if (bubble == null)
            {
                Debug.LogWarning("[TestInbox] bubble 失败：未找到 ChatBubble");
                return true;
            }
            if (text.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                bubble.Hide();
                Debug.Log("[TestInbox] bubble 已隐藏");
                return true;
            }
            bubble.ShowMessage(text, 15f, ChatBubble.MsgPriority.High);
            Debug.Log($"[TestInbox] bubble 已展示: len={text.Length}");
            return true;
        }

        if (body.StartsWith("bubble-snapshot", StringComparison.OrdinalIgnoreCase))
        {
            string suffix = body.Length > "bubble-snapshot".Length
                ? body.Substring("bubble-snapshot".Length).TrimStart(':', ' ', '\t')
                : "bubble";
            string safeName = SanitizeScreenshotName(suffix);
            ChatBubble bubble = UnityEngine.Object.FindObjectOfType<ChatBubble>();
            byte[] png = bubble != null ? bubble.CaptureBubbleSnapshot() : null;
            if (png == null || png.Length == 0)
            {
                Debug.LogWarning("[TestInbox] bubble-snapshot 失败：气泡尚未呈现在桌面 RenderTexture");
                return true;
            }
            string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "test_screenshots");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, safeName + ".png");
            System.IO.File.WriteAllBytes(path, png);
            Debug.Log($"[TestInbox] bubble-snapshot saved: {path} ({png.Length} bytes) size={bubble.BubbleWidth:F0}x{bubble.BubbleHeight:F0} font={bubble.ResolvedFontSize} multi={bubble.IsMultiLineLayout} pad=({bubble.PaddingX:F0},{bubble.PaddingY:F0})");
            return true;
        }

        return false;
    }

    private static bool TryHandleModelSnapshots(string body)
    {
        if (body.Equals("model-snapshot", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            byte[] png = renderer != null ? renderer.CaptureModelSnapshot() : null;
            if (png == null || png.Length == 0)
            {
                Debug.LogWarning("[TestInbox] model snapshot failed: 叠加相机或 RT 不可用");
                return true;
            }

            string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "test_screenshots");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "model_rt_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            System.IO.File.WriteAllBytes(path, png);
            Debug.Log("[TestInbox] model snapshot saved: " + path + " (" + png.Length + " bytes)");
            return true;
        }

        if (body.Equals("model-measurement-snapshot", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            byte[] png = renderer != null ? renderer.CaptureModelSnapshot(cropToModelArea: false) : null;
            if (png == null || png.Length == 0)
            {
                Debug.LogWarning("[TestInbox] measurement snapshot failed: 叠加相机或 RT 不可用");
                return true;
            }

            string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "test_screenshots");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "model_measurement_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            System.IO.File.WriteAllBytes(path, png);
            Debug.Log("[TestInbox] measurement snapshot saved: " + path + " (" + png.Length + " bytes)");
            return true;
        }

        return false;
    }

    private static bool TryHandleScreenSnapshot(string body)
    {
        if (body.Equals("screen-snapshot", StringComparison.OrdinalIgnoreCase))
        {
            string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "test_screenshots");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "screen_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log("[TestInbox] screen snapshot queued: " + path);
            return true;
        }

        return false;
    }

    private static bool TryHandleBurst(string body)
    {
        if (body.StartsWith("3drecord:", StringComparison.OrdinalIgnoreCase))
        {
            string spec = body.Substring("3drecord:".Length).Trim();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d == null)
            {
                Debug.LogWarning("[TestInbox] 3drecord 失败：未找到 Model3DRenderer");
                return true;
            }
            string[] parts = spec.Split(',');
            string prefix = parts.Length >= 1 && !string.IsNullOrWhiteSpace(parts[0]) ? parts[0].Trim() : "burst";
            float dur = 7.0f;
            int fps = 24;
            if (parts.Length >= 2) float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out dur);
            if (parts.Length >= 3) int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out fps);
            m3d.StartSnapshotBurst(prefix, dur, fps);
            Debug.Log($"[TestInbox] 3D 连拍录制已启动 → prefix={prefix}, dur={dur:F1}s, fps={fps}");
            return true;
        }

        return false;
    }

    private static bool TryHandlePanelScreenshot(string body)
    {
        if (body.StartsWith("screenshot", StringComparison.OrdinalIgnoreCase))
        {
            string suffix = body.Length > "screenshot".Length
                ? body.Substring("screenshot".Length).TrimStart(':', ' ', '\t')
                : "drag";
            string safeName = SanitizeScreenshotName(suffix);
            string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "test_screenshots");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir,
                $"{safeName}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            RightPanel panel = UnityEngine.Object.FindObjectOfType<RightPanel>();
            if (panel == null)
            {
                Debug.LogWarning("[TestInbox] screenshot failed: 未找到 RightPanel");
                return true;
            }
            if (panel.RequestTestScreenshot(path))
                Debug.Log("[TestInbox] screenshot queued/requested: " + path);
            else
                Debug.LogWarning("[TestInbox] screenshot failed: Unity 面板尚未准备好");
            return true;
        }

        return false;
    }

    private static string SanitizeScreenshotName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "drag";
        var chars = raw.Trim().ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '-' && chars[i] != '_')
                chars[i] = '_';
        }
        string result = new string(chars).Trim('_');
        return string.IsNullOrEmpty(result) ? "drag" : result;
    }

}

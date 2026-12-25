using System;
using System.Globalization;
using UnityEngine;

/// <summary>
/// 测试模式运行时输入模拟器。
///
/// 命令从 DataPathConfig.InboxFile 进入，由 RightPanel 轮询调用。
/// 这里只模拟桌宠自身的输入语义，不调用 OS 鼠标 API，因此不会移动开发者真实鼠标。
/// </summary>
public static partial class RuntimeInputSimulator
{
    private const string SIM_PREFIX = "@@sim:";
    private const string INPUT_PREFIX = "@@input:";

    /// <summary>
    /// 处理 @@sim / @@input 命令。返回 true 表示该文本已被识别，不能继续进入聊天。
    /// 所有模拟命令都要求 .test_mode，避免生产 inbox 被当成调试遥控入口。
    /// </summary>
    public static bool TryHandle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string body;
        if (raw.StartsWith(SIM_PREFIX, StringComparison.OrdinalIgnoreCase))
            body = raw.Substring(SIM_PREFIX.Length).Trim();
        else if (raw.StartsWith(INPUT_PREFIX, StringComparison.OrdinalIgnoreCase))
            body = raw.Substring(INPUT_PREFIX.Length).Trim();
        else
            return false;

        if (!ChatManager.IsTestMode)
        {
            Debug.LogWarning("[TestInbox] 模拟输入已忽略：仅测试模式允许 @@sim/@@input");
            return true;
        }

        if (body.StartsWith("soulprobe:", StringComparison.OrdinalIgnoreCase) ||
            body.StartsWith("soul:", StringComparison.OrdinalIgnoreCase))
        {
            var model = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (model != null)
            {
                string soulCmd = body.StartsWith("soul:", StringComparison.OrdinalIgnoreCase)
                    ? "soul:" + body.Substring(5) : body.Substring("soulprobe:".Length);
                model.RunSoulProbeInbox(soulCmd);
            }
            return true;
        }

        if (TryHandleHoliday(body) || TryHandleLifeSnapshots(body) || TryHandleModelSnapshots(body) ||
            TryHandleLive2DActions(body) || TryHandleScreenSnapshot(body) || TryHandleStarArmState(body))
            return true;

        if (body.Equals("desktop-state", StringComparison.OrdinalIgnoreCase))
        {
            DesktopPet pet = UnityEngine.Object.FindObjectOfType<DesktopPet>();
            if (pet == null)
            {
                Debug.LogWarning("[TestInbox] desktop-state failed: 未找到 DesktopPet");
                return true;
            }

            DesktopBodySnapshot snapshot = pet.DesktopBodySnapshot;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[DesktopState] version={0} mode={1} x={2} y={3} velocity=({4},{5}) onGround={6} dragging={7} paused={8} actionLocked={9} groundTask={10}",
                snapshot.Version, snapshot.Mode, snapshot.X, snapshot.Y,
                snapshot.VelocityX, snapshot.VelocityY, snapshot.OnGround,
                snapshot.IsDragging, snapshot.IsPaused,
                snapshot.IsActionMovementLocked, snapshot.GroundTask));
            return true;
        }

        if (body.Equals("pause", StringComparison.OrdinalIgnoreCase)
            || body.StartsWith("pause:", StringComparison.OrdinalIgnoreCase))
        {
            DesktopPet pet = UnityEngine.Object.FindObjectOfType<DesktopPet>();
            if (pet == null)
            {
                Debug.LogWarning("[TestInbox] pause failed: 未找到 DesktopPet");
                return true;
            }

            float duration = 0f;
            if (body.Length > "pause".Length)
            {
                string rawDuration = body.Substring("pause:".Length).Trim();
                if (!float.TryParse(rawDuration, NumberStyles.Float, CultureInfo.InvariantCulture, out duration)
                    || duration < 0f)
                {
                    WarnFormat("pause", rawDuration, "非负秒数");
                    return true;
                }
            }

            pet.Pause(duration);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[TestInbox] pause accepted: duration={0:0.###} paused={1}", duration, pet.isPaused));
            return true;
        }

        if (body.Equals("resume", StringComparison.OrdinalIgnoreCase))
        {
            DesktopPet pet = UnityEngine.Object.FindObjectOfType<DesktopPet>();
            if (pet == null)
            {
                Debug.LogWarning("[TestInbox] resume failed: 未找到 DesktopPet");
                return true;
            }

            pet.Resume();
            Debug.Log("[TestInbox] resume accepted: paused=" + pet.isPaused);
            return true;
        }

        DragHandler drag = UnityEngine.Object.FindObjectOfType<DragHandler>();
        if (drag == null)
        {
            Debug.LogWarning("[TestInbox] 模拟输入失败：未找到 DragHandler");
            return true;
        }

        if (body.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            Debug.Log("[TestInbox] 模拟输入状态: " + drag.GetDebugState());
            return true;
        }

        if (body.StartsWith("renderer:", StringComparison.OrdinalIgnoreCase))
        {
            string mode = body.Substring("renderer:".Length).Trim().ToLowerInvariant();
            HybridRenderer hybrid = UnityEngine.Object.FindObjectOfType<HybridRenderer>();
            if (hybrid == null)
            {
                Debug.LogWarning("[TestInbox] renderer 切换失败：未找到 HybridRenderer");
                return true;
            }
            if (mode == "3d" || mode == "model3d")
            {
                bool ok = hybrid.SwitchMode(true);
                Debug.Log($"[TestInbox] 渲染模式切换 → 3D (ok={ok})");
            }
            else if (mode == "live2d" || mode == "2d")
            {
                bool ok = hybrid.SwitchMode(false);
                Debug.Log($"[TestInbox] 渲染模式切换 → Live2D (ok={ok})");
            }
            else
            {
                WarnFormat("renderer", mode, "3d 或 live2d");
            }
            return true;
        }

        if (body.StartsWith("perch:", StringComparison.OrdinalIgnoreCase))
        {
            var model = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool accepted = model != null && model.RunPerchProbe(body.Substring("perch:".Length));
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.StartsWith("phase1a:", StringComparison.OrdinalIgnoreCase))
        {
            var model = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool accepted = model != null && model.RunPhase1APerceptionProbe(body.Substring("phase1a:".Length));
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (TryHandle3DControls(body) || TryHandleBurst(body) || TryHandle3DSpeechAndV1Review(body) ||
            TryHandleM3(body) || TryHandleM2(body) || TryHandleM1(body) || TryHandleM0(body) ||
            TryHandleGaze(body) || TryHandleWalk(body) || TryHandlePanelScreenshot(body))
            return true;

        if (body.Equals("reset", StringComparison.OrdinalIgnoreCase)
            || body.Equals("release", StringComparison.OrdinalIgnoreCase))
        {
            drag.ResetInputSimulation();
            return true;
        }

        if (body.StartsWith("click:", StringComparison.OrdinalIgnoreCase))
        {
            string value = body.Substring("click:".Length).Trim();
            Vector2 point;
            if (!TryResolvePoint(value, drag, out point))
            {
                WarnFormat("click", value, "x,y 或 center");
                return true;
            }
            drag.SimulateClick(point);
            return true;
        }

        if (body.StartsWith("drag:", StringComparison.OrdinalIgnoreCase))
        {
            string value = body.Substring("drag:".Length).Trim();
            Vector2 start;
            Vector2 end;
            int steps;
            if (TryParseOffsetDrag(value, drag, out start, out end, out steps)
                || TryParseAbsoluteDrag(value, drag, out start, out end, out steps))
            {
                drag.SimulateDrag(start, end, steps);
            }
            else
            {
                WarnFormat("drag", value, "x1,y1->x2,y2[,steps] 或 offset:dx,dy[,steps]");
            }
            return true;
        }

        Debug.LogWarning("[TestInbox] 未知模拟输入: " + body
            + "（支持 status/walk:left|right|stop/reset/release/holiday:list/holiday:status/holiday:cn_new_year/holiday:lantern_festival/holiday:dragon_boat/holiday:qixi/holiday:mid_autumn/holiday:off/holiday:auto/click:x,y/click:center/drag:x1,y1->x2,y2[,steps]/drag:offset:dx,dy[,steps]）");
        return true;
    }

    private static bool TryParseOffsetDrag(string value, DragHandler drag,
        out Vector2 start, out Vector2 end, out int steps)
    {
        start = Vector2.zero;
        end = Vector2.zero;
        steps = 12;
        if (!value.StartsWith("offset:", StringComparison.OrdinalIgnoreCase)) return false;

        string[] parts = value.Substring("offset:".Length).Split(',');
        float dx;
        float dy;
        if (parts.Length < 2 || !TryFloat(parts[0], out dx) || !TryFloat(parts[1], out dy)) return false;
        if (parts.Length >= 3 && !int.TryParse(parts[2].Trim(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out steps)) return false;

        Rect rect = drag.GetDebugPetRect();
        start = rect.center;
        end = start + new Vector2(dx, dy);
        return true;
    }

    private static bool TryParseAbsoluteDrag(string value, DragHandler drag,
        out Vector2 start, out Vector2 end, out int steps)
    {
        start = Vector2.zero;
        end = Vector2.zero;
        steps = 12;
        string[] ends = value.Split(new[] { "->" }, StringSplitOptions.None);
        if (ends.Length != 2) return false;
        if (!TryResolvePoint(ends[0].Trim(), drag, out start)) return false;

        string[] endParts = ends[1].Split(',');
        if (endParts.Length < 2) return false;
        float x;
        float y;
        if (!TryFloat(endParts[0], out x) || !TryFloat(endParts[1], out y)) return false;
        if (endParts.Length >= 3 && !int.TryParse(endParts[2].Trim(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out steps)) return false;
        end = new Vector2(x, y);
        return true;
    }

    private static bool TryResolvePoint(string value, DragHandler drag, out Vector2 point)
    {
        point = Vector2.zero;
        if (value.Equals("center", StringComparison.OrdinalIgnoreCase))
        {
            point = drag.GetDebugPetRect().center;
            return true;
        }

        string[] parts = value.Split(',');
        float x;
        float y;
        if (parts.Length != 2 || !TryFloat(parts[0], out x) || !TryFloat(parts[1], out y)) return false;
        point = new Vector2(x, y);
        return true;
    }

    private static bool TryFloat(string raw, out float value)
    {
        return float.TryParse(raw.Trim(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out value);
    }

    private static void WarnFormat(string command, string value, string expected)
    {
        Debug.LogWarning($"[TestInbox] {command} 参数格式错误: {value}（应为 {expected}）");
    }
}

using System;
using System.Globalization;
using UnityEngine;

public static partial class RuntimeInputSimulator
{
    private static bool TryHandle3DControls(string body)
    {
        if (body.StartsWith("3dexp:", StringComparison.OrdinalIgnoreCase))
        {
            string exp = body.Substring("3dexp:".Length).Trim();
            HybridRenderer hybrid = UnityEngine.Object.FindObjectOfType<HybridRenderer>();
            if (hybrid != null)
            {
                hybrid.PlayExpression(exp);
                hybrid.PulseSpeaking(1.2f);
                Debug.Log($"[TestInbox] 3D 表情切换 → {exp}");
            }
            return true;
        }

        if (body.StartsWith("3dprofile:", StringComparison.OrdinalIgnoreCase))
        {
            string sub = body.Substring("3dprofile:".Length).Trim().ToLowerInvariant();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d == null)
            {
                Debug.LogWarning("[TestInbox] 3dprofile 失败：未找到 Model3DRenderer");
                return true;
            }
            if (sub == "reload")
                m3d.ReloadVisualProfile();
            else
                Debug.Log("[TestInbox] " + m3d.GetVisualProfileSummary());
            return true;
        }

        if (body.StartsWith("3dact:", StringComparison.OrdinalIgnoreCase))
        {
            string arg = body.Substring("3dact:".Length).Trim();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d == null)
            {
                Debug.LogWarning("[TestInbox] 3dact 失败：未找到 Model3DRenderer");
                return true;
            }
            if (arg.Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                m3d.StopAction();
                Debug.Log("[TestInbox] 3D 动作已停止");
            }
            else if (arg.Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                Debug.Log("[TestInbox] 3D 可用动作: " + string.Join(", ", m3d.GetAvailableActions()));
            }
            else if (arg.Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                Debug.Log("[TestInbox] " + m3d.GetActionDebugStatus());
            }
            else
            {
                bool ok = m3d.PlayAction(arg);
                Debug.Log($"[TestInbox] 3D 动作触发 → {arg} (ok={ok})");
            }
            return true;
        }

        return false;
    }

    private static bool TryHandle3DSpeechAndV1Review(string body)
    {
        if (body.StartsWith("3dspeak:", StringComparison.OrdinalIgnoreCase))
        {
            string text = body.Substring("3dspeak:".Length).Trim();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d != null)
            {
                m3d.SpeakText(text);
                Debug.Log($"[TestInbox] 3D 口型同步 → len={text.Length}");
            }
            return true;
        }

        if (body == "neural:load" || body == "neural:off")
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool accepted = ChatManager.IsTestMode && renderer != null && renderer.RequestNeuralMotion(body == "neural:load");
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.StartsWith("v1:", StringComparison.OrdinalIgnoreCase))
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool accepted = false;
            if (renderer != null)
            {
                if (body == "v1:position") accepted = renderer.PositionV1Review();
                else if (body == "v1:anchor" && renderer.TryGetV1LiftReview(out Vector2 shoulder, out Vector2 lift))
                {
                    Debug.Log($"[V1] mouse anchor={Mathf.RoundToInt(shoulder.x)},{Mathf.RoundToInt(shoulder.y)} lift={Mathf.RoundToInt(lift.y)}");
                    accepted = true;
                }
                else if (body == "v1:edge:left" || body == "v1:edge:right")
                    accepted = renderer.WalkV1ReviewEdge(body.EndsWith(":right", StringComparison.Ordinal));
                else if (body is "v1:patrol:left" or "v1:patrol:right" or "v1:reentry:left" or "v1:reentry:right")
                    accepted = renderer.PrepareV1StagePatrol(body.EndsWith(":right", StringComparison.Ordinal),
                        body.StartsWith("v1:reentry:", StringComparison.Ordinal));
                else if (body == "v1:stage-status") accepted = renderer.ReportV1StageState();
                else if (body == "v1:lift" && renderer.TryGetV1LiftReview(out Vector2 start, out Vector2 end))
                    accepted = UnityEngine.Object.FindObjectOfType<DragHandler>()?.SimulateDrag(start, end, 58) ?? false;
            }
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        return false;
    }

}

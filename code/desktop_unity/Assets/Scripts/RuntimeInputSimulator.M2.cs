using System;
using System.Globalization;
using UnityEngine;

public static partial class RuntimeInputSimulator
{
    private static bool TryHandleM2(string body)
    {
        if (body.Equals("m2:dialogue", StringComparison.OrdinalIgnoreCase) ||
            body.Equals("m2:dialogue:cancel", StringComparison.OrdinalIgnoreCase))
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool accepted = renderer != null;
            if (accepted && body.EndsWith(":cancel", StringComparison.OrdinalIgnoreCase))
                renderer.InterruptDialogue("explicit cancel");
            else
                accepted = accepted && renderer.PrepareDialogueGoldenScene();
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.Equals("m2:golden", StringComparison.OrdinalIgnoreCase))
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool accepted = renderer != null && renderer.PrepareScreenGoldenScene();
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.StartsWith("m2:lookback:", StringComparison.OrdinalIgnoreCase))
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            string sub = body.Substring("m2:lookback:".Length).Trim().ToLowerInvariant();
            bool accepted = false;
            if (renderer != null)
            {
                switch (sub)
                {
                    case "desktop": accepted = renderer.PrepareLookBackBenchmarkScene(closeup: false); break;
                    case "closeup": accepted = renderer.PrepareLookBackBenchmarkScene(closeup: true); break;
                    case "observe": accepted = renderer.StartLookBackObservation(); break;
                    case "arm": accepted = renderer.ArmLookBackReference(); break;
                    case "ref": accepted = renderer.StartLookBackReference(); break;
                    case "interrupt": accepted = renderer.InterruptLookBackReference(); break;
                    case "stop": renderer.StopLookBackReference("explicit_stop"); accepted = true; break;
                }
            }
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        return false;
    }

    private static bool TryHandleGaze(string body)
    {
        if (body.StartsWith("3dgaze:", StringComparison.OrdinalIgnoreCase))
        {
            string spec = body.Substring("3dgaze:".Length).Trim();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d != null)
            {
                if (spec.Equals("clear", StringComparison.OrdinalIgnoreCase) || spec.Equals("reset", StringComparison.OrdinalIgnoreCase))
                {
                    m3d.SetEyeTarget(null, null);
                    Debug.Log("[TestInbox] 3D 视线目标已重置");
                }
                else
                {
                    string[] parts = spec.Split(',');
                    if (parts.Length == 2 &&
                        float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float gx) &&
                        float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float gy))
                    {
                        m3d.SetEyeTarget(gx, gy);
                        Debug.Log($"[TestInbox] 3D 视线目标 → ({gx:F2}, {gy:F2})");
                    }
                    else
                    {
                        WarnFormat("3dgaze", spec, "x,y 或 clear");
                    }
                }
            }
            return true;
        }

        return false;
    }

}

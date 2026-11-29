using System;
using System.Globalization;
using UnityEngine;

public static partial class RuntimeInputSimulator
{
    private static bool TryHandleM0(string body)
    {
        if (body.Equals("m0:mouse:normal", StringComparison.OrdinalIgnoreCase) ||
            body.Equals("m0:mouse:limit", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            DragHandler m0Drag = UnityEngine.Object.FindObjectOfType<DragHandler>();
            bool started = renderer != null && m0Drag != null &&
                renderer.TryGetM0MouseReplay(body.EndsWith(":limit", StringComparison.OrdinalIgnoreCase), out Vector2 start, out Vector2 end) &&
                m0Drag.SimulateDrag(start, end, 54);
            Debug.Log($"[TestInbox] {body} started={started}");
            return true;
        }
        if (body.StartsWith("m0:grab:", StringComparison.OrdinalIgnoreCase))
        {
            string scenario = body.Substring("m0:grab:".Length).Trim();
            Model3DRenderer renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool started = renderer != null && renderer.StartM0GrabProbe(scenario);
            Debug.Log($"[TestInbox] {body} started={started}");
            return true;
        }

        if (body.Equals("m0:attention:control", StringComparison.OrdinalIgnoreCase) ||
            body.Equals("m0:attention:interrupt", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool started = renderer != null &&
                renderer.StartM0AttentionProbe(body.EndsWith(":interrupt", StringComparison.OrdinalIgnoreCase));
            Debug.Log($"[TestInbox] {body} started={started}");
            return true;
        }

        return false;
    }

}

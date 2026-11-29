using System;
using System.Globalization;
using UnityEngine;

public static partial class RuntimeInputSimulator
{
    private static bool TryHandleM3(string body)
    {
        if (body.StartsWith("m3:", StringComparison.OrdinalIgnoreCase))
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            string[] args = body.Split(':');
            if (renderer == null || args.Length != 3) return true;
            bool right = args[2].Equals("right", StringComparison.OrdinalIgnoreCase);
            if (args[1] == "pick")
            {
                if (renderer.TryFindStageReviewPoint(args[2] == "exposed", out Vector2Int point))
                    Debug.Log($"[M3] probe {args[2]}={point.x},{point.y}");
                return true;
            }
            bool accepted = args[1] == "ready" ? renderer.PrepareStageReview(right) :
                args[1] == "walk" && renderer.StartStageReviewTravel(right);
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        return false;
    }

}

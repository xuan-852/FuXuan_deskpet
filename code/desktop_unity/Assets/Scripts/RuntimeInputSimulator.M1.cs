using System;
using System.Globalization;
using UnityEngine;

public static partial class RuntimeInputSimulator
{
    private static bool TryHandleM1(string body)
    {
        if (body.StartsWith("m1:microlife:", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            string spec = body.Substring("m1:microlife:".Length).ToLowerInvariant();
            bool accepted = renderer != null && (spec == "gaze" ? renderer.SetMicroLifeInspectionGaze(true) :
                spec == "clear" ? renderer.SetMicroLifeInspectionGaze(false) :
                spec == "end" ? renderer.EndMicroLifeInspection() :
                int.TryParse(spec, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed) &&
                renderer.StartMicroLifeInspection(seed));
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.StartsWith("m1:locomotion:", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer m12Renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            string command = body.Substring("m1:locomotion:".Length).ToLowerInvariant();
            bool accepted = m12Renderer != null &&
                (command == "full" ? m12Renderer.StartM12Locomotion(true) :
                 command == "desktop" ? m12Renderer.StartM12Locomotion(false) :
                 command == "end" ? m12Renderer.FinishM12Locomotion() :
                 (command == "stop" || command == "call") && m12Renderer.StopM12Locomotion());
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.Equals("m1:landing", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer m1Renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool started = m1Renderer != null && m1Renderer.StartM1LandingProbe();
            Debug.Log($"[TestInbox] {body} started={started}");
            return true;
        }

        return false;
    }

    private static bool TryHandleWalk(string body)
    {
        if (body.StartsWith("walk:", StringComparison.OrdinalIgnoreCase))
        {
            string direction = body.Substring("walk:".Length).Trim();
            DesktopPet pet = UnityEngine.Object.FindObjectOfType<DesktopPet>();
            if (pet == null)
            {
                Debug.LogWarning("[TestInbox] 强制走路失败：未找到 DesktopPet");
                return true;
            }

            if (direction.Equals("left", StringComparison.OrdinalIgnoreCase))
            {
                pet.StartGroundTask(DesktopPet.GroundTask.MoveLeftTime);
                Debug.Log("[TestInbox] 已强制开始向左走");
            }
            else if (direction.Equals("right", StringComparison.OrdinalIgnoreCase))
            {
                pet.StartGroundTask(DesktopPet.GroundTask.MoveRightTime);
                Debug.Log("[TestInbox] 已强制开始向右走");
            }
            else if (direction.Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                pet.ForceStop();
                Debug.Log("[TestInbox] 已强制停止走路");
            }
            else
            {
                WarnFormat("walk", direction, "left、right 或 stop");
            }
            return true;
        }

        return false;
    }

}

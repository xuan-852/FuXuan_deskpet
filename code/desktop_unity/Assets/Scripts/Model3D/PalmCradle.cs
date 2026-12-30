#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

/// <summary>掌中成字的左臂托举。在已有 PoseFrame 内求解，沿用原有手位和抬手权重。</summary>
public static class PalmCradle
{
    // 与 MeasureHand 和旧 SolveArm 共用腕到中指根的取点比例。
    const float PalmFraction = .84f;

    /// <summary>依据实际指根辨别掌面。与 MotionSynergyLayer.ShapeHand 的左掌 inward 一致。</summary>
    public static bool TryLeftNormal(Vector3 middleFromWrist, Vector3 indexFromLittle, out Vector3 normal)
    {
        normal = Vector3.zero;
        float span = middleFromWrist.magnitude;
        float width = indexFromLittle.magnitude;
        if (!(span > .018f && span < .15f && width > .15f * span && width < 2f * span))
            return false;

        Vector3 cross = Vector3.Cross(indexFromLittle / width, middleFromWrist / span);
        if (!(cross.sqrMagnitude > .25f)) return false;
        normal = cross.normalized;
        return true;
    }

    /// <summary>以跟随前臂后的自然掌面为零位，按掌上目标分配旋后及少量腕部余角。</summary>
    public static bool TryRoll(Vector3 along, Vector3 neutral, Vector3 toCenter,
        float weight, float read, out float forearm, out float wrist)
    {
        forearm = wrist = 0f;
        if (!(weight > 0f && weight <= 1f && read >= 0f && read <= 1f &&
            along.sqrMagnitude > .5f && along.sqrMagnitude < 1.5f && toCenter.sqrMagnitude < 4f))
            return false;

        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, along);
        Vector3 palm = Vector3.ProjectOnPlane(neutral, along);
        if (!(palm.sqrMagnitude > .1f && palm.sqrMagnitude < 1.5f))
            return false;

        // 低垂时掌轴接近竖直，投影无法稳定判定旋转方向。
        if (up.sqrMagnitude < .0001f) return true;
        float confidence = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(up.sqrMagnitude / .2f));

        // 星点从掌中升起，尚未分离或已落至手下时避免按微小残差追转。
        Vector3 target = Vector3.ProjectOnPlane(toCenter, along);
        float tilt = 0f;
        if (target.sqrMagnitude > 1e-6f && toCenter.y > 0f)
        {
            float visible = Mathf.Clamp01(Vector3.Dot(target, up.normalized) / .06f);
            tilt = Mathf.Clamp(Vector3.SignedAngle(up, target, along), -12f, 12f) * read * visible;
        }

        // 左掌完全背向目标时优先经拇指朝上的一侧旋后。消除 ±180° 的符号翻转。
        float roll = Vector3.SignedAngle(palm, up, along);
        float turn = Mathf.Clamp(roll + tilt, -75f, 110f);
        turn = Mathf.SmoothStep(turn, 110f, Mathf.InverseLerp(-100f, -170f, roll)) * weight * confidence;
        forearm = turn * .8f;
        wrist = turn - forearm;
        return true;
    }

    /// <summary>肩轴推断本帧左侧，拒绝跨身反向的托举。星点刚点燃时尚无稳定的字心。</summary>
    public static bool OnLeft(Vector3 side, Vector3 hand, Vector3 direction, Vector3 center, float read)
    {
        return side.sqrMagnitude > 1e-6f && hand.sqrMagnitude < 4f && center.sqrMagnitude < 4f &&
            Vector3.Dot(side, hand) > 0f && Vector3.Dot(side, direction) > 0f &&
            (read == 0f || Vector3.Dot(side, center) > 0f);
    }

    /// <summary>仅在左臂和指根几何有效且无接触约束时托掌。失败后可沿用原左臂求解。</summary>
    public static bool TrySolve(PoseFrame f, Vector3 cradle, Vector3 palmDirection,
        Vector3 formationCenter, float weight, float read)
    {
        if (f == null || f.LeftHandSupport.Weight > 0f ||
            !f.HasBone(H.Chest) || !f.HasBone(H.RightUpperArm) || !f.HasBone(H.LeftUpperArm) ||
            !f.HasBone(H.LeftLowerArm) || !f.HasBone(H.LeftHand) || !f.HasBone(H.LeftMiddleProximal) ||
            !f.HasBone(H.LeftIndexProximal) || !f.HasBone(H.LeftLittleProximal)) return false;

        Vector3 P(H bone) => f.WorldMatrix(bone).GetColumn(3);
        Vector3 start = P(H.LeftUpperArm);
        Vector3 elbow = P(H.LeftLowerArm);
        Vector3 end = P(H.LeftHand);
        Vector3 ray = P(H.LeftMiddleProximal) - end;
        Vector3 fan = P(H.LeftIndexProximal) - P(H.LeftLittleProximal);
        if (!TryLeftNormal(ray, fan, out var inward)) return false;

        Vector3 side = start - P(H.RightUpperArm);
        Vector3 direction = palmDirection.normalized;
        Vector3 chest = P(H.Chest);
        float upper = (start - elbow).magnitude;
        float lower = (elbow - end).magnitude;
        if (!(weight > 0f && weight <= 1f && read >= 0f && read <= 1f &&
            upper > .001f && lower > .001f && upper + lower < 2f &&
            OnLeft(side, cradle - chest, direction, formationCenter - chest, read) &&
            Vector3.Dot(ray.normalized, direction) > -.995f)) return false;

        // 沿用旧的腕目标、屈肘平面和伸展余量。绕掌长轴翻转不改变掌心位置。
        Vector3 goal = start + Vector3.ClampMagnitude(cradle - direction * (ray.magnitude * PalmFraction)
            - start, .965f * (upper + lower));
        var armBefore = f.GetRotation(H.LeftUpperArm);
        var elbowBefore = f.GetRotation(H.LeftLowerArm);
        var wristBefore = f.GetRotation(H.LeftHand);
        var oldForearm = f.WorldRotation(H.LeftLowerArm);
        var swing = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(ray, direction), .92f * weight);
        f.SolveTwoBone(H.LeftUpperArm, H.LeftLowerArm, H.LeftHand, goal, new Vector3(.42f, -1f, .12f),
            weight, swing * f.WorldRotation(H.LeftHand));

        // 先随实际前臂搬运旧腕姿，再求指向相同、无额外拧腕的掌面。
        var carry = f.WorldRotation(H.LeftLowerArm) * Quaternion.Inverse(oldForearm);
        Vector3 wrist = P(H.LeftHand);
        Vector3 along = (P(H.LeftMiddleProximal) - wrist).normalized;
        Vector3 axis = (wrist - P(H.LeftLowerArm)).normalized;
        Vector3 neutral = Vector3.zero;
        if (axis.sqrMagnitude > .5f && along.sqrMagnitude > .5f &&
            Vector3.Dot(carry * ray.normalized, axis) > -.995f && Vector3.Dot(axis, along) > -.995f)
        {
            neutral = Quaternion.FromToRotation(axis, along) *
                (Quaternion.FromToRotation(carry * ray, axis) * (carry * inward));
        }

        Vector3 palm = wrist + along * (PalmFraction * ray.magnitude);
        if (!TryRoll(along, neutral, formationCenter - palm, weight, read, out var armRoll, out var wristRoll))
        {
            f.SetRotation(H.LeftUpperArm, armBefore);
            f.SetRotation(H.LeftLowerArm, elbowBefore);
            f.SetRotation(H.LeftHand, wristBefore);
            return false;
        }

        // 前臂轴与掌长轴一般不共线。撤掉腕继承的轴转，再绕掌长轴恢复托举量。
        float align = Vector3.SignedAngle(swing * inward, neutral, along);
        f.AddWorldRotation(H.LeftLowerArm, axis, armRoll);
        f.AddWorldRotation(H.LeftHand, axis, -armRoll);
        f.AddWorldRotation(H.LeftHand, along, align + armRoll + wristRoll);
        return true;
    }
}
#endif

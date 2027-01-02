#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// The authorization belongs to the current avatar. Continuity only transports
// measured joint position/velocity, never the old goal, grasp or activity ticket.
public sealed class R52ArmSolver : FxBody51.IArmHandoff
{
    [FxExport("body.coordinator52")]
    static FxUnit Install() => FxBody51.Assemble("body.coordinator52", () => new R52ArmSolver());

    readonly R51ArmSolver inner = new R51ArmSolver();
    // The hand inherits the rib cage and clavicle rotations before its own
    // joint solve. A simultaneous change in all three can move both wrists
    // even if the elbow and wrist channels are perfectly continuous.
    static readonly H[] Parents = { H.Spine, H.Chest, H.UpperChest, H.LeftShoulder, H.RightShoulder };
    readonly Quaternion[] committed = new Quaternion[Parents.Length];
    bool ready, following;
    public bool Following => following || inner.Following;

    public void Reset()
    {
        ready = following = false;
        inner.Reset();
    }

    public void Observe(PoseFrame frame)
    {
        inner.Observe(frame);
        ready = frame != null;
        if (!ready) { following = false; return; }
        for (int i = 0; i < Parents.Length; ++i)
            committed[i] = frame.HasBone(Parents[i]) ? frame.GetRotation(Parents[i]) : default;
    }

    void LimitParents(PoseFrame frame, float step)
    {
        following = false;
        if (!ready || frame == null || frame.LeftHandSupport.Weight > 0 || frame.RightHandSupport.Weight > 0)
            return;
        float trunk = 0, shoulder = 0;
        for (int i = 0; i < Parents.Length; ++i)
        {
            H bone = Parents[i];
            if (!frame.HasBone(bone)) continue;
            Quaternion next = frame.GetRotation(bone);
            if (!(Mathf.Abs(Quaternion.Dot(next, next) - 1) < .01f &&
                Mathf.Abs(Quaternion.Dot(committed[i], committed[i]) - 1) < .01f)) return;
            float degrees = Quaternion.Angle(committed[i], next);
            if (bone == H.LeftShoulder || bone == H.RightShoulder) shoulder = Mathf.Max(shoulder, degrees);
            else trunk += degrees;
        }
        // Use the larger of the two root-to-arm paths. The hands still
        // have separate targets. Hips, feet, head and eyes remain untouched.
        float budget = 105f * step;
        if (trunk + shoulder <= budget) return;
        float fraction = budget / (trunk + shoulder);
        for (int i = 0; i < Parents.Length; ++i)
            if (frame.HasBone(Parents[i]))
                frame.SetRotation(Parents[i], Quaternion.Slerp(committed[i], frame.GetRotation(Parents[i]), fraction));
        following = true;
    }

    public void Apply(PoseFrame frame, float dt)
    {
        // An isolated hitch is not permission to traverse the entire arc in one
        // displayed frame. Preserve real elapsed time for velocity measurement.
        if (!(dt > 0 && dt <= .25f)) { Reset(); return; }
        float step = Math.Min(dt, 1f / 30f);
        LimitParents(frame, step);
        ready = false;
        inner.ApplyBounded(frame, dt, step);
    }
}
#endif

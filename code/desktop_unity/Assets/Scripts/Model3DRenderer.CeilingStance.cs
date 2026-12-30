#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    // D only. Resolve legs on the same rig and floor as the measured A take.
    // No transform, motor, ground contact or root motion writes.
    static void CeilingLegReference(PoseFrame f, Quaternion axis, float blend,
        float prep, float chest, float ease, float turn)
    {
        if (blend <= 0 || !f.HasBone(H.Hips) ||
            !f.HasBone(H.LeftUpperLeg) || !f.HasBone(H.RightUpperLeg) ||
            !f.HasBone(H.LeftLowerLeg) || !f.HasBone(H.RightLowerLeg) ||
            !f.HasBone(H.LeftFoot) || !f.HasBone(H.RightFoot)) return;
        Vector3 P(H h) => f.WorldMatrix(h).GetColumn(3);
        var l = P(H.LeftFoot);
        var r = P(H.RightFoot);
        var lk = P(H.LeftLowerLeg);
        var rk = P(H.RightLowerLeg);
        var lh = P(H.LeftUpperLeg);
        var rh = P(H.RightUpperLeg);
        float ll = Vector3.Distance(lh,lk) + Vector3.Distance(lk,l);
        float rl = Vector3.Distance(rh,rk) + Vector3.Distance(rk,r);
        float leg = Mathf.Min(ll,rl);
        if (leg < .01f) return;
        var lateral = axis * Vector3.right;
        var back = axis * Vector3.forward;
        // Preserve ankle height and plantar angle. Keep the same lead foot
        // throughout. Open the fore/aft gap more in the profile view.
        float depth = Mathf.Lerp(.058f,.205f,Mathf.SmoothStep(0,1,(back.x+.64f)/1.45f));
        var half = (lateral*.083f + back*(depth*.5f)) * leg;
        var middle = .5f*(l+r);
        var left = Vector3.Lerp(l,middle+half,blend);
        var right = Vector3.Lerp(r,middle-half,blend);
        left.y = l.y;
        right.y = r.y;
        var lrot = f.WorldRotation(H.LeftFoot);
        var rrot = f.WorldRotation(H.RightFoot);

        // Shift towards the supporting leg. Counter-tilt the pelvis against
        // the upper-body line. Keep the knee slightly soft at full height.
        float weight = turn*(1-.66f*chest-.28f*prep);
        f.AddWorldRotation(H.Hips,back,2.45f*weight*blend);
        lh = P(H.LeftUpperLeg);
        rh = P(H.RightUpperLeg);
        var shift = lateral*(leg*.053f*weight) + back*(leg*(.035f*weight+.023f*prep));
        float Limit(Vector3 hip,Vector3 ankle,float len)
        {
            var span = Vector3.ProjectOnPlane(hip+shift-ankle,Vector3.up);
            float reach = len*(.994f+.003f*chest);
            return ankle.y + Mathf.Sqrt(Mathf.Max(0,reach*reach-span.sqrMagnitude)) - hip.y;
        }
        float drop = Mathf.Min(Limit(lh,left,ll), Limit(rh,right,rl));
        shift.y = Mathf.Clamp(drop - leg*(.032f*prep+.016f*ease),-.085f*leg,.025f*leg);
        // Convert a world delta through the pose frame's parent basis, not
        // the previous committed transform. Account for imported root scale.
        var position = f.HipsLocalPosition;
        var origin = P(H.Hips);
        Vector3 Basis(Vector3 dir)
        {
            f.HipsLocalPosition = position + dir;
            return P(H.Hips) - origin;
        }
        var basis = Matrix4x4.identity;
        basis.SetColumn(0,Basis(Vector3.right));
        basis.SetColumn(1,Basis(Vector3.up));
        basis.SetColumn(2,Basis(Vector3.forward));
        f.HipsLocalPosition = position + basis.inverse.MultiplyVector(shift)*blend;
        f.SolveTwoBone(H.LeftUpperLeg,H.LeftLowerLeg,H.LeftFoot,left,
            -back+lateral*.13f,1f,lrot);
        f.SolveTwoBone(H.RightUpperLeg,H.RightLowerLeg,H.RightFoot,right,
            -back-lateral*.16f,1f,rrot);
    }
}
#endif

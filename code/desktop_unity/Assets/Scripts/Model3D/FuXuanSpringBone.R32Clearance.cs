#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class FuXuanSpringBone
{
    // The last complete sleeve solve is read-only. The normal spring pass
    // still resolves the garment against this frame's committed body.
    internal bool ClearsR32Garment(bool left, R32Garment.Arm original, R32Garment.Arm candidate)
    {
        if (!HasLifeSleeves || _sleeveFrame != Time.frameCount-1 || _skirtSegments.Count == 0) return false;
        var fore = left ? _forearmL : _forearmR;
        var palm = left ? _leftPalm : _rightPalm;
        if (fore == null || !(fore.Radius > 0 && palm.Radius > 0)) return false;
        bool Clears(ChainNode node)
        {
            float cloth = Mathf.Min(node.Radius, palm.Radius * .45f);
            return R32Garment.Clears(original, candidate, node.AnchorWorld,
                node.CurTipWorld - node.AnchorWorld, fore.Radius + Mathf.Min(.012f, .35f * node.Radius),
                palm.Radius + cloth, .68f * palm.Radius + cloth);
        }
        foreach (var panel in _sleevePanels)
            if (!Clears(panel.Node)) return false;
        foreach (var node in _skirtSegments)
            if (!Clears(node)) return false;
        foreach (var trim in _sleeveTrim)
            if (!R32Garment.Clears(original, candidate, trim.A, trim.B - trim.A,
                fore.Radius + trim.Radius, palm.Radius + trim.Radius, .68f * palm.Radius + trim.Radius))
                return false;
        return true;
    }

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
    // Isolated observation only. Record the worst loss of space against the
    // same previously solved rods. Never advance a chain or write the pose.
    internal Vector3 ReadR32Obstacle(bool left, R32Garment.Arm old, R32Garment.Arm next)
    {
        var fore = left ? _forearmL : _forearmR;
        var palm = left ? _leftPalm : _rightPalm;
        if (!HasLifeSleeves || _sleeveFrame != Time.frameCount-1 || _skirtSegments.Count == 0 ||
            fore == null || !(fore.Radius > 0 && palm.Radius > 0)) return new Vector3(-1,0,0);
        Vector3 worst = default;
        float loss = 0;
        void Test(int id, Vector3 anchor, Vector3 rod, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float size)
        {
            float after = M19SleeveMath.Separation(anchor,rod,c,d,out _,0).magnitude-size;
            if (after >= loss) return;
            float before = M19SleeveMath.Separation(anchor,rod,a,b,out _,0).magnitude-size;
            float delta = after-Mathf.Min(0,before);
            if (delta >= loss) return;
            loss = delta;
            worst = new Vector3(id,before,after);
        }
        void Probe(int id, Vector3 origin, Vector3 rod, float radius, float cloth)
        {
            Test(id+1,origin,rod,old.Elbow,old.Wrist,next.Elbow,next.Wrist,fore.Radius+radius);
            Test(id+2,origin,rod,old.Wrist,old.Knuckle,next.Wrist,next.Knuckle,palm.Radius+cloth);
            Test(id+3,origin,rod,old.Knuckle,old.Tip,next.Knuckle,next.Tip,.68f*palm.Radius+cloth);
        }
        void Strand(int id, ChainNode n) => Probe(id,n.AnchorWorld,n.CurTipWorld-n.AnchorWorld,
            Mathf.Min(.012f,.35f*n.Radius),Mathf.Min(n.Radius,palm.Radius*.45f));
        foreach (var p in _sleevePanels) Strand(10,p.Node);
        foreach (var rod in _skirtSegments) Strand(20,rod);
        foreach (var trim in _sleeveTrim) Probe(30,trim.A,trim.B-trim.A,trim.Radius,trim.Radius);
        return worst;
    }
#endif
}
#endif

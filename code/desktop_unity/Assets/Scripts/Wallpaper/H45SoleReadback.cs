#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// Optional H45 observation only. Bind with the actor's existing neutral bake,
// before changing body scale. World Y is stage up. A fixed surface vertex is
// tracked for slip; the lowest candidate can change as a foot rolls. Neither
// quantity is a contact flag, proof of load, nor a per-frame BakeMesh result.
public sealed class H45SoleReadback
{
    public const string Fields = ",soleMask45,heelLX45,heelLY45,heelLZ45,heelLMin45,foreLX45,foreLY45,foreLZ45,foreLMin45" +
                                 ",heelRX45,heelRY45,heelRZ45,heelRMin45,foreRX45,foreRY45,foreRZ45,foreRMin45";
    public const string Missing = ",0,,,,,,,,,,,,,,,,";
    const string Empty = ",,,,";
    readonly Side left, right;
    public string Mapping { get; }

    H45SoleReadback(string reason) => Mapping = "missing=" + reason;

    H45SoleReadback(Side l, Side r, int count)
    {
        left = l;
        right = r;
        Mapping = "source=bake+linear-skin-estimate noMorphCorrection vertices=" + count +
                  " samples=meshIndex:toeWeight(first=fixed) L=" + l.Map + " R=" + r.Map;
    }

    public static H45SoleReadback Bind(Animator rig, SkinnedMeshRenderer skin, Mesh baked)
    {
        if (!rig || !rig.isHuman || !skin || !skin.sharedMesh || !baked ||
            skin.sharedMesh.vertexCount != baked.vertexCount || baked.vertexCount == 0)
            return new H45SoleReadback("rig-or-bake");
        if (skin.quality == SkinQuality.Bone1 ||
            (skin.quality == SkinQuality.Auto && QualitySettings.skinWeights == SkinWeights.OneBone))
            return new H45SoleReadback("single-weight-renderer");

        // The model may have Read/Write disabled. Only the existing bake's
        // positions and triangles are read. Never replace missing skin data
        // with ankle offsets or with transforms taken from the other actor.
        var mesh = skin.sharedMesh;
        BoneWeight[] weights;
        Matrix4x4[] bind;
        try
        {
            weights = mesh.boneWeights;
            bind = mesh.bindposes;
        }
        catch (UnityException) { return new H45SoleReadback("skin-data-unavailable"); }
        var bones = skin.bones;
        if (weights == null || weights.Length != baked.vertexCount || bind == null ||
            bones == null || bind.Length != bones.Length)
            return new H45SoleReadback("weights-or-bind");
        var world = baked.vertices;
        var triangles = baked.triangles;
        Matrix4x4 m = skin.localToWorldMatrix;
        for (int i = 0; i < world.Length; i++) world[i] = m.MultiplyPoint3x4(world[i]);

        Side Build(HumanBodyBones a, HumanBodyBones b) => new Side(rig.GetBoneTransform(a),
            rig.GetBoneTransform(b), bones, bind, world, weights, triangles);
        return new H45SoleReadback(Build(HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
            Build(HumanBodyBones.RightFoot, HumanBodyBones.RightToes), world.Length);
    }

    sealed class Side
    {
        readonly Transform foot, toe;
        readonly Matrix4x4 bindF, bindT;
        readonly Patch heel, fore;
        public readonly string Map;

        public Side(Transform f, Transform t, Transform[] bones, Matrix4x4[] bind,
            Vector3[] world, BoneWeight[] weights, int[] triangles)
        {
            int fi = Array.IndexOf(bones, f), ti = Array.IndexOf(bones, t);
            if (!f || !t || fi < 0 || ti < 0 || fi == ti || Array.LastIndexOf(bones, f) != fi ||
                Array.LastIndexOf(bones, t) != ti)
            {
                Map = "missing-foot-or-toes";
                return;
            }
            foot = f;
            toe = t;
            bindF = bind[fi];
            bindT = bind[ti];
            var mf = f.localToWorldMatrix * bindF;
            var mt = t.localToWorldMatrix * bindT;
            Patch Choose(bool front) => Patch.Select(front, fi, ti, f.position, t.position,
                mf, mt, world, weights, triangles);
            heel = Choose(false);
            fore = Choose(true);
            Map = $"bones({fi},{ti}) heel[{heel.Map}] fore[{fore.Map}]";
        }

        public void Preview(PoseFrame pose, HumanBodyBones ankle, HumanBodyBones toes,
            out Sample rear, out Sample front)
        {
            rear = front = default;
            if (!foot || !toe) return;
            Matrix4x4 f = pose.WorldMatrix(ankle)*bindF, t = pose.WorldMatrix(toes)*bindT;
            rear = heel.Read(f,t);
            front = fore.Read(f,t);
        }

        public void Read(out Sample rear, out Sample front)
        {
            rear = front = default;
            if (!foot || !toe) return;
            Matrix4x4 f = foot.localToWorldMatrix * bindF, t = toe.localToWorldMatrix * bindT;
            rear = heel.Read(f, t);
            front = fore.Read(f, t);
        }
    }

    public readonly struct Sample
    {
        public readonly bool Valid;
        public readonly Vector3 Fixed;
        public readonly float LowY;

        public Sample(Vector3 point, float minimum)
        {
            Valid = true;
            Fixed = point;
            LowY = minimum;
        }

        internal string Csv => Valid ? FormattableString.Invariant(
            $",{Fixed.x:F6},{Fixed.y:F6},{Fixed.z:F6},{LowY:F6}") : Empty;
    }

    public static string Csv(Sample lh, Sample lf, Sample rh, Sample rf)
    {
        int mask = (lh.Valid ? 1 : 0) | (lf.Valid ? 2 : 0) | (rh.Valid ? 4 : 0) | (rf.Valid ? 8 : 0);
        return "," + mask.ToString(CultureInfo.InvariantCulture) + lh.Csv + lf.Csv + rh.Csv + rf.Csv;
    }

    // Same committed surface patches as Trace(), without building a CSV row.
    internal bool Read(out Sample lh, out Sample lf, out Sample rh, out Sample rf)
    {
        lh = lf = rh = rf = default;
        if (left == null || right == null) return false;
        left.Read(out lh, out lf);
        right.Read(out rh, out rf);
        return lh.Valid && lf.Valid && rh.Valid && rf.Valid;
    }

    public string Trace()
    {
        if (left == null || right == null) return Missing;
        left.Read(out var lh, out var lf);
        right.Read(out var rh, out var rf);
        return Csv(lh, lf, rh, rf);
    }

    // Preview the same surface patches in the pending PoseFrame. The measured
    // telemetry above still comes from the independently committed transforms.
    internal bool Preview(PoseFrame pose, out Sample lh, out Sample lf, out Sample rh, out Sample rf)
    {
        lh = lf = rh = rf = default;
        if (left == null || right == null || !pose.HasRootPose) return false;
        left.Preview(pose,HumanBodyBones.LeftFoot,HumanBodyBones.LeftToes,out lh,out lf);
        right.Preview(pose,HumanBodyBones.RightFoot,HumanBodyBones.RightToes,out rh,out rf);
        return lh.Valid && lf.Valid && rh.Valid && rf.Valid;
    }

    // Data-only path, also used by CPU tests. Matrices map the original mesh
    // vertex to world (current bone.localToWorld * its authored bind pose).
    public sealed class Patch
    {
        readonly List<(int id, float toe, Vector3 rest)> points = new List<(int, float, Vector3)>(16);
        public int Count => points.Count;
        public int FixedIndex => Count == 0 ? -1 : points[0].id;
        internal string Map => Count == 0 ? "missing" : string.Join(" ", points.ConvertAll(p =>
            FormattableString.Invariant($"{p.id}:{p.toe:G8}")));

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static bool Finite(Vector3 p) => Finite(p.x) && Finite(p.y) && Finite(p.z);
        static bool HasVolume(Matrix4x4 m)
        {
            var area = Vector3.Cross(m.MultiplyVector(Vector3.right), m.MultiplyVector(Vector3.up));
            float volume = Vector3.Dot(area, m.MultiplyVector(Vector3.forward));
            return Finite(volume) && volume != 0;
        }

        // Only accept vertices wholly owned by this side's Foot and Toes.
        static float ToeWeight(BoneWeight b, int f, int t)
        {
            float sum = 0, toe = 0;
            bool Add(int id, float w)
            {
                if (w == 0) return true;
                if (!(w > 0) || (id != f && id != t)) return false;
                sum += w;
                if (id == t) toe += w;
                return true;
            }
            return Add(b.boneIndex0, b.weight0) && Add(b.boneIndex1, b.weight1) &&
                   Add(b.boneIndex2, b.weight2) && Add(b.boneIndex3, b.weight3) &&
                   Math.Abs(sum - 1) <= .001f ? toe / sum : -1;
        }

        static Vector3 Blend(Vector3 f, Vector3 t, float w) => f * (1 - w) + t * w;

        // Calibration can already contain a non-bind pose. Invert the weighted
        // affine transform once per selected vertex. Applying each inverse
        // separately to a blended point causes a drift when the toe bends.
        static bool Unskin(Matrix4x4 f, Matrix4x4 t, float w, Vector3 point, out Vector3 rest)
        {
            rest = default;
            Vector3 Axis(Vector3 axis) => Blend(f.MultiplyVector(axis), t.MultiplyVector(axis), w);
            var x = Axis(Vector3.right);
            var y = Axis(Vector3.up);
            var z = Axis(Vector3.forward);
            var v = point - Blend(f.MultiplyPoint3x4(Vector3.zero), t.MultiplyPoint3x4(Vector3.zero), w);
            float det = Vector3.Dot(x, Vector3.Cross(y, z));
            if (!(Math.Abs(det) > 1e-6f * x.magnitude * y.magnitude * z.magnitude)) return false;
            rest = new Vector3(Vector3.Dot(v, Vector3.Cross(y, z)), Vector3.Dot(v, Vector3.Cross(z, x)),
                Vector3.Dot(v, Vector3.Cross(x, y))) / det;
            return Finite(rest);
        }

        public static Patch Select(bool front, int fi, int ti, Vector3 foot, Vector3 toe,
            Matrix4x4 f, Matrix4x4 t, Vector3[] world, BoneWeight[] weights, int[] triangles)
        {
            var result = new Patch();
            if (fi < 0 || ti < 0 || fi == ti || world == null || weights == null || !HasVolume(f) || !HasVolume(t) ||
                weights.Length != world.Length || triangles == null || triangles.Length % 3 != 0)
                return result;
            var axis = toe - foot;
            axis.y = 0;
            float span = axis.magnitude;
            if (!(span > 0) || !Finite(span)) return result;
            axis /= span;
            var across = Vector3.Cross(Vector3.up, axis);
            var shares = new float[world.Length];
            float bottom = float.PositiveInfinity;
            for (int i = 0; i < world.Length; i++)
            {
                shares[i] = -1;
                if (!(world[i].y < Math.Min(foot.y, toe.y))) continue;
                var rel = world[i] - foot;
                float along = Vector3.Dot(rel, axis);
                // Heel behind the ankle; forefoot from midfoot to past the toe.
                if (!(Math.Abs(Vector3.Dot(rel, across)) <= span && along >= -span &&
                    along <= 2 * span && (front ? along >= .5f * span : along <= 0))) continue;
                shares[i] = ToeWeight(weights[i], fi, ti);
                if (shares[i] >= 0) bottom = Math.Min(world[i].y, bottom);
            }
            if (!Finite(bottom)) return result;

            // Require an actual lower-facing surface, not an isolated vertex.
            // Winding varies for two-sided PMX sheets. Bound the band by the
            // measured foot span, not actor, material, frame or world units.
            var rim = new bool[world.Length];
            bool Near(int i) => (uint)i < world.Length && shares[i] >= 0 && world[i].y <= bottom + span / 5;
            for (int k = 0; k < triangles.Length; k += 3)
            {
                int a = triangles[k], b = triangles[k + 1], c = triangles[k + 2];
                if (!Near(a) || !Near(b) || !Near(c)) continue;
                float area = Math.Abs(Vector3.Cross(world[b] - world[a], world[c] - world[a]).y);
                if (area > 1e-6f * span * span) rim[a] = rim[b] = rim[c] = true;
            }
            var ids = new List<int>();
            bool owned = false;
            for (int i = 0; i < rim.Length; i++)
                if (rim[i])
                {
                    ids.Add(i);
                    if (front ? shares[i] > 0 : shares[i] < 1) owned = true;
                }
            if (!owned) return result;

            // The first point stays fixed. For the patch minimum, keep only
            // support vertices on a small grid of slopes about the ankle and
            // toe. Sampling the toe term matters on flexible forefeet. This
            // grid selects geometry at bind, never drives a joint at runtime.
            float[] forward = { 0, -2f/3, 2f/3, -1f/3, 1f/3, -1f/6, 1f/6 };
            float[] side = { 0, -1f/3, 1f/3, -1f/6, 1f/6 };
            float[] flex = { 0, -1f/3, 1f/3 };
            var sampled = new HashSet<int>();
            foreach (float pitch in forward)
            foreach (float roll in side)
            foreach (float bend in flex)
            {
                var slope = pitch * axis + roll * across;
                int best = -1;
                float min = float.PositiveInfinity;
                foreach (int i in ids)
                {
                    float cost = world[i].y + Vector3.Dot(world[i] - foot, slope) +
                                 bend * shares[i] * Vector3.Dot(world[i] - toe, axis);
                    if (cost < min) { min = cost; best = i; }
                }
                if (best < 0 || (result.Count == 0 && min > bottom + .01f * span)) return new Patch();
                if (!sampled.Add(best)) continue;
                float ratio = shares[best];
                if (!Unskin(f, t, ratio, world[best], out var rest)) return new Patch();
                result.points.Add((best, ratio, rest));
                if (result.Count == 20) return result;
            }
            return result;
        }

        public Sample Read(Matrix4x4 f, Matrix4x4 t)
        {
            if (Count == 0 || !HasVolume(f) || !HasVolume(t)) return default;
            Vector3 fixedPoint = default;
            float low = float.PositiveInfinity;
            for (int i = 0; i < Count; i++)
            {
                var p = points[i];
                var next = Blend(f.MultiplyPoint3x4(p.rest), t.MultiplyPoint3x4(p.rest), p.toe);
                if (!Finite(next)) return default;
                if (i == 0) fixedPoint = next;
                low = Math.Min(low, next.y);
            }
            return new Sample(fixedPoint, low);
        }
    }
}
#endif

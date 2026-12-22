using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FuXuanPet.StarMaking
{
    /// <summary>
    /// SC02 · 掌中光尘通用几何与光效视图（Overlay Camera 在 -Z 朝 +Z 观测）。
    /// 提供具有真实前后深度透明遮挡、视角相关明暗金边、旋转可辨螺旋/棱纹纹理，
    /// 以及从掌心真实世界坐标向构造体汇聚/随体流转的多色光尘，完全独立于特定题型或物体。
    /// </summary>
    public sealed class LightcraftView : IDisposable
    {
        private struct SortedTri
        {
            public int TemplateIndex;
            public float DepthZ;
        }

        // Inspirational harmonic accents echoing Model3DRenderer.LifeScene (Cream / Dusk Plum / Rose)
        private static readonly Color32 WarmCream = new Color32(255, 248, 211, 255);
        private static readonly Color32 RoseMist = new Color32(255, 139, 204, 245);
        private static readonly Color32 DuskShadow = new Color32(72, 28, 108, 255);
        private static readonly Vector3 KeyLightDir = new Vector3(-0.48f, 0.72f, -0.50f).normalized;

        private readonly int _layer;
        private readonly GameObject _node;
        private readonly Mesh _mesh;
        private readonly Material _material;
        private readonly MeshRenderer _renderer;

        private readonly List<Vector3> _verts = new List<Vector3>(2400);
        private readonly List<Color32> _colors = new List<Color32>(2400);
        private readonly List<int> _tris = new List<int>(3600);

        private readonly List<Vector3> _xformOuter = new List<Vector3>(512);
        private readonly List<Vector3> _xformInner = new List<Vector3>(512);
        private readonly List<Vector3> _xformNormals = new List<Vector3>(512);
        private readonly List<SortedTri> _sortedTris = new List<SortedTri>(1024);

        private LightcraftShapeMeshData _shape;
        private Color _baseColor = new Color(0.62f, 0.45f, 1.0f, 1.0f);
        private Color _rimColor = new Color(1.0f, 0.82f, 0.49f, 1.0f);
        private float _animTime;
        private float _equator, _radius;
        public float AngularVelocity { get; set; }
        private bool _disposed;

        public LightcraftView(int layer)
        {
            _layer = layer;
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                return;
            }

            const HideFlags flags = HideFlags.HideAndDontSave;
            _node = new GameObject("LightcraftObject") { layer = _layer, hideFlags = flags };
            _node.SetActive(false);

            _mesh = new Mesh { name = "LightcraftDynamicMesh", hideFlags = flags };
            _mesh.MarkDynamic();
            _node.AddComponent<MeshFilter>().sharedMesh = _mesh;

            _material = new Material(shader) { mainTexture = Texture2D.whiteTexture, hideFlags = flags };
            _renderer = _node.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = _material;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
        }

        public bool Available
        {
            get { return !_disposed && _node != null && _mesh != null; }
        }

        public void SetShape(
            float[] profile,
            int facets,
            int lobes,
            float twist,
            Color baseColor,
            Color rimColor,
            int seed)
        {
            if (_disposed) return;

            _baseColor = SanitizeColor(baseColor, _baseColor);
            _rimColor = SanitizeColor(rimColor, _rimColor);
            _shape = LightcraftShapeMeshData.Build(profile, facets, lobes, twist, seed);
            _radius=AngularVelocity=0f;
            for(int j=0;j<profile.Length-1;j+=2)
                if(profile[j+1]>_radius){_radius=profile[j+1];_equator=profile[j]-.5f;}
            _animTime = 0f;
        }

        public void Draw(Vector3 center, Quaternion rotation, float size, float formation, Vector3 source, float dt)
        {
            if (_disposed || _node == null || _mesh == null) return;

            if (_shape == null || !_shape.Valid ||
                !IsFiniteVec3(center) || !IsFiniteVec3(source) ||
                float.IsNaN(size) || float.IsInfinity(size) || size <= 0.0005f ||
                float.IsNaN(formation) || float.IsInfinity(formation) || formation <= 0.001f)
            {
                if (_node.activeSelf) _node.SetActive(false);
                return;
            }

            float safeDt = (!float.IsNaN(dt) && !float.IsInfinity(dt) && dt > 0f) ? Mathf.Min(dt, 0.1f) : 0f;
            _animTime += safeDt;

            float form = Mathf.Clamp01(formation);
            float bodyPresence = SmoothStep(Mathf.InverseLerp(0.37f, 0.96f, form));
            float rimPresence = SmoothStep(Mathf.InverseLerp(0.26f, 0.84f, form));
            float dustPresence = SmoothStep(Mathf.InverseLerp(0.01f, 0.35f, form));

            // Set node at center (which already contains isolatedWorldOrigin). Local vertices are scaled by size.
            if (!_node.activeSelf) _node.SetActive(true);
            _node.transform.SetPositionAndRotation(center, Quaternion.identity);

            Vector3 palmLocal = source - center;
            float safeSize = Mathf.Clamp(size, 0.002f, 2.5f);
            float scalePulse = 0.84f + 0.16f * form;
            float effectiveSize = safeSize * scalePulse;

            _verts.Clear();
            _colors.Clear();
            _tris.Clear();

            // 1. Controlled subtle atmosphere halo behind object (+Z), soft enough never to obscure silhouette at 45px..140px
            float haloStrength = form * (0.20f + 0.06f * Mathf.Sin(_animTime * 2.4f));
            AddSubtleHalo(new Vector3(0f, 0f, effectiveSize * 0.22f), effectiveSize * 0.56f, Blend32(_baseColor, WarmCream, 0.35f, haloStrength));

            // 2. Transform outer/inner shell vertices to view-aligned local frame around center
            TransformTemplateVertices(rotation, effectiveSize);

            // 3. Draw depth-sorted inner luminous core + translucent outer faceted skin (largest +Z first -> smallest -Z last)
            if (bodyPresence > 0.01f)
            {
                BuildSortedBody(bodyPresence);
            }

            // 4. Draw crisp gilded/iridescent seam ribs & silhouette highlights (keeps rotation legible at 45px!)
            if (rimPresence > 0.01f)
            {
                BuildGildedSeams(effectiveSize, rimPresence);
            }

            // 5. Flowing multi-color light dust from palm world `source` spiraling into the forming object & orbiting ribs
            if (dustPresence > 0.01f)
            {
                BuildLightDustStreams(rotation, effectiveSize, form, dustPresence, palmLocal);
                if(AngularVelocity>4f) DrawWake(rotation,effectiveSize,bodyPresence);
            }

            _mesh.Clear();
            if (_verts.Count > 0 && _tris.Count > 0)
            {
                _mesh.SetVertices(_verts);
                _mesh.SetColors(_colors);
                _mesh.SetTriangles(_tris, 0, true);
            }
        }

        private void TransformTemplateVertices(Quaternion rotation, float scale)
        {
            _xformOuter.Clear();
            _xformInner.Clear();
            _xformNormals.Clear();

            List<LightcraftVertexSample> outer = _shape.OuterVertices;
            List<LightcraftVertexSample> inner = _shape.InnerVertices;
            for (int i = 0; i < outer.Count; i++)
            {
                _xformOuter.Add(rotation * (outer[i].LocalPos * scale));
                _xformInner.Add(rotation * (inner[i].LocalPos * scale));
                Vector3 rn = rotation * outer[i].LocalNormal;
                _xformNormals.Add(rn.sqrMagnitude > 1e-5f ? rn.normalized : Vector3.back);
            }
        }

        private void BuildSortedBody(float bodyPresence)
        {
            _sortedTris.Clear();
            List<LightcraftTriTemplate> templates = _shape.Triangles;

            for (int i = 0; i < templates.Count; i++)
            {
                LightcraftTriTemplate tri = templates[i];
                List<Vector3> buf = tri.IsInnerCore ? _xformInner : _xformOuter;
                float avgZ = (buf[tri.A].z + buf[tri.B].z + buf[tri.C].z) * 0.333333f;
                // Slightly bias inner core vs backface so back outer shell precedes inner core precedes front outer shell
                _sortedTris.Add(new SortedTri { TemplateIndex = i, DepthZ = avgZ });
            }

            // Camera looks from -Z toward +Z -> descending DepthZ paints far-to-near cleanly
            _sortedTris.Sort((x, y) => y.DepthZ.CompareTo(x.DepthZ));

            Color shadowTone = Color.Lerp(_baseColor, ToColor(DuskShadow), 0.73f);
            Color warmCore = Color.Lerp(_rimColor, ToColor(WarmCream), 0.60f);

            for (int s = 0; s < _sortedTris.Count; s++)
            {
                LightcraftTriTemplate tri = templates[_sortedTris[s].TemplateIndex];
                if (tri.IsInnerCore)
                {
                    Vector3 pa = _xformInner[tri.A];
                    Vector3 pb = _xformInner[tri.B];
                    Vector3 pc = _xformInner[tri.C];

                    float key = Mathf.Clamp01(Vector3.Dot((_xformNormals[tri.A] + _xformNormals[tri.B] + _xformNormals[tri.C]).normalized, KeyLightDir) * 0.5f + 0.5f);
                    Color coreCol = Color.Lerp(Color.Lerp(shadowTone, _baseColor, 0.5f), warmCore, key * 0.72f);
                    Color32 c32 = ToColor32(coreCol, bodyPresence * 0.62f * tri.FacetShade);
                    EmitTriangle(pa, pb, pc, c32, c32, c32);
                }
                else
                {
                    Vector3 pa = _xformOuter[tri.A];
                    Vector3 pb = _xformOuter[tri.B];
                    Vector3 pc = _xformOuter[tri.C];

                    Color32 ca = ShadeOuterVertex(tri.A, shadowTone, warmCore, bodyPresence, tri.FacetShade);
                    Color32 cb = ShadeOuterVertex(tri.B, shadowTone, warmCore, bodyPresence, tri.FacetShade);
                    Color32 cc = ShadeOuterVertex(tri.C, shadowTone, warmCore, bodyPresence, tri.FacetShade);
                    EmitTriangle(pa, pb, pc, ca, cb, cc);
                }
            }
        }

        private Color32 ShadeOuterVertex(int idx, Color shadowTone, Color warmCore, float presence, float facetShade)
        {
            LightcraftVertexSample sample = _shape.OuterVertices[idx];
            Vector3 n = _xformNormals[idx];

            // Camera looks from -Z toward +Z, so camera direction vector from surface is Vector3.back (0, 0, -1).
            float facingView = Vector3.Dot(n, Vector3.back);
            float fresnel = Mathf.Pow(1f - Mathf.Abs(facingView), 1.75f);
            float keyLight = Mathf.Clamp01(Vector3.Dot(n, KeyLightDir) * 0.55f + 0.45f);

            // Axial + rib modulation makes rotation crisp and unmistakable even at 45px
            float axialGrad = 0.76f + 0.24f * sample.V;
            float ribHighlight = sample.IsAccentRib ? 0.12f : 0f;

            Color bodyMix = Color.Lerp(shadowTone, _baseColor, keyLight * facetShade * axialGrad);
            bodyMix = Color.Lerp(bodyMix, warmCore, Mathf.Clamp01(keyLight * 0.25f + ribHighlight));
            bodyMix = Color.Lerp(bodyMix, _rimColor, fresnel * 0.60f);
            float specular = Mathf.Pow(Mathf.Max(0f,Vector3.Dot(n,(KeyLightDir+Vector3.back).normalized)),19);
            bodyMix = Color.Lerp(bodyMix,ToColor(WarmCream),specular*.75f);

            // Back faces slightly softer alpha so inner core & front shell read with crystalline depth
            float frontBackAlpha = facingView >= 0f ? 0.87f : 0.27f;
            float alpha = presence * Mathf.Clamp01(frontBackAlpha + fresnel * 0.28f);
            return ToColor32(bodyMix, alpha);
        }

        private void BuildGildedSeams(float effectiveSize, float rimPresence)
        {
            // Keep line width crisp at both 45px (~0.07m) and 140px (~0.24m)
            float baseWidth = Mathf.Clamp(effectiveSize * 0.022f, 0.0018f, 0.0068f);
            List<LightcraftSeamEdge> seams = _shape.SeamEdges;

            for (int i = 0; i < seams.Count; i++)
            {
                LightcraftSeamEdge seam = seams[i];
                Vector3 a = _xformOuter[seam.A];
                Vector3 b = _xformOuter[seam.B];
                if ((a - b).sqrMagnitude < 1e-8f) continue;

                // Nudge slightly toward viewer (-Z) so gilded hems stay razor-sharp without z-fighting
                Vector3 na = _xformNormals[seam.A];
                Vector3 nb = _xformNormals[seam.B];
                float facing = (na.z + nb.z) * 0.5f; // < 0 means facing camera (-Z)
                float visFactor = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.25f,-.1f,facing));

                float fresnelBoost = 0.55f + 0.45f * (1f - Mathf.Abs(facing));
                Color edgeCol = Color.Lerp(_rimColor, ToColor(WarmCream), (seam.IsRim ? 0.38f : 0.16f) * fresnelBoost);
                float alpha = rimPresence * visFactor * (seam.IsRim ? 0.94f : 0.46f);
                Color32 ca = ToColor32(edgeCol, alpha);
                Color32 cb = ToColor32(Color.Lerp(_rimColor, _baseColor, 0.22f), alpha * 0.92f);

                Vector3 push = new Vector3(0f, 0f, -baseWidth * 0.35f);
                EmitRibbon(a + push, b + push, baseWidth * seam.Weight, ca, cb);
            }
        }

        // An afterglow from a single moving facet on the broadest ring. Its
        // angle follows the body, not the scene clock. Occlude the far arc.
        private void DrawWake(Quaternion rotation,float size,float presence)
        {
            float energy=Mathf.Clamp01(AngularVelocity/235f)*presence;
            float length=Mathf.Min(2.75f,.0062f*AngularVelocity);
            Vector3 last=default;
            Color32 previous=default;
            for(int j=0;j<=24;j++)
            {
                float t=j/24f;
                float theta=length*t;
                Vector3 normal=rotation*new Vector3(Mathf.Cos(theta),0,Mathf.Sin(theta));
                Vector3 pos=size*(rotation*Vector3.up*_equator+normal*(_radius*1.083f+.014f));
                float power=energy*(1f-t)*Mathf.InverseLerp(.26f,-.1f,normal.z);
                Color32 stroke=ToColor32(Color.Lerp(ToColor(WarmCream),ToColor(RoseMist),t),power);
                if(j>0) EmitRibbon(last,pos,Mathf.Lerp(.011f,.003f,t),previous,stroke);
                else
                {
                    AddSubtleHalo(pos,.051f,Fade(stroke,.64f));
                    AddSubtleHalo(pos,.015f,stroke);
                }
                previous=stroke;last=pos;
            }
        }

        private void BuildLightDustStreams(
            Quaternion rotation,
            float effectiveSize,
            float formation,
            float dustPresence,
            Vector3 palmLocal)
        {
            List<LightcraftDustMote> motes = _shape.DustMotes;
            float starRadiusBase = Mathf.Clamp(effectiveSize * 0.066f, 0.011f, 0.017f);
            float palmDist = palmLocal.magnitude;
            bool hasPalmSource = palmDist > 0.005f && palmDist < 2.2f;
            Vector3 boundedPalm = hasPalmSource ? palmLocal : new Vector3(0f, -effectiveSize * 0.65f, -effectiveSize * 0.1f);

            for (int i = 0; i < motes.Count; i++)
            {
                LightcraftDustMote mote = motes[i];
                // Continuous periodic flow: some motes actively stream in from palm toward object; others settle & orbit surface
                float cycle = (_animTime * 0.52f + i * 0.071f);
                float frac = cycle - Mathf.Floor(cycle);
                float gatherT = SmoothStep(Mathf.Clamp01((formation - 0.05f) * 1.15f));

                float angle = mote.BasePhase + _animTime * mote.OrbitSpeed;
                Vector3 targetLocal = _shape.SampleSurfacePoint(mote.AxialV, angle, mote.RadiusBias) * effectiveSize;
                Vector3 targetPos = rotation * targetLocal;

                // Blend between spiral inflow from palm `source` and object-attached rotating constellation orbit
                float streamMix = Mathf.Lerp(frac, 1f - 0.28f * (1f - frac), gatherT);
                float arcEnv = Mathf.Sin(streamMix * Mathf.PI);
                Vector3 tangentSide = Vector3.Cross((targetPos - boundedPalm).normalized, Vector3.back);
                if (tangentSide.sqrMagnitude < 1e-4f) tangentSide = Vector3.right;
                Vector3 spiralOffset = tangentSide * (mote.SideSign * mote.ArcLift * effectiveSize * arcEnv)
                                     + Vector3.up * (mote.ArcLift * 0.45f * effectiveSize * arcEnv);

                Vector3 pos = Vector3.Lerp(boundedPalm, targetPos, SmoothStep(streamMix)) + spiralOffset * (1f - 0.45f * gatherT);

                float twinkle = 0.68f + 0.32f * Mathf.Sin(_animTime * 4.2f + mote.BasePhase * 3f);
                float r = starRadiusBase * mote.SizeScale * (0.65f + 0.45f * twinkle);
                float alpha = dustPresence * twinkle * (streamMix < 0.12f ? streamMix / 0.12f : 1f) * (1f-.32f*gatherT);

                Color32 moteEdge = PickDustColor(mote.ColorMixKind, alpha);
                Color32 moteHeart = Fade(WarmCream, alpha);

                Vector3 radial=targetPos;
                radial.z=0;
                pos+=radial.normalized*(.025f+effectiveSize*.22f)*(.5f+.5f*Mathf.Sin(angle*1.4f+i));
                // A luminous point with a diffused envelope, with only sparse diffraction.
                AddSubtleHalo(pos,r*2.2f,Fade(moteEdge,.43f));
                AddSubtleHalo(pos,r*.77f,moteHeart);
                if(i%9==0)EmitStarGlint(pos,r*1.32f,_animTime*mote.OrbitSpeed*.7f,moteEdge,moteHeart);

                if (streamMix < 0.94f && arcEnv > 0.08f)
                {
                    Vector3 prevDir = (boundedPalm - targetPos);
                    if (prevDir.sqrMagnitude > 1e-5f)
                    {
                        Vector3 tail = pos + prevDir.normalized * Mathf.Min(effectiveSize * 0.16f, prevDir.magnitude * 0.20f);
                        EmitRibbon(tail, pos, r * 0.34f, Fade(moteEdge, 0.05f), Fade(moteEdge, alpha * 0.72f));
                    }
                }
            }
        }

        private Color32 PickDustColor(byte kind, float alpha)
        {
            if (kind == 0) return ToColor32(Color.Lerp(_baseColor, Color.white, 0.25f), alpha);
            if (kind == 1) return ToColor32(_rimColor, alpha);
            if (kind == 2) return Fade(WarmCream, alpha);
            return Fade(RoseMist, alpha);
        }

        private void AddSubtleHalo(Vector3 center, float radius, Color32 centerColor)
        {
            const int slices = 14;
            int cIdx = AddVertex(center, centerColor);
            Color32 edgeCol = Fade(centerColor, 0f);
            for (int i = 0; i <= slices; i++)
            {
                float a = i * (Mathf.PI * 2f / slices);
                int pIdx = AddVertex(center + new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f), edgeCol);
                if (i > 0)
                {
                    _tris.Add(cIdx);
                    _tris.Add(pIdx - 1);
                    _tris.Add(pIdx);
                }
            }
        }

        private void EmitStarGlint(Vector3 center, float r, float rot, Color32 edge, Color32 heart)
        {
            int cIdx = AddVertex(center + new Vector3(0f, 0f, -r * 0.2f), heart);
            float cr = Mathf.Cos(rot);
            float sr = Mathf.Sin(rot);
            for (int i = 0; i <= 8; i++)
            {
                float a = i * (Mathf.PI * 2f / 8f);
                float k = (i & 1) == 0 ? r : r * 0.30f;
                float lx = Mathf.Cos(a) * k;
                float ly = Mathf.Sin(a) * k;
                Vector3 p = center + new Vector3(cr * lx - sr * ly, sr * lx + cr * ly, 0f);
                int vIdx = AddVertex(p, edge);
                if (i > 0)
                {
                    _tris.Add(cIdx);
                    _tris.Add(vIdx - 1);
                    _tris.Add(vIdx);
                }
            }
        }

        private void EmitRibbon(Vector3 a, Vector3 b, float width, Color32 ca, Color32 cb)
        {
            Vector3 d = b - a;
            if (d.sqrMagnitude < 1e-8f) return;
            Vector3 side = Vector3.Cross(Vector3.forward, d).normalized * (width * 0.5f);
            if (side.sqrMagnitude < 1e-8f) side = Vector3.right * (width * 0.5f);
            int n = AddVertex(a + side, ca);
            AddVertex(a - side, ca);
            AddVertex(b + side, cb);
            AddVertex(b - side, cb);
            _tris.Add(n); _tris.Add(n + 1); _tris.Add(n + 2);
            _tris.Add(n + 1); _tris.Add(n + 3); _tris.Add(n + 2);
        }

        private void EmitTriangle(Vector3 a, Vector3 b, Vector3 c, Color32 ca, Color32 cb, Color32 cc)
        {
            int idx = AddVertex(a, ca);
            AddVertex(b, cb);
            AddVertex(c, cc);
            _tris.Add(idx);
            _tris.Add(idx + 1);
            _tris.Add(idx + 2);
        }

        private int AddVertex(Vector3 p, Color32 c)
        {
            _verts.Add(p);
            _colors.Add(c);
            return _verts.Count - 1;
        }

        private static bool IsFiniteVec3(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
                   !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
                   !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static Color SanitizeColor(Color c, Color fallback)
        {
            if (float.IsNaN(c.r) || float.IsNaN(c.g) || float.IsNaN(c.b) || float.IsNaN(c.a))
                return fallback;
            return new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), Mathf.Clamp01(c.a));
        }

        private static float SmoothStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private static Color ToColor(Color32 c)
        {
            return new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
        }

        private static Color32 Blend32(Color a, Color32 b, float t, float alpha)
        {
            Color mixed = Color.Lerp(a, ToColor(b), t);
            return ToColor32(mixed, alpha);
        }

        private static Color32 ToColor32(Color c, float alpha)
        {
            return new Color32(
                (byte)Mathf.RoundToInt(Mathf.Clamp01(c.r) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(c.g) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(c.b) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
        }

        private static Color32 Fade(Color32 c, float alphaScale)
        {
            c.a = (byte)Mathf.RoundToInt(c.a * Mathf.Clamp01(alphaScale));
            return c;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_node != null) Object.Destroy(_node);
            if (_material != null) Object.Destroy(_material);
            if (_mesh != null) Object.Destroy(_mesh);
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FuXuanPet.StarMaking
{
    /// <summary>
    /// 通用 Unity 三维星图渲染视图（ModelLayer = 30）。
    /// 只消费 StarMakingStageController 的空间原语与演化权重，与特定问题域完全解耦；
    /// 遵循主次明暗层次、半透与实体材质区分及优雅撤收清理规范。
    /// </summary>
    public sealed class StarMakingRenderer : IDisposable
    {
        private sealed class NodeView
        {
            public GameObject Go;
            public MeshRenderer Renderer;
            public MeshFilter Filter;
            public Material Material;
            public StarFormKind CachedForm;
            public StarMaterialKind CachedMatKind;
        }

        private readonly int _layer;
        private readonly GameObject _root;
        private readonly Dictionary<StarFormKind, Mesh> _sharedMeshes = new Dictionary<StarFormKind, Mesh>();
        private readonly Dictionary<string, NodeView> _nodeViews = new Dictionary<string, NodeView>(StringComparer.Ordinal);
        private readonly List<string> _staleKeys = new List<string>();

        private readonly GameObject _edgeNode;
        private readonly Mesh _edgeMesh;
        private readonly Material _edgeMaterial;
        private readonly List<Vector3> _edgeVerts = new List<Vector3>(1024);
        private readonly List<Color32> _edgeColors = new List<Color32>(1024);
        private readonly List<int> _edgeTris = new List<int>(2048);

        private Shader _toonShader;
        private Shader _transparentShader;
        private Shader _spriteShader;
        private bool _disposed;

        public StarMakingRenderer(int modelLayer = 30)
        {
            _layer = modelLayer;
            _toonShader = Shader.Find("FuXuan/AnimeToon");
            _transparentShader = Shader.Find("FuXuan/AnimeToonTransparent");
            _spriteShader = Shader.Find("Sprites/Default");

            const HideFlags flags = HideFlags.HideAndDontSave;
            _root = new GameObject("StarMakingStage") { layer = _layer, hideFlags = flags };
            _root.SetActive(false);

            Shader edgeShader = _spriteShader != null ? _spriteShader : _transparentShader;
            if (edgeShader != null)
            {
                _edgeNode = new GameObject("StarMakingEdges") { layer = _layer, hideFlags = flags };
                _edgeNode.transform.SetParent(_root.transform, false);
                _edgeMesh = new Mesh { name = "StarMakingDynamicEdges", hideFlags = flags };
                _edgeMesh.MarkDynamic();
                _edgeNode.AddComponent<MeshFilter>().sharedMesh = _edgeMesh;
                _edgeMaterial = new Material(edgeShader) { mainTexture = Texture2D.whiteTexture, hideFlags = flags };
                MeshRenderer er = _edgeNode.AddComponent<MeshRenderer>();
                er.sharedMaterial = _edgeMaterial;
                er.shadowCastingMode = ShadowCastingMode.Off;
                er.receiveShadows = false;
            }
        }

        public bool Ready
        {
            get { return !_disposed && _root != null && (_spriteShader != null || _toonShader != null); }
        }

        public void Render(StarMakingStageController controller, Vector3 isolatedWorldOrigin, Vector3 cameraForward)
        {
            if (_disposed || controller == null || _root == null) return;

            bool visible = controller.Lifecycle != StarStageLifecycle.Idle && controller.MasterPresence > 0.005f;
            if (!visible)
            {
                if (_root.activeSelf) _root.SetActive(false);
                return;
            }

            if (!_root.activeSelf) _root.SetActive(true);
            _root.transform.position = isolatedWorldOrigin;

            IList<StarNodeRuntimeState> nodes = controller.Nodes;
            HashSet<string> aliveSet = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, StarNodeRuntimeState> lookup = new Dictionary<string, StarNodeRuntimeState>(StringComparer.Ordinal);

            for (int i = 0; i < nodes.Count; i++)
            {
                StarNodeRuntimeState st = nodes[i];
                aliveSet.Add(st.Id);
                lookup[st.Id] = st;

                NodeView view;
                if (!_nodeViews.TryGetValue(st.Id, out view))
                {
                    view = CreateNodeView(st);
                    _nodeViews[st.Id] = view;
                }
                else if (view.CachedForm != st.Form)
                {
                    view.Filter.sharedMesh = GetOrCreateMesh(st.Form);
                    view.CachedForm = st.Form;
                }

                if (view.CachedMatKind != st.Material)
                {
                    AssignMaterial(view, st.Material);
                }

                float focusScaleBoost = 1f + st.FocusEmphasis * 0.14f;
                view.Go.transform.localPosition = st.CurrentPos;
                view.Go.transform.localRotation = Quaternion.Euler(st.CurrentRotDeg);
                view.Go.transform.localScale = st.CurrentScale * focusScaleBoost;

                float alpha = ComputeAlpha(st);
                Color tint = Color.Lerp(st.CurrentMainColor, st.CurrentAccentColor, st.FocusEmphasis * 0.45f);
                tint.a = alpha;
                ApplyTint(view.Material, st.Material, tint);
                view.Renderer.enabled = st.VisibilityWeight > 0.01f;
            }

            _staleKeys.Clear();
            foreach (KeyValuePair<string, NodeView> kv in _nodeViews)
            {
                if (!aliveSet.Contains(kv.Key))
                {
                    _staleKeys.Add(kv.Key);
                }
            }
            for (int i = 0; i < _staleKeys.Count; i++)
            {
                string key = _staleKeys[i];
                DestroyNodeView(_nodeViews[key]);
                _nodeViews.Remove(key);
            }

            RenderEdges(controller, lookup, cameraForward);
        }

        private NodeView CreateNodeView(StarNodeRuntimeState st)
        {
            const HideFlags flags = HideFlags.HideAndDontSave;
            GameObject go = new GameObject("StarNode_" + st.Id) { layer = _layer, hideFlags = flags };
            go.transform.SetParent(_root.transform, false);

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = GetOrCreateMesh(st.Form);

            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            NodeView view = new NodeView
            {
                Go = go,
                Filter = mf,
                Renderer = mr,
                CachedForm = st.Form,
                CachedMatKind = st.Material
            };
            AssignMaterial(view, st.Material);
            return view;
        }

        private void AssignMaterial(NodeView view, StarMaterialKind kind)
        {
            if (view.Material != null)
            {
                Object.Destroy(view.Material);
                view.Material = null;
            }

            const HideFlags flags = HideFlags.HideAndDontSave;
            Shader chosen = _spriteShader;
            if (kind == StarMaterialKind.StarlightSolid && _toonShader != null)
            {
                chosen = _toonShader;
            }
            else if ((kind == StarMaterialKind.TranslucentVeil || kind == StarMaterialKind.PrismGlass) && _transparentShader != null)
            {
                chosen = _transparentShader;
            }

            if (chosen == null) chosen = _toonShader ?? _transparentShader ?? _spriteShader;
            Material mat = new Material(chosen) { mainTexture = Texture2D.whiteTexture, hideFlags = flags };
            if (mat.HasProperty("_OutlineEnable")) mat.SetFloat("_OutlineEnable", 0f);
            if (mat.HasProperty("_ToonRampStrength")) mat.SetFloat("_ToonRampStrength", 0.35f);
            if (mat.HasProperty("_RimStrength")) mat.SetFloat("_RimStrength", 0.5f);
            if (mat.HasProperty("_FlatFace")) mat.SetFloat("_FlatFace", kind == StarMaterialKind.PrismGlass ? 0.2f : 0.85f);

            view.Material = mat;
            view.CachedMatKind = kind;
            view.Renderer.sharedMaterial = mat;
        }

        private static float ComputeAlpha(StarNodeRuntimeState st)
        {
            float matBase = 1f;
            if (st.Material == StarMaterialKind.TranslucentVeil) matBase = 0.52f;
            else if (st.Material == StarMaterialKind.PrismGlass) matBase = 0.72f;
            else if (st.Material == StarMaterialKind.WireFiligree) matBase = 0.82f;
            else if (st.Material == StarMaterialKind.EmberDust) matBase = 0.48f;

            float tierScale = st.Tier == StarTierKind.Primary ? 1f : (st.Tier == StarTierKind.Secondary ? 0.88f : 0.62f);
            return Mathf.Clamp01(st.VisibilityWeight * matBase * tierScale);
        }

        private static void ApplyTint(Material mat, StarMaterialKind kind, Color color)
        {
            if (mat == null) return;
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_AlphaScale")) mat.SetFloat("_AlphaScale", color.a);
        }

        private void RenderEdges(
            StarMakingStageController controller,
            Dictionary<string, StarNodeRuntimeState> lookup,
            Vector3 cameraForward)
        {
            if (_edgeMesh == null) return;

            _edgeVerts.Clear();
            _edgeColors.Clear();
            _edgeTris.Clear();

            Vector3 viewDir = cameraForward.sqrMagnitude > 1e-4f ? cameraForward.normalized : Vector3.forward;
            IList<StarEdgeRuntimeState> edges = controller.Edges;

            for (int i = 0; i < edges.Count; i++)
            {
                StarEdgeRuntimeState edge = edges[i];
                StarNodeRuntimeState a, b;
                if (!lookup.TryGetValue(edge.Spec.FromId, out a) || !lookup.TryGetValue(edge.Spec.ToId, out b)) continue;
                if (edge.Presence <= 0.02f) continue;

                Color mainCol, accentCol;
                StarToneKind tone = edge.Spec.HasToneOverride ? edge.Spec.ToneOverride : a.Tone;
                StarTonePalette.GetColors(tone, out mainCol, out accentCol);

                float alpha = edge.Presence * (0.42f + 0.35f * edge.Spec.Weight + 0.23f * edge.Highlight);
                Color32 baseC = ToColor32(mainCol, alpha);
                Color32 pulseC = ToColor32(accentCol, Mathf.Min(1f, alpha * 1.3f));

                Vector3 p0 = a.CurrentPos;
                Vector3 p2 = b.CurrentPos;
                Vector3 mid = (p0 + p2) * 0.5f + new Vector3(0f, edge.Spec.ArcLift, -Mathf.Abs(edge.Spec.ArcLift) * 0.35f);
                float width = (0.0038f + 0.0042f * edge.Spec.Weight) * (1f + edge.Highlight * 0.45f);

                const int segs = 12;
                float pulseT = edge.PulsePhase - Mathf.Floor(edge.PulsePhase);
                Vector3 prev = p0;
                for (int s = 1; s <= segs; s++)
                {
                    float t = (float)s / segs;
                    Vector3 cur = EvalQuadratic(p0, mid, p2, t);
                    float dPulse = Mathf.Abs(t - pulseT);
                    bool nearSpark = dPulse < 0.14f;
                    Color32 segCol = nearSpark ? pulseC : baseC;
                    float segW = nearSpark ? width * 1.85f : width;
                    AddRibbonSegment(prev, cur, viewDir, segW, segCol);
                    prev = cur;
                }
            }

            _edgeMesh.Clear();
            _edgeMesh.SetVertices(_edgeVerts);
            _edgeMesh.SetColors(_edgeColors);
            _edgeMesh.SetTriangles(_edgeTris, 0, true);
        }

        private void AddRibbonSegment(Vector3 a, Vector3 b, Vector3 viewDir, float width, Color32 col)
        {
            Vector3 tangent = b - a;
            if (tangent.sqrMagnitude < 1e-8f) return;
            Vector3 side = Vector3.Cross(viewDir, tangent).normalized * (width * 0.5f);
            int start = _edgeVerts.Count;
            _edgeVerts.Add(a + side);
            _edgeVerts.Add(a - side);
            _edgeVerts.Add(b + side);
            _edgeVerts.Add(b - side);
            _edgeColors.Add(col);
            _edgeColors.Add(col);
            _edgeColors.Add(col);
            _edgeColors.Add(col);
            _edgeTris.Add(start); _edgeTris.Add(start + 2); _edgeTris.Add(start + 1);
            _edgeTris.Add(start + 1); _edgeTris.Add(start + 2); _edgeTris.Add(start + 3);
        }

        private static Vector3 EvalQuadratic(Vector3 p0, Vector3 p1, Vector3 p2, float t)
        {
            float u = 1f - t;
            return (u * u) * p0 + (2f * u * t) * p1 + (t * t) * p2;
        }

        private static Color32 ToColor32(Color c, float a)
        {
            return new Color32(
                (byte)Mathf.RoundToInt(Mathf.Clamp01(c.r) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(c.g) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(c.b) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
        }

        private Mesh GetOrCreateMesh(StarFormKind form)
        {
            Mesh mesh;
            if (!_sharedMeshes.TryGetValue(form, out mesh))
            {
                mesh = StarMakingProceduralMeshes.BuildFormMesh(form);
                _sharedMeshes[form] = mesh;
            }
            return mesh;
        }

        private static void DestroyNodeView(NodeView view)
        {
            if (view == null) return;
            if (view.Go != null) Object.Destroy(view.Go);
            if (view.Material != null) Object.Destroy(view.Material);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            foreach (KeyValuePair<string, NodeView> kv in _nodeViews)
            {
                DestroyNodeView(kv.Value);
            }
            _nodeViews.Clear();

            foreach (KeyValuePair<StarFormKind, Mesh> kv in _sharedMeshes)
            {
                if (kv.Value != null) Object.Destroy(kv.Value);
            }
            _sharedMeshes.Clear();

            if (_edgeNode != null) Object.Destroy(_edgeNode);
            if (_edgeMaterial != null) Object.Destroy(_edgeMaterial);
            if (_edgeMesh != null) Object.Destroy(_edgeMesh);
            if (_root != null) Object.Destroy(_root);
        }
    }
}

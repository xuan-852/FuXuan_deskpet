using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace FuXuanPet.StarMaking
{
    public enum StarNodeOp { Add = 0, Keep = 1, Morph = 2, Remove = 3 }
    public enum StarFormKind { CoreStar = 0, Orb = 1, Polyhedron = 2, Prism = 3, Ring = 4, Disc = 5, Lattice = 6, Arch = 7 }
    public enum StarTierKind { Primary = 0, Secondary = 1, Ambient = 2 }
    public enum StarMaterialKind { StarlightSolid = 0, TranslucentVeil = 1, WireFiligree = 2, PrismGlass = 3, EmberDust = 4 }
    public enum StarToneKind { Gold = 0, Jade = 1, Violet = 2, Rose = 3, Ice = 4, Amber = 5, Crimson = 6 }
    public enum StarRelationKind { Flow = 0, Orbit = 1, Tension = 2, Hierarchy = 3, Split = 4, Barrier = 5 }
    public enum StarGestureHint { Weave = 0, Gather = 1, Balance = 2, Split = 3, Reveal = 4, Settle = 5 }
    public enum StarCompositionBias { Centered = 0, Bilateral = 1, LayeredDepth = 2, Orbital = 3, Stacked = 4 }

    public struct StarStagePlacement
    {
        public Vector3 AnchorOffsetFromFeet;
        public Vector3 HalfExtentsMeters;
        public int ModelLayer;

        public static StarStagePlacement Default
        {
            get
            {
                return new StarStagePlacement
                {
                    // Centered in chest/upper-torso foreground band relative to isolatedWorldOrigin (0, -200, 0).
                    // Overlay camera views +Z from -Z, so negative Z floats closer to the viewer.
                    AnchorOffsetFromFeet = new Vector3(0.0f, 1.08f, -0.34f),
                    HalfExtentsMeters = new Vector3(0.36f, 0.26f, 0.18f),
                    ModelLayer = 30
                };
            }
        }

        public Vector3 NormalizedToStageOffset(Vector3 normalizedPos)
        {
            return new Vector3(
                normalizedPos.x * HalfExtentsMeters.x + AnchorOffsetFromFeet.x,
                normalizedPos.y * HalfExtentsMeters.y + AnchorOffsetFromFeet.y,
                normalizedPos.z * HalfExtentsMeters.z + AnchorOffsetFromFeet.z);
        }
    }

    public sealed class StarNodeSpec
    {
        public string Id;
        public StarNodeOp Op;
        public string Label;
        public StarFormKind Form;
        public StarTierKind Tier;
        public StarMaterialKind Material;
        public StarToneKind Tone;
        public Vector3 NormalizedPos;
        public Vector3 Scale;
        public Vector3 RotationDeg;
        public Vector3 SpinDegPerSec;
        public int BirthOrder;
    }

    public sealed class StarEdgeSpec
    {
        public string Id;
        public string FromId;
        public string ToId;
        public StarRelationKind Relation;
        public float Weight;
        public float ArcLift;
        public float PulseSpeed;
        public bool HasToneOverride;
        public StarToneKind ToneOverride;
    }

    public sealed class StarPhaseSpec
    {
        public int Step;
        public string Title;
        public List<string> FocusNodeIds = new List<string>();
        public List<string> HighlightEdgeIds = new List<string>();
        public StarGestureHint GestureHint;
        public float DurationSec;
    }

    public sealed class StarSceneSpec
    {
        public string SchemaVersion;
        public string Title;
        public string Narration;
        public string MutationSummary;
        public StarCompositionBias CompositionBias;
        public float WhitespaceRatio;
        public List<StarNodeSpec> Nodes = new List<StarNodeSpec>();
        public List<StarEdgeSpec> Edges = new List<StarEdgeSpec>();
        public List<StarPhaseSpec> Phases = new List<StarPhaseSpec>();

        public StarNodeSpec FindNode(string id)
        {
            for (int i = 0; i < Nodes.Count; i++)
            {
                if (string.Equals(Nodes[i].Id, id, StringComparison.Ordinal))
                {
                    return Nodes[i];
                }
            }
            return null;
        }
    }

    public static class StarTonePalette
    {
        public static void GetColors(StarToneKind tone, out Color mainColor, out Color accentColor)
        {
            switch (tone)
            {
                case StarToneKind.Jade:
                    mainColor = new Color(0.24f, 0.90f, 0.85f, 1f);
                    accentColor = new Color(0.75f, 1.00f, 0.96f, 1f);
                    break;
                case StarToneKind.Violet:
                    mainColor = new Color(0.65f, 0.52f, 1.00f, 1f);
                    accentColor = new Color(0.88f, 0.80f, 1.00f, 1f);
                    break;
                case StarToneKind.Rose:
                    mainColor = new Color(1.00f, 0.55f, 0.80f, 1f);
                    accentColor = new Color(1.00f, 0.88f, 0.95f, 1f);
                    break;
                case StarToneKind.Ice:
                    mainColor = new Color(0.62f, 0.91f, 1.00f, 1f);
                    accentColor = new Color(0.92f, 0.98f, 1.00f, 1f);
                    break;
                case StarToneKind.Amber:
                    mainColor = new Color(1.00f, 0.62f, 0.31f, 1f);
                    accentColor = new Color(1.00f, 0.90f, 0.72f, 1f);
                    break;
                case StarToneKind.Crimson:
                    mainColor = new Color(1.00f, 0.36f, 0.50f, 1f);
                    accentColor = new Color(1.00f, 0.74f, 0.80f, 1f);
                    break;
                case StarToneKind.Gold:
                default:
                    mainColor = new Color(1.00f, 0.82f, 0.49f, 1f);
                    accentColor = new Color(1.00f, 0.97f, 0.83f, 1f);
                    break;
            }
        }
    }

    public static class StarSceneValidator
    {
        public const int MaxJsonBytes = 48000;
        public const int MinNodes = 2;
        public const int MaxNodes = 24;
        public const int MaxEdges = 36;
        public const int MinPhases = 1;
        public const int MaxPhases = 6;
        public const int MaxIdLen = 32;
        public const int MaxTitleLen = 48;
        public const int MaxNarrationLen = 140;
        public const int MaxLabelLen = 24;
        public const int MaxPhaseTitleLen = 36;

        private static readonly string[] ForbiddenFragments = new[]
        {
            "<script", "</script", "<iframe", "javascript:", "vbscript:", "data:text/html",
            "eval(", "function(", "require(", "child_process", "process.env",
            "http://", "https://", "ws://", "wss://", "ftp://", "file://",
            "../", "..\\", "__proto__", "constructor.prototype"
        };

        private static readonly HashSet<string> ForbiddenKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "script", "code", "js", "shaderCode", "eval", "url", "href", "src",
            "endpoint", "webhook", "command", "cmd", "shell", "filePath", "filepath",
            "path", "__proto__", "constructor", "prototype"
        };

        public static bool TryParseAndValidate(
            string jsonText,
            StarSceneSpec previousScene,
            out StarSceneSpec scene,
            out string errorCode,
            out string errorMessage)
        {
            scene = null;
            errorCode = string.Empty;
            errorMessage = string.Empty;

            if (string.IsNullOrEmpty(jsonText))
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Empty star scene JSON.";
                return false;
            }

            if (System.Text.Encoding.UTF8.GetByteCount(jsonText) > MaxJsonBytes)
            {
                errorCode = "QUOTA_EXCEEDED";
                errorMessage = "Star scene JSON exceeds byte quota.";
                return false;
            }

            object parsed;
            try
            {
                parsed = MinimalJsonReader.Parse(jsonText);
            }
            catch (Exception ex)
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Malformed JSON: " + ex.Message;
                return false;
            }

            Dictionary<string, object> root = parsed as Dictionary<string, object>;
            if (root == null)
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Scene root must be a JSON object.";
                return false;
            }

            if (!CheckKeyTreeSafe(root, 0, out errorCode, out errorMessage))
            {
                return false;
            }

            string schemaVer;
            if (TryGetString(root, "schemaVersion", out schemaVer) &&
                !string.Equals(schemaVer, "fx.starmaking.v1", StringComparison.Ordinal))
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Unsupported schemaVersion.";
                return false;
            }

            string title;
            if (!TryValidateStringField(root, "title", MaxTitleLen, false, out title, out errorCode, out errorMessage)) return false;

            string narration;
            if (!TryValidateStringField(root, "narration", MaxNarrationLen, false, out narration, out errorCode, out errorMessage)) return false;

            string mutationSummary = string.Empty;
            object rawMut;
            if (root.TryGetValue("mutationSummary", out rawMut) && rawMut != null)
            {
                if (!TryValidateSafeStringValue(rawMut as string, "mutationSummary", MaxNarrationLen, true, out mutationSummary, out errorCode, out errorMessage))
                {
                    return false;
                }
            }

            StarCompositionBias bias = StarCompositionBias.LayeredDepth;
            string biasText;
            if (TryGetString(root, "compositionBias", out biasText))
            {
                if (!TryParseCompositionBias(biasText, out bias))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid compositionBias: " + biasText;
                    return false;
                }
            }

            float whitespaceRatio = 0.42f;
            if (root.ContainsKey("whitespaceRatio"))
            {
                if (!TryGetFiniteFloat(root, "whitespaceRatio", 0.2f, 0.8f, out whitespaceRatio))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid whitespaceRatio range.";
                    return false;
                }
            }

            object rawNodesObj;
            if (!root.TryGetValue("nodes", out rawNodesObj) || !(rawNodesObj is List<object>))
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Missing or invalid nodes array.";
                return false;
            }

            List<object> rawNodes = (List<object>)rawNodesObj;
            if (rawNodes.Count < MinNodes)
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Too few nodes.";
                return false;
            }
            if (rawNodes.Count > MaxNodes)
            {
                errorCode = "QUOTA_EXCEEDED";
                errorMessage = "Node count exceeds quota.";
                return false;
            }

            StarSceneSpec spec = new StarSceneSpec
            {
                SchemaVersion = "fx.starmaking.v1",
                Title = title,
                Narration = narration,
                MutationSummary = mutationSummary,
                CompositionBias = bias,
                WhitespaceRatio = whitespaceRatio
            };

            HashSet<string> allIds = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> activeIds = new HashSet<string>(StringComparer.Ordinal);
            int primaryCount = 0;

            for (int i = 0; i < rawNodes.Count; i++)
            {
                Dictionary<string, object> nObj = rawNodes[i] as Dictionary<string, object>;
                if (nObj == null)
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Node item must be an object.";
                    return false;
                }

                string nid;
                if (!TryValidateId(nObj, "id", out nid, out errorCode, out errorMessage)) return false;
                if (!allIds.Add(nid))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Duplicate node id: " + nid;
                    return false;
                }

                StarNodeOp op = StarNodeOp.Add;
                string opStr;
                if (TryGetString(nObj, "op", out opStr))
                {
                    if (!TryParseOp(opStr, out op))
                    {
                        errorCode = "INVALID_MODEL_OUTPUT";
                        errorMessage = "Invalid node op: " + opStr;
                        return false;
                    }
                }
                if (previousScene == null && op != StarNodeOp.Add)
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Follow-up op requires previousScene.";
                    return false;
                }

                StarNodeSpec prevNode = previousScene != null ? previousScene.FindNode(nid) : null;
                bool canInherit = (op == StarNodeOp.Keep || op == StarNodeOp.Morph || op == StarNodeOp.Remove) && prevNode != null;

                string label = string.Empty;
                if (nObj.ContainsKey("label") && nObj["label"] != null)
                {
                    if (!TryValidateStringField(nObj, "label", MaxLabelLen, op == StarNodeOp.Remove, out label, out errorCode, out errorMessage)) return false;
                }
                else if (canInherit) { label = prevNode.Label; }
                else if (op != StarNodeOp.Remove)
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Missing string field: label";
                    return false;
                }

                string formStr, tierStr, matStr, toneStr;
                StarFormKind form = StarFormKind.Orb;
                StarTierKind tier = StarTierKind.Ambient;
                StarMaterialKind mat = StarMaterialKind.EmberDust;
                StarToneKind tone = StarToneKind.Violet;

                if (nObj.ContainsKey("form") && nObj["form"] != null)
                {
                    if (!TryGetString(nObj, "form", out formStr) || !TryParseForm(formStr, out form))
                    { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Invalid node form enum."; return false; }
                }
                else if (canInherit) form = prevNode.Form;
                else if (op != StarNodeOp.Remove) { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Missing node form."; return false; }

                if (nObj.ContainsKey("tier") && nObj["tier"] != null)
                {
                    if (!TryGetString(nObj, "tier", out tierStr) || !TryParseTier(tierStr, out tier))
                    { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Invalid node tier enum."; return false; }
                }
                else if (canInherit) tier = prevNode.Tier;
                else if (op != StarNodeOp.Remove) { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Missing node tier."; return false; }

                if (nObj.ContainsKey("material") && nObj["material"] != null)
                {
                    if (!TryGetString(nObj, "material", out matStr) || !TryParseMaterial(matStr, out mat))
                    { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Invalid node material enum."; return false; }
                }
                else if (canInherit) mat = prevNode.Material;
                else if (op != StarNodeOp.Remove) { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Missing node material."; return false; }

                if (nObj.ContainsKey("tone") && nObj["tone"] != null)
                {
                    if (!TryGetString(nObj, "tone", out toneStr) || !TryParseTone(toneStr, out tone))
                    { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Invalid node tone enum."; return false; }
                }
                else if (canInherit) tone = prevNode.Tone;
                else if (op != StarNodeOp.Remove) { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Missing node tone."; return false; }

                Vector3 pos = Vector3.zero;
                Vector3 scale = new Vector3(0.1f, 0.1f, 0.1f);
                Vector3 rot = canInherit ? prevNode.RotationDeg : Vector3.zero;
                Vector3 spin = new Vector3(0f, tier == StarTierKind.Primary ? 8f : 4f, 0f);

                if (nObj.ContainsKey("pos") && nObj["pos"] != null)
                {
                    if (!TryGetVec3(nObj, "pos", -1.0f, 1.0f, -0.85f, 0.85f, -0.85f, 0.85f, out pos))
                    { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Invalid node pos."; return false; }
                }
                else if (canInherit) pos = prevNode.NormalizedPos;
                else if (op != StarNodeOp.Remove) { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Missing node pos."; return false; }

                if (nObj.ContainsKey("scale") && nObj["scale"] != null)
                {
                    if (!TryGetVec3(nObj, "scale", 0.04f, 0.95f, 0.04f, 0.95f, 0.04f, 0.95f, out scale))
                    { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Invalid node scale."; return false; }
                }
                else if (canInherit) scale = prevNode.Scale;
                else if (op != StarNodeOp.Remove) { errorCode = "INVALID_MODEL_OUTPUT"; errorMessage = "Missing node scale."; return false; }

                if (nObj.ContainsKey("rotDeg") && nObj["rotDeg"] != null &&
                    !TryGetVec3(nObj, "rotDeg", -360f, 360f, -360f, 360f, -360f, 360f, out rot))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid node rotDeg.";
                    return false;
                }
                if (nObj.ContainsKey("spinDegSec") &&
                    !TryGetVec3(nObj, "spinDegSec", -45f, 45f, -45f, 45f, -45f, 45f, out spin))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid node spinDegSec.";
                    return false;
                }

                int birthOrder = 0;
                if (nObj.ContainsKey("birthOrder") && !TryGetIntRange(nObj, "birthOrder", 0, 23, out birthOrder))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid birthOrder.";
                    return false;
                }

                if (op != StarNodeOp.Remove)
                {
                    activeIds.Add(nid);
                    if (tier == StarTierKind.Primary) primaryCount++;
                }

                spec.Nodes.Add(new StarNodeSpec
                {
                    Id = nid,
                    Op = op,
                    Label = label,
                    Form = form,
                    Tier = tier,
                    Material = mat,
                    Tone = tone,
                    NormalizedPos = pos,
                    Scale = scale,
                    RotationDeg = rot,
                    SpinDegPerSec = spin,
                    BirthOrder = birthOrder
                });
            }

            if (activeIds.Count < 2 || primaryCount < 1)
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Scene requires at least 2 active nodes and 1 primary focal node.";
                return false;
            }

            object rawEdgesObj;
            if (!root.TryGetValue("edges", out rawEdgesObj) || !(rawEdgesObj is List<object>))
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Missing or invalid edges array.";
                return false;
            }

            List<object> rawEdges = (List<object>)rawEdgesObj;
            if (rawEdges.Count > MaxEdges)
            {
                errorCode = "QUOTA_EXCEEDED";
                errorMessage = "Edge count exceeds quota.";
                return false;
            }

            HashSet<string> edgeIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawEdges.Count; i++)
            {
                Dictionary<string, object> eObj = rawEdges[i] as Dictionary<string, object>;
                if (eObj == null)
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Edge item must be an object.";
                    return false;
                }

                string eid, fromId, toId, relStr;
                if (!TryValidateId(eObj, "id", out eid, out errorCode, out errorMessage) ||
                    !TryValidateId(eObj, "from", out fromId, out errorCode, out errorMessage) ||
                    !TryValidateId(eObj, "to", out toId, out errorCode, out errorMessage))
                {
                    return false;
                }

                if (!edgeIds.Add(eid) || !activeIds.Contains(fromId) || !activeIds.Contains(toId) ||
                    string.Equals(fromId, toId, StringComparison.Ordinal))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid edge id or endpoints.";
                    return false;
                }

                StarRelationKind rel;
                if (!TryGetString(eObj, "relation", out relStr) || !TryParseRelation(relStr, out rel))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid edge relation.";
                    return false;
                }

                float weight = 0.65f, arcLift = 0.08f, pulseSpeed = 1.0f;
                if (eObj.ContainsKey("weight") && !TryGetFiniteFloat(eObj, "weight", 0.1f, 1.0f, out weight))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid edge weight.";
                    return false;
                }
                if (eObj.ContainsKey("arcLift") && !TryGetFiniteFloat(eObj, "arcLift", -0.45f, 0.45f, out arcLift))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid edge arcLift.";
                    return false;
                }
                if (eObj.ContainsKey("pulseSpeed") && !TryGetFiniteFloat(eObj, "pulseSpeed", 0.0f, 3.0f, out pulseSpeed))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid edge pulseSpeed.";
                    return false;
                }

                StarToneKind edgeTone = StarToneKind.Gold;
                bool hasEdgeTone = false;
                string edgeToneStr;
                if (TryGetString(eObj, "tone", out edgeToneStr))
                {
                    if (!TryParseTone(edgeToneStr, out edgeTone))
                    {
                        errorCode = "INVALID_MODEL_OUTPUT";
                        errorMessage = "Invalid edge tone.";
                        return false;
                    }
                    hasEdgeTone = true;
                }

                spec.Edges.Add(new StarEdgeSpec
                {
                    Id = eid,
                    FromId = fromId,
                    ToId = toId,
                    Relation = rel,
                    Weight = weight,
                    ArcLift = arcLift,
                    PulseSpeed = pulseSpeed,
                    HasToneOverride = hasEdgeTone,
                    ToneOverride = edgeTone
                });
            }

            object rawPhasesObj;
            if (!root.TryGetValue("phases", out rawPhasesObj) || !(rawPhasesObj is List<object>))
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Missing or invalid phases array.";
                return false;
            }

            List<object> rawPhases = (List<object>)rawPhasesObj;
            if (rawPhases.Count < MinPhases || rawPhases.Count > MaxPhases)
            {
                errorCode = rawPhases.Count > MaxPhases ? "QUOTA_EXCEEDED" : "INVALID_MODEL_OUTPUT";
                errorMessage = "Invalid phases count.";
                return false;
            }

            for (int i = 0; i < rawPhases.Count; i++)
            {
                Dictionary<string, object> pObj = rawPhases[i] as Dictionary<string, object>;
                if (pObj == null)
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Phase item must be an object.";
                    return false;
                }

                int step = i + 1;
                if (pObj.ContainsKey("step")) TryGetIntRange(pObj, "step", 0, 20, out step);

                string pTitle;
                if (!TryValidateStringField(pObj, "title", MaxPhaseTitleLen, false, out pTitle, out errorCode, out errorMessage)) return false;

                object focusObj;
                if (!pObj.TryGetValue("focusNodeIds", out focusObj) || !(focusObj is List<object>))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Phase focusNodeIds must be an array.";
                    return false;
                }

                List<object> focusList = (List<object>)focusObj;
                if (focusList.Count == 0 || focusList.Count > 6)
                {
                    errorCode = focusList.Count > 6 ? "QUOTA_EXCEEDED" : "INVALID_MODEL_OUTPUT";
                    errorMessage = "Phase focusNodeIds length invalid.";
                    return false;
                }

                StarPhaseSpec phase = new StarPhaseSpec
                {
                    Step = step,
                    Title = pTitle,
                    GestureHint = StarGestureHint.Weave,
                    DurationSec = 2.4f
                };

                for (int j = 0; j < focusList.Count; j++)
                {
                    string fid = focusList[j] as string;
                    if (!IsSafeIdToken(fid) || !activeIds.Contains(fid))
                    {
                        errorCode = "INVALID_MODEL_OUTPUT";
                        errorMessage = "Invalid focusNodeId in phase.";
                        return false;
                    }
                    phase.FocusNodeIds.Add(fid);
                }

                object hiEdgesObj;
                if (pObj.TryGetValue("highlightEdgeIds", out hiEdgesObj) && hiEdgesObj is List<object>)
                {
                    List<object> hiList = (List<object>)hiEdgesObj;
                    int limit = Math.Min(8, hiList.Count);
                    for (int j = 0; j < limit; j++)
                    {
                        string hid = hiList[j] as string;
                        if (!IsSafeIdToken(hid) || !edgeIds.Contains(hid))
                        {
                            errorCode = "INVALID_MODEL_OUTPUT";
                            errorMessage = "Invalid highlightEdgeId in phase.";
                            return false;
                        }
                        phase.HighlightEdgeIds.Add(hid);
                    }
                }

                string hintStr;
                if (TryGetString(pObj, "gestureHint", out hintStr))
                {
                    StarGestureHint hint;
                    if (!TryParseGestureHint(hintStr, out hint))
                    {
                        errorCode = "INVALID_MODEL_OUTPUT";
                        errorMessage = "Invalid gestureHint.";
                        return false;
                    }
                    phase.GestureHint = hint;
                }

                float dur = 2.4f;
                if (pObj.ContainsKey("durationSec") && !TryGetFiniteFloat(pObj, "durationSec", 0.3f, 12.0f, out dur))
                {
                    errorCode = "INVALID_MODEL_OUTPUT";
                    errorMessage = "Invalid durationSec.";
                    return false;
                }
                phase.DurationSec = dur;
                spec.Phases.Add(phase);
            }

            scene = spec;
            return true;
        }

        private static bool CheckKeyTreeSafe(object value, int depth, out string errorCode, out string errorMessage)
        {
            if (depth > 8)
            {
                errorCode = "UNSAFE_PAYLOAD";
                errorMessage = "JSON nesting depth exceeded.";
                return false;
            }
            List<object> list = value as List<object>;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (!CheckKeyTreeSafe(list[i], depth + 1, out errorCode, out errorMessage)) return false;
                }
                errorCode = string.Empty;
                errorMessage = string.Empty;
                return true;
            }
            Dictionary<string, object> dict = value as Dictionary<string, object>;
            if (dict != null)
            {
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    if (ForbiddenKeys.Contains(kv.Key))
                    {
                        errorCode = "UNSAFE_PAYLOAD";
                        errorMessage = "Forbidden key in JSON: " + kv.Key;
                        return false;
                    }
                    if (!CheckKeyTreeSafe(kv.Value, depth + 1, out errorCode, out errorMessage)) return false;
                }
            }
            errorCode = string.Empty;
            errorMessage = string.Empty;
            return true;
        }

        private static bool TryValidateId(Dictionary<string, object> obj, string key, out string id, out string errorCode, out string errorMessage)
        {
            id = null;
            string raw;
            if (!TryValidateStringField(obj, key, MaxIdLen, false, out raw, out errorCode, out errorMessage)) return false;
            if (!IsSafeIdToken(raw))
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Invalid identifier token at " + key;
                return false;
            }
            id = raw;
            return true;
        }

        private static bool IsSafeIdToken(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > MaxIdLen) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        private static bool TryValidateStringField(Dictionary<string, object> obj, string key, int maxLen, bool allowEmpty, out string result, out string errorCode, out string errorMessage)
        {
            result = string.Empty;
            object raw;
            if (!obj.TryGetValue(key, out raw) || !(raw is string))
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Missing string field: " + key;
                return false;
            }
            return TryValidateSafeStringValue((string)raw, key, maxLen, allowEmpty, out result, out errorCode, out errorMessage);
        }

        private static bool TryValidateSafeStringValue(string raw, string key, int maxLen, bool allowEmpty, out string result, out string errorCode, out string errorMessage)
        {
            result = (raw ?? string.Empty).Trim();
            if (!allowEmpty && result.Length == 0)
            {
                errorCode = "INVALID_MODEL_OUTPUT";
                errorMessage = "Empty string at " + key;
                return false;
            }
            if (result.Length > maxLen)
            {
                errorCode = "QUOTA_EXCEEDED";
                errorMessage = "String exceeds length cap at " + key;
                return false;
            }
            string lower = result.ToLowerInvariant();
            for (int i = 0; i < ForbiddenFragments.Length; i++)
            {
                if (lower.Contains(ForbiddenFragments[i]))
                {
                    errorCode = "UNSAFE_PAYLOAD";
                    errorMessage = "Forbidden text fragment at " + key;
                    return false;
                }
            }
            if (result.IndexOf('\0') >= 0 || ContainsDriveOrUncPath(result))
            {
                errorCode = "UNSAFE_PAYLOAD";
                errorMessage = "Forbidden path pattern at " + key;
                return false;
            }
            errorCode = string.Empty;
            errorMessage = string.Empty;
            return true;
        }

        private static bool ContainsDriveOrUncPath(string text)
        {
            if (text.StartsWith("\\\\", StringComparison.Ordinal)) return true;
            for (int i = 1; i + 1 < text.Length; i++)
            {
                if (text[i] == ':' && text[i + 1] == '\\')
                {
                    char d = text[i - 1];
                    if ((d >= 'A' && d <= 'Z') || (d >= 'a' && d <= 'z')) return true;
                }
            }
            return false;
        }

        private static bool TryGetString(Dictionary<string, object> obj, string key, out string val)
        {
            val = null;
            object raw;
            if (!obj.TryGetValue(key, out raw) || !(raw is string)) return false;
            val = (string)raw;
            return true;
        }

        private static bool TryGetFiniteFloat(Dictionary<string, object> obj, string key, float min, float max, out float val)
        {
            val = 0f;
            object raw;
            if (!obj.TryGetValue(key, out raw)) return false;
            double d;
            if (!TryAsDouble(raw, out d) || double.IsNaN(d) || double.IsInfinity(d) || d < min || d > max) return false;
            val = (float)d;
            return true;
        }

        private static bool TryGetIntRange(Dictionary<string, object> obj, string key, int min, int max, out int val)
        {
            val = 0;
            object raw;
            if (!obj.TryGetValue(key, out raw)) return false;
            double d;
            if (!TryAsDouble(raw, out d) || double.IsNaN(d) || double.IsInfinity(d)) return false;
            long rounded = (long)Math.Round(d);
            if (Math.Abs(d - rounded) > 1e-6 || rounded < min || rounded > max) return false;
            val = (int)rounded;
            return true;
        }

        private static bool TryGetVec3(Dictionary<string, object> obj, string key, float minX, float maxX, float minY, float maxY, float minZ, float maxZ, out Vector3 vec)
        {
            vec = Vector3.zero;
            object raw;
            if (!obj.TryGetValue(key, out raw) || !(raw is List<object>)) return false;
            List<object> list = (List<object>)raw;
            if (list.Count != 3) return false;
            double x, y, z;
            if (!TryAsDouble(list[0], out x) || !TryAsDouble(list[1], out y) || !TryAsDouble(list[2], out z)) return false;
            if (double.IsNaN(x) || double.IsInfinity(x) || x < minX || x > maxX) return false;
            if (double.IsNaN(y) || double.IsInfinity(y) || y < minY || y > maxY) return false;
            if (double.IsNaN(z) || double.IsInfinity(z) || z < minZ || z > maxZ) return false;
            vec = new Vector3((float)x, (float)y, (float)z);
            return true;
        }

        private static bool TryAsDouble(object raw, out double val)
        {
            val = 0;
            if (raw is double) { val = (double)raw; return true; }
            if (raw is float) { val = (float)raw; return true; }
            if (raw is int) { val = (int)raw; return true; }
            if (raw is long) { val = (long)raw; return true; }
            return false;
        }

        private static bool TryParseOp(string s, out StarNodeOp v)
        {
            if (s == "add") { v = StarNodeOp.Add; return true; }
            if (s == "keep") { v = StarNodeOp.Keep; return true; }
            if (s == "morph") { v = StarNodeOp.Morph; return true; }
            if (s == "remove") { v = StarNodeOp.Remove; return true; }
            v = StarNodeOp.Add; return false;
        }

        private static bool TryParseForm(string s, out StarFormKind v)
        {
            if (s == "core-star") { v = StarFormKind.CoreStar; return true; }
            if (s == "orb") { v = StarFormKind.Orb; return true; }
            if (s == "polyhedron") { v = StarFormKind.Polyhedron; return true; }
            if (s == "prism") { v = StarFormKind.Prism; return true; }
            if (s == "ring") { v = StarFormKind.Ring; return true; }
            if (s == "disc") { v = StarFormKind.Disc; return true; }
            if (s == "lattice") { v = StarFormKind.Lattice; return true; }
            if (s == "arch") { v = StarFormKind.Arch; return true; }
            v = StarFormKind.CoreStar; return false;
        }

        private static bool TryParseTier(string s, out StarTierKind v)
        {
            if (s == "primary") { v = StarTierKind.Primary; return true; }
            if (s == "secondary") { v = StarTierKind.Secondary; return true; }
            if (s == "ambient") { v = StarTierKind.Ambient; return true; }
            v = StarTierKind.Secondary; return false;
        }

        private static bool TryParseMaterial(string s, out StarMaterialKind v)
        {
            if (s == "starlight-solid") { v = StarMaterialKind.StarlightSolid; return true; }
            if (s == "translucent-veil") { v = StarMaterialKind.TranslucentVeil; return true; }
            if (s == "wire-filigree") { v = StarMaterialKind.WireFiligree; return true; }
            if (s == "prism-glass") { v = StarMaterialKind.PrismGlass; return true; }
            if (s == "ember-dust") { v = StarMaterialKind.EmberDust; return true; }
            v = StarMaterialKind.StarlightSolid; return false;
        }

        private static bool TryParseTone(string s, out StarToneKind v)
        {
            if (s == "gold") { v = StarToneKind.Gold; return true; }
            if (s == "jade") { v = StarToneKind.Jade; return true; }
            if (s == "violet") { v = StarToneKind.Violet; return true; }
            if (s == "rose") { v = StarToneKind.Rose; return true; }
            if (s == "ice") { v = StarToneKind.Ice; return true; }
            if (s == "amber") { v = StarToneKind.Amber; return true; }
            if (s == "crimson") { v = StarToneKind.Crimson; return true; }
            v = StarToneKind.Gold; return false;
        }

        private static bool TryParseRelation(string s, out StarRelationKind v)
        {
            if (s == "flow") { v = StarRelationKind.Flow; return true; }
            if (s == "orbit") { v = StarRelationKind.Orbit; return true; }
            if (s == "tension") { v = StarRelationKind.Tension; return true; }
            if (s == "hierarchy") { v = StarRelationKind.Hierarchy; return true; }
            if (s == "split") { v = StarRelationKind.Split; return true; }
            if (s == "barrier") { v = StarRelationKind.Barrier; return true; }
            v = StarRelationKind.Flow; return false;
        }

        private static bool TryParseGestureHint(string s, out StarGestureHint v)
        {
            if (s == "weave") { v = StarGestureHint.Weave; return true; }
            if (s == "gather") { v = StarGestureHint.Gather; return true; }
            if (s == "balance") { v = StarGestureHint.Balance; return true; }
            if (s == "split") { v = StarGestureHint.Split; return true; }
            if (s == "reveal") { v = StarGestureHint.Reveal; return true; }
            if (s == "settle") { v = StarGestureHint.Settle; return true; }
            v = StarGestureHint.Weave; return false;
        }

        private static bool TryParseCompositionBias(string s, out StarCompositionBias v)
        {
            if (s == "centered") { v = StarCompositionBias.Centered; return true; }
            if (s == "bilateral") { v = StarCompositionBias.Bilateral; return true; }
            if (s == "layered-depth") { v = StarCompositionBias.LayeredDepth; return true; }
            if (s == "orbital") { v = StarCompositionBias.Orbital; return true; }
            if (s == "stacked") { v = StarCompositionBias.Stacked; return true; }
            v = StarCompositionBias.LayeredDepth; return false;
        }
    }

    internal sealed class MinimalJsonReader
    {
        private readonly string _s;
        private int _i;

        private MinimalJsonReader(string s)
        {
            _s = s;
        }

        public static object Parse(string json)
        {
            MinimalJsonReader r = new MinimalJsonReader(json);
            object val = r.ReadValue();
            r.SkipWs();
            if (r._i < r._s.Length) throw new FormatException("Trailing characters after JSON.");
            return val;
        }

        private object ReadValue()
        {
            SkipWs();
            if (_i >= _s.Length) throw new FormatException("Unexpected end of JSON.");
            char c = _s[_i];
            if (c == '{') return ReadObject();
            if (c == '[') return ReadArray();
            if (c == '"') return ReadString();
            if (c == 't') { Expect("true"); return true; }
            if (c == 'f') { Expect("false"); return false; }
            if (c == 'n') { Expect("null"); return null; }
            return ReadNumber();
        }

        private Dictionary<string, object> ReadObject()
        {
            Dictionary<string, object> dict = new Dictionary<string, object>(StringComparer.Ordinal);
            _i++; // {
            SkipWs();
            if (_i < _s.Length && _s[_i] == '}') { _i++; return dict; }
            while (true)
            {
                SkipWs();
                string key = ReadString();
                SkipWs();
                if (_i >= _s.Length || _s[_i] != ':') throw new FormatException("Expected ':'.");
                _i++;
                dict[key] = ReadValue();
                SkipWs();
                if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                if (_i < _s.Length && _s[_i] == '}') { _i++; break; }
                throw new FormatException("Expected ',' or '}'.");
            }
            return dict;
        }

        private List<object> ReadArray()
        {
            List<object> list = new List<object>();
            _i++; // [
            SkipWs();
            if (_i < _s.Length && _s[_i] == ']') { _i++; return list; }
            while (true)
            {
                list.Add(ReadValue());
                SkipWs();
                if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                if (_i < _s.Length && _s[_i] == ']') { _i++; break; }
                throw new FormatException("Expected ',' or ']'.");
            }
            return list;
        }

        private string ReadString()
        {
            if (_i >= _s.Length || _s[_i] != '"') throw new FormatException("Expected '\"'.");
            _i++;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            while (_i < _s.Length)
            {
                char c = _s[_i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (_i >= _s.Length) throw new FormatException("Incomplete escape.");
                    char e = _s[_i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) throw new FormatException("Incomplete \\u escape.");
                            int code = int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                            _i += 4;
                            sb.Append((char)code);
                            break;
                        default:
                            throw new FormatException("Bad escape char: " + e);
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            throw new FormatException("Unterminated string.");
        }

        private double ReadNumber()
        {
            int start = _i;
            if (_s[_i] == '-') _i++;
            while (_i < _s.Length && ((_s[_i] >= '0' && _s[_i] <= '9') || _s[_i] == '.' || _s[_i] == 'e' || _s[_i] == 'E' || _s[_i] == '+' || _s[_i] == '-'))
            {
                _i++;
            }
            string num = _s.Substring(start, _i - start);
            double d;
            if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out d) || double.IsNaN(d) || double.IsInfinity(d))
            {
                throw new FormatException("Invalid number: " + num);
            }
            return d;
        }

        private void Expect(string lit)
        {
            if (_i + lit.Length > _s.Length || string.Compare(_s, _i, lit, 0, lit.Length, StringComparison.Ordinal) != 0)
            {
                throw new FormatException("Expected " + lit);
            }
            _i += lit.Length;
        }

        private void SkipWs()
        {
            while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
        }
    }
}

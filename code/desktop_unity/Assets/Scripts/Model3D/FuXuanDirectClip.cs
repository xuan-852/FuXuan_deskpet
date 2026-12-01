using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 无损原生 MMD 骨骼+表情采样轨（.fxanim.bytes）：
/// - 绕开 Unity Humanoid 肌肉重定向对 MMD A-Pose 肘轴的截断与对 下半身/腕捩/手捩/肩P 中间骨骼的丢弃；
/// - 完整保留每一帧的全身骨骼 localRotation（含所有扭转骨与 30 根手指骨）、贴地防穿模根位移（rootOffset），
///   以及原版 VMD 的面部 Morph 曲线；
/// - 运行期仅执行零分配线性/球面插值，不改动骨骼 localScale（完全保留五头身桌面比例），
///   并排除头发/裙摆/袖带次级骨骼让 FuXuanSpringBone 420 骨 XPBD 物理全程实时生效。
/// </summary>
public sealed class FuXuanDirectClip
{
    public const string ResourceSubdir = "CustomMotions";
    public const string Magic = "FXA1";

    public string Name;
    public float Fps;
    public int FrameCount;
    public float Duration => FrameCount > 1 && Fps > 0.01f ? (FrameCount - 1) / Fps : 0f;

    public string[] BoneNames;
    public Vector3[] RootOffsets;       // [FrameCount] 模型局部空间根偏移（已做脚底贴地校准）
    public Quaternion[] BoneRotations;  // [FrameCount * BoneCount]

    public string[] MorphNames;
    public float[] MorphWeights;        // [FrameCount * MorphCount] (0..100)

    private float[] _morphScratch;

    public static FuXuanDirectClip LoadFromResources(string clipName)
    {
        if (string.IsNullOrWhiteSpace(clipName)) return null;
        string path = ResourceSubdir + "/" + clipName.Trim() + ".fxanim";
        TextAsset asset = Resources.Load<TextAsset>(path);
        if (asset == null || asset.bytes == null || asset.bytes.Length < 16)
            return null;
        return Deserialize(clipName.Trim(), asset.bytes);
    }

    public static byte[] Serialize(FuXuanDirectClip clip)
    {
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms, Encoding.UTF8))
        {
            bw.Write(Encoding.ASCII.GetBytes(Magic));
            bw.Write(clip.Fps);
            bw.Write(clip.FrameCount);
            int boneCount = clip.BoneNames != null ? clip.BoneNames.Length : 0;
            int morphCount = clip.MorphNames != null ? clip.MorphNames.Length : 0;
            bw.Write(boneCount);
            bw.Write(morphCount);

            for (int b = 0; b < boneCount; b++)
                bw.Write(clip.BoneNames[b] ?? "");
            for (int m = 0; m < morphCount; m++)
                bw.Write(clip.MorphNames[m] ?? "");

            for (int f = 0; f < clip.FrameCount; f++)
            {
                Vector3 v = clip.RootOffsets[f];
                bw.Write(v.x); bw.Write(v.y); bw.Write(v.z);
            }
            int totalRots = clip.FrameCount * boneCount;
            for (int i = 0; i < totalRots; i++)
            {
                Quaternion q = clip.BoneRotations[i];
                bw.Write(q.x); bw.Write(q.y); bw.Write(q.z); bw.Write(q.w);
            }
            int totalMorphs = clip.FrameCount * morphCount;
            for (int i = 0; i < totalMorphs; i++)
                bw.Write(clip.MorphWeights[i]);

            return ms.ToArray();
        }
    }

    public static FuXuanDirectClip Deserialize(string name, byte[] bytes)
    {
        using (var ms = new MemoryStream(bytes))
        using (var br = new BinaryReader(ms, Encoding.UTF8))
        {
            string magic = Encoding.ASCII.GetString(br.ReadBytes(4));
            if (magic != Magic)
                throw new InvalidDataException($"Unsupported FuXuanDirectClip magic: {magic}");

            var clip = new FuXuanDirectClip
            {
                Name = name,
                Fps = br.ReadSingle(),
                FrameCount = br.ReadInt32()
            };
            int boneCount = br.ReadInt32();
            int morphCount = br.ReadInt32();

            clip.BoneNames = new string[boneCount];
            for (int b = 0; b < boneCount; b++)
                clip.BoneNames[b] = br.ReadString();

            clip.MorphNames = new string[morphCount];
            for (int m = 0; m < morphCount; m++)
                clip.MorphNames[m] = br.ReadString();

            clip.RootOffsets = new Vector3[clip.FrameCount];
            for (int f = 0; f < clip.FrameCount; f++)
                clip.RootOffsets[f] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

            int totalRots = clip.FrameCount * boneCount;
            clip.BoneRotations = new Quaternion[totalRots];
            for (int i = 0; i < totalRots; i++)
                clip.BoneRotations[i] = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

            int totalMorphs = clip.FrameCount * morphCount;
            clip.MorphWeights = new float[totalMorphs];
            for (int i = 0; i < totalMorphs; i++)
                clip.MorphWeights[i] = br.ReadSingle();

            clip._morphScratch = morphCount > 0 ? new float[morphCount] : Array.Empty<float>();
            return clip;
        }
    }

    /// <summary>
    /// 按时间采样并平滑融合到当前骨架 Transform（仅改 localRotation，绝不改 localScale）。
    /// </summary>
    public void SampleAndBlend(
        float timeSec,
        float weight,
        Dictionary<string, Transform> boneMap,
        out Vector3 rootOffset,
        out float[] morphWeightsOut,
        Action<Transform, Quaternion> applyRotation = null)
    {
        rootOffset = Vector3.zero;
        morphWeightsOut = _morphScratch;
        if (FrameCount <= 0 || weight <= 0.0005f) return;

        float frameF = Mathf.Clamp(timeSec * Fps, 0f, FrameCount - 1);
        int f0 = Mathf.FloorToInt(frameF);
        int f1 = Mathf.Min(f0 + 1, FrameCount - 1);
        float frac = frameF - f0;

        rootOffset = Vector3.Lerp(RootOffsets[f0], RootOffsets[f1], frac) * weight;

        int boneCount = BoneNames.Length;
        int base0 = f0 * boneCount;
        int base1 = f1 * boneCount;
        for (int b = 0; b < boneCount; b++)
        {
            if (!boneMap.TryGetValue(BoneNames[b], out Transform tr) || tr == null)
                continue;
            Quaternion target = Quaternion.Slerp(BoneRotations[base0 + b], BoneRotations[base1 + b], frac);
            Quaternion rotation = weight >= 0.999f
                ? target
                : Quaternion.Slerp(tr.localRotation, target, weight);
            if (applyRotation != null) applyRotation(tr, rotation);
            else tr.localRotation = rotation;
        }

        int morphCount = MorphNames.Length;
        if (morphCount > 0)
        {
            if (_morphScratch == null || _morphScratch.Length != morphCount)
                _morphScratch = new float[morphCount];
            int mBase0 = f0 * morphCount;
            int mBase1 = f1 * morphCount;
            for (int m = 0; m < morphCount; m++)
                _morphScratch[m] = Mathf.Lerp(MorphWeights[mBase0 + m], MorphWeights[mBase1 + m], frac);
            morphWeightsOut = _morphScratch;
        }
    }
}

$ErrorActionPreference = 'Stop'
$repo = 'D:\Unity\projects\Desktop_per_pro'
$starCs = "$repo\code\desktop_unity\Assets\Scripts\StarMaking"
$scratch = 'E:\FuXuanLab\scratch\20261223-sc01-starmaking'
New-Item -ItemType Directory -Force -Path $scratch | Out-Null

$shimPath = "$scratch\UnityStarMakingShim.cs"
$shimCode = @'
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public enum HideFlags { None = 0, HideAndDontSave = 61 }

    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static Color Lerp(Color a, Color b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);
        }
    }

    public struct Color32
    {
        public byte r, g, b, a;
        public Color32(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }
    }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero { get { return new Vector3(0f, 0f, 0f); } }
        public static Vector3 forward { get { return new Vector3(0f, 0f, 1f); } }
        public float sqrMagnitude { get { return x * x + y * y + z * z; } }
        public Vector3 normalized
        {
            get
            {
                float m = (float)Math.Sqrt(sqrMagnitude);
                return m > 1e-5f ? new Vector3(x / m, y / m, z / m) : zero;
            }
        }
        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.x + b.x, a.y + b.y, a.z + b.z); }
        public static Vector3 operator -(Vector3 a, Vector3 b) { return new Vector3(a.x - b.x, a.y - b.y, a.z - b.z); }
        public static Vector3 operator *(Vector3 a, float d) { return new Vector3(a.x * d, a.y * d, a.z * d); }
        public static Vector3 operator *(float d, Vector3 a) { return new Vector3(a.x * d, a.y * d, a.z * d); }
        public static Vector3 Cross(Vector3 a, Vector3 b)
        {
            return new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        }
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
        }
    }

    public struct Quaternion
    {
        public float x, y, z, w;
        public static Quaternion Euler(Vector3 e) { return new Quaternion { w = 1f }; }
    }

    public static class Mathf
    {
        public const float PI = 3.14159265f;
        public static float Sin(float f) { return (float)Math.Sin(f); }
        public static float Cos(float f) { return (float)Math.Cos(f); }
        public static float Floor(float f) { return (float)Math.Floor(f); }
        public static int RoundToInt(float f) { return (int)Math.Round(f); }
        public static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }
        public static float Max(float a, float b) { return a > b ? a : b; }
        public static float Min(float a, float b) { return a < b ? a : b; }
        public static float Abs(float f) { return Math.Abs(f); }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * Clamp01(t); }
    }

    public class Object
    {
        public string name;
        public HideFlags hideFlags;
        public static void Destroy(Object obj) { }
    }

    public class Component : Object { }

    public sealed class Transform : Component
    {
        public Vector3 position;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public Vector3 localScale;
        public void SetParent(Transform parent, bool worldPositionStays) { }
    }

    public sealed class GameObject : Object
    {
        public int layer;
        public bool activeSelf = true;
        public Transform transform = new Transform();
        public GameObject(string n) { name = n; }
        public void SetActive(bool v) { activeSelf = v; }
        public T AddComponent<T>() where T : Component, new() { return new T(); }
    }

    public sealed class Mesh : Object
    {
        public int vertexCount { get; private set; }
        public void Clear() { vertexCount = 0; }
        public void MarkDynamic() { }
        public void SetVertices(List<Vector3> verts) { vertexCount = verts != null ? verts.Count : 0; }
        public void SetTriangles(List<int> tris, int submesh) { }
        public void SetTriangles(List<int> tris, int submesh, bool calcBounds) { }
        public void SetColors(List<Color32> colors) { }
        public void SetUVs(int channel, List<Vector2> uvs) { }
        public void RecalculateNormals() { }
        public void RecalculateBounds() { }
    }

    public sealed class Texture2D : Object
    {
        public static readonly Texture2D whiteTexture = new Texture2D();
    }

    public sealed class Shader : Object
    {
        public static Shader Find(string name) { return new Shader { name = name }; }
    }

    public sealed class Material : Object
    {
        public Texture2D mainTexture;
        public Material(Shader s) { }
        public bool HasProperty(string prop) { return true; }
        public void SetFloat(string prop, float v) { }
        public void SetColor(string prop, Color c) { }
    }

    public sealed class MeshFilter : Component
    {
        public Mesh sharedMesh;
    }

    namespace Rendering
    {
        public enum ShadowCastingMode { Off = 0, On = 1 }
    }

    public sealed class MeshRenderer : Component
    {
        public Material sharedMaterial;
        public Rendering.ShadowCastingMode shadowCastingMode;
        public bool receiveShadows;
        public bool enabled = true;
    }
}
'@
[System.IO.File]::WriteAllText($shimPath, $shimCode, (New-Object System.Text.UTF8Encoding($false)))

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = "$scratch\UnityStarMakingVerify.exe"
& $csc /nologo /warn:4 /warnaserror+ /out:$exe `
  $shimPath `
  "$starCs\StarMakingContracts.cs" `
  "$starCs\StarMakingStageController.cs" `
  "$starCs\StarMakingProceduralMeshes.cs" `
  "$starCs\StarMakingRenderer.cs" `
  "$repo\scripts\test\starmaking\UnityStarMakingVerify.cs"
$cscExit = $LASTEXITCODE
Write-Host "CSC_EXIT=$cscExit"
if ($cscExit -ne 0) { exit $cscExit }

& $exe *>&1 | Tee-Object -FilePath "$scratch\unity-cs-verify.log"
exit $LASTEXITCODE

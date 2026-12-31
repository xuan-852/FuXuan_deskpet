#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// The overlay camera has a multisampled depth buffer until its AfterEverything
// resolve. Draw the existing skinned surfaces there, before translucent stars.
internal sealed class R40Spill : IDisposable
{
    const CameraEvent Stage = CameraEvent.BeforeForwardAlpha;
    static readonly int Source = Shader.PropertyToID("_R40Source");
    static readonly int Light = Shader.PropertyToID("_R40Light");

    readonly Camera camera;
    readonly SkinnedMeshRenderer skin;
    readonly Mesh mesh;
    Material material;
    CommandBuffer pass;
    bool attached;

    public bool Ready => pass != null && material && camera && skin && mesh &&
        skin.sharedMesh == mesh && (camera.cullingMask & (1 << skin.gameObject.layer)) != 0;

    // The short form is for callers already in the overlay camera callback.
    public R40Spill(Animator rig) : this(rig, Camera.current) { }

    public R40Spill(Animator rig, Camera overlay)
    {
        if (!rig || !overlay) return;
        camera = overlay;
        skin = rig.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (!skin || !skin.sharedMesh) return;
        mesh = skin.sharedMesh;

        var shader = Resources.Load<Shader>("R40Spill");
        if (!shader || !shader.isSupported) return;
        var surfaces = skin.sharedMaterials;
        try
        {
            for (int i = 0; i < Mathf.Min(surfaces.Length, mesh.subMeshCount); i++)
            {
                var surface = surfaces[i];
                if (!surface || !surface.shader || surface.renderQueue > 2500) continue;
                var name = surface.shader.name;
                if (name != "FuXuan/AnimeToon" && name != "FuXuan/AnimeHair") continue;
                // Omit the masked underlay, iris and depth-biased mouth. The
                // remaining base passes all use UnityObjectToClipPos unchanged.
                if (Positive(surface, "_Cutoff") || Positive(surface, "_DepthBias") ||
                    Positive(surface, "_EyeGlow")) continue;
                if (pass == null)
                {
                    material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                    pass = new CommandBuffer { name = "R40 reflected starlight" };
                }
                pass.DrawRenderer(skin, material, i, 0);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    static bool Positive(Material surface, string property) =>
        surface.HasProperty(property) && surface.GetFloat(property) > .001f;

    public void Present(Vector3 centre, float radius, Color tint, float energy)
    {
        if (!Ready || !skin.enabled || !skin.gameObject.activeInHierarchy ||
            skin.forceRenderingOff || !(energy > .001f && radius > 0 && tint.maxColorComponent > 0))
        {
            Hide();
            return;
        }
        radius = Mathf.Clamp(radius, .15f, .69f);
        material.SetVector(Source, new Vector4(centre.x, centre.y, centre.z, radius));
        material.SetVector(Light, new Vector4(tint.r, tint.g, tint.b, Mathf.Clamp01(energy)));
        if (attached) return;
        camera.AddCommandBuffer(Stage, pass);
        attached = true;
    }

    public void Hide()
    {
        if (!attached) return;
        if (camera) camera.RemoveCommandBuffer(Stage, pass);
        attached = false;
    }

    public void Dispose()
    {
        Hide();
        pass?.Release();
        pass = null;
        if (!material) return;
        if (Application.isPlaying) Object.Destroy(material);
        else Object.DestroyImmediate(material);
        material = null;
    }
}
#endif

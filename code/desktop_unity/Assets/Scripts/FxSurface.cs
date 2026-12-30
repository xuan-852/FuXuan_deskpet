using System;

// Both renderer slots participate in normal graph validation and replacement.
// Do not run either renderer's Start before the hybrid selects a surface.
public static class FxSurface
{
    public static void Prepare(Live2DRenderer renderer)
    {
        renderer.enabled = false;
        renderer.GetComponent<DesktopPet>().SupplyFallbackModel(renderer);
    }

    public static void Prepare(Model3DRenderer renderer)
    {
        renderer.enabled = false;
    }

    public static void Bind(FxInputs inputs, HybridRenderer target)
    {
        var two = inputs.Read(FxUnity.Port<Live2DRenderer>());
        var three = inputs.Read(FxUnity.Port<Model3DRenderer>());
        if (two.gameObject != target.gameObject || three.gameObject != target.gameObject)
            throw new InvalidOperationException("Renderers must share their desktop host");
        target.live2DRenderer = two;
        target.model3DRenderer = three;
        target.SurfacesBound = true;
    }

    // Only pre-surface profiles and standalone scenes reach this path. An
    // explicit graph never recreates a lost provider behind the executor.
    internal static void BindLegacy(HybridRenderer target)
    {
        if (target.SurfacesBound) return;
        var host = target.gameObject;
        if (target.live2DRenderer == null)
        {
            target.live2DRenderer = FxUnity.Install<Live2DRenderer>(host, typeof(Live2DRenderer), false);
            Prepare(target.live2DRenderer);
        }
        if (target.model3DRenderer == null)
        {
            target.model3DRenderer = FxUnity.Install<Model3DRenderer>(host, typeof(Model3DRenderer), false);
            Prepare(target.model3DRenderer);
        }
        target.SurfacesBound = true;
    }
}

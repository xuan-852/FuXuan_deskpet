using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public sealed class R36SurfaceTests
{
    static string Profiles => Path.Combine(Application.streamingAssetsPath, "Profiles");
    static string Daily => FxProfile.Read(Profiles, "daily");
    GameObject host;

    [SetUp]
    public void InactiveHost()
    {
        host = new GameObject("R36 surfaces");
        host.SetActive(false);
        host.AddComponent<DesktopPet>();
    }

    [TearDown]
    public void RemoveHost() => UnityEngine.Object.DestroyImmediate(host);

    [Test]
    public void BothReplacementsReachHybridAndPreserveTheSceneAsset()
    {
        var pet = host.GetComponent<DesktopPet>();
        var model = new GameObject("fallback");
        model.transform.SetParent(host.transform);
        typeof(DesktopPet).GetField("fallbackModelPrefab", BindingFlags.NonPublic | BindingFlags.Instance)
            .SetValue(pet, model);
        bool two = false, three = false;
        Action<FxCatalog> register = catalog =>
        {
            catalog.Register(FxUnity.Replace<Live2DRenderer, Live2DRenderer>("surface.flat", (_, r) => two = true));
            catalog.Register(FxUnity.Replace<Model3DRenderer, Model3DRenderer>("surface.model", (_, r) => three = true));
        };
        FxRuntime.RegisterComponents += register;
        try
        {
            using var graph = FxRuntime.Compile(Daily.Replace("Live2DRenderer", "surface.flat")
                .Replace("Model3DRenderer", "surface.model"), true);
            graph.Run(FxDomain.Startup, host);
            graph.Run(FxDomain.Window, host);
            graph.Run(FxDomain.Services, host);
            graph.Run(FxDomain.Services, host);
            var hybrid = graph.Read(FxUnity.Port<HybridRenderer>());
            Assert.IsTrue(two && three);
            Assert.AreSame(graph.Read(FxUnity.Port<Live2DRenderer>()), hybrid.live2DRenderer);
            Assert.AreSame(graph.Read(FxUnity.Port<Model3DRenderer>()), hybrid.model3DRenderer);
            Assert.AreSame(model, hybrid.live2DRenderer.modelPrefab);
            Assert.IsFalse(hybrid.live2DRenderer.enabled);
            Assert.IsFalse(hybrid.model3DRenderer.enabled);
            Assert.AreEqual(1, host.GetComponents<Model3DRenderer>().Length);
            Assert.AreEqual(1, host.GetComponents<Live2DRenderer>().Length);
        }
        finally { FxRuntime.RegisterComponents -= register; }
    }

    [TestCase("Live2DRenderer")]
    [TestCase("Model3DRenderer")]
    public void PartialSurfaceConfigurationCannotStart(string name)
    {
        Assert.Throws<InvalidOperationException>(() => FxRuntime.Compile(Daily.Replace("  - " + name, ""), true));
    }

    [Test]
    public void OldManifestsMountBothRenderersOnce()
    {
        using var graph = FxRuntime.Compile(File.ReadAllText(Path.Combine(Profiles, "daily.json")), true);
        graph.Run(FxDomain.Startup, host);
        graph.Run(FxDomain.Window, host);
        graph.Run(FxDomain.Services, host);
        var hybrid = graph.Read(FxUnity.Port<HybridRenderer>());
        var legacy = typeof(FxSurface).GetMethod("BindLegacy", BindingFlags.NonPublic | BindingFlags.Static);
        legacy.Invoke(null, new object[] { hybrid });
        legacy.Invoke(null, new object[] { hybrid });
        Assert.AreSame(host.GetComponent<Live2DRenderer>(), hybrid.live2DRenderer);
        Assert.AreSame(host.GetComponent<Model3DRenderer>(), hybrid.model3DRenderer);
        Assert.AreEqual(1, host.GetComponents<Model3DRenderer>().Length);
        Assert.AreEqual(1, host.GetComponents<Live2DRenderer>().Length);
    }
}

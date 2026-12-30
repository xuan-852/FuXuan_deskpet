using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

public sealed class R34MotorTests
{
    static string Daily() => File.ReadAllText(Path.Combine(
        Application.streamingAssetsPath,"Profiles","daily.json"));

    // Run only the provider. Loading an avatar or starting a worker requires
    // a bound body and must be deferred until a resident actually spawns.
    static bool Enabled(FxGraph profile)
    {
        var provider = new FxGraph(profile.Units.Where(u => u.Output == FxRuntime.Worker));
        provider.Run(FxDomain.Startup,null);
        return provider.Read(FxRuntime.Worker).Enabled;
    }

    [Test]
    public void SwappingOnlyTheMotorDoesNotChangeTheBrainOrMountThePlayer()
    {
        string config = Daily();
        var worker = FxRuntime.Compile(config,true);
        var matching = FxRuntime.Compile(config.Replace("motion.m17","motion.m4"),true);
        Assert.IsTrue(Enabled(worker));
        Assert.IsFalse(Enabled(matching));
        CollectionAssert.AreEqual(
            worker.Units.Where(u => u.Output != FxRuntime.Worker).Select(u => u.Id),
            matching.Units.Where(u => u.Output != FxRuntime.Worker).Select(u => u.Id));
        Assert.IsTrue(worker.Units.All(u => worker.Count(u.Id) == 0));
        Assert.IsTrue(matching.Units.All(u => matching.Count(u.Id) == 0));
    }

    [Test]
    public void CommandTickCannotSilentlyReplaceTheResidentMotor()
    {
        Action<FxCatalog> register = catalog => catalog.Register(FxUnit.Provide(
            "test.late-motor",FxDomain.Command,FxRuntime.Worker,x => default(FxRuntime.MotorBinding)));
        FxRuntime.RegisterComponents += register;
        try
        {
            string config = Daily().Replace("motion.m17","test.late-motor");
            Assert.Throws<InvalidDataException>(() => FxRuntime.Compile(config,true));
        }
        finally { FxRuntime.RegisterComponents -= register; }
    }
}

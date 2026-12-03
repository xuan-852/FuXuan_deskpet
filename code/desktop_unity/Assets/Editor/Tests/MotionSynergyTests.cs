using FuXuanPet.Core.Autonomy;
using NUnit.Framework;
using UnityEngine;

public class MotionSynergyTests
{
    [Test]
    public void LabanEffortModulatesByActivityAndDrives()
    {
        var drives = new CompanionDrives(0.8f, 0.2f, 0.1f, 0.5f);
        LabanEffort divine = LabanEffort.Evaluate(CompanionActivity.SoloDivine, drives, inFlow: true);
        LabanEffort relocate = LabanEffort.Evaluate(CompanionActivity.Relocate, drives, inFlow: false);

        Assert.Greater(divine.Sustain, relocate.Sustain);
        Assert.Greater(divine.Boundness, relocate.Boundness);
        Assert.That(divine.Weight, Is.InRange(0f, 1f));
        Assert.That(divine.Directness, Is.InRange(0f, 1f));
    }

    [Test]
    public void BasalGangliaGateSuppressesContrappostoDuringLocomotionAndGrab()
    {
        BasalGangliaGate idle = BasalGangliaGate.Compute(
            hasPhysicalControl: false, usesLocomotion: false, seated: false, maintainsPosture: true, responseWeight: 0f);
        BasalGangliaGate walk = BasalGangliaGate.Compute(
            hasPhysicalControl: false, usesLocomotion: true, seated: false, maintainsPosture: false, responseWeight: 0f);
        BasalGangliaGate grab = BasalGangliaGate.Compute(
            hasPhysicalControl: true, usesLocomotion: false, seated: false, maintainsPosture: false, responseWeight: 0f);

        Assert.Greater(idle.ContrappostoGate, 0.7f);
        Assert.Greater(idle.UpperSynergyGate, 0.8f);
        Assert.AreEqual(0f, walk.ContrappostoGate, 1e-4f);
        Assert.AreEqual(0f, grab.ContrappostoGate, 1e-4f);
        Assert.AreEqual(1f, grab.GrabGuardGate, 1e-4f);
    }

    [Test]
    public void FingerSynergiesProduceDistinctPhysiologicalCurls()
    {
        LabanEffort effort = LabanEffort.FuXuanBaseline;
        MotionSynergyLayer.EvaluateFingerTargets(FingerSynergyId.DivinerPoint, effort, out float[] divL, out float[] divR);
        MotionSynergyLayer.EvaluateFingerTargets(FingerSynergyId.GuardedFold, effort, out float[] guardL, out float[] guardR);

        Assert.Less(divR[0], divR[3]); // Index poised straighter than ring/little
        Assert.Greater(guardL[0], divL[0]); // Guarded fold curls tighter than relaxed/diviner
        Assert.AreEqual(4, guardR.Length);
    }

    [Test]
    public void MotionSynergyLayerAppliesAndGatesOnStateChange()
    {
        var go = new GameObject("SynergyTestRig");
        try
        {
            var layer = go.AddComponent<MotionSynergyLayer>();
            layer.Initialize(go.transform, Vector3.forward);

            // Step in SoloDivine standing posture -> Contrapposto & Finger gates open
            for (int i = 0; i < 30; i++)
            {
                layer.UpdateAutonomousState(
                    CompanionActivity.SoloDivine, LabanEffort.FuXuanBaseline, FingerSynergyId.DivinerPoint,
                    hasPhysicalControl: false, usesLocomotion: false, seated: false, maintainsPosture: true, responseWeight: 0f, dt: 0.05f);
            }
            Assert.Greater(layer.ContrappostoGate, 0.7f);
            Assert.AreEqual(0f, layer.GrabGuardGate, 0.05f);

            // Transition to Grab -> GrabGuard opens & Contrapposto shuts down
            for (int i = 0; i < 30; i++)
            {
                layer.UpdateAutonomousState(
                    CompanionActivity.EngageUser, LabanEffort.FuXuanBaseline, FingerSynergyId.GuardedFold,
                    hasPhysicalControl: true, usesLocomotion: false, seated: false, maintainsPosture: false, responseWeight: 0f, dt: 0.05f);
            }
            Assert.Greater(layer.GrabGuardGate, 0.9f);
            Assert.Less(layer.ContrappostoGate, 0.05f);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }
}

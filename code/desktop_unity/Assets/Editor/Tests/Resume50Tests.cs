using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// Exercise the actual lifecycle and frame-gap handlers without starting Unity's
// Player, opening a native window, changing PlayerPrefs or waiting in real time.
[TestFixture]
public sealed class Resume50Tests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    GameObject host;
    DesktopPet pet;
    WindowOverlay display;

    [SetUp]
    public void SetUp()
    {
        host = new GameObject("R50 resume");
        host.SetActive(false);
        pet = host.AddComponent<DesktopPet>();
        display = host.AddComponent<WindowOverlay>();
        typeof(DesktopPet).GetField("_windowOverlay", Private).SetValue(pet, display);
        pet.onGround = true;
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(host);

    static void Call(object target, string method, object value) =>
        target.GetType().GetMethod(method, Private).Invoke(target, new[] { value });
    void Frame(double now) => Call(pet, "ObserveFrameTime", now);
    void Tick(double now) => Call(display, "TryRebuildDisplay", now);
    double Deadline => (double)typeof(WindowOverlay).GetField("_rebuildAt", Private).GetValue(display);
    void PauseApplication(bool pause)
    {
        Call(pet, "OnApplicationPause", pause);
        Call(display, "OnApplicationPause", pause);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ColdStartGapsKeepExistingPauseAndGround(bool requested)
    {
        pet.isPaused = requested;
        PauseApplication(false); // Unity can send an unpaired false at startup.
        Frame(0);
        Frame(15);
        Assert.AreEqual(requested, pet.isPaused);
        Frame(27);
        Assert.AreEqual(requested, pet.isPaused);
        Assert.IsTrue(pet.onGround);
        Assert.IsFalse(display.RecoveringDisplay);
    }

    [Test]
    public void MissingDisplayCannotStrandPetAfterGap()
    {
        Object.DestroyImmediate(display);
        Frame(1);
        Frame(16);
        Assert.IsFalse(pet.isPaused);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void DisplayDelayReleasesOnlyItsOwnPause(bool before, bool during)
    {
        if (before) pet.Pause(0);
        PauseApplication(true);
        Assert.IsTrue(pet.isPaused);
        PauseApplication(false);
        Assert.IsTrue(display.RecoveringDisplay);
        double deadline = Deadline;
        display.OnResumeFromSleep();
        Assert.AreEqual(deadline, Deadline);
        if (during) pet.isPaused = true;
        Tick(deadline - .01);
        Assert.IsTrue(pet.isPaused);
        Tick(deadline); // No native handle in EditMode.
        Assert.IsFalse(display.RecoveringDisplay);
        Assert.AreEqual(before || during, pet.isPaused);
    }

    [Test]
    public void ExplicitResumeCannotSkipDisplayDelayOrStartTravel()
    {
        pet.isPaused = true;
        PauseApplication(true);
        PauseApplication(false);
        pet.Resume();
        Assert.IsTrue(pet.isPaused);
        Assert.AreEqual(DesktopPet.GroundTask.None, pet.currentTask);
        Tick(Deadline);
        Assert.IsFalse(pet.isPaused);
    }

    [Test]
    public void SecondSuspendInvalidatesFirstDeadline()
    {
        PauseApplication(true);
        PauseApplication(false);
        double oldDeadline = Deadline;
        PauseApplication(true);
        Tick(oldDeadline + 1);
        Assert.IsTrue(pet.isPaused);
        Assert.IsFalse(display.RecoveringDisplay);
        Call(display, "OnApplicationPause", false);
        Tick(Deadline);
        Assert.IsTrue(pet.isPaused); // DesktopPet has not received its callback.
        Call(pet, "OnApplicationPause", false);
        Assert.IsFalse(pet.isPaused);
    }

    [Test]
    public void ExtraFrameAfterSuspendDoesNotWakeDisplay()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        Frame(now - 15);
        PauseApplication(true);
        Frame(now);
        Assert.IsTrue(pet.isPaused);
        Assert.IsFalse(display.RecoveringDisplay);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MissingWakeCallbackStillWaitsForDisplayAfterSleep(bool requested)
    {
        pet.isPaused = requested;
        double now = Time.realtimeSinceStartupAsDouble;
        Frame(now);
        PauseApplication(true);
        Frame(now + 90);
        Assert.IsTrue(display.RecoveringDisplay);
        Assert.IsTrue(pet.isPaused);
        Assert.IsFalse(pet.onGround);
        Tick(Deadline);
        Assert.AreEqual(requested, pet.isPaused);
    }
}

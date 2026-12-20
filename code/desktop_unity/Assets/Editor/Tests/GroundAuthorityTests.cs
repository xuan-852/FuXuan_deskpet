using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public sealed class GroundAuthorityTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    GameObject host;
    DesktopPet pet;
    Model3DRenderer stage;

    [SetUp]
    public void SetUp()
    {
        host = new GameObject("ground handoff");
        host.SetActive(false);
        pet = host.AddComponent<DesktopPet>();
        stage = host.AddComponent<Model3DRenderer>();
        typeof(DesktopPet).GetField("_renderer", Instance).SetValue(pet, stage);
        pet.onGround = true;
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(host);

    [TestCase("_perchOwnsAutonomy", false)]
    [TestCase("_perchOwnsAutonomy", true)]
    [TestCase("_stageReview", false)]
    [TestCase("_stageReview", true)]
    public void LandingAndResumeDoNotIssueAnotherOwnersTravel(string field, bool resume)
    {
        typeof(Model3DRenderer).GetField(field, Instance).SetValue(stage, true);
        pet.petVx = 1; // horizontal pointer movement before release
        if (resume)
        {
            pet.isPaused = true;
            pet.Resume();
            Assert.IsFalse(pet.isPaused);
        }
        else typeof(DesktopPet).GetMethod("OnLand", Instance).Invoke(pet, null);
        Assert.AreEqual(DesktopPet.GroundTask.None, pet.currentTask);
        Assert.AreEqual(0, pet.petVx);
    }

    [Test]
    public void ARealTravelRequestKeepsItsDirection()
    {
        typeof(Model3DRenderer).GetField("_perchOwnsAutonomy", Instance).SetValue(stage, true);
        pet.currentTask = DesktopPet.GroundTask.MoveLeftTime;
        pet.petVx = -1;
        pet.StartNextGroundTask();
        Assert.AreEqual(DesktopPet.GroundTask.MoveLeftTime, pet.currentTask);
        Assert.AreEqual(-1, pet.petVx);
    }

    [Test]
    public void PausedGroundTasksResumeWhenFree()
    {
        pet.isPaused = true;
        pet.StartNextGroundTask();
        Assert.AreEqual(DesktopPet.GroundTask.None, pet.currentTask);
        pet.Resume();
        Assert.AreNotEqual(DesktopPet.GroundTask.None, pet.currentTask);
    }
}

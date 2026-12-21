#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class LifeSpaceTests
{
    static void Stay(LifeSpace space, float x, int seconds)
    {
        for (int i = 0; i < seconds * 4; i++) space.Visit(x, .25f);
    }

    [Test]
    public void ATaskCanRequireSteppingBackWithoutAClockOrExternalInput()
    {
        var space = new LifeSpace();
        float dx = space.Choose(3, .27f, 1, 1, .18f, .35f, 0);
        Assert.That(dx, Is.InRange(-1.1f, -.34f));
        Assert.AreEqual(-dx, space.Choose(.27f, 3, -1, 1, .18f, .35f, 0), .0001f);
        Assert.Zero(space.Choose(3 + dx, .27f - dx, 1, 1, .18f, .35f, 0));
        Assert.Zero(space.Choose(3, .27f, 1, 0, .18f, .35f, 0));
    }

    [Test]
    public void EnoughRoomAndTimeAloneDoNotCreateAPatrol()
    {
        var space = new LifeSpace();
        Stay(space, 1.4f, 600);
        Assert.Zero(space.Choose(1.4f, 5, 1, 0, 0, 1, 0));
        Assert.Zero(space.Choose(1.4f, 5, 1, 1, .4f, .28f, 0));
    }

    [Test]
    public void AnUnresolvedQuestionCanEarnAnotherViewButNotAnImmediateReturn()
    {
        var space = new LifeSpace();
        float Choose(float x) => space.Choose(x, 4 - x, 1, .4f, .16f, .92f, .95f);
        Assert.Zero(Choose(2));
        Stay(space, 2, 45);
        float dx = Choose(2);
        Assert.That(dx, Is.InRange(.34f, 1.1f));
        Assert.AreEqual(dx, Choose(2));
        Assert.Zero(space.Choose(2, 2, 1, .4f, 1, .92f, .95f));
        Assert.Zero(space.Choose(2, 2, 1, .4f, .16f, .92f, 0));
        space.Visit(2 + dx, .25f);
        Assert.Zero(Choose(2 + dx));
        space.Reset();
        Assert.Zero(Choose(2));
    }

    [Test]
    public void WhereSheHasBeenBreaksATieWithoutRandomDirection()
    {
        var space = new LifeSpace();
        float Choose() => space.Choose(2, 2, 0, .4f, 0, 1, 1);
        Stay(space, 2, 60);
        Assert.Zero(Choose());
        Stay(space, 2.72f, 8);
        Assert.Less(Choose(), 0);
        space.Reset();
        Stay(space, 2, 60);
        Stay(space, 1.28f, 8);
        Assert.Greater(Choose(), 0);
    }

    [Test]
    public void CannotCreateSpaceOnANarrowOrUnavailableStage()
    {
        var space = new LifeSpace();
        Stay(space, .48f, 65);
        Assert.Zero(space.Choose(.48f, .1f, 1, 1, 0, 1, 1));
        Assert.Zero(space.Choose(float.NaN, 2, -1, 1, 0, 1, 1));
        Assert.Zero(space.Choose(2, -1, 1, 1, 0, 1, 1));
        Assert.Zero(space.Choose(2, .1f, 1, 1, 0, float.NaN, 1));
    }
}
#endif

using FuXuanPet.Core.M4;
using NUnit.Framework;

[TestFixture]
public sealed class R32TravelTests
{
    [Test]
    public void FacingACrowdedEdgeOnlyContributesDemandToTheExistingChoice()
    {
        Assert.IsTrue(R32Travel.NeedsRoom(-.8f,.57f,3));
        Assert.IsTrue(R32Travel.NeedsRoom(.8f,3,.57f));
        Assert.IsFalse(R32Travel.NeedsRoom(-.8f,3,.57f));
        Assert.IsFalse(R32Travel.NeedsRoom(.45f,3,.57f));
        Assert.IsFalse(R32Travel.NeedsRoom(.8f,3,.84f));
        Assert.IsFalse(R32Travel.NeedsRoom(.8f,float.NaN,.5f));
        Assert.IsFalse(R32Travel.NeedsRoom(-.8f,-1,2));
        // A high resting cost can still win, even in a cramped stance.
        var space=new LifeSpace();
        Assert.Zero(space.Choose(.57f,3,-.8f,.92f,1,0,0));
        for (int i=0;i<180;i++) space.Visit(.57f,.25f);
        Assert.Greater(space.Choose(.57f,3,-.8f,.92f,0,1,1),0);
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void ARequestAndOnePixelOfSwayAreNotAReceipt(int side)
    {
        var trip=new R32Travel();
        Assert.IsTrue(trip.Issue(9,38,720,1600,294,side));
        Assert.IsFalse(trip.Issue(9,38,720,1600,294,-side));
        Assert.Zero(trip.Observe(9,38,720+side*4,1600,294,side,true));
        Assert.Zero(trip.Observe(9,39,720+side*4,1600,294,side,false));
        Assert.Zero(trip.Observe(9,39,720-side*6,1600,294,side,true));
        Assert.Zero(trip.Observe(9,39,720+side,1600,294,side,true));
        Assert.IsTrue(trip.Pending);
        Assert.AreEqual(side*6f/294,trip.Observe(9,39,720+side*6,1600,294,side,true));
        Assert.Zero(trip.Observe(9,39,720+side*25,1600,294,side,true));
        trip.Retire();
        Assert.AreEqual("moved",trip.Status);
        Assert.AreEqual(1,trip.Bids);
        Assert.AreEqual(1,trip.Moved);
        Assert.Zero(trip.Retired);
    }

    [TestCase(4,730,1600,294,1)]
    [TestCase(3,730,1600,294,0)]
    [TestCase(3,730,1600,294,-1)]
    [TestCase(3,730,1920,294,1)]
    [TestCase(3,730,1600,320,1)]
    [TestCase(3,980,1600,294,1)]
    public void InterruptionCannotBeCreditedToTheNextStep(int epoch, int x, int width, int height, int owner)
    {
        var trip=new R32Travel();
        Assert.IsTrue(trip.Issue(3,10,720,1600,294,1));
        Assert.Zero(trip.Observe(epoch,11,x,width,height,owner,true));
        Assert.IsFalse(trip.Pending);
        Assert.Zero(trip.Observe(3,12,730,1600,294,1,true));
        Assert.Zero(trip.Moved);
        Assert.AreEqual(1,trip.Retired);
        Assert.IsTrue(trip.Issue(4,13,730,1600,294,1));
        Assert.Greater(trip.Observe(4,14,739,1600,294,1,true),0);
        Assert.AreEqual(1,trip.Moved);
    }

    [Test]
    public void BrakingBeforeTheFirstStepDoesNotReserveFutureTravel()
    {
        var trip=new R32Travel();
        Assert.IsTrue(trip.Issue(3,10,720,1600,294,1));
        trip.Retire();
        trip.Retire();
        Assert.Zero(trip.Observe(3,11,728,1600,294,1,true));
        Assert.AreEqual("retired",trip.Status);
        Assert.AreEqual(1,trip.Retired);
        Assert.Zero(trip.Moved);
        Assert.IsFalse(trip.Issue(3,-1,720,1600,294,1));
        Assert.IsFalse(trip.Issue(3,11,720,1600,float.NaN,1));
        Assert.IsFalse(trip.Issue(3,11,720,1600,294,0));
        Assert.AreEqual(1,trip.Bids);
    }
}

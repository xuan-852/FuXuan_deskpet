#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;

public sealed class R44ReturnTests
{
    static readonly Vector3 At=new Vector3(.45f,.24f,-.12f);
    R44Return note;

    [SetUp] public void SetUp()=>note=new R44Return();

    [Test] public void OnlyARealUnfinishedContactCanBeReviewed()
    {
        note.Pause(5,7,At,18,3,false,0);
        note.Pause(5,7,At,18,3,true,.06f);
        note.Pause(-1,7,At,18,3,true,.01f);
        note.Pause(5,-1,At,18,3,true,.01f);
        Assert.IsFalse(note.Pending);
        note.Pause(5,7,At,18,3,true,.02f);
        Assert.IsTrue(note.Pending);
        Assert.AreEqual(1,note.Saved);
        Assert.IsFalse(note.Reconsider(5,7));
    }

    [Test] public void VisibilityAndFreshEvidenceAreNeededForTheSamePair()
    {
        note.Pause(5,7,At,18,3,true,.02f);
        note.Check(true,At+.05f*Vector3.up,21,3);
        note.Witness(5,-1); note.Witness(1,5);
        Assert.IsFalse(note.Reconsider(5,7));
        note.Witness(5,5);
        Assert.IsTrue(note.Reconsider(5,7));
        Assert.IsFalse(note.Reconsider(6,7) || note.Reconsider(5,4));
        note.Bid(5,7);
        Assert.IsFalse(note.Pending);
        Assert.AreEqual(1,note.Seen);
        Assert.AreEqual(1,note.Bids);
    }

    [TestCase(false,3,21,0)]
    [TestCase(true,4,21,0)]
    [TestCase(true,3,26,0)]
    [TestCase(true,3,17,0)]
    [TestCase(true,3,21,.31f)]
    public void LostContextCannotBeResumed(bool exists,int epoch,float now,float shift)
    {
        note.Pause(5,7,At,18,3,true,.01f);
        note.Check(exists,At+shift*Vector3.up,now,epoch);
        note.Witness(5,5);
        Assert.IsFalse(note.Reconsider(5,7));
        Assert.IsFalse(note.Pending);
    }
}
#endif

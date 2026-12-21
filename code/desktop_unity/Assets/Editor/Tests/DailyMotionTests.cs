#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using NUnit.Framework;
using FuXuanPet.Core.M4;

public class DailyMotionTests
{
    [Test]
    public void DefaultEditorAndNormalBuildAreNotDaily()
    {
        Assert.False(DailyMotion.Enabled);
        Assert.AreEqual("", DailyMotion.Root);
    }

    [Test]
    public void DailyFieldIsSessionLocalAndOnlyAcceptsMenuEntries()
    {
        try
        {
            DailyMotion.SelectField(2);
            Assert.Throws<ArgumentOutOfRangeException>(() => DailyMotion.SelectField(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => DailyMotion.SelectField(4));
            Assert.AreEqual(2, DailyMotion.Field);
        }
        finally { DailyMotion.SelectField(0); }
    }

    [TestCase(1, false, true)]
    [TestCase(2, true, false)]
    [TestCase(3, false, false)]
    public void PhysicalWristFeedbackSurvivesPromotion(int mode, bool left, bool right)
    {
        var same = new FieldSense(mode, 6149);
        var useLeft = new FieldSense(mode, 6149);
        var useRight = new FieldSense(mode, 6149);
        var l = new Vector2(.135f, -.23f);
        var r = new Vector2(-.135f, -.23f);
        Vector3 a = default, b = default, c = default;
        for (int i=0;i<7;i++)
        {
            a = same.Step(.03f, l, r);
            b = useLeft.Step(.03f, l + new Vector2(0,.30f), r);
            c = useRight.Step(.03f, l, r + new Vector2(0,.30f));
        }
        Assert.AreEqual(left, Vector3.Distance(a,b) > .05f);
        Assert.AreEqual(right, Vector3.Distance(a,c) > .05f);
    }
}
#endif

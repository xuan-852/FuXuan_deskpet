#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class M19ReboundTests
{
    static M18ObjectSense Sense(float x, int side = 0) => new M18ObjectSense
    {
        Visible = true, Position = new Vector3(x, -.07f, .22f),
        HitSide = side, Impulse = side == 0 ? 0 : .31f,
        Velocity = new Vector3(-.23f, .05f, 0),
        LeftGap = .1f, RightGap = .1f
    };
    static float Value(M19Rebound b, M18ObjectSense s, int arm = -1, float reserve = .76f) =>
        b.Value(s, s.Position + .55f * s.Velocity, arm, reserve, .44f);

    [Test] public void NoStoredCommandOrCreditWithoutTravel()
    {
        var b = new M19Rebound();
        var contact = Sense(.15f, 1);
        var moving = Sense(-.05f);
        Assert.Zero(Value(b, moving));
        b.Observe(contact);
        Assert.Zero(Value(b, contact));
        Assert.Zero(Value(b, Sense(.146f)));
        b.Observe(moving);
        Assert.Greater(Value(b, moving), Value(b, moving, 1));
        Assert.Greater(Value(b, moving, 1), 0);
        Assert.Zero(Value(b, moving, -1, .39f));
        moving.Velocity = Vector3.zero;
        Assert.Zero(Value(b, moving));
    }

    [Test] public void LostVisibilityOrFamiliarMotionClosesTheWindow()
    {
        var b = new M19Rebound();
        var s = Sense(-.05f);
        b.Observe(Sense(.15f, 1));
        b.Observe(default);
        Assert.Zero(Value(b, s));
        b.Observe(Sense(.15f, 1));
        for (int i=0; i<20; ++i) b.Observe(s);
        Assert.Zero(Value(b, s));
    }
}
#endif

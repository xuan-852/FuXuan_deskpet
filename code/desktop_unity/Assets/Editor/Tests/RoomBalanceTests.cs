#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class RoomBalanceTests
{
    static RoomBalance.Surface Surface(float x, float change = 0) => new RoomBalance.Surface
    {
        Visible = true, Movable = true, Offset = new Vector2(x, 0), Change = change
    };

    static M18Plan Tick(RoomBalance room, StudyLift lift = null) =>
        room.Decide(new M18Input { Stable = true, Free = true }, 0, 0, lift ?? new StudyLift());

    static void Acquire(RoomBalance room, int expected)
    {
        for (int i = 0; i < 80 && room.Target < 0; i++) Tick(room);
        Assert.AreEqual(expected, room.Target);
    }

    static void ExpectReach(RoomBalance room, StudyLift lift = null)
    {
        for (int i = 0; i < 12 && !room.Asking; i++) Tick(room, lift);
        Assert.True(room.Asking);
    }

    static void Look(RoomBalance room, double time, long epoch, float residual = 0)
    {
        for (int i = 0; i < 5; i++)
            room.Witness(time - .16 + .04 * i, epoch, Vector2.right,
                Vector2.right * 11, Vector2.right * 13.5f, residual);
    }

    static void Read(RoomBalance room, double time, float clarity, bool stable = true, bool moving = false)
    {
        Look(room, time, 7);
        Assert.True(room.Receipt(time + .01, 7));
        room.Observe(.5f, clarity, stable, moving);
    }

    [Test]
    public void AnInvisibleChangeDoesNotInventAnErrandEvenAfterLongRest()
    {
        var room = new RoomBalance(1);
        room.Field[0] = Surface(.1f, 1);
        room.Field[0].Visible = false;
        for (int i = 0; i < 240; i++)
        {
            var plan = Tick(room);
            Assert.Less(room.Target, 0);
            Assert.False(room.Asking);
            Assert.AreNotEqual(M18Focus.Cue, plan.Focus);
            Assert.IsNull(room.Facing);
            Assert.Zero(room.Travel);
        }
    }

    [Test]
    public void GazeMustAlignUnderOneAuthorityAndCanOnlyBeSpentOnce()
    {
        var room = new RoomBalance(1);
        room.Field[0] = Surface(.1f);
        Acquire(room, 0);
        Look(room, 1, 5, 70);
        Assert.False(room.Receipt(1.01, 5));
        Look(room, 2, 5);
        Assert.False(room.Receipt(2.01, 6));
        Look(room, 3, 6);
        room.Witness(3.04, 7, Vector2.right, Vector2.right * 11, Vector2.right * 13.5f, 0);
        Assert.False(room.Receipt(3.05, 7));
        Assert.Zero(room.Knowledge(0));
        Read(room, 4, 1);
        Assert.False(room.Receipt(4.02, 7));
        Assert.Greater(room.Knowledge(0), 0);
    }

    [Test]
    public void PoorViewsMotionAndDisappearanceCannotEarnFamiliarity()
    {
        var room = new RoomBalance(1);
        room.Field[0] = Surface(.1f);
        Acquire(room, 0);
        Read(room, 1, 0);
        Read(room, 2, 1, stable: false);
        Read(room, 3, 1, moving: true);
        Look(room, 4, 7);
        Assert.True(room.Receipt(4.01, 7));
        room.Field[0].Visible = false;
        room.Observe(.5f, 1, true, false);
        Assert.Zero(room.Knowledge(0));
        Assert.Zero(room.Ease);
        Tick(room);
        Assert.Less(room.Target, 0);
        Assert.False(room.Asking);
    }

    [Test]
    public void OnlyRetainingExperienceChangesTheNextChoice()
    {
        foreach (bool forget in new[] { false, true })
        {
            var room = new RoomBalance(2, forget);
            room.Field[1] = Surface(.1f, 1);
            Acquire(room, 1);
            for (int i = 0; i < 10; i++)
            {
                Read(room, 1 + i * .25, 1);
                Tick(room);
                Assert.False(room.Asking);
            }
            Assert.Greater(room.Knowledge(1), 0);
            room.Interrupt(false);
            room.Field[1].Change = 0;
            room.Field[0] = Surface(-.65f);
            Acquire(room, forget ? 1 : 0);
            room.Interrupt(true);
            Assert.Zero(room.Knowledge(1));
        }
    }

    [Test]
    public void ApproachTracksGeometryAcrossSidesAndSlotNumbers()
    {
        foreach (int slot in new[] { 0, 3 })
        foreach (int side in new[] { -1, 1 })
        {
            var room = new RoomBalance(4);
            room.Field[3 - slot] = Surface(.1f);
            room.Field[slot] = Surface(side * 1.8f, 1);
            Acquire(room, slot);
            Assert.Zero(room.Travel);
            Read(room, 1, .1f);
            Tick(room);
            Assert.Greater(room.Travel * side, 0);
            Assert.False(room.Asking);
            room.Field[slot].Offset = new Vector2(side * .15f, 0);
            Read(room, 2, .1f);
            ExpectReach(room);
            Assert.Zero(room.Travel);
            Assert.AreEqual(side, room.Side);
        }
    }

    [Test]
    public void InterruptPreservesMemoryButNotPermissionToReach()
    {
        var room = new RoomBalance(1);
        room.Field[0] = Surface(.1f, 1);
        Acquire(room, 0);
        Read(room, 1, .1f);
        ExpectReach(room);
        Look(room, 2, 7);
        room.Interrupt(false);
        Acquire(room, 0);
        Assert.False(room.Receipt(2.01, 7));
        Assert.Greater(room.Knowledge(0), 0);
        for (int i = 0; i < 8; i++)
        {
            Tick(room);
            Assert.False(room.Asking);
        }
        Read(room, 5, .1f);
        ExpectReach(room);
    }

    static RoomBalance FirstAttempt(bool pivot, bool movable = true)
    {
        var room = new RoomBalance(1);
        room.Field[0] = Surface(.1f, 1);
        room.Field[0].Pivot = pivot;
        room.Field[0].Movable = movable;
        Acquire(room, 0);
        Assert.False(room.Asking);
        Read(room, 1, 0);
        ExpectReach(room);
        return room;
    }

    [Test]
    public void ArmHeightNeedsNewMotionAndCurrentAuthority()
    {
        foreach (bool pivot in new[] { false, true })
        {
            var room = FirstAttempt(pivot);
            Assert.False(room.Applied(4, 6, 6, .64f));
            Assert.False(room.Applied(4, 7, 7, .64f));
            Assert.False(room.Applied(4, 7, 7, .17f));
            Assert.True(room.Applied(4, 7, 7, .48f));
            Assert.False(room.Applied(5, 8, 8, .55f));
            Assert.False(room.Applied(5, 9, 8, .72f));
            room.Interrupt(false);
            Assert.False(room.Applied(5, 9, 9, .79f));
        }
    }

    [Test]
    public void ApproachInvalidatesFarViewBeforeTheWristCanRise()
    {
        var room = new RoomBalance(1);
        room.Field[0] = Surface(1.8f, 1);
        Acquire(room, 0);
        Read(room, 1, .05f);
        Tick(room);
        Assert.Greater(room.Travel, 0);
        room.Decide(new M18Input { Free=true, Walking=true }, 0, 0, new StudyLift());
        room.Field[0] = Surface(.42f);
        var settled = new M18Input { Free=true, Stable=true };
        var lift = new StudyLift();
        // Face the same near point both before and after reacquiring it.
        float yaw = -Mathf.Atan2(.42f, .65f)*Mathf.Rad2Deg;
        for (int i=0; i<3; i++)
        {
            room.Decide(settled,yaw,0,lift);
            Assert.False(room.Asking);
        }
        Read(room, 2, 0);
        room.Decide(settled,yaw,0,lift);
        Assert.True(room.Asking);
    }

    [Test]
    public void TheSameImprintStaysInReachOnBothSidesOfTheRoom()
    {
        foreach (int side in new[] { -1,1 })
        {
            var memory = new WakingRest();
            var chest = new Vector2(.5f+side*.20f,.44f);
            memory.Learn(0,new Vector2(.5f+side*.36f,.36f),
                new [] { Vector2.zero, Vector2.right },side,.6f,1,false,true,0);
            memory.FrameAt(chest,.427f);
            foreach (float t in new[] { 0f,1f })
            {
                float x = (memory.Project(t).x-chest.x)*side;
                Assert.That(x, Is.InRange(.05f,.16f));
                Assert.Greater(memory.Project(t).y,chest.y);
            }
        }
    }

    [Test]
    public void AFreePivotMakesTheFirstReachLighterThanLiftingTheSameSurface()
    {
        var pivot = FirstAttempt(true);
        var lift = FirstAttempt(false);
        Assert.True(pivot.Tilting);
        Assert.False(lift.Tilting);
        Assert.Less(pivot.Effort, lift.Effort);
        Assert.Less(Tick(pivot).Lift, Tick(lift).Lift);
    }

    [Test]
    public void AFixedHingeCanTurnButCannotBePickedUp()
    {
        var room = FirstAttempt(true, movable: false);
        Assert.True(room.Tilting);
        room.Field[0].Pivot = false;
        room.Field[0].Shifting = true;
        Tick(room);
        room.Field[0].Shifting = false;
        Read(room, 2, 0);
        for (int i = 0; i < 8; i++)
        {
            Tick(room);
            Assert.False(room.Asking);
            Assert.False(room.Tilting);
        }
    }

    [Test]
    public void ACompletedHingeBetweenTicksAlsoInvalidatesTheOldObservation()
    {
        var room = FirstAttempt(true);
        room.Field[0].Pivot = false;
        for (int i = 0; i < 3; i++)
        {
            Tick(room);
            Assert.False(room.Asking);
        }
        Read(room, 3, 0);
        ExpectReach(room);
        Assert.False(room.Tilting);
    }

    [Test]
    public void AfterRotationOnlyAFreshPoorViewCanJustifyALift()
    {
        foreach (bool clear in new[] { true, false })
        {
            var room = FirstAttempt(true);
            Assert.True(room.Tilting);
            room.Field[0].Pivot = false;
            room.Field[0].Shifting = true;
            for (int i = 0; i < 4; i++)
            {
                Tick(room);
                Assert.False(room.Asking);
                Assert.False(room.Tilting);
            }
            // No gaze receipt during the shift. The old reading must still expire.
            room.Field[0].Shifting = false;
            Tick(room);
            Assert.False(room.Asking);
            Read(room, 3, clear ? 1 : 0);
            if (clear)
            {
                Assert.Greater(room.Knowledge(0), 0);
                for (int i = 0; i < 8; i++)
                {
                    Tick(room);
                    Assert.False(room.Asking);
                }
            }
            else
            {
                ExpectReach(room);
                Assert.False(room.Tilting);
            }
        }
    }

    [Test]
    public void StrongerAlternativeReleasesTheCurrentLiftBeforeRetargeting()
    {
        var room = new RoomBalance(2);
        var lift = new StudyLift();
        room.Field[0] = Surface(.1f);
        Acquire(room, 0);
        Read(room, 1, .1f);
        ExpectReach(room, lift);
        lift.Request(0, room.Side, room.Effort, 2);
        lift.Advance(2.05f, .05f, Vector2.zero, Vector2.right, Vector2.up, 1, true);
        Assert.AreEqual(0, lift.Payload);

        room.Field[1] = Surface(-.1f, 1);
        for (int i = 0; i < 40 && room.Asking; i++) Tick(room, lift);
        Assert.False(room.Asking);
        Tick(room, lift);
        Assert.Less(room.Target, 0);
        lift.Release();
        for (int i = 0; i < 100 && lift.Payload >= 0; i++)
            lift.Advance(3 + i * .05f, .05f, Vector2.zero, Vector2.right, Vector2.up, 0, true);
        Assert.Less(lift.Payload, 0);
        Acquire(room, 1);
    }
}
#endif

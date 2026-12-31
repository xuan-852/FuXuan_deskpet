using System;
using FuXuanPet.Soul;
using NUnit.Framework;
using O = FuXuanPet.Soul.Activity47Offers;

public sealed class Activity47Tests
{
    static Activity47Input Open(double now = 0) => new Activity47Input {
        Now = now, Epoch = 2, Allowed = true, Stable = true, HandsFree = true,
        CanMove = true, CanCreate = true, Curiosity = .55f, Absorption = .25f
    };
    static Activity47State Fresh => new Activity47State {
        Energy = .9f, Interest = .85f, Stiffness = .12f, Sleepiness = .18f
    };

    sealed class Alternative : IActivity47
    {
        public string Id { get; }
        readonly float appeal;
        public Alternative(string id, float appeal) { Id = id; this.appeal = appeal; }
        public Activity47Offer Offer(Activity47Input i, Activity47State s, bool continuing)
            => new Activity47Offer { Available = true, Appeal = appeal };
    }

    sealed class RepeatedOffer : IActivity47
    {
        public string Id => "external-study";
        public Activity47Offer Offer(Activity47Input input, Activity47State state, bool continuing)
            => new Activity47Offer { Available = true, Appeal = .66f, Repeat = 1f, Information = .11f };
    }

    [Test]
    public void SpacingUsesExperiencedEffortAndSeparatesGainsFromCompletion()
    {
        float Rebid(bool spaced, bool earned)
        {
            var engine = new Activity47(12, new IActivity47[] {new RepeatedOffer()}, Fresh, spaced);
            var first = engine.Step(Open());
            var receipt = new Activity47Receipt { Ticket=first.Ticket, Progress=1f, Finished=true,
                Information=earned ? .1f : 0 };
            engine.Step(Open(.25), receipt);
            // Advance the real decay clock while external control is held.
            for (int k=1; k<=70; k++)
            {
                var hold = Open(k);
                hold.Allowed = false;
                engine.Step(hold);
            }
            var next = engine.Step(Open(71));
            Assert.IsTrue(next.Started);
            return next.Score;
        }
        Assert.Greater(Rebid(false, true), Rebid(true, true));
        Assert.Greater(Rebid(true, true), Rebid(true, false));
    }

    [Test]
    public void SpacingStillLetsNewScreenEvidenceInterruptPresence()
    {
        var engine = new Activity47(35, new IActivity47[] { O.Observe, O.Quiet }, Fresh, true);
        Assert.AreEqual(O.Quiet.Id, engine.Step(Open()).Id);
        for (int n=1; n<=5; n++)
        {
            var seen=Open(n);
            seen.Target=n;
            seen.CanObserve=true;
            seen.Salience=1;
            var c=engine.Step(seen);
            Assert.AreEqual(n,c.Target);
            Assert.AreEqual(O.Observe.Id,c.Id);
        }
    }

    [Test]
    public void EmptyIsAnExplicitAuthorityAndTheControllerAcceptsExternalAbilities()
    {
        var empty = new Activity47(4, Array.Empty<IActivity47>());
        Assert.IsTrue(empty.Current.Authoritative);
        var c = empty.Step(Open());
        Assert.IsTrue(c.Authoritative);
        Assert.IsFalse(c.Active);
        Assert.AreEqual(0, c.Ticket);
        var custom = new Alternative("study-shadows", .9f);
        var mind = new Activity47(4, new IActivity47[] { O.Quiet, custom });
        Assert.AreEqual(custom.Id, mind.Step(Open()).Id);
        Assert.Throws<ArgumentException>(() => new Activity47(4, new[] { custom, custom }));
    }

    [Test]
    public void BoundedTiesAreStableAcrossFramesAndRegistrationOrder()
    {
        var a = new Alternative("new-a", .5f);
        var b = new Alternative("new-b", .5f);
        var worse = new Alternative("lower", .46f);
        bool first = false, second = false;
        for (int seed = 0; seed < 32; seed++)
        {
            var mind = new Activity47(seed, new[] { a, b, worse });
            var reversed = new Activity47(seed, new[] { worse, b, a });
            var start = mind.Step(Open());
            Assert.AreEqual(start.Id, reversed.Step(Open()).Id);
            Assert.AreNotEqual(worse.Id, start.Id);
            first |= start.Id == a.Id;
            second |= start.Id == b.Id;
            for (int n = 1; n <= 40; n++)
                Assert.AreEqual(start.Ticket, mind.Step(Open(.25 * n)).Ticket);
        }
        Assert.IsTrue(first && second);
    }

    [Test]
    public void MotorCompletionCannotRelieveSleepinessOrStiffness()
    {
        var tired = Fresh;
        tired.Sleepiness = .84f;
        tired.Stiffness = .80f;
        var mind = new Activity47(1, new[] { O.Cover }, tired);
        long t = mind.Step(Open()).Ticket;
        Assert.Greater(t, 0);
        mind.Step(Open(.25), new Activity47Receipt {
            Ticket = t, Finished = true, Progress = 1, Recovery = 1, Relief = 1
        });
        Assert.AreEqual("finished", mind.LastEnd.Reason);
        Assert.AreEqual(0f, mind.LastEnd.Recovery);
        Assert.AreEqual(0f, mind.LastEnd.Relief);
        Assert.GreaterOrEqual(mind.State.Sleepiness, tired.Sleepiness);
        Assert.GreaterOrEqual(mind.State.Stiffness, tired.Stiffness);
        Assert.IsFalse(mind.Current.Active);
    }

    [Test]
    public void OnlyNewDatedEvidenceForTheCurrentTicketCanRestoreCapacity()
    {
        var initial = Fresh;
        initial.Energy = .24f;
        initial.Sleepiness = .82f;
        var mind = new Activity47(8, new[] { O.Rest }, initial);
        long t = mind.Step(Open()).Ticket;
        var receipt = new Activity47Receipt { Ticket = t + 1, Recovery = .35f, Progress = .8f };
        mind.Step(Open(.25), receipt);
        Assert.LessOrEqual(mind.State.Energy, initial.Energy);
        receipt.Ticket = t;
        var c = mind.Step(Open(.5), receipt);
        float restored = mind.State.Energy;
        Assert.Greater(restored, .55f);
        Assert.Less(mind.State.Sleepiness, initial.Sleepiness);
        Assert.AreEqual(.8f, c.Progress);
        mind.Step(Open(.5), receipt);
        Assert.AreEqual(restored, mind.State.Energy);
        receipt.Progress = .2f;
        receipt.Recovery = 0;
        Assert.AreEqual(.8f, mind.Step(Open(.75), receipt).Progress);
    }

    [Test]
    public void ObserveRequiresAnIdentityAndStopsEvenIfReceiptsKeepArriving()
    {
        var i = Open();
        i.CanObserve = i.Flow = true;
        i.Allowed = false;
        i.Salience = 1;
        var mind = new Activity47(1, new[] { O.Observe, O.Starlight }, Fresh);
        Assert.IsFalse(mind.Step(i).Active);
        i.Target = 3;
        i.Now = .25;
        var c = mind.Step(i);
        Assert.AreEqual(Activity47Ids.Observe, c.Id);
        for (int k = 2; k <= 12 && mind.Current.Active; k++)
        {
            i.Now = k * .25;
            mind.Step(i, new Activity47Receipt { Ticket = c.Ticket, Information = .01f });
        }
        Assert.IsFalse(mind.Current.Active);
        Assert.AreEqual("budget", mind.LastEnd.Reason);
    }

    [Test]
    public void AChangedScreenObjectNeverInheritsAttentionOrAnOldCompletion()
    {
        var i = Open();
        i.Target = 4;
        i.CanObserve = true;
        i.Salience = 1;
        var mind = new Activity47(1, new[] { O.Observe }, Fresh);
        long t = mind.Step(i).Ticket;
        i.Target = 5;
        i.Now = .25;
        var c = mind.Step(i, new Activity47Receipt { Ticket = t, Finished = true, Information = 1 });
        Assert.AreEqual("invalid", mind.LastEnd.Reason);
        Assert.AreEqual(0f, mind.LastEnd.Information);
        Assert.AreEqual(5, c.Target);
        Assert.AreNotEqual(t, c.Ticket);
        Assert.IsFalse(c.Resumed);
        i.Now = .5;
        i.Target = 0;
        Assert.IsFalse(mind.Step(i).Active);
        Assert.AreEqual("invalid", mind.LastEnd.Reason);
    }

    [TestCase(0)]
    [TestCase(99)]
    public void DiscardedOrReplacedFieldCannotReviveThroughAnOldTicket(int replacement)
    {
        var mind = new Activity47(3, new[] { O.Starlight }, Fresh);
        var i = Open();
        long original = mind.Step(i).Ticket;
        i.Now = .25;
        i.WorkshopId = original;
        i.Allowed = false;
        mind.Step(i, new Activity47Receipt { Ticket = original, Progress = .25f });
        i.Now = .5;
        i.WorkshopId = replacement;
        Assert.IsFalse(mind.Step(i).Active);
        i.Now = .75;
        i.WorkshopId = original;
        i.Allowed = true;
        var next = mind.Step(i);
        Assert.IsTrue(next.Started && !next.Resumed);
        Assert.AreEqual(0, next.Progress);
    }

    [Test]
    public void TwoPausesPreserveTheOriginalObjectRatherThanTheMostRecentMotorTicket()
    {
        var mind = new Activity47(3, new[] { O.Starlight }, Fresh);
        var i = Open();
        var grant = mind.Step(i);
        i.WorkshopId = grant.Ticket;
        for (int k = 0; k < 2; ++k)
        {
            i.Now += .25;
            i.Allowed = false;
            Assert.IsFalse(mind.Step(i, new Activity47Receipt { Ticket = grant.Ticket, Progress = .2f }).Active);
            i.Now += .25;
            i.Allowed = true;
            var next = mind.Step(i);
            Assert.IsTrue(next.Resumed && next.Ticket > grant.Ticket);
            grant = next;
        }
    }

    [TestCase(1, .7f, false)]
    [TestCase(1, .75f, false)]
    [TestCase(1, .99f, true)]
    [TestCase(2, .7f, true)]
    public void AClockAloneCannotReopenAnUnansweredLook(long target, float salience, bool reopen)
    {
        var mind = new Activity47(3, new[] { O.Observe }, Fresh);
        var i = Open();
        i.Allowed = false;
        i.CanObserve = i.Flow = true;
        i.Target = 1;
        i.Salience = .70f;
        Assert.IsTrue(mind.Step(i).Active);
        for (int k = 1; k < 240; ++k)
        {
            i.Now = k * .25;
            var c = mind.Step(i);
            if (k >= 8) Assert.IsFalse(c.Active);
        }
        i.Now = 60;
        i.Salience = salience;
        i.Target = target;
        Assert.AreEqual(reopen, mind.Step(i).Active);
    }

    [Test]
    public void ResumptionRequiresProgressSameAuthorityAndANewTicket()
    {
        var mind = new Activity47(3, new[] { O.Starlight }, Fresh);
        var i = Open();
        long t = mind.Step(i).Ticket;
        i.Now = .25;
        i.WorkshopId = t;
        i.Allowed = false;
        Assert.IsFalse(mind.Step(i, new Activity47Receipt { Ticket = t, Progress = .3f }).Active);
        Assert.AreEqual("interrupted", mind.LastEnd.Reason);
        var next = Open(.5);
        next.WorkshopId = t;
        var c = mind.Step(next, new Activity47Receipt { Ticket = t, Finished = true });
        Assert.IsTrue(c.Started && c.Resumed && c.Ticket != t);
        Assert.AreEqual(0f, c.Progress);
        i.Now = .75;
        i.Epoch++;
        Assert.IsFalse(mind.Step(i, new Activity47Receipt { Ticket = c.Ticket, Progress = .7f }).Active);
        Assert.AreEqual("epoch", mind.LastEnd.Reason);
        i.Now = 1;
        i.Allowed = true;
        Assert.IsFalse(mind.Step(i).Resumed);
    }

    [Test]
    public void WalkingConsumesLaunchPermissionButNotAnAcceptedTrip()
    {
        var i = Open();
        i.SpaceNeed = 1;
        var mind = new Activity47(4, new[] { O.Move, O.Quiet }, Fresh);
        var c = mind.Step(i);
        Assert.AreEqual(Activity47Ids.Move, c.Id);
        i.Walking = true;
        i.Stable = i.CanMove = false;
        i.SpaceNeed = 0;
        for (int n = 1; n <= 7; n++)
        {
            i.Now = n * .25;
            Assert.AreEqual(c.Ticket, mind.Step(i,
                new Activity47Receipt { Ticket = c.Ticket, Progress = .1f * n }).Ticket);
        }
        i.Revoked = true;
        Assert.IsFalse(mind.Step(i).Active);
        Assert.AreEqual("revoked", mind.LastEnd.Reason);
    }

    [Test]
    public void LightingEveryPointDoesNotConcludeThePresentationOrInventLearning()
    {
        var mind = new Activity47(3, new[] { O.Starlight }, Fresh);
        var c = mind.Step(Open());
        Assert.IsTrue(c.Active);
        var r = new Activity47Receipt { Ticket = c.Ticket, Progress = 1 };
        for (int n = 1; n <= 88; n++)
            Assert.AreEqual(c.Ticket, mind.Step(Open(n * .25), r).Ticket);
        r.Finished = true;
        mind.Step(Open(22.25), r);
        Assert.AreEqual("finished", mind.LastEnd.Reason);
        Assert.AreEqual(0f, mind.LastEnd.Information);
    }

    [Test]
    public void UnansweredRequestTimesOutWithoutCreditingProgress()
    {
        var mind = new Activity47(3, new[] { O.Starlight }, Fresh);
        var c = mind.Step(Open());
        Assert.IsTrue(c.Active);
        for (int n = 1; n <= 40; n++) mind.Step(Open(n * .25));
        Assert.AreEqual("stalled", mind.LastEnd.Reason);
        Assert.AreEqual(0f, mind.LastEnd.Progress);
        Assert.AreEqual(0f, mind.LastEnd.Information);
        Assert.IsFalse(mind.Step(Open(10.25)).Active);
    }

    [Test]
    public void VoluntarySwitchCannotReviveThePreviousRestOnTheNextFrame()
    {
        for (int seed = 0; seed < 12; seed++)
        {
            var initial = Fresh;
            initial.Energy = .46f;
            initial.Interest = 0;
            var mind = new Activity47(seed, new[] { O.Quiet, O.Rest }, initial);
            var c = mind.Step(Open());
            Assert.AreEqual(Activity47Ids.Rest, c.Id);
            int switches = 0;
            for (int n = 1; n <= 120; n++)
            {
                var receipt = c.Id == Activity47Ids.Rest ?
                    new Activity47Receipt { Ticket = c.Ticket, Recovery = .009f, Progress = .35f } : default;
                c = mind.Step(Open(.25 * n), receipt);
                if (mind.LastEnd.Reason == "switch") switches++;
                Assert.IsFalse(c.Resumed);
            }
            Assert.AreEqual(1, switches);
        }
    }
}

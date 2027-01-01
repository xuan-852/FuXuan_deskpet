using Next.Contracts;
using Next.Runtime;

namespace Next.Activities;

// Providers only score a query. The selector owns all per-resident history.
file static class OfferRules
{
    public static bool Free(in ActivityQuery q) =>
        q.Input.Stable && !q.Input.Walking && !q.Input.Flow;

    public static bool CanStart(in ActivityQuery q) =>
        Free(q) && q.Input.HandsFree && !q.Input.PostureBlocked;

    public static ActivityOffer Starlight(in ActivityQuery q, float appeal, float repeat) => new()
    {
        Available = !q.Input.Flow && q.Input.CanCreate && (q.Continuing || Free(q) && q.Input.HandsFree),
        Appeal = appeal,
        Information = .78f,
        Cost = .46f,
        Commitment = .95f,
        Repeat = repeat,
        StallSeconds = 10,
        CompletionGraceSeconds = 72,
        Resumable = true,
        NeedsWorkshop = true
    };
}

[Export("ability.quiet47")]
public sealed class Quiet : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Quiet() : base("/activities/bids", "quiet", Evaluate) { }

    private static ActivityOffer Evaluate(ActivityQuery q) => new()
    {
        Available = true,
        Appeal = .20f + .10f * q.Input.Absorption + (q.Input.Flow ? .18f : 0)
    };
}

[Export("ability.rest47")]
public sealed class Rest : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Rest() : base("/activities/bids", "rest", Evaluate) { }

    private static ActivityOffer Evaluate(ActivityQuery q) => new()
    {
        Available = OfferRules.Free(q) && (q.Continuing || q.Input.HandsFree),
        Appeal = .045f + .075f * q.Input.RestDrive,
        Recovery = .86f,
        Cost = .025f,
        Commitment = .17f,
        Repeat = .12f,
        StallSeconds = 8,
        Resumable = true
    };
}

[Export("ability.observe47")]
public sealed class Observe : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Observe() : base("/activities/bids", "observe", Evaluate) { }

    private static ActivityOffer Evaluate(ActivityQuery q)
    {
        var i = q.Input;
        return new ActivityOffer
        {
            Available = i.Target > 0 && i.CanObserve && !i.Walking && (q.Continuing || i.Salience > .045f),
            Target = i.Target,
            AwaitChangeOnMiss = true,
            Appeal = .20f + .48f * i.Salience,
            Information = .30f + .65f * i.Salience,
            Cost = .06f,
            Commitment = .35f,
            Repeat = .80f,
            StallSeconds = 2,
            BudgetSeconds = 1.15f + .9f * i.Salience,
            Resumable = true
        };
    }
}

[Export("ability.room48")]
public sealed class Room : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Room() : base("/activities/bids", "move", Evaluate) { }

    private static ActivityOffer Evaluate(ActivityQuery q)
    {
        var i = q.Input;
        var s = q.State;
        // WorkshopStep is already measured upstream. CanMove gates the start of a trip.
        bool makeSpace = !q.Continuing && i.WorkshopStep > 0 && !i.Flow && i.CanMove &&
            i.Stable && i.HandsFree && !i.Walking && !i.CanCreate && i.WorkshopId == 0;
        return new ActivityOffer
        {
            Available = makeSpace || !i.Flow && (q.Continuing || OfferRules.Free(q) && i.CanMove &&
                (i.SpaceNeed > .06f || s.Stiffness > .40f)),
            Appeal = makeSpace ? .62f + .14f * s.Interest :
                q.Continuing && i.Walking ? .85f : .085f + .70f * i.SpaceNeed,
            Relief = .50f,
            Information = .18f,
            Cost = .42f,
            Commitment = .92f,
            Repeat = .71f,
            StallSeconds = 6
        };
    }
}

[Export("ability.stars48")]
public sealed class Stars48 : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Stars48() : base("/activities/bids", "starlight", Evaluate) { }

    private static ActivityOffer Evaluate(ActivityQuery q)
    {
        var i = q.Input;
        var s = q.State;
        float appeal = .43f + .12f * i.Curiosity + .11f * s.Interest + .06f * s.Energy
            - .21f * s.Fatigue - .12f * s.Sleepiness;
        if (i.WorkshopId > 0) appeal += .11f;
        return OfferRules.Starlight(q, appeal, .63f);
    }
}

[Export("ability.stars47")]
public sealed class Stars47 : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Stars47() : base("/activities/bids", "starlight", Evaluate) { }

    private static ActivityOffer Evaluate(ActivityQuery q) =>
        OfferRules.Starlight(q, .055f + .14f * q.Input.Curiosity + .10f * q.State.Interest, .91f);
}

[Export("ability.stretch47")]
public sealed class Stretch : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Stretch() : base("/activities/bids", "stretch", Evaluate) { }

    private static ActivityOffer Evaluate(ActivityQuery q) => new()
    {
        Available = !q.Input.Flow && !q.Input.Walking &&
            (q.Continuing || OfferRules.CanStart(q) && q.State.Stiffness > .22f),
        Appeal = .085f + .13f * q.State.Stiffness,
        Relief = .93f,
        Cost = .34f,
        Commitment = .85f,
        Repeat = .88f,
        StallSeconds = 8
    };
}

[Export("ability.cover47")]
public sealed class Cover : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Cover() : base("/activities/bids", "cover", Evaluate) { }

    private static ActivityOffer Evaluate(ActivityQuery q) => new()
    {
        Available = !q.Input.Flow && !q.Input.Walking &&
            (q.Continuing || OfferRules.CanStart(q) && q.State.Sleepiness > .54f),
        Appeal = .055f + .56f * q.State.Sleepiness * q.State.Sleepiness,
        Cost = .18f,
        Commitment = .61f,
        Repeat = 1,
        StallSeconds = 4
    };
}

[Export("ability.ponder48")]
public sealed class Ponder : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Ponder() : base("/activities/bids", "support", Evaluate) { }

    private static ActivityOffer Evaluate(ActivityQuery q)
    {
        var i = q.Input;
        var s = q.State;
        return new ActivityOffer
        {
            Available = !i.Flow && !i.Walking && (q.Continuing || OfferRules.CanStart(q)),
            Appeal = .22f + .21f * i.Absorption + .09f * s.Interest + .06f * s.Fatigue,
            Recovery = .30f,
            Cost = .21f,
            Commitment = .68f,
            Repeat = .84f,
            StallSeconds = 5
        };
    }
}

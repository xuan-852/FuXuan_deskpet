namespace FuXuanPet.Soul
{
    // Available abilities are supplied by the host. Nothing here registers
    // an ability or obtains access to a screen, body, tool or animation.
    public static class Activity47Offers
    {
        public static readonly IActivity47 Quiet = new Presence();
        public static readonly IActivity47 Rest = new Unwind();
        public static readonly IActivity47 Observe = new Look();
        public static readonly IActivity47 Move = new Relocate();
        public static readonly IActivity47 Starlight = new Create();
        public static readonly IActivity47 Stretch = new Loosen();
        public static readonly IActivity47 Cover = new CoverMouth();
        public static readonly IActivity47 Support = new SupportChin();

        static bool Free(Activity47Input i) => i.Stable && !i.Walking && !i.Flow;
        static bool CanStart(Activity47Input i) => Free(i) && i.HandsFree && !i.PostureBlocked;

        sealed class Presence : IActivity47
        {
            public string Id => Activity47Ids.Quiet;
            public Activity47Offer Offer(Activity47Input i, Activity47State s, bool continuing)
                => new Activity47Offer {
                    Available = true,
                    Appeal = .20f + .10f * i.Absorption + (i.Flow ? .18f : 0)
                };
        }

        sealed class Unwind : IActivity47
        {
            public string Id => Activity47Ids.Rest;
            public Activity47Offer Offer(Activity47Input i, Activity47State s, bool continuing)
                => new Activity47Offer {
                    Available = Free(i) && (continuing || i.HandsFree),
                    Appeal = .045f + .075f * i.RestDrive,
                    Recovery = .86f, Cost = .025f, Commitment = .17f,
                    Repeat = .12f, StallSeconds = 8, Resumable = true
                };
        }

        sealed class Look : IActivity47
        {
            public string Id => Activity47Ids.Observe;
            public Activity47Offer Offer(Activity47Input i, Activity47State s, bool continuing)
                => new Activity47Offer {
                    Available = i.Target > 0 && i.CanObserve && !i.Walking &&
                        (continuing || i.Salience > .045f),
                    Target = i.Target, AwaitChangeOnMiss = true,
                    Appeal = .20f + .48f * i.Salience,
                    Information = .30f + .65f * i.Salience, Cost = .06f,
                    Commitment = .35f, Repeat = .80f, StallSeconds = 2,
                    BudgetSeconds = 1.15f + .9f * i.Salience, Resumable = true
                };
        }

        sealed class Relocate : IActivity47
        {
            public string Id => Activity47Ids.Move;
            public Activity47Offer Offer(Activity47Input i, Activity47State s, bool continuing)
                => new Activity47Offer {
                    // Acceptance consumes permission to START a trip. It does
                    // not invalidate that trip while turning or walking.
                    Available = !i.Flow && (continuing || Free(i) && i.CanMove &&
                        (i.SpaceNeed > .06f || s.Stiffness > .40f)),
                    Appeal = continuing && i.Walking ? .85f : .085f + .70f * i.SpaceNeed,
                    Relief = .50f, Information = .18f, Cost = .42f,
                    Commitment = .92f, Repeat = .71f, StallSeconds = 6
                };
        }

        sealed class Create : IActivity47
        {
            public string Id => Activity47Ids.Starlight;
            public Activity47Offer Offer(Activity47Input i, Activity47State s, bool continuing)
                => new Activity47Offer {
                    Available = !i.Flow && i.CanCreate && (continuing || Free(i) && i.HandsFree),
                    Appeal = .055f + .14f * i.Curiosity + .10f * s.Interest,
                    Information = .78f, Cost = .46f, Commitment = .95f,
                    // Once the last point is lit the skill can still present,
                    // inspect and manipulate the object before its own finish.
                    Repeat = .91f, StallSeconds = 10, CompletionGraceSeconds = 72, Resumable = true, NeedsWorkshop = true
                };
        }

        sealed class Loosen : IActivity47
        {
            public string Id => Activity47Ids.Stretch;
            public Activity47Offer Offer(Activity47Input i, Activity47State s, bool continuing)
                => new Activity47Offer {
                    Available = !i.Flow && !i.Walking && (continuing || CanStart(i) && s.Stiffness > .22f),
                    Appeal = .085f + .13f * s.Stiffness,
                    Relief = .93f, Cost = .34f, Commitment = .85f,
                    Repeat = .88f, StallSeconds = 8
                };
        }

        sealed class CoverMouth : IActivity47
        {
            public string Id => Activity47Ids.Cover;
            public Activity47Offer Offer(Activity47Input i, Activity47State s, bool continuing)
                => new Activity47Offer {
                    Available = !i.Flow && !i.Walking && (continuing || CanStart(i) && s.Sleepiness > .54f),
                    // Expressing drowsiness has no restorative value.
                    Appeal = .055f + .56f * s.Sleepiness * s.Sleepiness,
                    Cost = .18f, Commitment = .61f, Repeat = 1, StallSeconds = 4
                };
        }

        sealed class SupportChin : IActivity47
        {
            public string Id => Activity47Ids.Support;
            public Activity47Offer Offer(Activity47Input i, Activity47State s, bool continuing)
                => new Activity47Offer {
                    Available = !i.Flow && !i.Walking && (continuing || CanStart(i)),
                    Appeal = .045f + .19f * i.Absorption + .10f * s.Sleepiness + .09f * s.Fatigue,
                    Recovery = .30f, Cost = .21f, Commitment = .40f, Repeat = .73f, StallSeconds = 5
                };
        }
    }
}

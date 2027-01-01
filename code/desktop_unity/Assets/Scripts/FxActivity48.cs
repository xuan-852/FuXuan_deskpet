#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using UnityEngine;
using static FxActivity47;

// The same resident still arbitrates every request. These providers only
// change the value of free time and how an unavailable work surface is used.
public static class FxActivity48
{
    [FxExport("ability.stars48")]
    static FxUnit Studio() => Install("ability.stars48",new Entry(new Craft(),Channel.Studio));
    [FxExport("ability.ponder48")]
    static FxUnit Reflect() => Install("ability.ponder48",new Entry(new Reflecting(),Channel.Posture));
    [FxExport("ability.room48")]
    static FxUnit Room() => Install("ability.room48",new Entry(new MakeSpace(),Channel.Posture));

    public sealed class Craft : IActivity47
    {
        public string Id => Activity47Ids.Starlight;
        public Activity47Offer Offer(Activity47Input i,Activity47State s,bool continuing)
        {
            var p=Activity47Offers.Starlight.Offer(i,s,continuing);
            // An unfinished object has value even before a new stimulus.
            // Let a salient event win a fresh bid. Flow interrupts immediately.
            p.Appeal=.43f + .12f*i.Curiosity + .11f*s.Interest + .06f*s.Energy
                - .21f*s.Fatigue - .12f*s.Sleepiness;
            if (i.WorkshopId>0) p.Appeal+=.11f;
            p.Repeat=.63f;
            return p;
        }
    }

    public sealed class Reflecting : IActivity47
    {
        public string Id => Activity47Ids.Support;
        public Activity47Offer Offer(Activity47Input i,Activity47State s,bool continuing)
        {
            var p=Activity47Offers.Support.Offer(i,s,continuing);
            // Only the measured cheek / fingertip contact can support a
            // sustained reflection. An occupied arm is never borrowed.
            p.Appeal=.22f + .21f*i.Absorption + .09f*s.Interest + .06f*s.Fatigue;
            p.Commitment=.68f;
            p.Repeat=.84f;
            return p;
        }
    }

    // All geometry here is in metres. Leave a little clearance after walking
    // and decline a corridor that cannot fit the body and the exhibit together.
    public static float Clearance(float left,float right)
    {
        if (!(right>=0 && right<=1.91f && left>0 && left<float.PositiveInfinity)) return 0;
        float step=Mathf.Clamp(2.12f-right,.42f,1.47f);
        return left-step>=.66f && left+right>=2.78f ? step : 0;
    }

    public sealed class MakeSpace : IActivity47, IWorkshopRoom
    {
        public float LeftwardMetres(float leftMetres,float rightMetres) => Clearance(leftMetres,rightMetres);
        public string Id => Activity47Ids.Move;
        public Activity47Offer Offer(Activity47Input i,Activity47State s,bool continuing)
        {
            var p=Activity47Offers.Move.Offer(i,s,continuing);
            if (!continuing && i.WorkshopStep>0 && !i.Flow && i.CanMove && i.Stable &&
                i.HandsFree && !i.Walking && !i.CanCreate && i.WorkshopId==0)
            {
                p.Available=true;
                p.Appeal=.62f+.14f*s.Interest;
            }
            return p;
        }
    }
}
#endif

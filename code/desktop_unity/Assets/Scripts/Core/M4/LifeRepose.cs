#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.Autonomy;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // A standing character accumulates sleep pressure and shoulder stiffness
    // separately. Only a change in the measured arms can satisfy either one.
    // An offer is a direction and effort for the neural body, never a pose.
    public sealed class LifeRepose
    {
        const float Dt = .25f;
        float tired, stiff, breath, ease, since, refractory;
        float leftLoad, rightLoad, cost, resistance, space;
        float imbalance, strainBias;
        int arm;
        float tiredDelay, stiffDelay, extension, across, reached, peace;
        float settle, carry, avoid, weight, depth;
        M18Plan gathering;
        bool gathered;
        float effortUsed;
        int support;
        public bool Composed => support != 0;
        bool refined;
        float previousLift;
        bool approaching;
        public int CoverSide => cover ? arm : 0;
        public float Unwind => Active && !cover ? reached : 0;
        bool cover;
        public bool Active => arm != 0;
        public bool NeedsRoom { get; private set; }
        public float Drowsy => Active && cover ? Mathf.Clamp01(tired) : Mathf.Clamp01((tired-.72f)*2);
        public float Breath => breath;
        public float Relief => ease;
        public int Recovered { get; private set; }
        internal IExtensionPolicy Extension { get; set; }

        public LifeRepose(int seed)
        {
            var r = new System.Random(seed ^ 0x72ab9);
            tired = .32f + (float)r.NextDouble()*.27f;
            stiff = .21f + (float)r.NextDouble()*.35f;
            resistance = .82f + (float)r.NextDouble()*.18f;
        }

        public void Release(bool revoke = false)
        {
            // A visible attempt has already used the arm even if it didn't
            // relieve the need. Don't start the same response in every gap in
            // typing. This is an inhibition, not evidence of a benefit.
            if (Active)
            {
                float recovery = 42 + 58*reached + 24*Mathf.Clamp01(cost);
                if (cover) tiredDelay = Mathf.Max(tiredDelay,recovery);
                else stiffDelay = Mathf.Max(stiffDelay,recovery);
                refractory = Mathf.Max(refractory, 17);
                peace = 0;
            }
            Extension?.Reset();
            arm = 0;
            breath = since = cost = reached = 0;
            if (revoke) imbalance = ease = 0;
        }

        public void Sense(M18Input s, float fatigue, bool occupied, bool free,
            float leftRoom, float rightRoom, bool sharing = false)
        {
            NeedsRoom = false;
            ease = Mathf.MoveTowards(ease, 0, .14f*Dt);
            refractory = Mathf.Max(0,refractory-Dt);
            tiredDelay = Mathf.Max(0,tiredDelay-Dt);
            stiffDelay = Mathf.Max(0,stiffDelay-Dt);
            bool safe = s.Free && !s.Revoked && !s.Cancel && !s.Sense.Flow && !s.Sense.Call &&
                s.Activity != CompanionActivity.EngageUser && s.Height > .01f && s.Aspect > .10f &&
                s.LeftProgress >= 0 && s.RightProgress >= 0;
            if (!safe || occupied)
            {
                peace = 0;
                Release(s.Revoked);
                return;
            }
            // A long asymmetry in real wrist use outlasts the last pose.
            // This also shifts the next stretch after a one-handed task.
            if (!Active)
                imbalance = Mathf.Lerp(imbalance,s.LeftProgress-s.RightProgress,Dt*.025f);
            bool quiet = s.Stable && !s.Walking && s.Sense.Strength <= .02f && free;
            peace = quiet ? peace+Dt : 0;
            float lift = Mathf.Max(s.LeftProgress,s.RightProgress);
            if (!Active)
            {
                bool resting = s.Activity == CompanionActivity.PerchRest;
                float rest = Mathf.Clamp01(s.Drives.RestDrive);
                float demand = rest + .75f * Mathf.Clamp01(fatigue);
                float absorption = Mathf.Clamp01(s.Drives.Absorption);
                bool still = s.Stable && !s.Walking;
                leftLoad = Mathf.MoveTowards(leftLoad,s.LeftProgress,Dt*.055f);
                rightLoad = Mathf.MoveTowards(rightLoad,s.RightProgress,Dt*.055f);
                // Standing idle late at night makes a yawn more likely.
                // Walking relieves stiffness. Working the hands delays sleep.
                float spent = Mathf.InverseLerp(.21f,.65f,lift);
                float pace = Dt * (sharing ? .43f : 1);
                tired = Mathf.Clamp01(tired + pace * (still ?
                    .003f + .028f * demand + (resting ? .008f : 0) - .021f * spent : -.022f));
                stiff = Mathf.Clamp01(stiff + pace * (still ?
                    .016f + .009f * absorption - spent*.05f : -.047f));
                float pressure = tiredDelay <= 0 ? tired : 0;
                float strain = stiffDelay <= 0 && !sharing ? stiff : 0;
                if (refractory>0 || peace < 5.5f || !free || !still || s.GoalPending || lift > .35f ||
                    s.Activity == CompanionActivity.Relocate ||
                    s.Sense.Strength>.02f || Mathf.Max(pressure,strain) < resistance) return;
                if (Mathf.Abs(s.Facing) > .64f)
                {
                    NeedsRoom = Mathf.Max(leftRoom,rightRoom) > .41f;
                    return;
                }
                cover = pressure >= strain;
                bool left = leftRoom > .41f, right = rightRoom > .41f;
                if (!left && !right) return;
                arm = !left ? -1 : !right ? 1 :
                    leftLoad-rightLoad + .18f*s.Facing < 0 ? 1 : -1;
                strainBias = Mathf.InverseLerp(.004f,.065f,Mathf.Abs(imbalance));
                if (left && right && strainBias>.1f)
                {
                    int used = imbalance>0 ? 1 : -1;
                    arm = cover ? -used : used;
                }
                space = Mathf.InverseLerp(.40f,.88f,arm>0 ? leftRoom : rightRoom);
                since = breath = cost = reached = 0;
                refined = false;
                previousLift = arm>0 ? s.LeftProgress : s.RightProgress;
                extension = arm < 0 ? .27f : .36f;
                across = -.81f;
            }
            if (!s.Stable || s.Walking || !free || s.Sense.Strength > .02f ||
                (arm>0 ? leftRoom : rightRoom) < .36f)
            {
                Release();
                return;
            }
            since += Dt;
            float raised = arm>0 ? s.LeftProgress : s.RightProgress;
            if (!cover) raised = Mathf.Min(raised, Mathf.Min(s.LeftProgress,s.RightProgress)*1.13f);
            // A geometric error on the way up is not an endpoint miss.
            // The predictor still has follow-through after the request lands.
            approaching = raised - previousLift > .075f;
            previousLift = raised;
            float actual = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.46f,.91f,raised));
            bool assisted = !cover && Extension != null;
            if (assisted)
            {
                Extension.Advance(Dt,s.GoalPending,strainBias);
                reached = Extension.Progress;
                cost = Extension.Credit;
            }
            else
            {
                reached = actual;
                if (!s.GoalPending) cost += Dt*actual;
            }
            breath = cover ? actual * Mathf.Clamp01(tired+.21f) : 0;
            if (assisted ? Extension.Fulfilled : cost >= (cover ? 1.36f : 1.65f))
            {
                ++Recovered;
                if (cover)
                {
                    tired = 0;
                    tiredDelay = 154 + 103 * resistance + 18 * Mathf.Min(14,Recovered);
                }
                else
                {
                    stiff = 0;
                    imbalance *= .26f;
                    stiffDelay = 103 + 67 * resistance + 32 * Mathf.Min(15,Recovered);
                }
                ease = .86f;
                refractory = 14 + Mathf.Min(6,Recovered)*8;
                Release();
            }
            else if (assisted ? Extension.Finished : since > 4.75f)
            {
                // No successful response. Don't keep aiming for the same point.
                resistance = 1;
                Release();
                refractory = 35;
            }
        }

        // The room owns sight and travel. Borrow idle hands only while that
        // owner explicitly offers them. Do not infer permission from a label.
        public void OfferQuiet(ref M18Plan plan, M18Input body, bool available,
            float fatigue, float settled, float load, float leftRoom, float rightRoom)
        {
            bool free = available && !body.Walking && body.Free && !body.Away &&
                !body.Revoked && !body.Cancel && !body.Sense.Call && !body.Sense.Flow &&
                body.Sense.Strength<=.02f && plan.Reach==0 && !plan.Carrying &&
                plan.Focus==M18Focus.None && plan.Look==M18Focus.Horizon;
            Sense(body,fatigue,!free,free,leftRoom,rightRoom);
            if (free && Active && Propose(ref plan,body))
            {
                support=0;
                settle=0;
                return;
            }
            Compose(ref plan,body,free,false,load,false,Mathf.Clamp01(settled));
        }

        // Quiet does not require attention at parade rest. Standing with
        // no task puts some of the load on one leg and lets the hands come
        // together. Explicit input and a competing reach still take priority.
        public void Compose(ref M18Plan p, M18Input s, bool allowed, bool sharing,
            float biasedLoad = 0, bool attentionElsewhere = false, float? quietDepth = null)
        {
            avoid = Mathf.Max(0,avoid-Dt);
            // Moving cannot start a rest. Existing light arm effort may
            // continue independently of balance and gaze, still paying load.
            // Looking down at her own hands must not take the support
            // away. In particular, a free sleeve moving during acquisition
            // is a reason to look, not to put both hands straight back down.
            bool watching = Composed && p.Look==M18Focus.Hand && p.Reach==0;
            bool restingHorizon = quietDepth.HasValue && p.Look==M18Focus.Horizon && p.Reach==0;
            bool holdingObject = p.Focus==M18Focus.Cue || p.Focus==M18Focus.Object || (p.Carrying && !Composed);
            bool passive = allowed && s.Free && !s.Revoked && !s.Cancel && !s.Away && !holdingObject &&
                (Composed || !s.Walking && s.Stable) &&
                !s.Sense.Call && !s.Sense.Flow && s.Sense.Strength<=.02f &&
                (Composed || s.Activity!=CompanionActivity.Relocate) && s.Activity!=CompanionActivity.EngageUser &&
                (p.Look==M18Focus.None || watching || restingHorizon) && p.Reach==0 && !Active && (Composed || restingHorizon || Mathf.Abs(s.Facing)<.61f) &&
                s.LeftProgress>=0 && s.RightProgress>=0;
            if (!passive)
            {
                if (Composed) avoid = 31;
                support = 0;
                settle = 0;
                return;
            }
            float rest = Mathf.Clamp01(s.Drives.RestDrive);
            float absorption = Mathf.Clamp01(s.Drives.Absorption);
            float relaxDrive = Mathf.Clamp01(Mathf.Max(quietDepth ?? 0, Mathf.Max(rest, Mathf.Max(tired, ease))));
            bool outward = s.Activity==CompanionActivity.QuietWatch && !sharing;
            float targetWeight = Mathf.Clamp01(.41f + .62f*rest + .2f*stiff + .18f*ease - .28f*absorption - (outward ? .34f : 0));
            float targetDepth = Mathf.Clamp01(.15f + .6f*tired + .22f*ease - .26f*absorption);
            if (!Composed)
            {
                if (avoid > 0 || s.GoalPending || Mathf.Max(s.LeftProgress,s.RightProgress)>.25f) return;
                settle += Dt * (.067f + .058f*relaxDrive + (sharing ? .054f : 0) + (outward ? .024f : 0)
                    + (quietDepth ?? 0) * (.12f + .12f*stiff)) * (1f - .55f*absorption);
                if (settle < resistance) return;
                // Pick a side once from the observed pelvis and the support
                // line. Don't chase pressure as the new stance takes effect.
                support = Mathf.Abs(biasedLoad) > .009f ? (biasedLoad>0 ? -1 : 1) :
                    (s.Facing + .42f*(rightLoad-leftLoad) > 0 ? -1 : 1);
                weight = targetWeight;
                depth = targetDepth;
                carry = 0;
            }
            else
            {
                weight = Mathf.MoveTowards(weight, targetWeight, Dt * .08f);
                depth = Mathf.MoveTowards(depth, targetDepth, Dt * .08f);
            }
            // A second demand on attention makes maintaining two raised
            // wrists expensive. Only measured effort counts. Don't change
            // the goal while locomotion still needs the existing support.
            float loaded = Mathf.InverseLerp(.13f,.42f,Mathf.Min(s.LeftProgress,s.RightProgress));
            carry += Dt*(.50f + Mathf.Max(s.LeftProgress,s.RightProgress) +
                loaded * (attentionElsewhere && !sharing ? 2.25f : .25f));
            if (!s.Walking && s.Stable && !s.GoalPending && carry > (sharing ? 58 : 23) + weight*17)
            {
                support = 0;
                settle = 0;
                avoid = 95;
                return;
            }
            p = new M18Plan
            {
                Motive = restingHorizon ? p.Motive : "compose",
                Carrying = true, Result = "none", Focus = M18Focus.Hand, Side = support,
                Look = restingHorizon ? p.Look : (watching ? M18Focus.Hand : M18Focus.None),
                FollowWithHead = restingHorizon ? p.FollowWithHead : (watching && p.FollowWithHead),
                X = restingHorizon ? p.X : 0, Y = restingHorizon ? p.Y : 0,
                HoldTravel = restingHorizon && p.HoldTravel,
                Desktop = restingHorizon && p.Desktop,
                Reach = Mathf.Clamp(.67f + .12f*weight, .1f, .95f), Depth = -.96f,
                Lift = Mathf.Clamp(-.68f - .19f*depth, -1f, 1f),
                Spread = -.91f, Pair = Mathf.Clamp(.82f + .10f*depth, 0f, 1f), Offset = -.16f*support,
                Bend = Mathf.Clamp01(.33f + .16f*weight), Incline = Mathf.Clamp01(.19f + .15f*depth)
            };
        }

        public void ReleaseGather()
        {
            gathering=default;
            gathered=false;
            effortUsed=0;
        }

        // Shrinking space near the face makes a loose arm worth gathering.
        // A receding target, a static view and a tired arm need no gesture.
        // One stable wrist condition per observation. The network infers
        // the approach and release from the actual body, not a hand curve.
        public void Gather(ref M18Plan p, M18Input s, DesktopAttention view, float yaw,
            bool settled, double now)
        {
            if (!view.OwnsTurn || !view.Engaged || !s.Free || s.Revoked || s.Away ||
                s.Sense.Flow || s.Sense.Call || s.Cancel)
            {
                ReleaseGather();
                return;
            }
            if (Composed || Active || p.Reach>0 || !p.Desktop || view.RequestedFacing.HasValue ||
                s.Sense.Strength>.02f || !settled || s.Walking || !s.Stable)
            {
                gathering=default;
                return;
            }
            if (!gathered)
            {
                if (s.GoalPending || !view.Aligned(now) || view.Travelled<.09f || view.Approach<.065f ||
                    s.Height<=0 || s.Aspect<=0 || s.LeftProgress<0 || s.RightProgress<0) return;
                Vector2 gap=view.Point-new Vector2(s.ActorX,s.ActorY-.27f*s.Height);
                float clearance=new Vector2(gap.x*s.Aspect,gap.y).magnitude/s.Height;
                float near=Mathf.InverseLerp(1.65f,.28f,clearance);
                float proximity=near*Mathf.Clamp01(view.Approach*3);
                float rest=Mathf.Clamp01(s.Drives.RestDrive);
                if (proximity+.21f*view.Focus<.35f+.09f*rest || Mathf.Abs(yaw)<48) return;
                float load=leftLoad-rightLoad+.5f*(s.LeftProgress-s.RightProgress);
                int hand=Mathf.Abs(load)>.22f ? (load>0 ? -1 : 1) : (yaw>0 ? 1 : -1);
                float high=Mathf.InverseLerp(-.15f,.48f,-gap.y/s.Height);
                float share=Mathf.Clamp01(.36f*proximity+.44f*view.Focus+.20f*(1-rest));
                // Distinguish a distant approach from something already
                // overlapping the shoulder. Let the body lean to investigate
                // open space and draw the wrist closer when space runs out.
                float lateral=(Mathf.Abs(gap.x)-.5f*view.Size.x)*s.Aspect/s.Height;
                float shelter=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.94f,.08f,lateral));
                float interest=view.Focus*(1-.6f*rest)*(1-shelter);
                gathering=new M18Plan {
                    Side=hand, Focus=M18Focus.Hand, Carrying=true,
                    Reach=.55f+.17f*share+.17f*shelter, Depth=-.98f+.26f*interest,
                    Spread=-.93f+.42f*proximity, Lift=-.63f+.34f*high+.55f*shelter,
                    Incline=.12f+.72f*interest, Bend=.09f+.27f*interest
                };
                gathered=true;
            }
            if (gathering.Side==0) return;
            float raised=gathering.Side>0 ? s.LeftProgress : s.RightProgress;
            effortUsed+=Dt*(.11f+Mathf.Max(0,raised-.18f));
            if (effortUsed>1.45f || view.Approach<0)
            {
                gathering=default;
                return;
            }
            p.Focus=gathering.Focus;
            p.Side=gathering.Side;
            p.Carrying=true;
            p.Reach=gathering.Reach;
            p.Depth=gathering.Depth;
            p.Spread=gathering.Spread;
            p.Lift=gathering.Lift;
            p.Bend=gathering.Bend;
            p.Incline=gathering.Incline;
        }

        // Compare the submitted knuckle with the mouth in camera space.
        // A single correction requests a new whole-body inference. The hand
        // is never snapped to the face and cannot chase its own moving target.
        public void SeenHand(Vector2 delta, bool pending)
        {
            if (CoverSide == 0 || refined || pending || approaching || since < .89f || reached < .52f ||
                !(delta.sqrMagnitude < .0324f)) return;
            refined = true;
            if (Mathf.Abs(delta.y) > .023f)
                extension = Mathf.Clamp(extension + delta.y * 5.8f,.08f,.57f);
            if (Mathf.Abs(delta.x) > .031f)
                across = Mathf.Clamp(across - arm * delta.x * 5f,-1,-.52f);
        }

        public bool Propose(ref M18Plan p, M18Input s)
        {
            if (!Active || p.Focus==M18Focus.Object || p.Focus==M18Focus.Cue ||
                (p.Carrying && p.Motive!="compose")) return false;
            float lift = arm>0 ? s.LeftProgress : s.RightProgress;
            float need = cover ? tired : stiff;
            float extent = Mathf.Clamp01(.43f*space + .57f*need);
            p = new M18Plan {
                Focus = M18Focus.Hand, Side = arm, Motive = cover ? "stifle" : "stretch",
                Result = "none", HoldTravel = true, Look = M18Focus.Horizon,
                X = Mathf.Clamp01(s.ActorX + (cover ? -.14f : -.09f)*arm*s.Height/s.Aspect),
                Y = s.ActorY - s.Height*(cover ? .04f+.27f*breath : .25f+.18f*lift),
                FollowWithHead = true, Reach = cover ? .93f : .92f+.06f*extent,
                Spread = cover ? across : .74f+.26f*extent, Lift = cover ? extension : .98f,
                Pair = cover ? 0 : .88f+.09f*extent-.075f*strainBias,
                Offset = cover ? 0 : -(.19f+.26f*strainBias)*arm,
                Depth = cover ? -.98f : -.90f, Bend = cover ? .12f : 0,
                Incline = cover ? .26f : .14f + .09f*extent
            };
            if (!cover && Extension != null) Extension.Shape(ref p,space,strainBias);
            return true;
        }
    }
}
#endif

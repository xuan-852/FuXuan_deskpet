#if UNITY_EDITOR || FX_DAILY
using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using FuXuanPet.Core.Autonomy;

namespace FuXuanPet.Core.M4
{
    // A fixture may describe the environment, never which action to play.
    public readonly struct M14Sense
    {
        public readonly bool Flow, Call;
        public readonly float Cue, Strength;
        public M14Sense(bool flow, float cue, float strength, bool call = false)
        {
            if (!(cue >= -1 && cue <= 1 && strength >= 0 && strength <= 1))
                throw new InvalidDataException("Invalid sensor range");
            Flow = flow; Cue = cue; Strength = strength; Call = call;
        }

        public static M14Sense Parse(string row, int expected)
        {
            var fields = (row ?? "").Split(',');
            bool Bit(string f) => f == "1" ? true : f == "0" ? false : throw new InvalidDataException("Invalid bit");
            if (fields.Length != 5 || fields[0] != expected.ToString(CultureInfo.InvariantCulture))
                throw new InvalidDataException("Missing or out-of-order sense sample");
            return new M14Sense(Bit(fields[1]), float.Parse(fields[2], CultureInfo.InvariantCulture),
                float.Parse(fields[3], CultureInfo.InvariantCulture), Bit(fields[4]));
        }
    }

    // Measured on the submitted rig. Quiet means small planar translation,
    // not proof of support or balance. No ground reaction forces on this path.
    public sealed class M14Feedback
    {
        Vector2 last;
        int count;
        float quiet;
        public float Speed { get; private set; }
        public bool Stable => quiet >= .28f;

        public void Observe(Vector2 pelvis, float dt)
        {
            if (count++ > 0)
            {
                Speed = Mathf.Lerp(Speed, (pelvis - last).magnitude / dt, 1 - Mathf.Exp(-dt / .12f));
                quiet = Speed < .105f ? quiet + dt : 0;
            }
            last = pelvis;
        }
    }

    // A single ongoing activity can own a destination while attention shifts.
    // Re-evaluation uses the current observation only. Decisions do not index
    // a timeline, read future rows or prescribe joint angles.
    public sealed class M14Initiative
    {
        readonly CompanionUtility utility;
        readonly System.Random choices;
        CompanionDrives bias;
        float? observerAngle;
        float night;
        bool approaching;
        readonly float[] familiarity = new float[3];
        float salientTime, lastCue, sinceMotion, sinceLook = 20, walkAge, reach, startX, interest;
        float acceptedCue, acceptedInterest, evidence, invitation;
        bool tracking, starting = true, busy, noticed, callHeld, needRest;
        int side, lastSide;
        public CompanionActivity Activity => utility.Activity;
        public CompanionDrives Drives => utility.Drives;
        public string Reason { get; private set; } = "quiet";
        public string Command { get; private set; }
        public float Facing { get; private set; }
        public bool Offer { get; private set; }
        public bool Recall { get; private set; }
        public float Salience { get; private set; }
        public float LookDuration { get; private set; }
        public bool Walking { get; private set; }
        public bool Engaged => busy;
        public int Seed { get; }
        public bool Approaching => approaching;
        public bool ForPurpose { get; private set; }
        public bool HasSuspendedTravel { get; private set; }
        public float RemainingTravel { get; private set; } // metres of autonomous relocation

        // Only the M18 adapter supplies a measured stage and a second source
        // of interest. M14–17 retain their original choice and sampling order.
        public void SetContext(float viewer, CompanionDrives current, float nightWeight)
        {
            observerAngle = viewer;
            bias = current;
            night = nightWeight;
        }

        public bool FacePoint(float measured, float requested)
        {
            if (!observerAngle.HasValue || Walking || HasSuspendedTravel || busy || Command!=null ||
                !(Mathf.Abs(requested)<=151) || !(Mathf.Abs(Mathf.DeltaAngle(measured,requested))>22) ||
                Mathf.Abs(Mathf.DeltaAngle(Facing,requested))<15) return false;
            Move("face",requested);
            Reason="view";
            return true;
        }

        public bool Orient(float measured, float change)
        {
            if (!observerAngle.HasValue || Walking || HasSuspendedTravel || busy || Command != null ||
                !(Mathf.Abs(measured) > 34 && Mathf.Abs(measured) <= 180 && Mathf.Abs(change) <= 72 &&
                  measured * change < 0 && Mathf.Abs(change) > 25)) return false;
            // Facing is the last heading submitted to the locomotion model.
            // A settled stance can have a natural yaw offset. Do not apply
            // that offset twice when asking for a relative change of view.
            float reference = Mathf.Abs(Mathf.DeltaAngle(Facing, measured)) < 24 ? Facing : measured;
            float desired = reference + change;
            if (desired * measured < 0) desired = 0;
            if (Mathf.Abs(desired) >= Mathf.Abs(measured) || Mathf.Abs(desired - Facing) < 18) return false;
            Move("face", desired);
            Reason = "orient";
            return true;
        }

        public bool Approach(float metresRight, float currentX, bool purpose = false)
        {
            if (Walking || HasSuspendedTravel || busy || !(Mathf.Abs(metresRight) >= .25f && Mathf.Abs(metresRight) <= (purpose ? 1.55f : .90f)))
                return false;
            lastSide = metresRight > 0 ? -1 : 1;
            startX = currentX;
            walkAge = 0;
            reach = Mathf.Abs(metresRight);
            Move("walk", 90 * lastSide);
            approaching = true;
            ForPurpose = purpose;
            Reason = purpose ? "reposition" : "approach";
            return true;
        }

        public M14Initiative(int seed, CompanionDrives bias = default)
        {
            Seed = seed;
            this.bias = bias;
            utility = new CompanionUtility(seed);
            choices = new System.Random(seed ^ 7391);
        }

        float Sample() => (float)choices.NextDouble();

        // A submitted look at a body part or object satisfies curiosity without
        // teaching the ambient sensor that the last cursor sector was explored.
        public void ObserveNovelty() => noticed = true;

        // Only a pause can retain an unfinished relocation. A grab is a placement,
        // and a cursor approach must earn a new invitation after any interruption.
        public void SuspendTravel(bool preserveRelocation = false)
        {
            bool hadTrip = HasSuspendedTravel || Walking || Activity == CompanionActivity.Relocate;
            HasSuspendedTravel = preserveRelocation && !approaching && (Walking || HasSuspendedTravel)
                && Activity == CompanionActivity.Relocate && RemainingTravel >= .25f && walkAge <= 6;
            if (!HasSuspendedTravel)
            {
                if (hadTrip) needRest = true;
                RemainingTravel = walkAge = 0;
            }
            ForPurpose = false;
            Walking = approaching = tracking = busy = callHeld = noticed = false;
            Command = null;
            Offer = Recall = false;
            Facing = reach = startX = sinceMotion = 0;
            acceptedCue = acceptedInterest = lastCue = evidence = invitation = salientTime = 0;
            Salience = LookDuration = 0;
            Reason = HasSuspendedTravel ? "pause-travel" : hadTrip ? "abandon-travel" : "suspended";
        }

        public void RebaseFacing(float facing) => Facing = Mathf.DeltaAngle(0, facing);

        public void AcceptLook()
        {
            noticed = true;
            sinceLook = 0;
            acceptedCue = lastCue;
            acceptedInterest = interest;
            evidence = 0;
            familiarity[side] = Mathf.Min(1, familiarity[side] + .68f);
        }

        void Move(string command, float angle)
        {
            Command = command;
            Facing = angle;
            sinceMotion = 0;
            invitation = evidence = 0;
            Walking = command == "walk";
            ForPurpose = approaching = false;
            if (!Walking) RemainingTravel = 0;
        }

        public void Tick(M14Sense sense, float x, float speed, bool stable, bool attending, bool free,
            bool following = false, bool returning = false, bool roomToMove = true, bool lostTarget = false,
            bool brakeTravel = false, bool clearingWorkspace = false)
        {
            const float dt = .25f;
            roomToMove &= !brakeTravel;
            Command = null;
            Offer = false;
            Recall = sense.Call && !callHeld && !busy;
            callHeld = sense.Call;
            sinceLook += dt;
            sinceMotion += dt;
            for (int i = 0; i < familiarity.Length; i++)
                familiarity[i] *= Mathf.Exp(-dt / 19);
            side = sense.Cue < -.25f ? 0 : sense.Cue > .25f ? 2 : 1;
            bool changed = !tracking || Mathf.Abs(sense.Cue - lastCue) > .4f;
            tracking = sense.Strength > .02f;
            if (changed || !tracking) salientTime = 0;
            if (tracking) salientTime += dt;
            lastCue = sense.Cue;
            Salience = sense.Strength * (1 - familiarity[side]);
            bool user = Recall || (busy && !free);
            bool release = busy && !user;
            busy = user;

            // Wait for a new, quiet support observation. The utility travel
            // budget measures the journey, not a pause or the sensor debounce.
            bool abandon = HasSuspendedTravel && (user || sense.Flow || tracking || noticed ||
                !(1.45f - lastSide * x >= RemainingTravel));
            if (HasSuspendedTravel && !abandon && (!free || !stable || attending || returning || !roomToMove))
            {
                Reason = "review-travel";
                return;
            }
            if (abandon)
            {
                HasSuspendedTravel = false;
                RemainingTravel = 0;
                needRest = true;
            }
            bool reached = Walking && ((x - startX) * lastSide + speed * .36f >= reach || walkAge > 6);
            var context = new CompanionContext(sense.Flow, user, noticed, roomToMove && stable && !attending && !release,
                reached || needRest || (release && utility.BaseActivity == CompanionActivity.Relocate), night, bias);
            if (starting) { utility.BeginPresence(context); starting = false; }
            utility.Tick(dt, context);
            noticed = needRest = false;

            if (user)
            {
                Reason = "recall";
                if (Recall)
                {
                    // A call cancels this short excursion. A new walk needs
                    // a fresh utility decision, not just an expired lease.
                    Move("face", 0);
                }
                return;
            }
            if (release)
            {
                Reason = "release";
                return; // The next sample re-evaluates the current situation.
            }
            if (abandon || HasSuspendedTravel)
            {
                HasSuspendedTravel = false;
                if (abandon || Activity != CompanionActivity.Relocate)
                {
                    RemainingTravel = 0;
                    Reason = "abandon-travel";
                    return;
                }
                startX = x;
                reach = RemainingTravel;
                Move("walk", 90 * lastSide);
                Reason = "resume-travel";
                return;
            }
            bool watching = Activity == CompanionActivity.QuietWatch;
            var d = Drives;
            float curiosity = Mathf.Clamp01(d.Curiosity + bias.Curiosity);
            float rest = Mathf.Clamp01(d.RestDrive + bias.RestDrive);
            interest = Salience * (.77f + curiosity + (watching ? .14f : 0) - .28f * rest);
            if (sense.Flow) interest *= .32f;
            bool fresh = sinceLook > 2.2f + rest * 2 && salientTime > 0 && salientTime <= 1;
            if (!observerAngle.HasValue && fresh && !attending && !returning && interest > .32f + .24f * Sample())
            {
                Offer = true;
                LookDuration = Mathf.Clamp(.45f + interest + .55f * Sample(), .55f, 2.4f);
            }
            Reason = sense.Flow ? "flow" : attending || Offer ? "watch"
                : tracking && familiarity[side] > .3f ? "habit" : "quiet";
            if (Walking)
            {
                if (!approaching) RemainingTravel = Mathf.Clamp(reach - (x - startX) * lastSide, 0, reach);
                walkAge += dt;
                // Preserve flow for every other activity. Only an accepted
                // purposeful exit with current authority may finish its step.
                bool yielding = clearingWorkspace && approaching && ForPurpose && free && !sense.Call;
                if (reached || brakeTravel || !yielding &&
                    (sense.Flow || (approaching ? lostTarget : Activity != CompanionActivity.Relocate)))
                {
                    Move("stop", Facing);
                    Reason = "brake";
                }
                else Reason = "walk";
                return;
            }
            if (!stable || sinceMotion < 1.25f)
            {
                if (!attending && !Offer) Reason = "settle";
                return;
            }
            if (roomToMove && !sense.Flow && Activity == CompanionActivity.Relocate && !attending && !Offer)
            {
                // Prefer room on the stage. The displacement budget belongs
                // to this excursion, never to a particular place on screen.
                float pull = Mathf.Clamp(.5f - .44f * x + .20f * sense.Cue * Salience, 0, 1);
                lastSide = Sample() < pull ? 1 : -1;
                reach = Mathf.Min(1.45f - lastSide * x, .78f + .48f * Sample() + .16f * curiosity);
                if (reach < .58f) { needRest = true; return; }
                startX = x; walkAge = 0;
                RemainingTravel = reach;
                Move("walk", 90 * lastSide);
                Reason = "walk";
                return;
            }
            // A glance cannot recruit the feet. Accumulate evidence only
            // while the accepted target itself is still present. Familiarity
            // inhibits the next offer, not the ongoing orientation.
            bool sustained = following && attending && tracking && !sense.Flow
                && Mathf.Abs(acceptedCue - sense.Cue) < .18f;
            evidence = sustained ? evidence + dt * sense.Strength * acceptedInterest : 0;
            float bearing = acceptedCue * 54f;
            if (evidence > .51f + .28f * rest && Mathf.Abs(bearing - Facing) > 32 && sinceMotion > 3)
            {
                Move("face", Mathf.MoveTowards(Facing,bearing,95));
                Reason = "explore";
                return;
            }

            // The viewer is in front of the *stage*, not always in front
            // of the avatar. Rest, concentration and new peripheral events
            // compete with the desire to reorient. No timed return to zero.
            float viewer = observerAngle ?? -Mathf.Atan2(x, 2.2f) * Mathf.Rad2Deg;
            float eccentricity = Mathf.InverseLerp(25,100,Mathf.Abs(viewer - Facing));
            float social = d.SocialDrive + bias.SocialDrive + (watching ? .20f : 0);
            float reluctance = .24f * rest + .14f * d.Absorption;
            bool available = !attending && !Offer && !sense.Flow && !returning;
            // A quiet observer can watch the room. Facing the viewer costs
            // attention and must compete with the current occupation.
            if (observerAngle.HasValue)
                reluctance += .64f + (watching ? .08f : 0);
            float push = available ? eccentricity * (social - reluctance) - .28f * Salience : -.25f;
            invitation = Mathf.Clamp01(invitation + dt * push);
            if (available && invitation >= .99f && eccentricity > .15f)
            {
                Move("face",Mathf.MoveTowards(Facing,viewer,100));
                Reason = "settle";
            }
        }
    }
}
#endif

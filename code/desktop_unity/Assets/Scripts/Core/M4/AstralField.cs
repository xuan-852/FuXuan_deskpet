#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using FuXuanPet.Core.Autonomy;

namespace FuXuanPet.Core.M4
{
    // An optional spatial task, evaluated on the same 4 Hz samples as M18Mind.
    // A one-hand reading follows a passing light. A narrow, receding target
    // calls for a second hand. Only MotionBricks generates the actual movement.
    public sealed class AstralField
    {
        int side;
        float interest, energy, rest, path, lastHeight, costOfChange;
        Vector3 previous, waypoint;
        bool paired;
        // Novelty is spatial. A light circling back through the same reach
        // earns less interest than a new opening, even after arm recovery.
        float familiarity;
        Vector3 lastOpening;
        float contour, support, confidence, lastSupport;
        // Physical agreement is above the visible palm and below the eye line.
        // Intention alone contributes nothing: a missed reach cannot complete a read.
        public float Confidence => confidence;
        public float Load => support;
        public static float Agreement(M18ObjectSense body, int side, float raised)
        {
            if (!(raised > .24f)) return 0;
            Vector3 distance = body.Position - body.ContactPoint(side);
            distance.y -= .076f;
            float gap = distance.magnitude;
            if (!(gap < .285f)) return 0;
            return Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.24f, .72f, raised)) *
                   Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.285f, .085f, gap));
        }
        M18Plan issued;
        public bool Engaged => side != 0;

        // The committed palm defines a moving potential well. No attraction
        // through the torso or from a dangling hand. Centre and fingertip
        // are in stage coordinates, shared with the contact solver.
        public static Vector3 Guide(Vector3 point, Vector3 velocity, Vector3 head,
            M21Hand palm, M21Hand other, float lift, float pair, out float engagement)
        {
            engagement = 0;
            if (!palm.Active || !(lift > .18f)) return default;
            Vector3 bearing = Vector3.Lerp(palm.Knuckle, palm.Index, .62f);
            if (other.Active && pair > 0)
                bearing = Vector3.Lerp(bearing, other.Index, Mathf.Min(.5f, pair * .63f));
            Vector3 vertex = bearing + new Vector3(0, .103f, -.045f);
            // Admit a wider catchment between two hands. The face guard and
            // the contact solver still have the last word.
            float joined = other.Active ? Mathf.Clamp01(pair * 1.35f) : 0;
            float clearance = Mathf.Abs(vertex.x - head.x);
            // Move a single-hand reading beside the temple as she lifts it.
            // Allow vertical separation from the finger once clear of the face.
            float high = (1 - joined) * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.11f, .245f, clearance));
            vertex.y = Mathf.Min(vertex.y + .032f * high, head.y - Mathf.Lerp(.225f, -.10f, high));
            vertex.x += high * Mathf.Sign(vertex.x - head.x) * Mathf.Max(0, .276f - clearance);
            Vector3 offset = vertex - point;
            float strength = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.18f, .61f, lift));
            engagement = strength * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.14f + .09f * joined, .38f + .095f * joined, offset.magnitude)));
            return Vector3.ClampMagnitude((52f + 13f * joined) * offset - 4.8f * velocity, 4.5f) * engagement;
        }

        public void Interrupt()
        {
            if (Engaged) rest = Mathf.Max(rest, 1.2f);
            side = 0;
            support = confidence = 0;
            interest = 0;
            issued = default;
        }

        public M18Plan? Consider(M18Input s, float reserve, float discretion, float leftRisk, float rightRisk)
        {
            const float dt = .25f;
            rest = Mathf.Max(0, rest - dt);
            familiarity = Mathf.Max(0, familiarity - dt / 20f);
            var body = s.Item;
            bool empty = !body.InSight || !body.Valid;
            bool studying = empty && s.Inquiry.z > .04f && s.Inquiry.z < .5f &&
                Mathf.Abs(s.Inquiry.x) <= .36f && Mathf.Abs(s.Inquiry.y) <= .29f;
            Vector3 pos = studying ? s.Inquiry : body.Position;
            Vector3 velocity = studying ? Vector3.zero : body.Velocity;
            if (!s.Free || s.Cancel || s.Revoked || s.Walking || !s.Stable || s.Sense.Flow ||
                s.Sense.Call || s.Sense.Strength > .02f || (empty && !studying) ||
                s.Activity == CompanionActivity.Relocate || s.Activity == CompanionActivity.EngageUser ||
                Mathf.Abs(s.Facing) > .65f || !(pos.z > .04f && pos.z < .5f) ||
                !(s.LeftProgress >= 0 && s.RightProgress >= 0))
            {
                Interrupt();
                return null;
            }

            Vector3 lead = pos + Vector3.ClampMagnitude(velocity *
                Mathf.Clamp(.46f + s.GoalLeadSeconds, .55f, .89f), .145f);
            if (!Engaged)
            {
                if (rest > 0 || reserve < .52f || discretion > .52f || s.GoalPending ||
                    Mathf.Max(s.LeftProgress, s.RightProgress) > .38f)
                {
                    interest = 0;
                    return null;
                }
                float salience = Mathf.Clamp01(.62f + .5f * s.Drives.Curiosity +
                    .9f * velocity.magnitude - .48f * s.Drives.RestDrive);
                float distance = Vector3.Distance(lead, lastOpening);
                float familiar = familiarity * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.09f, .33f, distance)));
                interest += dt * salience * Mathf.Clamp01(1 - 2.1f * familiar);
                if (interest < .54f || Mathf.Abs(lead.x) > .36f) return null;
                int hand = lead.x >= 0 ? 1 : -1;
                if ((hand > 0 ? leftRisk : rightRisk) > .38f) return null;
                side = hand;
                // Broaden the two-hand workspace as the light comes inwards.
                float inward = Mathf.Clamp01(-side * velocity.x * 6);
                // At waist height the free palm can support the inner edge
                // of the orbit. Never reach the second arm across the torso.
                float below = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-.055f, -.145f, pos.y));
                float aperture = Mathf.Min(.255f, .155f + .05f * inward + .094f * below);
                paired = Mathf.Abs(lead.x) < aperture && Mathf.Max(leftRisk, rightRisk) < .28f;
                familiarity = 1;
                lastOpening = lead;
                previous = pos;
                // A low, wide capture takes longer to settle; a passing point
                // demands a shorter, more decisive response.
                contour = Mathf.Clamp01(.72f * below + .28f * inward);
                support = lastSupport = contour;
                confidence = 0;
                energy = (paired ? 1.16f : .83f + .19f * Mathf.InverseLerp(.12f, .26f, Mathf.Abs(pos.x))) + .09f * contour;
                costOfChange = 0;
                path = 0;
                lastHeight = side > 0 ? s.LeftProgress : s.RightProgress;
            }

            float raised = side > 0 ? s.LeftProgress : s.RightProgress;
            path += Mathf.Min(.12f, Vector3.Distance(previous, pos));
            previous = pos;
            float meeting = studying ? 0 : Agreement(body, side, raised);
            // The fingertip needs room to follow a rising light. A downward
            // brush can finish immediately once the arm is in range.
            if (!paired && velocity.y > .015f)
                meeting *= Mathf.Lerp(.37f,1f,Mathf.InverseLerp(.56f,.98f,raised));
            if (paired && !studying)
            {
                float help = Agreement(body, -side, side > 0 ? s.RightProgress : s.LeftProgress);
                meeting = Mathf.Sqrt(meeting * help);
            }
            // Both raised palms carry the light. With one fingertip it takes
            // less work to identify the point, and a glancing pass can finish it.
            confidence = Mathf.Clamp01(confidence + dt * (meeting * (paired ? .71f : 1.16f) -
                .15f * (1 - meeting)));
            float lowNow = Mathf.Clamp01((-pos.y - .035f) / .155f);
            float weight = Mathf.Max(lowNow, contour * (1 - confidence));
            support = Mathf.Lerp(support, weight * (1 - confidence * .62f), .42f);
            float cost = (paired ? .157f : .212f) + .095f * s.Drives.RestDrive +
                .075f * raised + (paired ? .079f : .23f) * meeting;
            energy -= dt * cost + Mathf.Abs(raised - lastHeight) * .105f;
            lastHeight = raised;
            // No target switches across the chest. Release on pass, fatigue,
            // loss of a safe channel or a missed approach, even if inference stalls.
            // A fast deflection can reverse within the prediction horizon.
            // Two hands can exchange the load around the sternum. Keep the
            // single-arm crossing guard predictive, and use actual position
            // for the supported pass. No new goal beyond the opposite shoulder.
            bool passed = paired ? side * pos.x < -.187f : side * lead.x < -.076f;
            if (passed || energy <= 0 || confidence >= .975f ||
                path > (paired ? .87f : .59f + .11f * contour) ||
                (energy < .52f && raised < .19f) || (side > 0 ? leftRisk : rightRisk) > .62f ||
                (paired && Mathf.Max(leftRisk, rightRisk) > .50f))
            {
                float fatigue = paired ? 2.3f : 0f;
                float recovery = 1.43f + fatigue + 3.4f * s.Drives.RestDrive +
                    path * 2.2f + confidence * 1.7f;
                Interrupt();
                rest = recovery;
                return new M18Plan { Focus = studying ? M18Focus.Hand : M18Focus.Object,
                    Side = studying ? (pos.x >= 0 ? 1 : -1) : 0, Motive = "release", Result = "none" };
            }
            // Wait for the arm itself, not just the model's next packet.
            // Replanning on every sample kept restarting the approach.
            costOfChange = Mathf.Max(0, costOfChange - dt);
            if (issued.Reach > 0) issued.Focus = studying ? M18Focus.Hand : M18Focus.Object;
            if (issued.Reach > 0 && (s.GoalPending || costOfChange > 0 ||
                ((lead - waypoint).sqrMagnitude < (paired ? .0036f : .0053f) &&
                 Mathf.Abs(support-lastSupport) < .175f))) return issued;
            lastSupport = support;
            costOfChange = issued.Reach > 0 ? .49f : .74f;
            waypoint = lead;

            float outward = Mathf.Clamp01(Mathf.Abs(lead.x) / .26f);
            float low = Mathf.Max(support, Mathf.Clamp01(-lead.y / .15f) * .62f);
            float sweep = Mathf.Clamp(velocity.x * 2.4f, -.48f, .48f);
            float forward = Mathf.Clamp01((lead.z - .12f) / .20f);
            // The aperture is keyed to the projected diameter of the orbit.
            // A narrower, lower object closes the aperture and takes more weight.
            float assist = paired ? Mathf.Clamp(.93f - .20f * outward + .11f * support, .7f, .94f) : 0;
            float across = paired ? Mathf.Lerp(lead.x, pos.x, .6f) : lead.x;
            float bearing = Mathf.Clamp((across * 4.4f + .36f * sweep) * (1 - confidence * .38f), -.76f, .76f);
            if (paired) bearing = side * Mathf.Max(-.32f, side * bearing);
            float extension = Mathf.Clamp01(.72f * forward + .45f * low);
            float lift = Mathf.Clamp(.2f + 2.3f * lead.y + .21f * velocity.y, -.45f, .65f);
            issued = new M18Plan {
                Focus = studying ? M18Focus.Hand : M18Focus.Object,
                Side = side, Motive = paired ? "span" : "trace",
                Result = "none", HoldTravel = true, Pair = assist,
                Reach = paired ? .91f - .045f * low : .83f + .055f * extension,
                Lift = Mathf.Clamp(lift + (paired ? -.11f : .055f + .22f * outward * (1-low)) - .18f * support, -.55f, .71f),
                Depth = Mathf.Lerp(paired ? -.37f : -.54f, .53f, extension),
                Spread = paired ? .68f - .96f * support : Mathf.Clamp((side * lead.x - .145f) * 5.6f, -.45f, .74f),
                Offset = paired ? bearing : 0,
                Bend = Mathf.Min(.80f, low * (.71f + .17f * forward)),
                Incline = Mathf.Clamp(.14f + .60f * low + .2f * forward +
                    (paired ? .13f * Mathf.Abs(bearing) : .04f * outward), .13f, .91f)
            };
            return issued;
        }
    }
}
#endif

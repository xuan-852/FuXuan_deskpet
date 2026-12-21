#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // 4 Hz competition for otherwise unused gaze. Cloth movement correlated
    // with a wrist lift, two-sided sway and sustained motion are less salient.
    // No arm goal, walk request or recovered target is generated here.
    public sealed class M19Attention
    {
        float previousLeft = -1, previousRight = -1;
        float background, salience, familiar, travel;
        int side;
        bool following, passing;
        float leftTrace, rightTrace;

        // A falling cuff can finish a sweep between two 4 Hz decisions.
        // Retain only its measured, asymmetric energy, not a gaze command.
        public void Sense(float dt, float left, float right)
        {
            if (!(dt > 0 && dt <= .18f && left >= 0 && left <= 1 && right >= 0 && right <= 1))
            {
                leftTrace = rightTrace = 0;
                return;
            }
            float decay = Mathf.Exp(-dt * .72f);
            leftTrace = Mathf.Max(leftTrace * decay, left - right);
            rightTrace = Mathf.Max(rightTrace * decay, right - left);
        }
        public void Clear()
        {
            background = salience = familiar = travel = leftTrace = rightTrace = 0;
            previousLeft = previousRight = -1;
            following = passing = false;
            side = 0;
        }

        public void Offer(ref M18Plan p, bool available, float left, float right,
            float leftArm, float rightArm, M18ObjectSense item, bool walking)
        {
            if (!available || !(left >= 0 && left <= 1 && right >= 0 && right <= 1 &&
                leftArm >= 0 && leftArm <= 1 && rightArm >= 0 && rightArm <= 1))
            {
                Clear();
                return;
            }
            float swing = left - right;
            float movement = Mathf.Max(Mathf.Abs(leftArm - previousLeft), Mathf.Abs(rightArm - previousRight));
            float novelty = Mathf.Max(0, Mathf.Abs(swing) - background - 1.8f * movement);
            previousLeft = leftArm;
            previousRight = rightArm;
            background = Mathf.Lerp(background, Mathf.Abs(swing), .27f);
            familiar *= .956f;
            travel *= .70f;
            salience *= .66f;

            bool free = p.Reach == 0 && p.Step == 0 && p.Turn == 0 &&
                p.Focus == M18Focus.None && p.Look == M18Focus.None && p.Result == "none";
            if (!free)
            {
                following = passing = false;
                salience = travel = 0;
                if (p.Look == M18Focus.Cue || p.Step != 0 || p.Turn != 0)
                    leftTrace = rightTrace = 0;
                return;
            }
            if (walking && p.Motive == "moving" && item.Valid && item.InSight &&
                item.Position.z > .05f && item.Position.sqrMagnitude < .32f)
            {
                // A close object cutting across her path can win a glance.
                // Both the stimulus and the follow-through require visibility.
                float close = Mathf.Clamp01(1 - item.Position.magnitude / .57f);
                float speed = Mathf.Min(.65f, item.Velocity.magnitude);
                float value = close * speed;
                travel = Mathf.Max(travel, value - familiar * .22f);
                if (travel > (passing ? .075f : .135f))
                {
                    p.Motive = "notice-passing";
                    p.Look = M18Focus.Object;
                    p.FollowWithHead = passing && travel > .10f;
                    passing = true;
                    following = false;
                    familiar = Mathf.Min(1, familiar + .19f);
                    return;
                }
            }
            passing = false;
            if (walking || !(p.Motive == "quiet" || p.Motive == "wait" ||
                p.Motive == "away" || p.Motive == "settling"))
            {
                following = false;
                salience = 0;
                return;
            }
            float trace = leftTrace - rightTrace;
            float residual = Mathf.Abs(trace) - background * .22f - .48f * movement;
            if (residual > novelty)
            {
                novelty = residual;
                swing = trace;
            }
            float offer = novelty - familiar * .48f;
            if (offer > Mathf.Max(.21f, salience) && (!following || side * swing > 0))
            {
                side = swing > 0 ? 1 : -1;
                salience = offer;
            }
            if (salience > (following ? .08f : .21f))
            {
                p.Motive = "notice-sleeve";
                leftTrace = rightTrace = 0;
                p.Look = M18Focus.Hand;
                p.Side = side;
                p.FollowWithHead = following;
                following = true;
                familiar = Mathf.Min(1, familiar + .21f);
            }
            else following = false;
        }
    }
}
#endif

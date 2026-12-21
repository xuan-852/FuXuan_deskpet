#if UNITY_EDITOR || FX_DAILY
using System;

namespace FuXuanPet.Core.M4
{
    // The only spatial history here is where the character actually stood.
    // Distances use character heights, measured from the left end of the stage.
    public sealed class LifeSpace
    {
        const float MinStep = .34f, MaxStep = 1.10f, Margin = .26f;
        const int Capacity = 16;
        readonly float[] centres = new float[Capacity];
        readonly float[] weights = new float[Capacity];

        public void Reset()
        {
            Array.Clear(centres, 0, Capacity);
            Array.Clear(weights, 0, Capacity);
        }

        // Merge nearby observations into a bounded, decaying residence density.
        // Reconsidering a destination cannot make it familiar. Only Visit can.
        public void Visit(float x, float dt)
        {
            if (!(x >= 0 && x < float.PositiveInfinity && dt > 0 && dt < float.PositiveInfinity)) return;
            float decay = (float)Math.Exp(-dt / 32);
            int nearest = -1, weakest = 0;
            float distance = .16f;
            for (int i = 0; i < Capacity; i++)
            {
                weights[i] *= decay;
                if (weights[i] < weights[weakest]) weakest = i;
                float d = Math.Abs(x - centres[i]);
                if (weights[i] > 0 && d < distance) { nearest = i; distance = d; }
            }
            int slot = nearest < 0 ? weakest : nearest;
            float previous = nearest < 0 ? 0 : weights[slot];
            float newWeight = 1 - decay;
            if (newWeight <= 0) return;
            weights[slot] = previous + newWeight;
            centres[slot] = previous == 0 ? x :
                centres[slot] + (x - centres[slot]) * (newWeight / weights[slot]);
        }

        float Familiarity(float x)
        {
            float sum = 0;
            for (int i = 0; i < Capacity; i++)
            {
                float dx = x - centres[i];
                float proximity = Math.Max(0, 1 - dx * dx);
                sum += weights[i] * proximity * proximity * proximity;
            }
            return sum;
        }

        // Having more room than needed buys nothing. A well placed character
        // should be able to stay off-centre indefinitely.
        static float Shortfall(float room, float need)
        {
            float shortage = Math.Max(0, 1 - room / need);
            return shortage * shortage;
        }

        static bool Unit(float value) => value >= 0 && value <= 1;

        // Positive preference means she wants to look or extend to screen right.
        // She may need to step *left* to make room for that same intention.
        public float Choose(float left, float right, float preference, float demand,
            float rest, float curiosity, float unresolved)
        {
            if (!(left >= 0 && right >= 0 && left + right < float.PositiveInfinity) ||
                !Unit(Math.Abs(preference)) || !Unit(demand) || !Unit(rest) ||
                !Unit(curiosity) || !Unit(unresolved)) return 0;

            float space = .34f + .24f * demand;
            float needLeft = space + .48f * demand * Math.Max(0, -preference);
            float needRight = space + .48f * demand * Math.Max(0, preference);
            float here = Shortfall(left, needLeft) + Shortfall(right, needRight);
            float known = Familiarity(left);
            float interest = (.10f + .18f * demand + .65f * unresolved) *
                (.15f + .85f * curiosity) * (1 - .68f * rest);
            float startCost = .105f + .23f * rest;
            float best = 0, offset = 0;
            bool tied = false;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float limit = Math.Min(MaxStep, (sign < 0 ? left : right) - Margin);
                if (limit < MinStep) continue;
                // Compare reachable places with the current one, including the
                // last usable point on a narrow stage. No prescribed itinerary.
                for (int i = 0; i <= 8; i++)
                {
                    float distance = MinStep + (limit - MinStep) * (i / 8f);
                    float dx = sign * distance;
                    float there = Shortfall(left + dx, needLeft) + Shortfall(right - dx, needRight);
                    float comfort = (.10f + .90f * demand) * (here - there);
                    float newView = known - Familiarity(left + dx);
                    float bearing = preference * dx * (.10f + .22f * known);
                    float gain = comfort + interest * (newView + bearing) - startCost -
                        distance * (.064f + .090f * distance);
                    if (gain > best + .0001f)
                    {
                        best = gain;
                        offset = dx;
                        tied = false;
                    }
                    else if (offset * dx < 0 && Math.Abs(gain - best) <= .0001f)
                        tied = true;
                }
            }
            // No evidence resolves a symmetric choice. Don't drift left simply
            // because it happened to be evaluated first.
            return tied ? 0 : offset;
        }
    }
}
#endif

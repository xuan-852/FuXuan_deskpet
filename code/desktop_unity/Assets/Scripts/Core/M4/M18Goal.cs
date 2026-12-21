#if UNITY_EDITOR || FX_DAILY
using System;
using System.Globalization;
using System.IO;

namespace FuXuanPet.Core.M4
{
    // Spatial condition for a new neural continuation. The model produces all
    // joint samples, including the approach to and release of the condition.
    public readonly struct M18Goal
    {
        public readonly int Side;
        public readonly bool Portable;
        public readonly float Reach, Lift, Spread, Pair, Offset, Depth, Bend, Incline, Brace;

        // A hand she is studying needs room for the fingers below the
        // eyes. Budget in arm spans, using the rig rather than screen size.
        // Invert the height convention of m18_motion._arm for a loose arm.
        // This bounds an input only. It never adjusts the predicted joints.
        public static float ViewingLift(M18Plan plan, float eyeHeight, float armSpan, float handSpan)
        {
            if (plan.Focus!=M18Focus.Hand || plan.Look!=M18Focus.Hand || plan.Carrying ||
                plan.Brace>0 || !(plan.Reach>.1f && plan.Reach<=1) || !(plan.Lift>0 && plan.Lift<=1) ||
                !(armSpan>0 && handSpan>0 && handSpan<armSpan && eyeHeight>0 && eyeHeight<armSpan))
                return plan.Lift;
            float top = (eyeHeight-handSpan)/armSpan - .14f;
            float height = (top + (1-plan.Reach)) / plan.Reach;
            return Math.Min(plan.Lift, Math.Max(0, (height+.12f)/.58f));
        }

        public M18Goal(M18Plan plan)
        {
            if (!(plan.Brace >= 0 && plan.Brace <= 1) ||
                plan.Brace > 0 && (plan.Reach <= 0 || plan.Pair <= 0 || plan.Incline <= 0))
                throw new InvalidDataException("Invalid M18 arm support");
            if (plan.Reach == 0) { this = default; return; }
            if (plan.Side != -1 && plan.Side != 1)
                throw new InvalidDataException("Invalid M18 side " + plan.Side);
            if (plan.Focus != M18Focus.Cue && plan.Focus != M18Focus.Hand && plan.Focus != M18Focus.Object)
                throw new InvalidDataException("Invalid M18 focus " + plan.Focus);
            if (!(plan.Reach > 0 && plan.Reach <= 1 && plan.Pair >= 0 && plan.Pair <= 1))
                throw new InvalidDataException($"Invalid M18 reach {plan.Reach} or pairing {plan.Pair}");
            if (!(Math.Abs(plan.Lift) <= 1 && Math.Abs(plan.Spread) <= 1))
                throw new InvalidDataException($"Invalid M18 lift {plan.Lift} or spread {plan.Spread}");
            if (!(Math.Abs(plan.Offset) <= 1 && Math.Abs(plan.Depth) <= 1) ||
                (plan.Pair == 0 && plan.Offset != 0))
                throw new InvalidDataException("Invalid M18 wrist space");
            if (!(plan.Bend >= 0 && plan.Bend <= 1 && plan.Incline >= 0 && plan.Incline <= 1))
                throw new InvalidDataException("Invalid M18 body space");
            // Only self-relative resting effort can travel with the body.
            // A destination in the world or a supported elbow cannot.
            Portable = plan.Carrying && plan.Focus == M18Focus.Hand && plan.Brace == 0;
            Side = plan.Side;
            Reach = plan.Reach;
            Lift = plan.Lift;
            Spread = plan.Spread;
            Pair = plan.Pair;
            Offset = plan.Offset;
            Depth = plan.Depth;
            Bend = plan.Bend;
            Incline = plan.Incline;
            Brace = plan.Brace;
        }

        public bool Differs(M18Goal other)
            => Portable != other.Portable || Side != other.Side || Math.Abs(Reach-other.Reach) > .07f ||
               Math.Abs(Lift-other.Lift) > .13f || Math.Abs(Spread-other.Spread) > .13f ||
               Math.Abs(Pair-other.Pair) > .09f || Math.Abs(Offset-other.Offset) > .13f ||
               Math.Abs(Depth-other.Depth) > .13f || Math.Abs(Bend-other.Bend) > .10f ||
               Math.Abs(Incline-other.Incline) > .10f || Math.Abs(Brace-other.Brace) > .09f;
    }

    // The optional lab input is strictly a stream of normalized observations.
    // No poses, actor-relative action directives, future rows, or user content.
    public sealed class M18Observations : IDisposable
    {
        public const string Header = "sample,flow,x,y,strength";
        readonly TextReader reader;
        int next;
        public float Y { get; private set; } = .5f;
        public bool Ended { get; private set; }

        public M18Observations(TextReader input)
        {
            reader = input;
            if (reader.ReadLine() != Header)
            {
                reader.Dispose();
                throw new InvalidDataException("Bad M18 observation header");
            }
        }

        static float Normalized(string raw)
        {
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                !(value >= 0 && value <= 1))
                throw new InvalidDataException("Non-normalized observation");
            return value;
        }

        public M14Sense Read()
        {
            Y = .5f;
            string row = reader.ReadLine();
            if (row == null)
            {
                Ended = true;
                return new M14Sense(true, 0, 0);
            }
            string[] parts = row.Split(',');
            if (parts.Length != 5 || parts[0] != next.ToString(CultureInfo.InvariantCulture) ||
                (parts[1] != "0" && parts[1] != "1"))
                throw new InvalidDataException("Bad M18 sample");
            next++;
            float x = Normalized(parts[2]), y = Normalized(parts[3]), strength = Normalized(parts[4]);
            if (parts[1] == "1" || strength == 0) return new M14Sense(parts[1] == "1", 0, 0);
            Y = y;
            return new M14Sense(false, 1 - 2*x, strength);
        }

        public void Dispose() => reader.Dispose();
    }
}
#endif

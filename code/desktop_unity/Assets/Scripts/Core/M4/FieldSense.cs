#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Motion of the light. No access to decision state, plans, time services or I/O.
    public sealed class FieldSense
    {
        readonly int kind;
        readonly double phase;
        double time, lift, fast, slow;

        public FieldSense(int caseIndex, int seed)
        {
            if (caseIndex < 1 || caseIndex > 3)
                throw new ArgumentOutOfRangeException(nameof(caseIndex));
            kind = caseIndex;
            phase = (seed * 0.618033988749895 % 1.0) * (2.0 * Math.PI);
        }

        // Filter the measured wrist, never a requested height or a hand label.
        static double Range(double t)
        {
            if (!(t > 0.0)) return 0.0;
            if (t >= 1.0) return 1.0;
            return t*t*(3.0 - 2.0*t);
        }

        static double Approach(double x, double target, float dt, double tau)
        {
            return x + (target - x) * (1.0 - Math.Exp(-dt/tau));
        }

        public Vector3 Step(float dt, Vector2 left, Vector2 right)
        {
            if (dt > 0f && !float.IsInfinity(dt))
            {
                time += dt;
                if (kind == 1)
                {
                    double target = Range((right.y + 0.185) / 0.237);
                    lift = Approach(lift, target, dt, 0.32);
                }
                else if (kind == 2)
                {
                    double h = Range((left.y + 0.187 + 0.31*(left.x - 0.135)) / 0.242);
                    fast = Approach(fast, h, dt, 0.090);
                    slow = Approach(slow, h, dt, 0.820);
                }
            }

            // The carrier is bit-identical for equal time, seed and filter state.
            double a = 1.27*time + phase;
            double b = 2.033*time - 1.63*phase;
            double c = 0.647*time + 2.21*phase;
            double wave = fast - slow;
            double x = 0.406 + 0.051*Math.Cos(a) + 0.018*Math.Sin(b)
                       + 0.136*wave - 0.078*lift;
            double y = -0.131 + 0.077*Math.Sin(a) + 0.044*Math.Sin(c)
                       + 0.112*wave + 0.241*lift;
            double z = 0.369 + 0.105*Math.Cos(b) + 0.062*Math.Sin(a + c)
                       + 0.424*lift + 0.458*Math.Abs(wave);
            return new Vector3((float)x, (float)y, (float)z);
        }
    }
}
#endif

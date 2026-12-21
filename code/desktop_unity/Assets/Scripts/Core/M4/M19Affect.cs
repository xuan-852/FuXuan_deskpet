#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Short lived appraisal, scoped to one controller owner. No timer ever
    // schedules a gesture. A prediction changes interest, only physical
    // feedback can turn the previous uncertainty into satisfaction.
    public sealed class M19Affect
    {
        public float Uncertainty { get; private set; }
        public float Concern { get; private set; }
        public float Satisfaction { get; private set; }
        public float Resolve { get; private set; }
        public float Inquiry { get; private set; }
        public float Warmth { get; private set; }
        public float Focus { get; private set; }
        public float Side { get; private set; }

        public void Clear()
        {
            Uncertainty = Concern = Satisfaction = Resolve = Inquiry = Warmth = Focus = Side = 0;
        }

        public void Impact(float strength, bool expected, int arm)
        {
            if (!(strength > 0) || (arm != -1 && arm != 1)) return;
            float energy = Mathf.Clamp01(strength);
            Side = arm;
            float contradiction = expected ? .18f : .76f;
            Uncertainty = Mathf.Max(Uncertainty, contradiction * (.48f + .52f * energy));
            Inquiry = Mathf.Max(Inquiry, Mathf.Clamp01(.20f + contradiction * .74f + .23f * energy));
            if (!expected) return;
            Satisfaction = Mathf.Clamp01(Satisfaction + (.36f + .44f * energy) * (1 + .32f * Concern));
            Concern *= .24f;
            Resolve *= .38f;
        }

        public void Assess(M18Plan p, bool permitted)
        {
            if (!permitted || p.Result == "cancelled" || p.Result == "interrupted" ||
                p.Result == "revoked" || p.Result == "invalid" || p.Result == "busy")
            {
                Clear();
                return;
            }
            if (p.Side != 0) Side = Mathf.Sign(p.Side);
            if (p.Revision == "assist" || p.Revision == "redirect")
            {
                float change = Mathf.Clamp01(p.RevisionProgress * 2.6f);
                Resolve = Mathf.Max(Resolve, .24f + .62f * change);
                Uncertainty = Mathf.Max(Uncertainty, .12f + .36f * change);
            }
            if (p.Incidental) Inquiry = Mathf.Max(Inquiry, .88f);
            float setback = p.Result == "escaped" ? .54f : p.Result == "abandoned" ? .49f :
                p.Result == "miss" ? .69f : p.Result == "blocked" ? .78f : 0;
            if (setback <= 0) return;
            Concern = Mathf.Clamp01(Concern + setback);
            Resolve = Mathf.Clamp01(Resolve + .33f + .38f * Concern);
            Satisfaction *= .18f;
            Inquiry = Mathf.Max(Inquiry, setback);
        }

        public void Step(float dt, float tension)
        {
            if (!(dt > 0) || float.IsInfinity(dt)) return;
            float ease = Mathf.Exp(-dt * (tension > Focus ? 10f : 3.2f));
            Focus = Mathf.Lerp(Mathf.Clamp01(tension), Focus, ease);
            Warmth = Mathf.Lerp(Satisfaction, Warmth, Mathf.Exp(-dt * 1.36f));
            Concern *= Mathf.Exp(-dt * .50f);
            Satisfaction *= Mathf.Exp(-dt * .46f);
            Uncertainty *= Mathf.Exp(-dt * 1.85f);
            Resolve *= Mathf.Exp(-dt * .72f);
            Inquiry *= Mathf.Exp(-dt * 1.48f);
        }

        // A gaze may linger on a real, visible object after release. Never
        // restore a lost object, request a new reach or compete with a cue.
        public bool CanLookAgain(M18Plan p, bool inSight)
            => inSight && Inquiry > .32f && p.Reach == 0 && p.Look == M18Focus.None &&
               p.Focus == M18Focus.None && p.Step == 0 && p.Turn == 0 &&
               p.Result != "interrupted" && p.Result != "cancelled";
    }
}
#endif

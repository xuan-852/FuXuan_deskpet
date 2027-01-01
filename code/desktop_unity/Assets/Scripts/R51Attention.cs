#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using Source = FuXuanPet.Core.M4.FocusSource51;

namespace FuXuanPet.Core.M4
{
    public enum FocusSource51 { None, Desktop, Pointer, Caret }

    public interface IFocusSelection51 : IActivityAttention47
    {
        FocusSource51 Select(in ContextObservation context, ResidentView view, bool pixel,
            bool ambient, bool busy, float pointer, long caret, out float salience);
    }

    // One active observation identity per plan. The work locus has a separate
    // episode handle and can compete with the currently visible desktop track.
    public sealed class R51Attention : R45Attention, IFocusSelection51
    {
        [FxExport("attention.context51")]
        public static FxUnit Register51() => FxUnit.Provide("attention.context51", FxDomain.Startup,
            global::FxRuntime.R37AttentionPort, _ => () => new R51Attention());

        public Source Select(in ContextObservation c, ResidentView view, bool pixel, bool ambient,
            bool busy, float pointer, long caret, out float salience)
        {
            bool visible = view.Desktop && view.VisualId > 0;
            bool authorized = visible && (ambient || c.Authorized && (!pixel || c.VisualAuthorized));
            // A retained box and this tick's strongest window pulse needn't be
            // the same subject. Don't charge one object's gaze to another.
            bool matched = !c.HasWindowTarget ||
                Mathf.Abs(c.WX-view.X) <= c.CellX && Mathf.Abs(c.WY-view.Y) <= 1f/36f;
            long track = authorized && !ambient && (pixel || matched) ? view.VisualId : 0;
            if (!c.HasCaret || !c.Typing || !busy) caret = 0;
            var kind = PreviewSources(in c,track,pixel,caret);
            if (kind == ContextEventKind.WorkLocus)
            {
                salience = ContextWorth.LocusScore(ContextWorth.DriveFactor(c.Curiosity,c.Absorption,c.Rest));
                return Source.Caret;
            }

            // Only an admitted glance is available while the user is working.
            // Outside work, a rechecked box may still request the existing
            // whole-body turn, but a fresh pointer can displace a stale box.
            bool glance = kind != ContextEventKind.None;
            bool desktop = authorized && (glance || !busy && !pixel);
            float interest = desktop ? Mathf.Max(view.Gain, view.Strength) : 0;
            if (!busy && pointer > .02f && (!desktop ||
                !IsPresenting && pointer > (view.Gain > 0 ? interest : .35f * interest)))
            {
                if (glance) Release47();
                salience = pointer;
                return Source.Pointer;
            }
            salience = interest;
            return desktop ? Source.Desktop : Source.None;
        }
    }
}
#endif

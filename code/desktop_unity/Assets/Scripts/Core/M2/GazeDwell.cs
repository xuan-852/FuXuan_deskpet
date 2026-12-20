using UnityEngine;

namespace FuXuanPet.Core.M2
{
    // A receipt for an observed pose, never evidence of visual recognition.
    // The owner must reset it on target replacement or loss of authority.
    public struct GazeDwell
    {
        private int samples;
        private double first, last;
        private bool consumed;

        public void Commit(double now, Vector2 requested, Vector2 eyesDeg, Vector2 headDeg, bool followHead)
        {
            if (consumed || double.IsNaN(now) || double.IsInfinity(now) || samples > 0 && now <= last)
                return;

            // Normalized excursions in FuXuanLookAtController.Step.
            var eyes = new Vector2(eyesDeg.x / 11f, eyesDeg.y / 7.5f);
            var head = new Vector2(headDeg.x / 13.5f, headDeg.y / 8.5f);
            float amplitude = requested.sqrMagnitude;
            bool aligned = amplitude >= .01f && (eyes - requested).sqrMagnitude <= .09f &&
                Vector2.Dot(eyes, requested) >= .55f * amplitude &&
                (!followHead || Vector2.Dot(head, requested) >= .30f * amplitude);
            if (!aligned) { samples = 0; return; }

            if (now - last > .12) samples = 0;
            if (samples++ == 0) first = now;
            last = now;
        }

        public bool TryConsume(double now)
        {
            if (consumed || samples < 3 || last - first < .10 || !(now >= last && now - last <= .12))
                return false;
            consumed = true;
            return true;
        }
    }
}

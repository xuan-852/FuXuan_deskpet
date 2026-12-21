#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // A sweep across the screen can displace a light object in the image
    // plane. No device events, pose requests or hand contacts. Retain exactly
    // one coarse cell, and never connect two pulses separated by a veto.
    public struct M18Draft
    {
        Vector2 previous;
        bool primed;

        public Vector2 Sample(bool permitted, Vector2 cell, Vector2 gem, Vector2 pitchMetres)
        {
            if (!permitted || !(cell.x >= 0 && cell.x <= 63 && cell.y >= 0 && cell.y <= 35 &&
                gem.sqrMagnitude < 1e6f && pitchMetres.x > 0 && pitchMetres.x <= .40f &&
                pitchMetres.y > 0 && pitchMetres.y <= .40f))
            {
                this = default;
                return default;
            }

            cell = new Vector2(Mathf.Round(cell.x), Mathf.Round(cell.y));
            Vector2 from = previous;
            previous = cell;
            bool ready = primed;
            primed = true;
            Vector2 delta = cell - from;
            if (!ready || delta == Vector2.zero || delta.sqrMagnitude > 16) return default;
            Vector2 path = Vector2.Scale(delta, pitchMetres);
            if (path.sqrMagnitude > .60f * .60f) return default;
            Vector2 offset = Vector2.Scale(gem - from, pitchMetres);
            float closest = Mathf.Clamp01(Vector2.Dot(offset, path) / path.sqrMagnitude);
            float distance = (offset - closest * path).magnitude;
            // Include half a cell of measurement uncertainty. A distant
            // cursor or a fading signal in a parked cell moves no air.
            float radius = .13f + .5f * Mathf.Min(pitchMetres.x, pitchMetres.y);
            float coupling = Mathf.SmoothStep(1, 0, distance / radius);
            Vector2 breeze = Vector2.ClampMagnitude(path * 1.40f, .36f) * coupling;
            return new Vector2(breeze.x, -breeze.y);
        }
    }
}
#endif

#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Measure actual separation after impact. An opening can increase the
    // value of any available hand, without storing a next action.
    public struct M19Rebound
    {
        float momentum;
        Vector3 origin;
        int side;

        public void Observe(M18ObjectSense item)
        {
            if (!item.InSight || !item.Valid)
            {
                this = default;
                return;
            }
            momentum *= .87f;
            if ((item.HitSide == -1 || item.HitSide == 1) && item.Impulse > .001f && item.Impulse < float.PositiveInfinity)
            {
                momentum = Mathf.Clamp01(item.Impulse / .25f);
                origin = item.Position;
                side = item.HitSide;
            }
        }

        public float Value(M18ObjectSense item, Vector3 aim, int candidate, float effort, float interest)
        {
            if (momentum < .12f || !item.Valid || !item.InSight || item.HitSide != 0 ||
                effort <= .4f || interest <= .06f || (candidate != -1 && candidate != 1) ||
                aim.z < .035f || aim.z > .46f || Mathf.Abs(aim.y) > .24f) return 0;
            float travel = Vector3.Distance(item.Position, origin);
            float speed = item.Velocity.magnitude;
            float separation = Mathf.Clamp01((travel - .052f) / .095f);
            float mobile = Mathf.InverseLerp(.035f, .145f, speed) *
                (1 - Mathf.InverseLerp(.34f, .54f, speed));
            float reachable = Mathf.Clamp01((.38f - Mathf.Abs(aim.x)) / .11f);
            float fresh = side == candidate ? .55f : 1;
            float willingness = Mathf.Clamp01(.35f + .83f * interest + .35f * (effort - .4f));
            return Mathf.Clamp01(2.25f * momentum * separation * mobile * reachable * fresh * willingness);
        }
    }
}
#endif

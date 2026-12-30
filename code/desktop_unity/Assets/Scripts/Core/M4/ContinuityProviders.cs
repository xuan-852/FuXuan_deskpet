#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.Autonomy;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // One mutable account per resident. Only personal exploration may use
    // LocalInput. Attention, desktop decisions and the Soul see the original.
    public interface ILifeContinuity
    {
        M18Input LocalInput(M18Input input);
        void Observe(M18Input s, float x, float shoulder, bool quiet, float rightRoom = float.PositiveInfinity);
        void Observe(M18Input s, float x, float shoulder, bool quiet, float rightRoom,
            Vector2? ground, bool contiguous);
        void Interrupt(bool revoke);
        void LeaveSpace();
        void Attend();
        void Witness(double now, Vector2 requested, Vector2 eyes, Vector2 head);
        bool Same(M18Plan p);
        bool CanSupport(bool composed, M18Plan bid);
        bool SharesAttention(M18Plan p);
        bool Explore(ref M18Plan p, M18Input s, float left, float right, float load);
        void Measure(M18Plan p, M18Input s);
        void Release(float verified, float setback);
        void Yield();
        float Choose(float left, float right, float facing, M18Input s, bool needsRoom);
        void Accepted(float offset);

        bool Occupied { get; }
        bool Measuring { get; }
        bool NeedAttention { get; }
        float PreferredSide { get; }
        float Interest { get; }
        float Prior { get; }
        float Ease { get; }
        float Doubt { get; }
        float Residue { get; }
        float Resolve { get; }
        float Appraisal { get; }
        float Direction { get; }
        float Strain { get; }
        float Exploration { get; }
        float StillSeconds { get; }
        string SpaceTrace();
    }

    public static class ContinuityProviders
    {
        public static ILifeContinuity Original() => new LifeContinuity();
        public static ILifeContinuity Independent() => new IndependentContinuity();
    }

    // Reuse the original movement costs and posture evidence. Remote input
    // activity has no local cursor target and cannot occupy a resident's body.
    public sealed class IndependentContinuity : LifeContinuity
    {
        public override M18Input LocalInput(M18Input input)
        {
            if (!input.Away) return input;
            bool blocked = !input.Free || input.Cancel || input.Revoked ||
                input.Sense.Call || input.Activity == CompanionActivity.EngageUser;
            input.Desktop = default;
            input.Inquiry = default;
            input.CueY = input.CellX = input.CellY = 0;
            input.Sense = new M14Sense(blocked && input.Sense.Flow, 0, 0, input.Sense.Call);
            input.Away = blocked;
            return input;
        }

        public override void Observe(M18Input s, float x, float shoulder, bool quiet, float rightRoom,
            Vector2? ground, bool contiguous)
            => base.Observe(LocalInput(s), x, shoulder, quiet, rightRoom, ground, contiguous);

        public override void Measure(M18Plan p, M18Input s) => base.Measure(p, LocalInput(s));

        public override bool Explore(ref M18Plan p, M18Input s, float left, float right, float load)
            => base.Explore(ref p, LocalInput(s), left, right, load);
    }
}
#endif

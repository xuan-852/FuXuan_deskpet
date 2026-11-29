using UnityEngine;

namespace FuXuanPet.Core.M2
{
    public sealed class ExpressionSequencer
    {
        private readonly ExpressionProfile _profile;
        private float _fromBrow, _fromWide, _fromSquint;
        public float Brow { get; private set; }
        public float Wide { get; private set; }
        public float Squint { get; private set; }

        public ExpressionSequencer(ExpressionProfile profile) => _profile = profile;

        public void Start()
        {
            _fromBrow = Brow;
            _fromWide = Wide;
            _fromSquint = Squint;
        }

        public void Present(float age)
        {
            float anticipation = Pulse(age, _profile.notice);
            float responseAt = _profile.notice.fadeIn + _profile.notice.hold;
            float response = Ease(age - responseAt, _profile.respond.fadeIn);
            float takeover = Ease(age, _profile.notice.fadeIn);
            Brow = Mathf.Lerp(_fromBrow, _profile.noticeBrow * anticipation + _profile.respondBrow * response, takeover);
            Wide = Mathf.Lerp(_fromWide, _profile.noticeEyes * anticipation, takeover);
            Squint = Mathf.Lerp(_fromSquint, _profile.respondEyes * response, takeover);
        }

        public void Fade(float age)
        {
            float release = 1f - Ease(age, _profile.respond.fadeOut);
            float neutral = 1f - Ease(age, _profile.idleReset.fadeIn + _profile.idleReset.fadeOut);
            float weight = release * neutral;
            Brow = _fromBrow * weight;
            Wide = _fromWide * weight;
            Squint = _fromSquint * weight;
        }

        internal static float Ease(float seconds, float duration) =>
            duration <= 0f ? (seconds < 0f ? 0f : 1f) : Mathf.SmoothStep(0f, 1f, seconds / duration);

        private static float Pulse(float age, ExpressionTiming timing) =>
            Ease(age, timing.fadeIn) * (1f - Ease(age - timing.fadeIn - timing.hold, timing.fadeOut));
    }
}

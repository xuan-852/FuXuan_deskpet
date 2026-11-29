using FuXuanPet.Core.M1;
using UnityEngine;

namespace FuXuanPet.Core.M2
{
    [DefaultExecutionOrder(14)]
    internal sealed class DialogueFace : MonoBehaviour
    {
        private readonly int[] _indices = new int[(int)CanonicalExpression.Count];
        private readonly float[] _baseline = new float[(int)CanonicalExpression.Count];
        private SkinnedMeshRenderer _skin;
        private DialoguePerformance _performance;
        private ExpressionProfile _profile;
        private bool _applied;

        public bool Bind(SkinnedMeshRenderer skin, CharacterRigProfile rig, ExpressionProfile profile,
            DialoguePerformance performance)
        {
            _skin = skin;
            _profile = profile;
            _performance = performance;
            bool hasMouth = false;
            for (int slot = 0; slot < _indices.Length; slot++)
            {
                var channel = (CanonicalExpression)slot;
                _indices[slot] = rig.ResolveExpression(skin, channel);
                if (channel >= CanonicalExpression.MouthA && channel <= CanonicalExpression.MouthO && _indices[slot] >= 0)
                    hasMouth = true;
            }
            return hasMouth;
        }

        public void Restore()
        {
            if (!_applied || _skin == null) return;
            for (int slot = 0; slot < _indices.Length; slot++)
                if (_indices[slot] >= 0) _skin.SetBlendShapeWeight(_indices[slot], _baseline[slot]);
            _applied = false;
        }

        private void OnDisable() => Restore();

        private void LateUpdate()
        {
            if (_performance?.Active != true || _skin == null) return;

            for (int slot = 0; slot < _indices.Length; slot++)
                if (_indices[slot] >= 0) _baseline[slot] = _skin.GetBlendShapeWeight(_indices[slot]);

            var expression = _performance.Face;
            // Fill the eyelid budget in one pass after MicroLife has presented its blink.
            float blink = _baseline[(int)CanonicalExpression.Blink] * Mathf.Clamp01(
                1f - (expression.Squint / Mathf.Max(1f, _profile.respondEyes)) * _profile.blinkSuppression);
            Set(CanonicalExpression.Blink, blink);
            Add(CanonicalExpression.BrowRaised, expression.Brow);
            Add(CanonicalExpression.EyeWide, expression.Wide * (1f - blink / 100f));
            Set(CanonicalExpression.EyeSquint, Mathf.Min(_baseline[(int)CanonicalExpression.EyeSquint] +
                expression.Squint, 100f - blink));

            for (int slot = (int)CanonicalExpression.MouthA; slot <= (int)CanonicalExpression.MouthO; slot++)
                Set((CanonicalExpression)slot, _performance.MouthWeight((CanonicalExpression)slot));
            _applied = true;
        }

        private void Add(CanonicalExpression channel, float weight) =>
            Set(channel, _baseline[(int)channel] + weight);

        private void Set(CanonicalExpression channel, float weight)
        {
            int index = _indices[(int)channel];
            if (index >= 0) _skin.SetBlendShapeWeight(index, Mathf.Clamp(weight, 0f, 100f));
        }
    }
}

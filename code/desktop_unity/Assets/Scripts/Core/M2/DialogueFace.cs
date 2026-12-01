using FuXuanPet.Core.M1;
using UnityEngine;

namespace FuXuanPet.Core.M2
{
    [DefaultExecutionOrder(14)]
    public sealed class DialogueFace : MonoBehaviour
    {
        private readonly int[] _indices = new int[(int)CanonicalExpression.Count];
        private readonly float[] _baseline = new float[(int)CanonicalExpression.Count];
        private SkinnedMeshRenderer _skin;
        private DialoguePerformance _performance;
        private ExpressionProfile _profile;
        private bool _applied;
        private FuXuanLookAtController _lookAt;

        public bool Bind(SkinnedMeshRenderer skin, CharacterRigProfile rig, ExpressionProfile profile,
            DialoguePerformance performance, FuXuanLookAtController lookAt = null)
        {
            _skin = skin;
            _profile = profile;
            _performance = performance;
            _lookAt = lookAt;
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

        private void LateUpdate() => Present(_lookAt != null ? _lookAt.CurrentEyeAnglesDeg.y : 0f);

        internal void Present(float eyePitch)
        {
            if (_skin == null) return;
            Restore();

            for (int slot = 0; slot < _indices.Length; slot++)
                if (_indices[slot] >= 0) _baseline[slot] = _skin.GetBlendShapeWeight(_indices[slot]);

            float blink = _baseline[(int)CanonicalExpression.Blink];
            float wide = 0f, squint = 0f;
            if (_performance?.Active == true)
            {
                var expression = _performance.Face;
                wide = expression.Wide;
                squint = expression.Squint;
                blink *= Mathf.Clamp01(1f - (squint / Mathf.Max(1f, _profile.respondEyes)) * _profile.blinkSuppression);
                Set(CanonicalExpression.Blink, blink);
                Add(CanonicalExpression.BrowRaised, expression.Brow);
                for (int slot = (int)CanonicalExpression.MouthA; slot <= (int)CanonicalExpression.MouthO; slot++)
                {
                    var vowel = (CanonicalExpression)slot;
                    Set(vowel, Mathf.Max(_baseline[slot], _performance.MouthWeight(vowel)));
                }
            }

            Vector2 eyelids = GazeEyelidBlend(eyePitch, wide, squint, blink);
            Add(CanonicalExpression.EyeWide, eyelids.x);
            float squintBudget = Mathf.Max(0f, 100f - blink - _baseline[(int)CanonicalExpression.EyeSquint]);
            Add(CanonicalExpression.EyeSquint, Mathf.Min(eyelids.y, squintBudget));
            _applied = true;
        }

        public static Vector2 GazeEyelidBlend(float eyePitchDegrees, float expressionWide,
            float expressionSquint, float blink)
        {
            float gazeOpen = Mathf.Clamp(-eyePitchDegrees * 0.7f, -10f, 12f);
            float blinkWeight = Mathf.Clamp01(blink / 100f);
            float wide = (expressionWide + Mathf.Max(0f, gazeOpen)) * (1f - blinkWeight);
            float squint = Mathf.Min(expressionSquint + Mathf.Max(0f, -gazeOpen), 100f - blink);
            return new Vector2(wide, squint);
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

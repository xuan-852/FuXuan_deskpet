using System;
using FuXuanPet.Core.M1;
using UnityEngine;

namespace FuXuanPet.Core.M2
{
    [Serializable]
    public struct ExpressionTiming
    {
        [Min(0f)] public float fadeIn;
        [Min(0f)] public float hold;
        [Min(0f)] public float fadeOut;
        public float Length => fadeIn + hold + fadeOut;
    }

    [CreateAssetMenu(menuName = "Fu Xuan/Dialogue Expression Profile")]
    public sealed class ExpressionProfile : ScriptableObject
    {
        [Header("Bubble")]
        [Min(0f)] public float firstCharacterDelay = .14f;
        [Min(0.02f)] public float secondsPerCharacter = .13f;
        [Min(0f)] public float commaPause = .33f;
        [Min(0f)] public float periodPause = .46f;
        [Min(0f)] public float questionPause = .45f;
        [Min(0f)] public float exclamationPause = .39f;
        [Min(0f)] public float ellipsisPause = .60f;
        [Min(0f)] public float readingHold = 1.30f;
        [Min(0f)] public float bubbleFadeIn = .21f;
        [Min(0f)] public float bubbleFadeOut = .32f;
        public Vector2 headOffset = new Vector2(0f, 16f);
        [Min(0f)] public float screenMargin = 16f;
        [Min(100f)] public float bubbleWidth = 390f;
        [Min(60f)] public float bubbleHeight = 102f;
        [Min(12)] public int fontSize = 23;

        [Header("Mouth")]
        public CanonicalExpression[] mouthChannels =
        {
            CanonicalExpression.MouthA, CanonicalExpression.MouthI, CanonicalExpression.MouthU,
            CanonicalExpression.MouthE, CanonicalExpression.MouthO
        };
        [Range(0f, 100f)] public float openingLimit = 66f;
        [Min(1f)] public float mouthDamping = 28f;

        [Header("Expression timing")]
        public ExpressionTiming notice = new ExpressionTiming { fadeIn = .12f, hold = .14f, fadeOut = .26f };
        public ExpressionTiming respond = new ExpressionTiming { fadeIn = .27f, hold = .50f, fadeOut = .35f };
        public ExpressionTiming idleReset = new ExpressionTiming { fadeIn = .10f, hold = .08f, fadeOut = .19f };
        [Range(0f, 100f)] public float noticeBrow = 31f;
        [Range(0f, 100f)] public float noticeEyes = 23f;
        [Range(0f, 100f)] public float respondBrow = 21f;
        [Range(0f, 100f)] public float respondEyes = 23f;
        [Range(0f, 1f)] public float blinkSuppression = .9f;

        [TextArea] public string[] localLines =
        {
            "欸，你在叫我？我在听，慢慢说。",
            "我方才在看那边……现在，我听着。",
            "嗯，我在。有什么想告诉我？"
        };
    }
}

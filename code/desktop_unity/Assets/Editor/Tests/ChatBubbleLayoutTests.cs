using FuXuanPet.Core.M2;
using NUnit.Framework;
using UnityEngine;

namespace FuXuanPet.Tests
{
    public sealed class ChatBubbleLayoutTests
    {
        private GameObject _host;
        private ChatBubble _bubble;
        private ExpressionProfile _profile;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("ChatBubbleLayoutTest");
            _bubble = _host.AddComponent<ChatBubble>();
            _profile = ScriptableObject.CreateInstance<ExpressionProfile>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null) Object.DestroyImmediate(_host);
            if (_profile != null) Object.DestroyImmediate(_profile);
        }

        [Test]
        public void ShortSentence_ProducesCompactSingleLineBubbleWithoutDeadBottomSpace()
        {
            _bubble.RebuildTextures("嗯，我在听。", _profile);

            Assert.That(_bubble.IsMultiLineLayout, Is.False);
            Assert.That(_bubble.BubbleWidth, Is.LessThan(210f),
                "短句气泡应与 294px 角色比例协调，紧凑贴合");
            Assert.That(_bubble.BubbleHeight, Is.EqualTo(Mathf.Ceil(_bubble.TextBlockHeight + _bubble.PaddingY * 2f)).Within(1f),
                "气泡高度应严格等于文本块高度叠加对称上下 Padding，不得保留底部大片死空");
            Assert.That(_bubble.PaddingX, Is.InRange(12f, 15f));
            Assert.That(_bubble.PaddingY, Is.InRange(7f, 9f));
            Assert.That(_bubble.ResolvedFontSize, Is.InRange(14, 22));
        }

        [Test]
        public void LongSentence_WrapsToMultipleLinesWithSymmetricPadding()
        {
            _bubble.RebuildTextures("我方才在观星推演局势，如今既已唤我，便将你想说的事慢慢道来吧。", _profile);

            Assert.That(_bubble.IsMultiLineLayout, Is.True);
            Assert.That(_bubble.BubbleWidth, Is.InRange(180f, 290f),
                "长句气泡宽度应与角色体量协调，不致喧宾夺主");
            Assert.That(_bubble.BubbleHeight, Is.GreaterThan(_bubble.PaddingY * 2f + _bubble.ResolvedFontSize * 2f),
                "长句应自动折行并随文本高度增长");
            Assert.That(_bubble.BubbleHeight, Is.EqualTo(Mathf.Ceil(_bubble.TextBlockHeight + _bubble.PaddingY * 2f)).Within(1f));
        }
    }
}

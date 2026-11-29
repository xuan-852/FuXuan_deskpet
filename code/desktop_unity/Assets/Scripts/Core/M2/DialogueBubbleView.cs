using System;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace FuXuanPet.Core.M2
{
    internal sealed class DialogueBubbleView : IDisposable
    {
        private const int BubbleLayer = 29;
        private const int TailHeight = 10;
        private readonly ExpressionProfile _profile;
        private readonly GameObject _root;
        private readonly RenderTexture _texture;
        private readonly Texture2D _panelTexture, _tailTexture;
        private readonly Font _font;
        private readonly CanvasGroup _opacity;
        private readonly Text _text;
        private readonly RectTransform _tail;
        private readonly NativeLive2DOverlay _overlay;
        public Rect ScreenRect { get; private set; }
        public RenderTexture Texture => _texture;
        public bool Visible => _root.activeSelf;

        public DialogueBubbleView(ExpressionProfile profile)
        {
            _profile = profile;
            int width = Mathf.Clamp(Mathf.RoundToInt(profile.bubbleWidth), 100, Mathf.Max(100, Screen.width));
            int height = Mathf.Clamp(Mathf.RoundToInt(profile.bubbleHeight), 60, Mathf.Max(60, Screen.height));
            _root = new GameObject("Dialogue bubble overlay", typeof(Camera));
            _root.layer = BubbleLayer;
            _root.transform.position = new Vector3(1200f, -700f, -20f);
            var camera = _root.GetComponent<Camera>();
            camera.orthographic = true;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.cullingMask = 1 << BubbleLayer;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            _texture = new RenderTexture(width, height, 16, RenderTextureFormat.ARGB32) { name = "Dialogue bubble RT" };
            _texture.Create();
            camera.targetTexture = _texture;

            var canvasObject = new GameObject("Dialogue canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            canvasObject.layer = BubbleLayer;
            canvasObject.transform.SetParent(_root.transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1f;
            _opacity = canvasObject.GetComponent<CanvasGroup>();
            _opacity.interactable = false;
            _opacity.blocksRaycasts = false;

            Color top = new Color(.155f, .105f, .233f, .97f);
            Color bottom = new Color(.100f, .072f, .153f, .97f);
            Color border = new Color(.62f, .46f, .73f, .98f);
            _panelTexture = UiTextureFactory.GenBubbleTex(width, height - TailHeight, 14f, bottom, top, border);
            var panel = NewGraphic<RawImage>("Bubble panel", canvas.transform);
            Stretch(panel.rectTransform, Vector2.up * TailHeight, Vector2.zero);
            panel.texture = _panelTexture;

            _tailTexture = new Texture2D(18, TailHeight + 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < _tailTexture.height; y++)
            for (int x = 0; x < _tailTexture.width; x++)
                _tailTexture.SetPixel(x, y, Mathf.Abs(x - 8.5f) <= y * .8f ? bottom : Color.clear);
            _tailTexture.Apply();
            var tail = NewGraphic<RawImage>("Bubble pointer", canvas.transform);
            tail.texture = _tailTexture;
            _tail = tail.rectTransform;
            _tail.anchorMin = _tail.anchorMax = new Vector2(.5f, 0f);
            _tail.pivot = new Vector2(.5f, 0f);
            _tail.sizeDelta = new Vector2(18f, TailHeight + 2);

            _font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "DengXian", "SimHei" }, profile.fontSize);
            _text = NewGraphic<Text>("Dialogue text", canvas.transform);
            Stretch(_text.rectTransform, new Vector2(21f, TailHeight + 9f), new Vector2(-21f, -9f));
            _text.font = _font != null ? _font : Resources.GetBuiltinResource<Font>("Arial.ttf");
            _text.fontSize = profile.fontSize;
            _text.resizeTextForBestFit = true;
            _text.resizeTextMinSize = 12;
            _text.resizeTextMaxSize = profile.fontSize;
            _text.alignment = TextAnchor.MiddleLeft;
            _text.color = new Color(.99f, .96f, 1f);
            _text.supportRichText = false;

            _overlay = _root.AddComponent<NativeLive2DOverlay>();
            _root.SetActive(false);
        }

        public void Show(Vector2 head, string visibleText, float opacity)
        {
            if (opacity <= 0f) { Hide(); return; }
            Vector2 point = head + new Vector2(_profile.headOffset.x, -_profile.headOffset.y);
            float marginX = Mathf.Min(_profile.screenMargin, Mathf.Max(0f, (Screen.width - _texture.width) / 2f));
            float marginY = Mathf.Min(_profile.screenMargin, Mathf.Max(0f, (Screen.height - _texture.height) / 2f));
            float left = Mathf.Clamp(point.x - _texture.width / 2f, marginX, Screen.width - _texture.width - marginX);
            float top = Mathf.Clamp(point.y - _texture.height, marginY, Screen.height - _texture.height - marginY);
            ScreenRect = new Rect(Mathf.Round(left), Mathf.Round(top), _texture.width, _texture.height);
            _tail.anchoredPosition = new Vector2(Mathf.Clamp(point.x - left - _texture.width / 2f,
                -_texture.width / 2f + 22f, _texture.width / 2f - 22f), 0f);
            _opacity.alpha = opacity;
            if (_text.text != visibleText) _text.text = visibleText;
            _overlay.SetSource(_texture, ScreenRect, premultipliedAlpha: true);
            if (!_root.activeSelf) _root.SetActive(true);
        }

        public void Hide()
        {
            if (!_root.activeSelf) return;
            _root.SetActive(false);
            _overlay.DisposeOverlay();
        }

        public void Dispose()
        {
            Hide();
            _texture.Release();
            Object.Destroy(_texture);
            Object.Destroy(_panelTexture);
            Object.Destroy(_tailTexture);
            if (_font != null) Object.Destroy(_font);
            Object.Destroy(_root);
        }

        private static T NewGraphic<T>(string name, Transform parent) where T : Graphic
        {
            var child = new GameObject(name, typeof(RectTransform));
            child.layer = BubbleLayer;
            child.transform.SetParent(parent, false);
            var graphic = child.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = min;
            rect.offsetMax = max;
        }
    }
}

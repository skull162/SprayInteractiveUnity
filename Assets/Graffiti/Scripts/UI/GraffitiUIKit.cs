using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Graffiti
{
    /// <summary>Small uGUI widget factory (same look as the V0.1 panel) used by the V0.2 PS Move panels.</summary>
    public sealed class GraffitiUIKit
    {
        public static readonly Color PanelColor = new Color(0.06f, 0.06f, 0.07f, 0.88f);
        public static readonly Color ControlColor = new Color(0.18f, 0.18f, 0.2f, 1f);
        public static readonly Color AccentColor = new Color(1f, 0f, 0.55f, 1f);
        public static readonly Color TextColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        public static readonly Color DimText = new Color(0.62f, 0.62f, 0.66f, 1f);
        public static readonly Color Good = new Color(0.2f, 0.9f, 0.45f, 1f);
        public static readonly Color Warn = new Color(1f, 0.75f, 0.1f, 1f);
        public static readonly Color Bad = new Color(1f, 0.25f, 0.25f, 1f);

        Font font;
        // Loaded on first use (Awake/Start), never from a MonoBehaviour field initializer.
        Font UIFont => font != null ? font : (font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
        readonly List<Action> refreshers = new List<Action>();
        public bool Refreshing { get; private set; }

        public void Refresh()
        {
            Refreshing = true;
            try
            {
                foreach (var r in refreshers) r();
            }
            finally
            {
                Refreshing = false;
            }
        }

        /// <summary>True while a uGUI text field has keyboard focus (keyboard shortcuts must be ignored).</summary>
        public static bool TextInputFocused
        {
            get
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                var go = es != null ? es.currentSelectedGameObject : null;
                if (go == null) return false;
                var f = go.GetComponent<InputField>();
                return f != null && f.isFocused;
            }
        }

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        public Transform Panel(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 position, float width)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = position;
            rt.sizeDelta = new Vector2(width, 100);
            go.GetComponent<Image>().color = PanelColor;
            var layout = go.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(12, 12, 10, 10);
            layout.spacing = 3;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            go.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return go.transform;
        }

        public Transform Group(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var layout = go.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 3;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return go.transform;
        }

        public Text Label(Transform parent, string text, int size, FontStyle style, Color color, float height)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = UIFont;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleLeft;
            t.raycastTarget = false;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            go.GetComponent<LayoutElement>().preferredHeight = height;
            return t;
        }

        public Transform Row(Transform parent, float height)
        {
            var go = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var h = go.GetComponent<HorizontalLayoutGroup>();
            h.spacing = 5;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = true;
            h.childAlignment = TextAnchor.MiddleLeft;
            go.GetComponent<LayoutElement>().preferredHeight = height;
            return go.transform;
        }

        public Button Button(Transform parent, string label, Action onClick, int fontSize = 12, float flexible = 1f)
        {
            var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = ControlColor;
            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(() => onClick());
            go.GetComponent<LayoutElement>().flexibleWidth = flexible;
            var t = Label(go.transform, label, fontSize, FontStyle.Bold, TextColor, 20);
            t.alignment = TextAnchor.MiddleCenter;
            Stretch(t.rectTransform);
            return btn;
        }

        /// <summary>Horizontal bar; returns the fill image (set fillAmount 0..1).</summary>
        public Image Bar(Transform parent, float height, Color fillColor)
        {
            var go = new GameObject("Bar", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = ControlColor;
            var le = go.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.flexibleWidth = 1;
            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(go.transform, false);
            Stretch(fill.GetComponent<RectTransform>());
            var img = fill.GetComponent<Image>();
            img.color = fillColor;
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Horizontal;
            img.sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            img.fillAmount = 0f;
            return img;
        }

        public Slider Slider(Transform parent, string label, float min, float max, Func<float> get, Action<float> set, string format, string unit = "")
        {
            var row = Row(parent, 20);
            var l = Label(row, label, 12, FontStyle.Normal, DimText, 20);
            l.GetComponent<LayoutElement>().preferredWidth = 118;

            var go = new GameObject("Slider", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            go.transform.SetParent(row, false);
            go.GetComponent<LayoutElement>().flexibleWidth = 1;

            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(go.transform, false);
            var bgRt = bg.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0, 0.4f);
            bgRt.anchorMax = new Vector2(1, 0.6f);
            bgRt.offsetMin = bgRt.offsetMax = Vector2.zero;
            bg.GetComponent<Image>().color = ControlColor;

            var fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(go.transform, false);
            var faRt = fillArea.GetComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0, 0.4f);
            faRt.anchorMax = new Vector2(1, 0.6f);
            faRt.offsetMin = Vector2.zero;
            faRt.offsetMax = new Vector2(-6, 0);
            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(fillArea.transform, false);
            var fillRt = fill.GetComponent<RectTransform>();
            fillRt.sizeDelta = Vector2.zero;
            fill.GetComponent<Image>().color = AccentColor;

            var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(go.transform, false);
            var haRt = handleArea.GetComponent<RectTransform>();
            haRt.anchorMin = Vector2.zero;
            haRt.anchorMax = Vector2.one;
            haRt.offsetMin = new Vector2(6, 0);
            haRt.offsetMax = new Vector2(-6, 0);
            var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handle.transform.SetParent(handleArea.transform, false);
            var hRt = handle.GetComponent<RectTransform>();
            hRt.sizeDelta = new Vector2(10, 0);
            handle.GetComponent<Image>().color = Color.white;

            var slider = go.GetComponent<Slider>();
            slider.fillRect = fillRt;
            slider.handleRect = hRt;
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.minValue = min;
            slider.maxValue = max;

            var valueText = Label(row, "", 12, FontStyle.Normal, TextColor, 20);
            valueText.alignment = TextAnchor.MiddleRight;
            valueText.GetComponent<LayoutElement>().preferredWidth = 52;

            slider.onValueChanged.AddListener(v =>
            {
                if (Refreshing) return;
                set(v);
                valueText.text = v.ToString(format) + unit;
            });
            refreshers.Add(() =>
            {
                float v = get();
                slider.SetValueWithoutNotify(v);
                valueText.text = v.ToString(format) + unit;
            });
            return slider;
        }

        public Toggle Toggle(Transform parent, string label, Func<bool> get, Action<bool> set)
        {
            var row = Row(parent, 20);
            var go = new GameObject("Toggle", typeof(RectTransform), typeof(Toggle), typeof(LayoutElement));
            go.transform.SetParent(row, false);
            var le = go.GetComponent<LayoutElement>();
            le.preferredWidth = 20;
            le.preferredHeight = 20;
            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(go.transform, false);
            Stretch(bg.GetComponent<RectTransform>());
            bg.GetComponent<Image>().color = ControlColor;
            var check = new GameObject("Checkmark", typeof(RectTransform), typeof(Image));
            check.transform.SetParent(bg.transform, false);
            var cRt = check.GetComponent<RectTransform>();
            Stretch(cRt);
            cRt.offsetMin = new Vector2(4, 4);
            cRt.offsetMax = new Vector2(-4, -4);
            check.GetComponent<Image>().color = AccentColor;
            var toggle = go.GetComponent<Toggle>();
            toggle.targetGraphic = bg.GetComponent<Image>();
            toggle.graphic = check.GetComponent<Image>();
            var l = Label(row, label, 12, FontStyle.Normal, DimText, 20);
            l.GetComponent<LayoutElement>().flexibleWidth = 1;
            toggle.onValueChanged.AddListener(v =>
            {
                if (Refreshing) return;
                set(v);
            });
            refreshers.Add(() => toggle.SetIsOnWithoutNotify(get()));
            return toggle;
        }
    }
}

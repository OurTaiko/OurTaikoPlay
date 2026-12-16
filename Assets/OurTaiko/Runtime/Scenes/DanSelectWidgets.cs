using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The 段位道場 select's page tabs (ローカル / Fanmade / Database); the もどる button is DanBackButton and
    /// the 外伝 code entry CodeEntry below. All are built at run time over the saved scene, in its
    /// 1920×1080 top-left pixels, in the UI face of each text (SkinUi.UseUiFont).
    /// </summary>
    public sealed class PageTabs
    {
        /// <summary>
        /// The tabs' place and size.
        /// Stacked right of the ribbon, above the yellow board (where the arcade has its OK button and
        /// timer): the ribbon's 20 places end at x 1544, the board's top is at y 182.
        /// </summary>
        public const float Left = 1640, Top = 24, Width = 240, Height = 40, Gap = 8;
        public readonly RectTransform root;
        public readonly List<TextMeshProUGUI> labels = new List<TextMeshProUGUI>();
        public readonly List<Image> backs = new List<Image>();

        public PageTabs(RectTransform canvas, IReadOnlyList<string> titles, Action<int> tapped)
        {
            root = DanSelectUi.Rect("PageTabs", canvas, Left, Top, Width, titles.Count * (Height + Gap) - Gap);
            for (int i = 0; i < titles.Count; i++)
            {
                int index = i;
                var back = DanSelectUi.Box("Tab" + i, root, 0, i * (Height + Gap), Width, Height, new Color(0, 0, 0, 0.55f));
                var label = DanSelectUi.Text("Label", back.rectTransform, titles[i], 26, 0, 0, Width, Height);
                var hit = back.gameObject.AddComponent<PointerRelay>();
                hit.Clicked = () => tapped(index);
                backs.Add(back);
                labels.Add(label);
            }
        }

        /// <summary>Lights the current page's tab and dims the others.</summary>
        public void Show(int current)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                bool on = i == current;
                labels[i].color = on ? Color.white : new Color(1, 1, 1, 0.55f);
                backs[i].color = on ? new Color(0.1f, 0.45f, 0.3f, 0.9f) : new Color(0, 0, 0, 0.55f);
            }
        }
    }

    /// <summary>
    /// The 段位道場 select's もどる button: the back key for a player who has none. A touch screen has no
    /// Esc, and iOS no system back gesture, so without it the only way out of the screen was to quit
    /// the game (issue #240). It is always shown, as the page tabs are, and built the same way.
    /// </summary>
    public sealed class DanBackButton
    {
        /// <summary>
        /// The corner left of the ribbon, level with the page tabs' top: the first chip's centre is at
        /// DanSelectScene.RibbonLeft (220) and its arrow reaches x 115, so the button ends at 108.
        /// </summary>
        public const float Left = 8, Top = 24, Width = 100, Height = 100;
        public readonly RectTransform root;
        public readonly TextMeshProUGUI label;
        public readonly PointerRelay hit;

        public DanBackButton(RectTransform canvas, Action tapped)
        {
            var back = DanSelectUi.Box("BackButton", canvas, Left, Top, Width, Height, new Color(0, 0, 0, 0.55f));
            root = back.rectTransform;
            label = DanSelectUi.Text("Label", root, L10n.Get("Common", "back"), 26, 0, 0, Width, Height);
            hit = back.gameObject.AddComponent<PointerRelay>();
            hit.Clicked = tapped;
        }
    }

    /// <summary>
    /// The 外伝 code entry: a scrim over the whole screen (a tap on it cancels) and a box with the
    /// page's title, a field for six letters and digits (typed letters become capitals), a message
    /// line and a hint. Hidden until Open.
    /// </summary>
    public sealed class CodeEntry
    {
        public readonly RectTransform root;
        public readonly TMP_InputField field;
        public readonly TextMeshProUGUI title, message;
        readonly Action<string> submit;

        /// <param name="submit">Takes the typed text when the field is submitted (Enter).</param>
        /// <param name="cancel">A tap on the scrim.</param>
        /// <param name="keyConsumed">Called when the field ends an edit: the key that ended it was the field's.</param>
        public CodeEntry(RectTransform canvas, Action<string> submit, Action cancel, Action keyConsumed)
        {
            this.submit = submit;
            root = DanSelectUi.Rect("CodeEntry", canvas, 0, 0, 1920, 1080);
            var scrim = DanSelectUi.Box("Scrim", root, 0, 0, 1920, 1080, new Color(0, 0, 0, 0.6f));
            scrim.gameObject.AddComponent<PointerRelay>().Clicked = cancel;
            var box = DanSelectUi.Box("Box", root, 560, 300, 800, 320, new Color(0.08f, 0.08f, 0.1f, 0.96f));
            title = DanSelectUi.Text("Title", box.rectTransform, L10n.Get("Dan", "code.title"), 36, 0, 24, 800, 50);
            // TMP's stock input field, restyled: six capitals, wide spacing, the UI face.
            var resources = new TMP_DefaultControls.Resources();
            var fieldObject = TMP_DefaultControls.CreateInputField(resources);
            fieldObject.name = "Code";
            var rect = fieldObject.GetComponent<RectTransform>();
            rect.SetParent(box.rectTransform, false);
            DanSelectUi.Place(rect, 160, 100, 480, 80);
            field = fieldObject.GetComponent<TMP_InputField>();
            field.characterLimit = 6;
            field.contentType = TMP_InputField.ContentType.Alphanumeric;
            field.onValueChanged.AddListener(v => { string up = v.ToUpperInvariant(); if (up != v) field.text = up; });
            field.onSubmit.AddListener(v => submit(v));
            field.onEndEdit.AddListener(_ => keyConsumed());
            var image = fieldObject.GetComponent<Image>();
            image.color = new Color(1, 1, 1, 0.95f);
            foreach (var text in fieldObject.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                text.fontSize = 40;
                text.characterSpacing = 20;
                text.alignment = TextAlignmentOptions.Center;
                text.color = text == field.textComponent ? new Color(0.1f, 0.1f, 0.1f) : new Color(0.5f, 0.5f, 0.5f);
                // Dark text on the white field: the plain face, no outline.
                UiFonts.Use(text, outlined: false);
            }
            if (field.placeholder is TextMeshProUGUI placeholder) placeholder.text = "ABC123";
            message = DanSelectUi.Text("Message", box.rectTransform, "", 24, 0, 200, 800, 40);
            var hint = DanSelectUi.Text("Hint", box.rectTransform, L10n.Get("Dan", "code.hint"), 22, 0, 250, 800, 40);
            hint.color = new Color(1, 1, 1, 0.6f);
            root.gameObject.SetActive(false);
        }

        /// <summary>Shows the entry, empty, for the page named and puts the caret in its field.</summary>
        public void Open(string pageTitle)
        {
            title.text = L10n.Format("Dan", "code.titleFor", pageTitle);
            field.text = "";
            field.interactable = true;
            message.text = "";
            root.gameObject.SetActive(true);
            field.ActivateInputField();
        }

        public void Close()
        {
            field.DeactivateInputField();
            root.gameObject.SetActive(false);
        }

        public void Say(string text) => message.text = text;
    }

    /// <summary>
    /// The 段位 plates' lettering. The plaque art (yellow_box/frame, loading_dan/plaque, 280×560) is
    /// opaque in x 24..257, y 34..524 (measured on the texture): its wood is centred 140.5 px in and
    /// 279 px down, so a name centred there sits on the wood, not on the image's frame.
    /// </summary>
    public static class DanPlateText
    {
        public const float WoodCenterX = 140.5f, WoodCenterY = 279;
        /// <summary>
        /// The wood's centre on screen, for this and LoadingPlateCenter below: the select plate at
        /// (117, 171), the loading plaque at (1557, 40).
        /// </summary>
        public static readonly Vector2 SelectPlateCenter = new Vector2(117 + WoodCenterX, 171 + WoodCenterY);
        public static readonly Vector2 LoadingPlateCenter = new Vector2(1557 + WoodCenterX, 40 + WoodCenterY);
        public const float PlateWidth = 200, PlateHeight = 440, PlateFontMax = 96, PlateFontMin = 36;
        /// <summary>
        /// The arcade's chip (TaikoNauts screenshot, in 1920×1080 px) writes each character about 35 px
        /// wide and 32 tall, their tops 40 px apart, the pair centred 0.65 of the way down the chip;
        /// at the ribbon's ChipScale that is this size and pitch.
        /// </summary>
        public const float ChipFontSize = 43, ChipFontMin = 10, ChipTextTop = 72, ChipTextHeight = 112;
        /// <summary>The distance between two lines' baselines, in em (Write).</summary>
        public const float PlateLinePitch = 1.35f, ChipLinePitch = 1.07f;

        /// <summary>A name's characters one per line.</summary>
        public static string Vertical(string name) => string.Join("\n", (name ?? "").Where(c => !char.IsWhiteSpace(c)).Select(c => c.ToString()));

        /// <summary>
        /// Writes a name top to bottom with its lines pitch em apart. TMP's lineSpacing (1/100 em) adds
        /// to the face's own line height, which differs from face to face (2 em in the Japanese
        /// face, 1.28 em in the Chinese one), so it is set for the face this name is drawn in.
        /// </summary>
        public static void Write(TMP_Text text, string name, float pitch)
        {
            string stacked = Vertical(name);
            var face = UiFonts.FaceFor(stacked).font.faceInfo;
            text.lineSpacing = (pitch - face.lineHeight / face.pointSize) * 100;
            if (text.text != stacked) text.text = stacked;
        }

        /// <summary>A name written top to bottom in the plate, as large as fits its height.</summary>
        public static void StylePlate(TextMeshProUGUI text, Vector2 center)
        {
            var rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(center.x, -center.y);
            rect.sizeDelta = new Vector2(PlateWidth, PlateHeight);
            text.enableAutoSizing = true;
            text.fontSizeMin = PlateFontMin;
            text.fontSizeMax = PlateFontMax;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
        }

        /// <summary>A chip's two characters, big and close together, in the lower part of the folder.</summary>
        public static void StyleChip(TextMeshProUGUI text)
        {
            var rect = text.rectTransform;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -(ChipTextTop + ChipTextHeight / 2));
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, ChipTextHeight);
            // Two characters at full size; a longer name (a local course's own) shrinks to fit.
            text.enableAutoSizing = true;
            text.fontSizeMin = ChipFontMin;
            text.fontSizeMax = ChipFontSize;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
        }
    }

    /// <summary>
    /// The 自己ベスト lines under the exam conditions (dan_select "自己ベスト" rows): a small label
    /// at the left and the best value at the right, each a child of its condition's caption and
    /// as wide as it, so they line up with the caption however the board is laid out.
    /// </summary>
    public sealed class ExamBestLines
    {
        public static string Label => L10n.Get("Dan", "select.best");
        const float LineHeight = 30, LabelSize = 20, ValueSize = 26, Below = 50, LabelInset = 12;
        /// <summary>
        /// The gauge box art (exam_gauge_box) carries a white pill at its foot for this line (its
        /// rows 735..762 on screen, the caption's top at 668.5): the line sits on the pill.
        /// </summary>
        const float GaugeBelow = 64.5f;
        public readonly TextMeshProUGUI gaugeLabel, gaugeValue;
        public readonly TextMeshProUGUI[][] labels, values;

        public ExamBestLines(DanSelectView view)
        {
            gaugeLabel = Make("BestLabel", view.gaugeCaption, Label, LabelSize, TextAlignmentOptions.Left, GaugeBelow);
            gaugeValue = Make("BestValue", view.gaugeCaption, "", ValueSize, TextAlignmentOptions.Right, GaugeBelow);
            labels = new TextMeshProUGUI[view.examRows.Length][];
            values = new TextMeshProUGUI[view.examRows.Length][];
            for (int i = 0; i < view.examRows.Length; i++)
            {
                var row = view.examRows[i];
                labels[i] = new TextMeshProUGUI[row.captions.Length];
                values[i] = new TextMeshProUGUI[row.captions.Length];
                for (int k = 0; k < row.captions.Length; k++)
                {
                    labels[i][k] = Make("BestLabel", row.captions[k], Label, LabelSize, TextAlignmentOptions.Left);
                    values[i][k] = Make("BestValue", row.captions[k], "", ValueSize, TextAlignmentOptions.Right);
                }
            }
        }

        /// <summary>
        /// A line Below the caption's top, spanning the caption's width (its own text is right-aligned,
        /// so the value's right edge is the caption's).
        /// </summary>
        static TextMeshProUGUI Make(string name, TextMeshProUGUI caption, string text, float size, TextAlignmentOptions alignment, float below = Below)
        {
            var label = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            var rect = label.rectTransform;
            rect.SetParent(caption.rectTransform, false);
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = new Vector2(1, 1);
            rect.pivot = new Vector2(0.5f, 1);
            rect.anchoredPosition = new Vector2(0, -below);
            rect.sizeDelta = new Vector2(0, LineHeight);
            label.fontSize = size;
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            label.color = caption.color;
            label.margin = alignment == TextAlignmentOptions.Left ? new Vector4(LabelInset, 0, 0, 0) : Vector4.zero;
            label.text = text;
            // The face's shared outline material, as the caption has: a material of its own
            // (TMP's outlineWidth makes one) would keep one face's atlas when the text moves to another.
            label.UseUiFont();
            return label;
        }

        /// <summary>The best under the gauge's condition; value null hides its line.</summary>
        public void ShowGauge(string value)
        {
            gaugeValue.text = value ?? "";
            gaugeLabel.gameObject.SetActive(value != null);
            gaugeValue.gameObject.SetActive(value != null);
        }

        /// <summary>The best under a segment of an exam row; value null hides the segment's line.</summary>
        public void ShowRow(int row, int segment, string value)
        {
            labels[row][segment].gameObject.SetActive(value != null);
            values[row][segment].gameObject.SetActive(value != null);
            values[row][segment].text = value ?? "";
        }
    }

    /// <summary>Builders for the pieces above, in top-left pixels of their parent.</summary>
    static class DanSelectUi
    {
        /// <summary>A top-left anchored rectangle at (x, y) of the design's 1920×1080.</summary>
        public static RectTransform Rect(string name, RectTransform parent, float x, float y, float width, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            Place(rect, x, y, width, height);
            return rect;
        }

        /// <summary>Anchors and pivots a rect at its parent's top left, its corner at (x, y).</summary>
        public static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        public static Image Box(string name, RectTransform parent, float x, float y, float width, float height, Color color)
        {
            var image = Rect(name, parent, x, y, width, height).gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        /// <summary>A centred one-line label in the UI face that takes no pointer.</summary>
        public static TextMeshProUGUI Text(string name, RectTransform parent, string text, float size, float x, float y, float width, float height)
        {
            var label = Rect(name, parent, x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            label.fontSize = size;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            label.text = text;
            label.UseUiFont();
            return label;
        }
    }
}

using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The 段位道場 select's corner label: which pack is on the ribbon, and whether it is a formal one. A
    /// tap on it opens the pack list, as 「更多」 does. Built at run time over the saved scene, in its
    /// 1920×1080 top-left pixels, as the back button (DanBackButton) is.
    /// </summary>
    public sealed class DanPackLabel
    {
        /// <summary>
        /// Right of the ribbon, above the yellow board (where the arcade has its OK button and timer):
        /// the ribbon's 20 places end at x 1544, the board's top is at y 182.
        /// </summary>
        public const float Left = 1610, Top = 24, Width = 286, Height = 136;
        const float Pad = 18, NameTop = 50, TagHeight = 32;
        public readonly RectTransform root;
        public readonly TextMeshProUGUI name;
        public readonly PointerRelay hit;
        readonly Image formal;

        public DanPackLabel(RectTransform canvas, Action tapped)
        {
            var back = SettingsShapes.Box("PackLabel", canvas, new Color(0, 0, 0, 0.62f), 20);
            back.raycastTarget = true;
            root = back.rectTransform;
            root.sizeDelta = new Vector2(Width, Height);
            root.TopLeft(Left, Top);
            var caption = Text("Caption", root, 22, Pad, 10, Width - Pad * 2, 32);
            caption.color = new Color(1, 1, 1, 0.7f);
            caption.alignment = TextAlignmentOptions.Left;
            caption.text = L10n.Get("Dan", "pack.caption");
            // Two lines, the letters as large as fit them.
            name = Text("Name", root, 32, Pad, NameTop, Width - Pad * 2, Height - NameTop - 10);
            name.textWrappingMode = TextWrappingModes.Normal;
            name.enableAutoSizing = true;
            name.fontSizeMin = 14;
            name.fontSizeMax = 32;
            string word = L10n.Get("Dan", "pack.formal");
            formal = SettingsShapes.Box("Formal", root, GlassPalette.Accent, TagHeight / 2);
            var tag = Text("Word", formal.transform, 20, 0, 0, 0, TagHeight);
            tag.text = word;
            float width = Mathf.Ceil(tag.GetPreferredValues(word).x) + 28;
            tag.rectTransform.sizeDelta = new Vector2(width, TagHeight);
            tag.rectTransform.TopLeft(0, 0);
            formal.rectTransform.sizeDelta = new Vector2(width, TagHeight);
            formal.rectTransform.TopLeft(Width - Pad - width, 11);
            hit = root.gameObject.AddComponent<PointerRelay>();
            hit.Clicked = tapped;
        }

        static TextMeshProUGUI Text(string name, Transform parent, float size, float x, float y, float width, float height)
        {
            var text = SkinUi.Text(name, parent, size);
            text.UseCommonFont();
            text.rectTransform.sizeDelta = new Vector2(width, height);
            text.rectTransform.TopLeft(x, y);
            return text;
        }

        /// <summary>Names the pack on the ribbon; without one the label is hidden.</summary>
        public void Show(DanPack pack, string language)
        {
            root.gameObject.SetActive(pack != null);
            if (pack == null) return;
            name.text = pack.Title(language);
            formal.gameObject.SetActive(pack.Formal);
        }
    }

    /// <summary>
    /// The 段位道場 select's back button: the back key for a player who has none. A touch screen has no
    /// Esc, and iOS no system back gesture, so without it the only way out of the screen was to quit
    /// the game (issue #240). A round icon button (RoundButton) with the back arrow, always shown, as
    /// the pack label is, and built the same way.
    /// </summary>
    public sealed class DanBackButton
    {
        /// <summary>
        /// The corner left of the ribbon, level with the pack label's top: the first chip's centre is at
        /// DanSelectScene.RibbonLeft (220) and its arrow reaches x 115, so the button ends at 104.
        /// </summary>
        public const float Left = 24, Top = 24, Size = RoundButton.DesignSize;
        public readonly RectTransform root;
        public readonly PointerRelay hit;

        public DanBackButton(RectTransform canvas, Action tapped)
        {
            root = new RoundButton("BackButton", canvas, Size).DrawBack().root;
            root.TopLeft(Left, Top);
            hit = root.gameObject.AddComponent<PointerRelay>();
            hit.Clicked = tapped;
        }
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
        /// The result's plate, at (64, 57), has the name twice: large, between the wood's top edge (y 91,
        /// 105 in the dip at its middle) and the small one across its foot (centred at y 477), clear of
        /// both by its outline; the small one within the wood's face, 180 px wide there.
        /// </summary>
        public const float ResultNameTop = 120, ResultNameBottom = 438, ResultFontMax = 120, ResultFootWidth = 172;
        /// <summary>
        /// The arcade's chip (TaikoNauts screenshot, in 1920×1080 px) writes each character about 35 px
        /// wide and 32 tall, their tops 40 px apart, the pair centred 0.65 of the way down the chip;
        /// at the ribbon's ChipScale that is this size and pitch.
        /// </summary>
        public const float ChipFontSize = 43, ChipFontMin = 10, ChipTextTop = 72, ChipTextHeight = 112;
        /// <summary>The distance between two lines' baselines, in em (Write).</summary>
        public const float PlateLinePitch = 1.35f, ChipLinePitch = 1.07f;
        /// <summary>What WriteMore keeps clear either side: of the plate's wood, and of the chip's own face.</summary>
        public const float PlateMoreMargin = 32, ChipMoreMargin = 14;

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
            text.margin = Vector4.zero;
            if (text.text != stacked) text.text = stacked;
        }

        /// <summary>
        /// 「更多」, stacked as the names are; in Latin letters, a word of thin small ones that way, it is
        /// written across instead, as large as fits between `margin` px either side.
        /// </summary>
        public static void WriteMore(TMP_Text text, string label, float pitch, float margin)
        {
            if (label.Any(c => c > 127)) { Write(text, label, pitch); return; }
            text.margin = new Vector4(margin, 0, margin, 0);
            if (text.text != label) text.text = label;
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

        /// <summary>
        /// Writes the result plate's large name: as large as its characters fit between ResultNameTop and
        /// ResultNameBottom, and centred there by what is drawn. TMP's own auto size and centring go by the
        /// face's line box (2 em in the Japanese face), which is not where the characters are.
        /// </summary>
        public static void WriteResultPlate(TMP_Text text, string name)
        {
            const float height = ResultNameBottom - ResultNameTop;
            Write(text, name, PlateLinePitch);
            int lines = text.text.Count(c => c == '\n') + 1;
            text.enableAutoSizing = false;
            text.fontSize = Mathf.Min(ResultFontMax, height / (1 + PlateLinePitch * (lines - 1)));
            text.alignment = TextAlignmentOptions.Midline;
            text.rectTransform.anchoredPosition = new Vector2(64 + WoodCenterX, -(ResultNameTop + height / 2));
            text.rectTransform.sizeDelta = new Vector2(PlateWidth, height);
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
}

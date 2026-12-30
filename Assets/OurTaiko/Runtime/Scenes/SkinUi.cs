using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Runtime helpers for the 1920x1080 Nijiiro stage: positions are the skin's top-left pixel
    /// coordinates, every element is anchored to the stage's top-left corner and the Canvas scales it.
    /// </summary>
    public static class SkinUi
    {
        /// <summary>A new child anchored to its parent's top-left corner, with its pivot in its middle.</summary>
        public static RectTransform Rect(string name, Transform parent, float width = 0, float height = 0)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        /// <summary>
        /// A new Image, of the sprite's own size unless one is given; no raycast target, and sliced
        /// when the sprite has borders.
        /// </summary>
        public static Image Image(string name, Transform parent, Sprite sprite, float width = -1, float height = -1)
        {
            var rect = Rect(name, parent,
                width >= 0 ? width : sprite != null ? sprite.rect.width : 0,
                height >= 0 ? height : sprite != null ? sprite.rect.height : 0);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            if (sprite != null && sprite.border != Vector4.zero) image.type = UnityEngine.UI.Image.Type.Sliced;
            return image;
        }

        /// <summary>Centre of a child of a stage-anchored parent, in skin pixels (y grows downwards).</summary>
        public static void Center(this RectTransform rect, float x, float y) => rect.anchoredPosition = new Vector2(x, -y);
        /// <summary>The same by the element's top-left corner.</summary>
        public static void TopLeft(this RectTransform rect, float x, float y)
            => rect.anchoredPosition = new Vector2(x + rect.sizeDelta.x * rect.pivot.x, -y - rect.sizeDelta.y * (1 - rect.pivot.y));

        /// <summary>Sets a graphic's alpha and stops drawing it when that is 0.001 or less.</summary>
        public static void Alpha(this Graphic graphic, float alpha)
        {
            var color = graphic.color;
            color.a = alpha;
            graphic.color = color;
            graphic.enabled = alpha > 0.001f;
        }

        /// <summary>
        /// The outline of light text, as a fraction of the em.
        /// Text is drawn in the UI face of its script (UiFonts), one face per text. Light text gets an
        /// opaque black outline; text that is itself black (or near-black) gets none. TMP outline widths
        /// are a fraction of the em, so the border follows each text's font size and scale.
        /// </summary>
        public const float OutlineWidth = 0.125f;

        /// <summary>A new line of white text in the UI face: centred, not wrapped, in a box 1200 wide.</summary>
        public static TextMeshProUGUI Text(string name, Transform parent, float size)
        {
            var rect = Rect(name, parent, 1200, size * 1.6f);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.fontSize = size;
            text.UseUiFont();
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            text.color = Color.white;
            return text;
        }

        /// <summary>Whether a colour's luminance is under 0.3: text of it gets no outline.</summary>
        public static bool IsDark(Color color) => 0.2126f * color.r + 0.7152f * color.g + 0.0722f * color.b < 0.3f;

        /// <summary>
        /// Binds the UI face of the text's script and, by the text's colour, its outline or plain shared
        /// material (never a per-text instance). Call again after changing a text between light and dark.
        /// </summary>
        public static void UseUiFont(this TMP_Text text)
        {
            UiFonts.Use(text, outlined: !IsDark(text.color));
            text.UpdateMeshPadding();
        }

        /// <summary>
        /// The same in the one face of the game's own panels (UiFonts.UseCommon), for text that is not part
        /// of the arcade's picture.
        /// </summary>
        public static void UseCommonFont(this TMP_Text text)
        {
            UiFonts.UseCommon(text, outlined: !IsDark(text.color));
            text.UpdateMeshPadding();
        }

        /// <summary>
        /// Spaces letters evenly apart (in 1/100 em). Kerning goes off: TMP drops the spacing between two
        /// letters the font kerns, and which pairs it knows depends on what has been drawn before.
        /// </summary>
        public static void SpaceLetters(this TMP_Text text, float spacing)
        {
            text.characterSpacing = spacing;
            text.fontFeatures = text.fontFeatures.Where(f => f != OTL_FeatureTag.kern).ToList();
        }

        /// <summary>Arcade EditText boxes squeeze long text horizontally down to the box width.</summary>
        public static void Squeeze(this TMP_Text text, float maxWidth, float minScale = 0)
        {
            text.rectTransform.localScale = Vector3.one;
            UiFonts.Attach(text); // measure the face the text will be drawn in
            float width = text.preferredWidth;
            float scale = width > maxWidth && width > 0 ? Mathf.Max(minScale, maxWidth / width) : 1;
            text.rectTransform.localScale = new Vector3(scale, 1, 1);
        }

        /// <summary>Shrinks long text evenly, keeping its proportions, down to the width.</summary>
        /// <returns>The width drawn.</returns>
        public static float Shrink(this TMP_Text text, float maxWidth)
        {
            text.rectTransform.localScale = Vector3.one;
            UiFonts.Attach(text); // measure the face the text will be drawn in
            float width = text.preferredWidth;
            float scale = width > maxWidth && width > 0 ? maxWidth / width : 1;
            text.rectTransform.localScale = new Vector3(scale, scale, 1);
            return width * scale;
        }

        public static double CubicOut(double t) => 1 - System.Math.Pow(1 - System.Math.Min(1, System.Math.Max(0, t)), 3);
    }
}

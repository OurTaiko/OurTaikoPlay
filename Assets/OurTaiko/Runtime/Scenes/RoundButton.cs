using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The game's round icon button: a white disc with a dark rim on a drop shadow, its icon in the
    /// rim's ink. Entry's feedback and GitHub buttons (EntryAbout), the play screens' pause button
    /// and the 段位道場 select's back button are this one look. While the pointer holds it, its face
    /// sinks and turns yellow (PressedFace). It only draws: whoever makes one puts it in place and
    /// takes its taps.
    /// </summary>
    public sealed class RoundButton
    {
        /// <summary>The button size the look's measures are given for; another size scales them.</summary>
        public const float DesignSize = 80;
        const float Rim = 5, Drop = 5, Sink = 4;
        public static readonly Color Ink = new Color32(0x1A, 0x1A, 0x1A, 0xFF), PressedFill = new Color32(0xFF, 0xE9, 0x4D, 0xFF),
            DisabledFill = new Color32(0xC8, 0xC8, 0xC8, 0xFF), DropShadow = new Color(0, 0, 0, 0.35f);

        public readonly RectTransform root, face;
        public readonly Image fill;
        public readonly PressedFace press;
        /// <summary>The button's pixels per design pixel.</summary>
        readonly float unit;
        readonly float half;

        /// <summary>A new button `size` across under `parent`, anchored to its top-left corner (SkinUi.Rect).</summary>
        public RoundButton(string name, Transform parent, float size) : this(SkinUi.Rect(name, parent, size, size)) { }

        /// <summary>Draws the look over a rect that is already there, as wide as it, and makes it take the pointer.</summary>
        public RoundButton(RectTransform root)
        {
            this.root = root;
            float size = root.rect.width;
            half = size / 2;
            unit = size / DesignSize;
            SettingsShapes.Dot("Shadow", root, DropShadow, size).rectTransform.Center(half, half + Drop * unit);
            face = SkinUi.Rect("Face", root, size, size);
            face.Center(half, half);
            SettingsShapes.Dot("Rim", face, Ink, size).rectTransform.Center(half, half);
            fill = SettingsShapes.Dot("Fill", face, Color.white, size - 2 * Rim * unit);
            fill.rectTransform.Center(half, half);
            press = PressedFace.On(root, face, fill, PressedFill, Sink * unit);
        }

        /// <summary>
        /// Gives a saved scene's Button the look: its own picture and outline go (its place, size and
        /// hit area stay), and the Button tints the disc itself, yellow while pressed and grey while
        /// it cannot be pressed.
        /// </summary>
        public static RoundButton Over(Button button)
        {
            foreach (var outline in button.GetComponents<Outline>()) outline.enabled = false;
            var look = new RoundButton((RectTransform)button.transform);
            look.press.fill = null; // the Button tints it
            look.press.gate = button;
            var colors = button.colors;
            colors.normalColor = colors.highlightedColor = colors.selectedColor = Color.white;
            colors.pressedColor = PressedFill;
            colors.disabledColor = DisabledFill;
            button.colors = colors;
            button.transition = Selectable.Transition.ColorTint;
            button.targetGraphic = look.fill;
            return look;
        }

        /// <summary>Puts a picture in the rim's ink in the middle of the face, `size` design pixels across.</summary>
        public Image Picture(Sprite sprite, float size)
        {
            var image = SkinUi.Image("Icon", face, sprite, size * unit, size * unit);
            image.color = Ink;
            image.rectTransform.Center(half, half);
            return image;
        }

        /// <summary>Draws the pause sign: two upright bars.</summary>
        public RoundButton DrawPause()
        {
            Bar("PauseLeft", -10, 0, 10, 32, 3, 0);
            Bar("PauseRight", 10, 0, 10, 32, 3, 0);
            return this;
        }

        /// <summary>Draws the back sign: an arrow pointing left, its head's two strokes meeting the shaft's end.</summary>
        public RoundButton DrawBack()
        {
            Bar("ArrowShaft", 0, 0, 44, 8, 4, 0);
            Bar("ArrowUpper", -10, 8, 30.6f, 8, 4, 45);
            Bar("ArrowLower", -10, -8, 30.6f, 8, 4, -45);
            return this;
        }

        /// <summary>
        /// One rounded bar of a drawn sign, in the rim's ink: its middle at (x, y) design pixels from
        /// the face's middle (y up), turned `angle` degrees anticlockwise.
        /// </summary>
        void Bar(string name, float x, float y, float width, float height, float radius, float angle)
        {
            var bar = SettingsShapes.Box(name, face, Ink, radius * unit);
            bar.rectTransform.sizeDelta = new Vector2(width, height) * unit;
            bar.rectTransform.Center(half + x * unit, half - y * unit);
            bar.rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
        }
    }
}

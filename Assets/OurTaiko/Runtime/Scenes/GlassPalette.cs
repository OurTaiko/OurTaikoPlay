using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The colours of a dark plate of frosted glass (GlassBackdrop) and what lies on it: the login
    /// panel, the song search. The text on it is drawn plain: the black outline the Nijiiro screens
    /// give light text is not this plate's look. The wash is nearly all of the plate: the project
    /// blends in linear light, where a bright screen behind stays bright through anything thinner.
    /// </summary>
    public static class GlassPalette
    {
        public static readonly Color Ink = Hex(0xF4F7FB), Muted = Hex(0xB4C0D6), Accent = Hex(0x5B9DFF), Warn = Hex(0xFF9A8C),
            // A box on the plate, and one that is lit (under the cursor, pressed).
            Faint = new Color(1, 1, 1, 0.06f), Lit = new Color(1, 1, 1, 0.14f),
            Glass = new Color(0.08f, 0.1f, 0.17f, 0.9f), Rim = new Color(1, 1, 1, 0.22f), Line = new Color(1, 1, 1, 0.16f),
            // Over the screen around the plate.
            Shade = new Color(0.01f, 0.02f, 0.05f, 0.34f);
        /// <summary>The plate's corner, in design pixels.</summary>
        public const float Corner = 44;

        public static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1);
    }
}

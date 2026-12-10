using System;

namespace OurTaiko
{
    /// <summary>
    /// Nijiiro Scripts/global/nameplate.lua: the 408x96 plate canvas, its text boxes and the rainbow band.
    /// Coordinates are canvas pixels from the top-left; the single local player always has the 1P badge.
    /// </summary>
    public static class NameplateLayout
    {
        public const float Width = 408, Height = 96;
        /// <summary>Every text_name rect is 190 wide, text_title 215; OutlinedText spacing 2.</summary>
        public const float NameBoxWidth = 190, TitleBoxWidth = 215, TextSpacing = 2;
        /// <summary>
        /// Font sizes and row positions of the title and the name; the constants below likewise.
        /// nameplate.lua puts the title at y 34.5 and the name at 67.5 / 53, but TMP's line box sits
        /// the glyphs lower than the original's text, so the rows are raised to centre the glyphs in
        /// the band and the name box (measured on NameplatePlay.png, 2026-10-22).
        /// </summary>
        public const float TitleFontSize = 22;
        const float NameFontSize = 24, LargeNameFontSize = 30;
        const float TitleLift = 2.5f, NameLift = 3, LargeNameLift = 7;
        public const float TitleX = 226.5f, TitleY = 34.5f - TitleLift;
        /// <summary>
        /// A title's icon stands on the band's right end, from x 280 on (the set's own rule, checked by
        /// Tools/nameplate-samples/lumen); the title's text keeps IconGap left of where its picture
        /// really starts, and is never squeezed further than an icon starting at IconFrom would.
        /// </summary>
        public const float IconFrom = 280, IconGap = 4;

        /// <summary>
        /// How wide a title's text may be in its box (centre x and width, as a layout row gives them):
        /// the whole box, or with an icon starting at `iconLeft` only as wide as stays clear of it,
        /// still centred on x.
        /// </summary>
        public static float TitleRoom(float x, float boxWidth, float? iconLeft) =>
            iconLeft is float left ? Math.Max(0, Math.Min(boxWidth, 2 * (Math.Max(left, IconFrom) - IconGap - x))) : boxWidth;

        /// <summary>Apply the same TMP baseline correction at a layout's own text anchor.</summary>
        public static float TextLift(float fontSize) => fontSize switch
        {
            TitleFontSize => TitleLift,
            NameFontSize => NameLift,
            LargeNameFontSize => LargeNameLift,
            _ => 0
        };
        /// <summary>White fill, black border 3 (OutlinedText thickness 2 x screen_scale 1.5).</summary>
        public const float NameOutline = 3;
        public const float BadgeX = 36, BadgeY = 4, DanBackgroundX = 44, DanBackgroundY = 44, DanX = 106, DanY = 44;

        public readonly struct TextBox
        {
            public readonly float X, Y, FontSize;
            public TextBox(float x, float y, float fontSize) { X = x; Y = y; FontSize = fontSize; }
        }

        /// <summary>Nameplate:name_box for a plate with a badge: 1p_coin, 1p / 1p_shougou or *_dani.</summary>
        public static TextBox NameBox(PlayerInfo info)
        {
            if (info.IsCoin) return new TextBox(226, 53 - LargeNameLift, LargeNameFontSize);
            return new TextBox(info.HasDan ? 261 : 226, 67.5f - NameLift, NameFontSize);
        }
    }

    /// <summary>
    /// ScoreCounter::draw with Nijiiro's score_counter_pos (255, 277.5), score_number y -272 and the
    /// inherited score_counter_margin 20 x 1.5: digits right-aligned at x 255, 30 apart, no zero padding.
    /// </summary>
    public static class ScoreCounterLayout
    {
        public const float RightX = 255, Pitch = 30, DigitTop = 277.5f - 272, DigitWidth = 56, DigitHeight = 64;
        public const float CoverX = 0, CoverY = 12;

        public static string Text(int score) => Math.Max(score, 0).ToString();
        public static float DigitLeft(int index, int count) => RightX - count * Pitch + index * Pitch;
    }
}

using System.Collections.Generic;
using UnityEngine;
using static OurTaiko.Battle.BattleMath;

namespace OurTaiko.Battle
{
    /// <summary>
    /// What a battle shows once its song is over: the end banner, or over a beaten boss the seal that is
    /// cut and shatters and the win banner; フルコンボ in place of either banner's words. Ported from
    /// PyTaikoGreen's enso_battle.lua (draw_end_banner, draw_finish, draw_win_banner, draw_fc_text),
    /// GPL-3.0. Times are milliseconds, positions its 1280x720 pixels.
    /// </summary>
    internal sealed class BattleEnding
    {
        /// <summary>After the song's end the banner or the finish begins.</summary>
        public const float Delay = 1000;
        const float X = 804, Y = 260, SealX = 1040, SealY = 260, SlashDx = -285, SlashDy = 15;
        const float Shatter = 1517, ShardMs = 383, Banner = 1833;
        /// <summary>フルコンボ: its offset from the banner, the frames its pulse loops over, and its band.</summary>
        const float FcDx = -4, FcDy = -6.6f, FcLoopFrom = 44, FcLoopLen = 95, FcBandFrom = 39, FcBandPeriod = 90;
        /// <summary>The seal's four shards: from (x, y), to (x, y), the scale they grow to.</summary>
        static readonly float[][] Shards =
        {
            new[] { -15f, -139, -1, -244, 1.765f }, new[] { -159f, -49, -318, -158, 1.618f },
            new[] { -105f, 65, -148, 149, 1.618f }, new[] { 67f, -18, 241, -41, 1.882f },
        };

        readonly BattlePainter o;
        readonly HashSet<string> played = new();
        double start = double.NaN;
        bool finish, fullCombo;
        string bossLaugh;

        public bool Started => !double.IsNaN(start);

        public BattleEnding(BattlePainter painter) => o = painter;

        /// <summary>The song ended at `ms`.</summary>
        /// <param name="beaten">Its boss is down, so the finish plays instead of the banner.</param>
        /// <param name="bossLaugh">What the boss still standing laughs with (null: none).</param>
        public void Begin(double ms, bool fullCombo, bool beaten, string bossLaugh)
        {
            start = ms + Delay;
            this.fullCombo = fullCombo;
            finish = beaten;
            this.bossLaugh = beaten ? null : bossLaugh;
            played.Clear();
        }

        public void Draw(double ms)
        {
            if (!Started || ms < start) return;
            float t = (float)(ms - start);
            if (finish) Finish(t); else EndBanner(t);
        }

        /// <summary>The end banner: its band and line, then the words squashing in, or フルコンボ.</summary>
        void EndBanner(float t)
        {
            bool fc = fullCombo;
            o.Cue(played, true, fc ? "se_fc_start" : "se_battle_end");
            o.Cue(played, t >= 333, fc ? "se_fc_banner" : "se_battle_end_banner");
            if (fc) o.Cue(played, t >= 333, "vo_fullcombo");
            if (bossLaugh != null) o.Cue(played, t >= (fc ? 1500 : 733), bossLaugh);
            int copies = 2;
            float bandSx = 15.35f, bandX = 0, bandSy = 1, bandFade = 1;
            if (t < 167) { bandSx = Lerp(.108f, 15.35f, t / 167); bandX = Lerp(-473, 0, t / 167); bandFade = t / 167; }
            else if (t < 1317) { bandSy = Lerp(1, 1.126f, (t - 167) / 1150); bandFade = Lerp(1, 0, (t - 167) / 1150); }
            else if (t < 1483) { copies = 1; bandSy = 1.128f; bandFade = Lerp(0, .9f, (t - 1317) / 166); }
            else
            {
                bandFade = (1 + Mathf.Cos((t - 1483) / 2017 * 2 * Mathf.PI)) / 2;
                bandSy = .902f + .226f * bandFade;
            }
            for (int i = 0; i < copies; i++) o.Spr("boss_win_band", X + bandX, Y, sx: bandSx, sy: bandSy, fade: bandFade);
            if (t >= 83 && t < 733)
            {
                float sx = 1, sy = .017f, x = 0;
                if (t < 167)
                {
                    float q = (t - 83) / 84;
                    sx = Lerp(.187f, 1, q); sy = Lerp(2.533f, .167f, q); x = Lerp(-386, 0, q);
                }
                else if (t < 267) sy = Lerp(.137f, .017f, (t - 183) / 67);
                else
                {
                    float q = Clamp01((t - 267) / 250);
                    sy = Lerp(.047f, 3.332f, q * q);
                }
                o.Spr("boss_win_line", X + x, Y + 2, sx: sx, sy: sy, fade: Window(t, 83, 167, 517, 733));
            }
            if (t < 333) return;
            if (fc) { FullCombo(t - 333); return; }
            float squash = 1;
            if (t < 517) squash = Lerp(.08f, 1.8f, (t - 333) / 184);
            else if (t < 683) squash = Lerp(1.8f, .4f, (t - 517) / 166);
            else if (t < 733) squash = Lerp(.6f, .8f, (t - 700) / 17);
            o.Spr("battle_end_banner", X, Y, sy: squash, fade: Clamp01((t - 333) / 184));
            float glow = Window(t, 333, 517, 517, 733);
            if (glow > 0) o.Spr("battle_end_banner", X, Y, sy: squash, fade: glow, add: true);
        }

        /// <summary>Over a beaten boss: the seal fades in, is cut twice and shatters, then the win banner.</summary>
        void Finish(float t)
        {
            bool fc = fullCombo;
            o.Cue(played, true, fc ? "se_boss_fc_start" : "se_boss_finish_start");
            o.Cue(played, t >= 300, "se_boss_sword");
            o.Cue(played, t >= Shatter, "se_boss_break");
            if (fc)
            {
                o.Cue(played, t >= Banner, "se_boss_fc_banner");
                o.Cue(played, t >= Banner, "vo_fullcombo");
            }
            else o.Cue(played, t >= Banner + 433, "vo_boss_win");
            if (t >= Banner) WinBanner(t - Banner);
            if (t < 1183)
            {
                float dx = t < 583 ? Lerp(-5, 5, t / 583) : Mathf.FloorToInt((t - 583) / 33) % 2 == 0 ? -4 : 5;
                o.Spr("boss_seal", SealX + dx, SealY, fade: Clamp01(t / 583));
            }
            else if (t >= Shatter && t < Shatter + ShardMs)
            {
                float q = (t - Shatter) / ShardMs;
                for (int i = 0; i < Shards.Length; i++)
                {
                    var s = Shards[i];
                    o.Spr("boss_seal_shards", SealX + Lerp(s[0], s[2], q), SealY + Lerp(s[1], s[3], q), frame: i, s: Lerp(1, s[4], q), fade: 1 - q);
                }
            }
            float slashX = SealX + SlashDx, slashY = SealY + SlashDy;
            if (t >= 300 && t < 517)
            {
                float fade = t < 333 ? (t - 300) / 33 : t < 450 ? .95f : Lerp(.89f, 0, (t - 450) / 67);
                o.Spr("boss_seal_slash", slashX + 10 * (t - 300) / 217, slashY, s: .732f, fade: fade);
            }
            else if (t >= 500 && t < 717)
            {
                float fade = t < 517 ? (t - 500) / 17 : t < 667 ? .93f : Lerp(.67f, 0, (t - 667) / 50);
                o.Spr("boss_seal_slash", slashX, slashY, s: .74f, rot: 45, fade: fade);
            }
        }

        /// <summary>The win banner: its band and line, then the words sliding in with their glow, or フルコンボ.</summary>
        void WinBanner(float t)
        {
            float bandSx = 15.35f, bandX = 0, bandSy = 1, bandFade = 1;
            if (t < 100)
            {
                float q = t / 100;
                bandSx = Lerp(1.8f, 15.35f, q); bandX = Lerp(-881, 0, q); bandSy = Lerp(1, 1.155f, q); bandFade = q;
            }
            else if (t < 333) bandSy = Lerp(1.155f, 1, (t - 100) / 233);
            else if (t < 1167) bandSy = Lerp(1, .904f, (t - 333) / 834);
            else bandSy = 1.013f - .111f * Mathf.Cos((t - 1167) / 1833 * 2 * Mathf.PI);
            for (int i = 0; i < 2; i++) o.Spr("boss_win_band", X + bandX, Y, sx: bandSx, sy: bandSy, fade: bandFade);
            if (t < 650)
            {
                float sx = 1, sy = .167f, x = 0, fade = 1;
                if (t < 167)
                {
                    float q = t / 167;
                    sx = Lerp(.126f, 1, q); sy = Lerp(2.53f, .167f, q); x = Lerp(-877, 0, q); fade = q;
                }
                else if (t >= 333)
                {
                    float q = Clamp01((t - 333) / 167);
                    sy = Lerp(.417f, 3.33f, q * q);
                    fade = t < 500 ? 1 : Lerp(.89f, 0, (t - 500) / 150);
                }
                o.Spr("boss_win_line", X + x, Y + 2, sx: sx, sy: sy, fade: fade);
            }
            if (fullCombo) { FullCombo(t); return; }
            if (t >= 500)
            {
                float s = 2, fade = .77f;
                if (t < 667) { s = Lerp(1.68f, 2, (t - 500) / 167); fade = (t - 500) / 167; }
                else if (t < 1167) fade = Lerp(.965f, .77f, (t - 667) / 500);
                else s = 1.833f + .167f * Mathf.Cos((t - 1167) / 1833 * 2 * Mathf.PI);
                o.Spr("boss_win_glow", X, Y, s: s, fade: fade, add: true);
            }
            float slide = 0, shown = 1;
            if (t < 283) { slide = Lerp(-776, 256, t / 283); shown = Lerp(.06f, 1, t / 283); }
            else if (t < 333) slide = Lerp(170, 0, (t - 283) / 50);
            float pop = t >= 433 && t < 567 ? Mathf.Sin((t - 433) / 133 * Mathf.PI) : 0;
            o.Spr("boss_win_banner", X + slide, Y + 5, s: 1 + .167f * pop, fade: shown);
            if (pop > 0) o.Spr("boss_win_banner", X, Y + 5, s: 1 + .167f * pop, fade: 1 - (t - 433) / 133, add: true);
        }

        /// <summary>フルコンボ in a banner's place: its flashing band, the words rising in, then pulsing in a loop.</summary>
        void FullCombo(float t)
        {
            float f = t / FrameMs;
            float x = X + FcDx, y = Y + FcDy;
            if (f >= FcBandFrom)
            {
                float b = f - FcBandFrom;
                float sx = 15.32f, sy, fade;
                if (b < 4)
                {
                    float q = b / 4;
                    sx = Lerp(3.23f, 15.32f, q); sy = Lerp(1, 1.88f, q); fade = Lerp(0, .8f, q);
                }
                else
                {
                    float c = Mathf.Cos((b - 4) / FcBandPeriod * 2 * Mathf.PI);
                    sy = 1.555f + .325f * c; fade = .895f - .095f * c;
                }
                o.Spr("fc_band_flash", X, Y, sx: sx, sy: sy, fade: fade, add: true);
            }

            float p = f < FcLoopFrom ? f : FcLoopFrom + (f - FcLoopFrom) % FcLoopLen;
            float pulse = 1, flash = Window(p, 82, 88, 88, 95);
            if (p >= 82 && p < 89) pulse = Lerp(1.014f, 1.097f, (p - 82) / 7);
            else if (p >= 89 && p < 96) pulse = Lerp(1.083f, 1, (p - 89) / 7);

            if (f < 44)
            {
                float rise = -15, white = 1, glow = 1;
                if (f < 15)
                {
                    float q = f / 15;
                    rise = -15 * EaseOut(q); white = q; glow = q;
                }
                else if (f >= 25 && f < 38)
                {
                    float q = (f - 25) / 12;
                    rise = -15 * (1 - q * q); white = 1 - q; glow = Lerp(1, .5f, q);
                }
                else if (f >= 38) { rise = 0; white = 0; glow = Lerp(.42f, 0, (f - 38) / 6); }
                o.Spr("fc_text_flash", x, y + rise, fade: Clamp01(white));
                o.Spr("fc_text_glow", x, y + rise, fade: Clamp01(glow), add: true);
            }
            else if (flash > 0)
            {
                o.Spr("fc_text_flash", x, y, s: pulse, fade: .32f * flash);
                o.Spr("fc_text_glow", x, y, s: pulse, fade: flash, add: true);
            }

            if (f < 24) return;
            float dy = 0, squash = 1;
            if (f < 38)
            {
                float q = (f - 24) / 13;
                dy = -15 * (1 - q * q);
            }
            else if (f < 41) { squash = Lerp(.939f, .818f, (f - 38) / 2); dy = Lerp(2.35f, 7, (f - 38) / 2); }
            else if (f < 44) { squash = Lerp(.879f, 1, (f - 41) / 2); dy = Lerp(4.7f, 0, (f - 41) / 2); }
            float flicker = .8f + .2f * (1 - Mathf.Abs(2 * (f % 20) / 20 - 1));
            o.Spr("fc_text_glow", x, y + dy, sx: pulse, sy: squash * pulse, fade: flicker, add: true);
            o.Spr("fc_text", x, y + dy, sx: pulse, sy: squash * pulse);
        }
    }
}

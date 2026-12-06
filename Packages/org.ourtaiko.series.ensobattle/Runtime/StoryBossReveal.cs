using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    // A boss appears: a headline over speed lines, the stage darkening, the boss itself (the fight's
    // own rig, BattleBoss) making its entrance, then its name and what it guards. boss.lua.
    internal sealed class StoryBossReveal : StoryReveal
    {
        const float NameX = 367, NameY = 333, SubX = 143, SubY = 439, EmblemX = 241, EmblemY = 468;
        // The title group starts here; the reveal may be ended once it has settled.
        const float TitleAt = 187, HoldAt = 257;
        const float PlateAt = 240, PlateX = 641, PlateNameY = 598, QuakeFrom = 140, QuakeTo = 202, QuakeStep = 12;
        static readonly float[] Pulses = { 45, 55, 65, 75 };
        // The three title lines: rest centre, x and y scale, entry frame, frames to slide, slide-from x and scale.
        static readonly float[][] Lines =
        {
            new[] { 534f, 403, .603f, .714f, 51, 10, 363, .052f, .714f },
            new[] { 466f, 395, .776f, 1, 57, 10, 251, .052f, .429f },
            new[] { 575f, 470, .603f, 1, 62, 5, 729, .086f, 1 },
        };
        static readonly float[] SlamSquash = { .952f, 1, 1, .976f, .927f, .927f, .952f, 1, 1 };
        static readonly Color HeadlineFill = new Color32(235, 170, 250, 255), HeadlineGlow = new Color32(170, 50, 100, 255);
        static readonly Color GuardFill = new Color32(245, 240, 200, 255);

        readonly int stage;
        readonly string entry, from, to, throne, emblem, plate;
        readonly bool vignette;
        readonly float restX, restY, hold, lineAlpha, settle;
        readonly BattlePainter rig, scenery;
        readonly BattleBoss boss;
        readonly TextMeshProUGUI headline, headlineEcho, headlineGlow, name, glow, badge, final, finalGlow;
        // What the boss guards, in the language's order: each part's words, and the stage name's glow and shine.
        readonly (TextMeshProUGUI Text, TextMeshProUGUI Glow, TextMeshProUGUI Shine)[] sub;
        readonly (Image, Image) finalBadge;

        protected override float Hold => hold;

        public StoryBossReveal(RectTransform parent, StoryPack pack, string language, BattleSeries series)
            : base(parent, pack, language, series)
        {
            stage = (int)scene["stage"];
            entry = (string)scene["entry"]; from = (string)scene["from"]; to = (string)scene["to"];
            throne = (string)scene["throne"]; emblem = (string)scene["emblem"]; plate = (string)scene["plate"];
            vignette = (bool?)scene["vignette"] ?? false;
            restX = (float)scene["rest"][0]; restY = (float)scene["rest"][1];
            hold = (float?)scene["hold"] ?? HoldAt;
            lineAlpha = (float?)scene["line_alpha"] ?? .45f;
            settle = entry switch { "drop" => 170, "slam" => 164, "dragon" => 184, _ => 211 };
            // Silent painters: the boss neither speaks nor sounds its blows here.
            rig = new BattlePainter(pictures, new BattleView.Art(series, "hud"), additive);
            scenery = new BattlePainter(pictures, stages, additive);
            boss = new BattleBoss(rig, stage, speaks: false);

            string line = scene["headline"] != null ? Pick(scene["headline"]) : Pick("ボスがあらわれた!", "A boss appears!");
            headlineGlow = Words(line, 76, HeadlineGlow, HeadlineGlow);
            headline = Words(line, 76, HeadlineFill);
            headlineEcho = Words(line, 76, HeadlineFill);
            string bossName = Pick(scene["name"]);
            if (plate != null) name = Words(bossName, 54, White, new Color32(80, 20, 150, 255));
            else if (entry == "dragon")
            {
                finalBadge = Badge();
                badge = Words(Pick("ステージ10", "Stage 10"), 22, White);
                string last = Pick("最終決戦", "Final Battle");
                finalGlow = Fit(last, 72, 300, White, White);
                final = Fit(last, 72, 300, White);
                glow = Fit(bossName, 104, 300, White, White);
                name = Fit(bossName, 104, 300, White);
            }
            else
            {
                Color fill = Colour(scene["fill"]), glowColour = Colour(scene["glow"]), subFill = Colour(scene["sub_fill"]);
                glow = Fit(bossName, 92, 560, glowColour, glowColour);
                name = Fit(bossName, 92, 560, fill);
                string stageName = Word("battle_stage_" + stage), guard = Pick("をまもるもの", "Guardian of the");
                var parts = this.language == "ja" ? new[] { (stageName, true), (guard, false) } : new[] { (guard, false), (stageName, true) };
                sub = new (TextMeshProUGUI, TextMeshProUGUI, TextMeshProUGUI)[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    var (words, isStage) = parts[i];
                    var under = isStage ? Words(words, 46, glowColour, glowColour) : null;
                    var text = Words(words, isStage ? 46 : 38, isStage ? subFill : GuardFill);
                    sub[i] = (text, under, isStage ? Words(words, 46, White) : null);
                }
            }
            Text = line + "\n" + bossName;
            float fall = (float?)scene["fall"] ?? 120, land = (float?)scene["land"] ?? 138;
            if (entry == "maou") { Cue(QuakeFrom, "se_maou_quake"); Cue(189, "se_maou_appear"); }
            else if (entry == "dragon")
            {
                Cue(140, "se_dragon_appear"); Cue(TitleAt, "se_boss_title"); Cue(TitleAt, "vo_lastboss_amt"); Cue(TitleAt + 40, "se_boss_subtitle");
            }
            else
            {
                Cue(fall, "se_boss_fall"); Cue(land, "se_boss_land"); Cue(TitleAt, "se_boss_title"); Cue(TitleAt, "vo_boss_amt");
                Cue(TitleAt + 53, "se_boss_subtitle");
            }
            Music((string)pack.Script.Raw["music"]);
        }

        static float EaseOut(float u) { u = Clamp01(u); return 1 - (1 - u) * (1 - u); }
        // 0 -> 1 -> 0 over `period` frames
        static float Tri(float f, float period) { float u = f % period / period; return 1 - Mathf.Abs(2 * u - 1); }

        protected override void Draw(float f)
        {
            DrawBackdrops(f);
            DrawAura(f);
            DrawBoss(f);
            if (entry == "dragon") DrawFlames(f);
            DrawLines(f);
            DrawTitle(f);
            DrawHeadline(f);
            if (f >= hold) ShowHint();
        }

        void DrawBackdrops(float f)
        {
            if (throne != null)
            {
                // The throne room shakes as Maou stamps behind it.
                float s = f >= QuakeFrom && f <= QuakeTo ? 1 + .055f * (1 - (f - QuakeFrom) % QuakeStep / QuakeStep) : 1;
                Put(throne, 640, 360, at: true, s: s, fade: Clamp01(f / 40));
                return;
            }
            Backdrop(from);
            if (to != from && f >= 77) Backdrop(to, (f - 77) / 37);
            if (scene["scenery"] is Newtonsoft.Json.Linq.JArray piece && f >= 77)
            {
                float u = Clamp01((f - 138) / 6);
                scenery.Dx = scenery.Dy = 0; scenery.Alpha = Clamp01((f - 77) / 37);
                scenery.Spr((string)piece[0], (float)piece[1] + (f >= 138 ? 21 * (1 - u) : 0), (float)piece[2] - (f >= 138 ? 20 * (1 - u) : 0));
            }
            if (vignette && f >= 115) Put("boss_vignette", 320, 180, s: 2, fade: Lerp(.4f, .75f, (f - 115) / 461));
        }

        void DrawAura(float f)
        {
            if (scene["aura"] is not Newtonsoft.Json.Linq.JObject aura || f < (float)aura["at"]) return;
            float t = f - (float)aura["at"], peak = (float)aura["peak"];
            float fade = t <= 60 ? peak * t / 60 : peak * (.5f + .5f * Mathf.Cos(2 * Mathf.PI * (t - 60) / 120));
            Put((string)aura["key"], (float)aura["x"], (float)aura["y"], at: true, s: (float?)aura["s"] ?? 1, add: (bool?)aura["add"] ?? false, fade: fade);
        }

        // Each entrance: the boss's offset from its rest spot, its squash and fade at frame f; false while hidden.
        bool Entrance(float f, out float dx, out float dy, out float sy, out float fade)
        {
            dx = dy = 0; sy = fade = 1;
            switch (entry)
            {
                // Falls in from the upper right, hops back up and lands.
                case "drop":
                    if (f < 120) return false;
                    if (f <= 138) { float u = (f - 120) / 18; dx = Lerp(86, -48, u); dy = Lerp(-257, 0, u); fade = u; }
                    else if (f <= 150) { float u = (f - 139) / 11; dx = Lerp(-47, -32, u); dy = Lerp(-4, -48, u); }
                    else { float u = Mathf.Pow(Clamp01((f - 151) / 19), 2); dx = Lerp(-29, 0, u); dy = Lerp(-47, 0, u); }
                    return true;
                // Drops straight down left of its spot, bounces, then slides right to make room for the title.
                case "slam":
                    if (f < 115) return false;
                    dx = -313;
                    if (f <= 134) { float u = (f - 115) / 19; dx += Lerp(35, 0, u); dy = Lerp(-728, -8, u); sy = Lerp(1, .95f, u); }
                    else if (f <= 147) dy = Lerp(-21, -179, (f - 135) / 12);
                    else if (f <= 154) { float u = (f - 148) / 6; dy = Lerp(-153, 0, u); sy = Lerp(.994f, .927f, u); }
                    else if (f <= 163) sy = SlamSquash[Mathf.Clamp(Mathf.FloorToInt(f) - 155, 0, SlamSquash.Length - 1)];
                    else if (f >= 178) dx = -313 + Lerp(30, 313, EaseOut((f - 178) / 147));
                    return true;
                // Maou springs up in front of his throne, stretching on the way up and squashing as he lands.
                default:
                    if (f < 189) return false;
                    if (f <= 198) { float u = (f - 189) / 9; dy = Lerp(18, -59, u); sy = Lerp(.908f, 1.383f, u); fade = u; }
                    else if (f <= 205) { float u = (f - 199) / 6; dy = Lerp(-59, 15, u); sy = Lerp(1.383f, .949f, u); }
                    else { float u = (f - 206) / 4; dy = Lerp(12, 0, u); sy = Lerp(.959f, 1, u); }
                    return true;
            }
        }

        void DrawBoss(float f)
        {
            float idle = Mathf.Max(0, f - settle) * (1000f / 60);
            rig.Dx = restX; rig.Dy = restY; rig.Alpha = 1;
            if (entry == "dragon")
            {
                if (f < 139) return;
                if (f < 159) Put("boss_dragon_shadow", 854, 360, at: true, fade: (f - 139) / 20);
                else if (f < 184) boss.DrawPicture("boss_dragon_king", 857, 359);
                else boss.DrawStanding(idle, 1);
                return;
            }
            if (!Entrance(f, out float dx, out float dy, out float sy, out float fade)) return;
            rig.Dx += dx; rig.Dy += dy; rig.Alpha = fade;
            boss.DrawStanding(idle, sy);
        }

        // Purple flames rising in front of the Dragon King.
        void DrawFlames(float f)
        {
            if (f < 109) return;
            for (int i = 1; i <= 2; i++)
                for (int k = 0; k <= 1; k++)
                {
                    float u = ((f - 109) / 120 + k / 2f + i / 4f) % 1;
                    Put("boss_dragon_flames", i == 1 ? 330 : 990, 760 - 480 * u, at: true, add: true, fade: 1 - u, mirror: (i + k) % 2 == 0);
                }
        }

        void DrawLines(float f)
        {
            if (f < 31 || f > 114) return;
            float s = 1, fade = .7f;
            if (f <= 38) { float u = (f - 31) / 7; s = Lerp(1.328f, 1, u); fade = u; }
            else if (f <= 44) fade = Lerp(1, .8f, (f - 39) / 5);
            else if (f >= 100) { float u = (f - 100) / 14; s = Lerp(1.172f, 1, u); fade = Lerp(1, 0, u); }
            else foreach (float p in Pulses) if (f >= p && f <= p + 4) { s = 1.25f; fade = 1; }
            Put("boss_lines", 0, 0, s: s, fade: fade);
        }

        void DrawHeadline(float f)
        {
            if (f > 114) return;
            float s = 1, fade = 1;
            if (f <= 19) { s = Lerp(2.308f, 1, f / 19); fade = f / 19; }
            else if (f <= 24) s = Lerp(1.046f, 1.231f, (f - 20) / 4);
            else if (f <= 37) s = Lerp(1.209f, 1.011f, (f - 25) / 12);
            else if (f >= 106) { float u = (f - 106) / 8; s = Lerp(1.077f, 1.364f, u); fade = 1 - u; }
            Show(headlineGlow, 640, 360, s, fade * .8f);
            Show(headline, 640, 360, s, fade);
            // The headline's echo as it lands.
            if (f >= 19 && f <= 31) Show(headlineEcho, 640, 360, f <= 24 ? Lerp(1, 1.231f, (f - 19) / 5) : Lerp(1.209f, 1.077f, (f - 25) / 6), .5f);
        }

        void DrawTitle(float f)
        {
            if (plate != null) { DrawPlate(f); return; }
            float t = f - TitleAt;
            if (t < 0) return;
            if (entry == "dragon") { DrawFinalTitle(t); return; }
            foreach (var l in Lines)
            {
                if (t < l[4]) continue;
                float u = (t - l[4]) / l[5];
                float x = Lerp(l[6], l[0], u), sx = Lerp(l[7], l[2], u), sy = Lerp(l[8], l[3], u);
                float shown = lineAlpha * Clamp01(u);
                Put("boss_title_band", x, l[1], at: true, sx: sx, sy: sy, fade: shown * Tri(t - l[4], 102), add: true);
                Put("boss_title_line", x, l[1], at: true, sx: sx, sy: sy, fade: shown, add: true);
            }
            float streak = t <= 15 ? 12 * (1 - Mathf.Abs(t - 6) / 9) : 0;
            Show(glow, NameX + streak, NameY, 1, (t <= 10 ? t / 10 : 1) * (.8f + .15f * Mathf.Cos(2 * Mathf.PI * t / 60)));
            Show(name, NameX, NameY, 1, Clamp01((t - 13) / 10));
            if (t < 40) return;
            float fade = Clamp01((t - 40) / 13);
            float ex = 1, ey = 1;
            if (t >= 54 && t <= 58) { float u = (t - 54) / 4; ex = Lerp(1, 1.167f, u); ey = Lerp(1, 1.296f, u); }
            else if (t > 58 && t <= 69) { float u = (t - 59) / 10; ex = Lerp(1.151f, 1, u); ey = Lerp(1.269f, 1, u); }
            Put(emblem, EmblemX, EmblemY, at: true, sx: ex, sy: ey, fade: fade * (t >= 70 ? .9f : 1));
            float left = SubX;
            foreach (var part in sub)
            {
                float w = WidthOf(part.Text), cx = left + w / 2;
                if (part.Glow != null)
                {
                    float bump = t >= 53 && t <= 58 ? Lerp(1, 1.09f, (t - 53) / 5) : t > 58 && t <= 69 ? Lerp(1.08f, 1, (t - 59) / 10) : 1;
                    Show(part.Glow, cx, SubY, 1, fade * (t <= 160 ? 1 : Lerp(1, .18f, (t - 160) / 50)) * .8f);
                    Show(part.Text, cx, SubY, bump, fade);
                    if (t >= 60 && t <= 366) Show(part.Shine, cx, SubY, 1, .6f * Tri(t - 60, 102));
                }
                else Show(part.Text, cx, SubY, 1, fade);
                left += w + 10;
            }
        }

        // Maou's plate (his logo and name) fades in over a glow that swells and fades every 160 frames.
        void DrawPlate(float f)
        {
            float t = f - PlateAt;
            if (t < 0) return;
            float fade = Clamp01(t / 20);
            if (t >= 20)
            {
                float g = (t - 20) % 160;
                Put(plate + "_glow", 0, 0, fade: g < 80 ? g / 80 : 1 - (g - 80) / 80);
            }
            Put(plate, 0, 0, fade: fade);
            Show(name, PlateX, PlateNameY, 1, fade);
        }

        void DrawFinalTitle(float t)
        {
            float fade = Clamp01((t - 13) / 10);
            const float cx = 265;
            ShowBadge(finalBadge, cx, 259, 140, 32, new Color32(20, 20, 24, 255), new Color32(230, 230, 230, 255), fade);
            Show(badge, cx, 259, 1, fade);
            float glowing = fade * (.35f + .15f * Mathf.Cos(2 * Mathf.PI * t / 120));
            Show(finalGlow, cx, 350, 1, glowing);
            Show(final, cx, 350, 1, fade);
            Show(glow, cx, 466, 1, glowing);
            Show(name, cx, 466, 1, fade);
        }
    }
}

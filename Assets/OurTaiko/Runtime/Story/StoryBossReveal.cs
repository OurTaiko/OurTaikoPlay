using Newtonsoft.Json.Linq;
using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    /// <summary>
    /// A boss appears: a headline over speed lines, the stage darkening, the boss itself making its
    /// entrance (as its series has it come in: BattleSeries.CreateBossEntrance, drawn with the fight's
    /// own pictures), then its name and what it guards. boss.lua.
    /// The script says the rest: the backdrops, where the boss stands, its name, emblem and colours;
    /// the sounds on the reveal's frames (cues); and a boss's own touches: a shadow before it comes, the
    /// flames rising before it, a throne room that shakes (quake), a plate in place of the title, or
    /// the words of a final battle over its name (finalTitle).
    /// </summary>
    internal sealed class StoryBossReveal : StoryReveal
    {
        const float NameX = 367, NameY = 333, SubX = 143, SubY = 439, EmblemX = 241, EmblemY = 468;
        /// <summary>The title group starts here; the reveal may be ended once it has settled.</summary>
        const float TitleAt = 187, HoldAt = 257;
        const float PlateAt = 240, PlateX = 641, PlateNameY = 598;
        static readonly float[] Pulses = { 45, 55, 65, 75 };
        /// <summary>The three title lines: rest centre, x and y scale, entry frame, frames to slide, slide-from x and scale.</summary>
        static readonly float[][] Lines =
        {
            new[] { 534f, 403, .603f, .714f, 51, 10, 363, .052f, .714f },
            new[] { 466f, 395, .776f, 1, 57, 10, 251, .052f, .429f },
            new[] { 575f, 470, .603f, 1, 62, 5, 729, .086f, 1 },
        };
        static readonly Color HeadlineFill = new Color32(235, 170, 250, 255), HeadlineGlow = new Color32(170, 50, 100, 255);
        static readonly Color GuardFill = new Color32(245, 240, 200, 255);

        readonly int stage;
        readonly string from, to, throne, emblem, plate;
        readonly bool vignette, finalBattle;
        readonly float restX, restY, hold, lineAlpha;
        readonly BattlePainter rig, scenery;
        /// <summary>The boss as its series has it come in; null: the series shows none.</summary>
        readonly IBattleBossEntrance boss;
        /// <summary>The script's: the throne's shaking (from, to, frames a shake), the boss's shadow and its flames.</summary>
        readonly JArray quake;
        readonly JObject shadow, flames;
        readonly TextMeshProUGUI headline, headlineEcho, headlineGlow, name, glow, badge, final, finalGlow;
        /// <summary>What the boss guards, in the language's order: each part's words, and the stage name's glow and shine.</summary>
        readonly (TextMeshProUGUI Text, TextMeshProUGUI Glow, TextMeshProUGUI Shine)[] sub;
        readonly (Image, Image) finalBadge;

        protected override float Hold => hold;

        public StoryBossReveal(RectTransform parent, StoryPack pack, string language, BattleSeries series)
            : base(parent, pack, language, series)
        {
            stage = (int)scene["stage"];
            from = (string)scene["from"]; to = (string)scene["to"];
            throne = (string)scene["throne"]; emblem = (string)scene["emblem"]; plate = (string)scene["plate"];
            vignette = (bool?)scene["vignette"] ?? false;
            restX = (float)scene["rest"][0]; restY = (float)scene["rest"][1];
            hold = (float?)scene["hold"] ?? HoldAt;
            lineAlpha = (float?)scene["line_alpha"] ?? .45f;
            var raw = pack.Script.Raw;
            quake = raw["quake"] as JArray;
            shadow = raw["shadow"] as JObject;
            flames = raw["flames"] as JObject;
            // Silent painters: the boss neither speaks nor sounds its blows here.
            rig = new BattlePainter(pictures, new BattleView.Art(series, "hud"), additive);
            scenery = new BattlePainter(pictures, stages, additive);
            boss = series.CreateBossEntrance(rig, stage);

            string line = scene["headline"] != null ? Pick(scene["headline"]) : Pick("ボスがあらわれた!", "A boss appears!");
            headlineGlow = Words(line, 76, HeadlineGlow, HeadlineGlow);
            headline = Words(line, 76, HeadlineFill);
            headlineEcho = Words(line, 76, HeadlineFill);
            string bossName = Pick(scene["name"]);
            finalBattle = plate == null && raw["finalTitle"] != null;
            if (plate != null) name = Words(bossName, 54, White, new Color32(80, 20, 150, 255));
            else if (finalBattle)
            {
                finalBadge = Badge();
                badge = Words(Pick("ステージ" + stage, "Stage " + stage), 22, White);
                string last = Pick(raw["finalTitle"]);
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
            Music((string)pack.Script.Raw["music"]);
        }

        /// <summary>0 -> 1 -> 0 over `period` frames</summary>
        static float Tri(float f, float period) { float u = f % period / period; return 1 - Mathf.Abs(2 * u - 1); }

        protected override void Draw(float f)
        {
            DrawBackdrops(f);
            DrawAura(f);
            DrawBoss(f);
            DrawFlames(f);
            DrawLines(f);
            DrawTitle(f);
            DrawHeadline(f);
            if (f >= hold) ShowHint();
        }

        /// <summary>
        /// The throne room fading in, shaking through the script's quake; or the stage's backdrop, from
        /// frame 77 turning into `to` with its scenery piece, under the vignette from 115.
        /// </summary>
        void DrawBackdrops(float f)
        {
            if (throne != null)
            {
                // The throne room shakes as the boss stamps behind it.
                float s = 1;
                if (quake != null)
                {
                    float start = (float)quake[0], end = (float)quake[1], step = (float)quake[2];
                    if (f >= start && f <= end) s = 1 + .055f * (1 - (f - start) % step / step);
                }
                Put(throne, 640, 360, at: true, s: s, fade: Clamp01(f / 40));
                return;
            }
            Backdrop(from);
            if (to != from && f >= 77) Backdrop(to, (f - 77) / 37);
            if (scene["scenery"] is JArray piece && f >= 77)
            {
                float u = Clamp01((f - 138) / 6);
                scenery.Dx = scenery.Dy = 0; scenery.Alpha = Clamp01((f - 77) / 37);
                scenery.Spr((string)piece[0], (float)piece[1] + (f >= 138 ? 21 * (1 - u) : 0), (float)piece[2] - (f >= 138 ? 20 * (1 - u) : 0));
            }
            if (vignette && f >= 115) Put("boss_vignette", 320, 180, s: 2, fade: Lerp(.4f, .75f, (f - 115) / 461));
        }

        /// <summary>The script's aura: fades up to its peak over 60 frames from its `at`, then swells and fades every 120.</summary>
        void DrawAura(float f)
        {
            if (scene["aura"] is not JObject aura || f < (float)aura["at"]) return;
            float t = f - (float)aura["at"], peak = (float)aura["peak"];
            float fade = t <= 60 ? peak * t / 60 : peak * (.5f + .5f * Mathf.Cos(2 * Mathf.PI * (t - 60) / 120));
            Put((string)aura["key"], (float)aura["x"], (float)aura["y"], at: true, s: (float?)aura["s"] ?? 1, add: (bool?)aura["add"] ?? false, fade: fade);
        }

        /// <summary>The boss's shadow fades in before it, then the boss makes its entrance where the script stands it.</summary>
        void DrawBoss(float f)
        {
            if (shadow != null && f >= (float)shadow["at"] && f < (float)shadow["to"])
                Put((string)shadow["key"], (float)shadow["x"], (float)shadow["y"], at: true, fade: (f - (float)shadow["at"]) / ((float)shadow["to"] - (float)shadow["at"]));
            rig.Dx = restX; rig.Dy = restY; rig.Alpha = 1;
            boss?.Draw(f);
        }

        /// <summary>Flames rising in front of the boss (the Dragon King's purple ones), in two columns at the script's x.</summary>
        void DrawFlames(float f)
        {
            if (flames == null) return;
            float at = (float)flames["at"];
            if (f < at) return;
            for (int i = 1; i <= 2; i++)
                for (int k = 0; k <= 1; k++)
                {
                    float u = ((f - at) / 120 + k / 2f + i / 4f) % 1;
                    Put((string)flames["key"], (float)flames["x"][i - 1], 760 - 480 * u, at: true, add: true, fade: 1 - u, mirror: (i + k) % 2 == 0);
                }
        }

        /// <summary>The speed lines, frames 31 to 114: they zoom in, flash at each of Pulses, and zoom out as they fade.</summary>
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

        /// <summary>
        /// The headline, to frame 114: it lands from 2.3 times its size, bounces, and swells as it fades; its
        /// echo as it lands.
        /// </summary>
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

        /// <summary>
        /// The title, from TitleAt: the plate, the final battle's words, or the three lines sliding in
        /// under the boss's name, then the emblem and what the boss guards.
        /// </summary>
        void DrawTitle(float f)
        {
            if (plate != null) { DrawPlate(f); return; }
            float t = f - TitleAt;
            if (t < 0) return;
            if (finalBattle) { DrawFinalTitle(t); return; }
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

        /// <summary>The plate (the boss's logo with its name: Maou's) fades in over a glow that swells and fades every 160 frames.</summary>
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

        /// <summary>
        /// A final battle's title: the stage's badge, the script's words and the boss's name, each over a
        /// glow that breathes.
        /// </summary>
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

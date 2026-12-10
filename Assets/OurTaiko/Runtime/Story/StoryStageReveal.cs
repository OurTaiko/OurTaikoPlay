using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    /// <summary>
    /// A new stage: the old backdrop gives way to the new one behind speed lines and a headline, the
    /// stage's enemies jump in, and its name comes up on the left. stage.lua. Its sounds (the stage's
    /// ambience, a voice, the enemies' landing) are the script's cues.
    /// </summary>
    internal sealed class StoryStageReveal : StoryReveal
    {
        const float LoopAt = 250, LoopLength = 81, BadgeX = 108, BadgeW = 152, BadgeH = 47, NameDy = 80;
        static readonly Color HeadlineFill = new Color32(236, 247, 175, 255), HeadlineLine = new Color32(40, 90, 0, 255);
        static readonly Color BadgeBack = new Color32(20, 18, 10, 255);
        /// <summary>The speed lines pulse bigger on these frames.</summary>
        static readonly float[] Pulses = { 39, 47, 55, 63 };

        readonly TextMeshProUGUI headline, halo, badgeText, name;
        readonly (Image, Image) badge;
        readonly Color accent;
        readonly string key, from, to, haze, glow;
        readonly float titleY, shadow;

        protected override float Hold => LoopAt;

        public StoryStageReveal(RectTransform parent, StoryPack pack, string language, BattleSeries series)
            : base(parent, pack, language, series)
        {
            int stage = (int)scene["stage"];
            key = (string)scene["key"]; from = (string)scene["from"]; to = (string)scene["to"];
            haze = (string)scene["haze"]; glow = (string)scene["glow"];
            titleY = (float)scene["title_y"]; shadow = (float)scene["shadow"];
            accent = Colour(scene["accent"]);
            string line = Pick("あたらしいステージにすすもう!", "On to a new stage!");
            halo = Words(line, 68, White, White);
            headline = Words(line, 68, HeadlineFill, HeadlineLine);
            badge = Badge();
            badgeText = Words(Pick("ステージ" + stage, "Stage " + stage), 26, accent);
            name = Fit(Word("battle_stage_" + stage), 72, 640, Colour(scene["fill"]), Colour(scene["line"]));
            Text = line + "\n" + name.text;
            Music((string)pack.Script.Raw["music"]);
        }

        protected override void Draw(float f)
        {
            // Once everything is in, the last stretch repeats.
            float lf = f < LoopAt ? f : LoopAt + (f - LoopAt) % LoopLength;
            if (lf <= 188) Backdrop(from);
            if (lf >= 172) Backdrop(to, (lf - 172) / 16);
            if (haze != null && lf >= 200) Put(haze, 0, 0, s: 1.778f, fade: Clamp01((lf - 200) / 47));
            DrawLines(lf);
            DrawEnemies(lf);
            if (lf >= 222) DrawTitle(lf);
            DrawHeadline(lf);
            if (f >= LoopAt) ShowHint();
        }

        /// <summary>
        /// The white and green speed lines: fading in to frame 35, pulsing at Pulses to 66, fading to 155,
        /// then zooming out, gone by 177.
        /// </summary>
        void DrawLines(float f)
        {
            float white = 0, green = 0, s = 1;
            if (f <= 35) { white = Lerp(0, .5f, f / 35); green = Lerp(0, .523f, f / 34); }
            else if (f <= 66)
            {
                white = green = .5f;
                foreach (float p in Pulses) if (f >= p && f <= p + 3) s = 1.406f;
            }
            else if (f <= 155) { white = Lerp(.551f, .121f, (f - 67) / 88); green = Lerp(.398f, .09f, (f - 67) / 88); }
            else if (f <= 177)
            {
                float u = (f - 156) / 21;
                white = Lerp(.117f, 0, u); green = Lerp(.086f, 0, u); s = Lerp(1.018f, 1.406f, u);
            }
            Put("stage_lines_white", 0, 0, s: s, fade: white);
            Put("stage_lines_green", 0, 0, s: 2 * s, fade: green);
        }

        /// <summary>
        /// The headline over its halo, frames 23 to 165: it pops in, stays while the halo dims and
        /// brightens, and swells as it fades.
        /// </summary>
        void DrawHeadline(float f)
        {
            if (f < 23 || f > 165) return;
            float s, fade, glowing;
            if (f <= 31) { float u = (f - 23) / 8; s = Lerp(.909f, 1.364f, u); fade = Lerp(0, .73f, u); glowing = Lerp(0, 1, u); }
            else if (f <= 35) { float u = (f - 32) / 3; s = Lerp(1.273f, 1, u); fade = Lerp(.8f, 1, u); glowing = Lerp(.93f, .7f, u); }
            else if (f <= 155)
            {
                s = fade = 1;
                glowing = f <= 95 ? Lerp(.695f, .398f, 1 - Mathf.Pow(1 - (f - 36) / 59, 2)) : Lerp(.41f, 1, (f - 96) / 59);
            }
            else { float u = (f - 156) / 9; s = Lerp(1.036f, 1.364f, u); fade = Lerp(.9f, 0, u); glowing = Lerp(.9f, 0, u); }
            Show(halo, 640, 360, s, glowing * .6f);
            Show(headline, 640, 360, s, fade);
        }

        /// <summary>
        /// The stage's badge and its name on the left, from frame 222, over the script's glow, which
        /// swells and fades each loop.
        /// </summary>
        void DrawTitle(float f)
        {
            float fade = Clamp01((f - 222) / 15);
            if (glow != null && f >= LoopAt)
            {
                float u = f <= 290 ? (f - 250) / 40 : 1 - (f - 291) / 39;
                Put(glow, 0, 0, sx: 1, sy: Lerp(1, 1.667f, u), fade: Lerp(0, .25f, u));
            }
            ShowBadge(badge, BadgeX + BadgeW / 2, titleY, BadgeW, BadgeH, BadgeBack, accent, fade);
            Show(badgeText, BadgeX + BadgeW / 2, titleY, 1, fade);
            // The name starts at the badge's left edge.
            Show(name, BadgeX + 4 + WidthOf(name) / 2, titleY + NameDy, 1, fade);
        }

        /// <summary>The enemies jump in from below, squashed, and bob each loop.</summary>
        void DrawEnemies(float f)
        {
            if (f < 222) return;
            Put(key + "_shadows", 0, 0, fade: Lerp(0, shadow, (f - 239) / 8));
            float dy = 0, sy = 1, fade = 1;
            if (f <= 237) { float u = (f - 222) / 15; dy = Lerp(105.4f, -63.6f, u); sy = Lerp(.083f, 1.055f, u); fade = u; }
            else if (f <= 246) { float u = (f - 238) / 8; dy = Lerp(-55.55f, 9, u); sy = Lerp(1.042f, .938f, u); }
            else if (f <= 250) { float u = (f - 247) / 3; dy = Lerp(6.8f, 0, u); sy = Lerp(.953f, 1, u); }
            else if (f >= 287 && f <= 300)
            {
                float u = f <= 290 ? (f - 287) / 3 : 1 - (f - 291) / 9;
                dy = Lerp(0, 2, u); sy = Lerp(1, .986f, u);
            }
            Put(key + "_enemies", 0, dy, sx: 1, sy: sy, fade: fade);
        }
    }
}

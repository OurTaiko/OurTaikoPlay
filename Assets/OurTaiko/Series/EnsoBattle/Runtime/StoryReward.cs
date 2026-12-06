using System.Collections.Generic;
using OurTaiko.Battle;
using TMPro;
using UnityEngine;

namespace OurTaiko.Story
{
    // A reward: a purple band slides in, a white beam bursts into a flash, and a panel names what was
    // won under three hopping words; or, at the greatest bond, a card of thanks over the ending
    // picture. reward.lua.
    internal sealed class StoryReward : StoryReveal
    {
        // The beam's effects loop over these frames once they have played through.
        const float LoopAt = 70, LoopLength = 150, PanelAt = 34, RewardHold = 184, CardHold = 50;
        const float BeamX = 757, BeamY = 347, PanelX = 638, PanelY = 366;
        static readonly Color HeadlineFill = new Color32(255, 205, 30, 255), HeadlineLine = new Color32(60, 25, 0, 255);
        static readonly Color NameFill = new Color32(255, 255, 99, 255), CardLine = new Color32(40, 30, 30, 255);
        // Light streaks crossing the band each loop: from, to, brightest at, y, x from, x to, x-scale from, to, y-scale.
        static readonly float[][] Streaks =
        {
            new[] { 118f, 146, 132, 202, 93, 1960, .23f, 1.37f, .47f }, new[] { 145f, 197, 171, 514, 221, 2022, .52f, 1.64f, .46f },
            new[] { 185f, 215, 200, 231, -255, 1754, .52f, 1.27f, .15f },
        };
        // Sparkles around the panel: start frame in its 140-frame cycle, scale, offset from the panel.
        static readonly float[][] Sparkles =
        {
            new[] { 0, .6f, 285.85f, -10.8f }, new[] { 9, 1.2f, -211.1f, 112.85f }, new[] { 29, 1.145f, 246.5f, 99.95f },
            new[] { 60, 1, -227.3f, -20.35f }, new[] { 46, 1, 205.65f, 89.75f }, new[] { 19, .9f, -137.45f, 11.6f },
            new[] { 46, 1, 213.65f, -138.25f }, new[] { 19, 1.145f, -244.2f, -121.85f }, new[] { 60, .6f, 337.65f, 41.55f },
            new[] { 46, 1, 79.65f, -35.35f }, new[] { 19, 1.145f, -79.15f, -30.3f }, new[] { 46, 1, 354.65f, -93.25f },
            new[] { 19, 1.145f, -383.85f, -2.75f },
        };
        // The thanks card's twinkles: scale, offset from (642, 360), in the second phase.
        static readonly (float S, float X, float Y, bool Second)[] Twinkles =
        {
            (.727f, -185, 188.4f, false), (.455f, -176.6f, 37.9f, false), (.424f, -17.9f, 32.75f, false), (.606f, -221.15f, -74.25f, false),
            (.424f, -185.9f, -277.25f, false), (.424f, 421.1f, -295.25f, false), (.333f, 444.2f, -277.75f, true),
            (.303f, 546.85f, -309.95f, false), (.342f, 609.25f, -197.7f, true), (.303f, 104.9f, -270.95f, false),
            (.152f, -210.55f, -321.8f, false), (.364f, -300.5f, -301.6f, true), (.364f, -372.45f, -298.6f, false),
            (.303f, -424.05f, -268.95f, true), (.242f, -592.6f, -242.3f, false), (.727f, -603.95f, -208.55f, true),
            (.273f, -569.3f, 66.85f, false), (.183f, -337.2f, 137.35f, true), (.364f, -137.5f, 228.35f, true),
            (.364f, -195.5f, -103.6f, true), (.424f, -109.9f, -290.25f, true),
        };

        readonly bool card, tint;
        readonly string backdrop;
        readonly float hold;
        readonly List<TextMeshProUGUI> lines = new List<TextMeshProUGUI>(), words = new List<TextMeshProUGUI>();
        readonly TextMeshProUGUI kind, name;

        protected override float Hold => hold;

        public StoryReward(RectTransform parent, StoryPack pack, string language, BattleSeries series)
            : base(parent, pack, language, series)
        {
            card = scene["message"] != null;
            backdrop = (string)scene["backdrop"];
            tint = (bool?)scene["tint"] ?? true;
            if (card)
            {
                foreach (string row in Pick(scene["message"]).Split('\n')) lines.Add(Fit(row, 46, 640, White, CardLine));
                hold = CardHold;
                Cue(0, "vo_bond_max");
                Text = Pick(scene["message"]);
            }
            else
            {
                foreach (string word in this.language == "ja" ? new[] { "新しい", "ごほうびを", "ゲット!" } : new[] { "New", "reward", "unlocked!" })
                    words.Add(Words(word, 54, HeadlineFill, HeadlineLine));
                kind = Words((string)scene["reward"] switch
                {
                    "song" => Pick("楽曲", "Song"), "costume" => Pick("きぐるみ", "Costume"), _ => Pick("称号", "Title"),
                }, 28, White);
                name = Fit(Pick(scene["name"]).Split('\n')[0], 34, 330, NameFill);
                hold = RewardHold;
                Cue(0, "se_reward_beam");
                Cue(20, "se_reward_flash");
                Text = kind.text + "\n" + name.text;
            }
            Music((string)pack.Script.Raw["music"]);
        }

        // 0 -> 1 -> 0 over `period` frames
        static float Tri(float f, float period) { float u = f % period / period; return 1 - Mathf.Abs(2 * u - 1); }

        protected override void Draw(float f)
        {
            if (card) DrawCard(f);
            else
            {
                Backdrop(backdrop);
                if (tint) Put("reward_tint", 639, 360, at: true, sx: 160.75f, sy: 1);
                DrawBeam(f);
                if (f >= PanelAt) DrawPanel(f);
            }
            if (f >= hold) ShowHint();
        }

        // The purple band slides in, a white beam flips in and bursts into a flash, then a glow pulses with streaks.
        void DrawBeam(float f)
        {
            float lf = f < LoopAt + LoopLength ? f : LoopAt + (f - LoopAt) % LoopLength;
            float u = f / 6;
            float bandX = BeamX + Lerp(-1439, 0, u), bandSx = Lerp(1.193f, 10, u) * 1.632f, bandFade = Clamp01(u);
            Put("reward_band", bandX, BeamY, at: true, sx: bandSx, sy: 3.01f, fade: bandFade);
            Put("reward_band", bandX, BeamY, at: true, sx: bandSx, sy: 3.01f,
                fade: bandFade * (lf < LoopAt ? Lerp(1, .6f, (lf - 21) / 49) : Lerp(.6f, 1, Tri(lf - LoopAt, LoopLength))));
            if (f <= 38)
            {
                float x = 0, sx = 1, sy = .23f, fade = .9f;
                if (f <= 9) { x = Lerp(-1432, 0, f / 9); sx = Lerp(.13f, 1, f / 9); sy = Lerp(3.3f, .23f, f / 9); fade = f / 10; }
                else if (f >= 20)
                {
                    float v = Clamp01((f - 20) / 10);
                    sy = f <= 30 ? Lerp(.77f, 19, v * v) : Lerp(19.9f, 26.3f, (f - 31) / 7);
                    fade = f <= 30 ? 1 : Lerp(.89f, .11f, (f - 31) / 7);
                }
                Put("reward_beam", BeamX + x, BeamY + 9, at: true, sx: sx * 1.632f, sy: sy, fade: fade, add: f >= 20);
            }
            if (lf >= LoopAt)
            {
                float g = 1 - Tri(lf - LoopAt, LoopLength);
                Put("reward_glow", BeamX, BeamY - Lerp(4.6f, 13.9f, g), at: true, sx: 25, sy: (.15f + 1.35f * g) * 4.634f, fade: .8f * g);
            }
            if (f < LoopAt) return;
            foreach (var s in Streaks)
            {
                if (lf < s[0] || lf > s[1]) continue;
                float v = (lf - s[0]) / (s[1] - s[0]);
                Put("reward_streak", Lerp(s[4], s[5], v), s[3], at: true, sx: Lerp(s[6], s[7], v), sy: s[8],
                    fade: lf <= s[2] ? (lf - s[0]) / (s[2] - s[0]) : 1 - (lf - s[2]) / (s[1] - s[2]));
            }
        }

        void DrawPanel(float f)
        {
            float pf = f - PanelAt;
            float fade = Clamp01(pf / 7), breath = Tri(pf, 140);
            Put("reward_shadow", PanelX + 11, PanelY + 1, at: true, sx: 1.293f + .546f * breath, sy: 1 + .278f * breath, fade: fade);
            Put("reward_panel", PanelX, PanelY + 37, at: true, fade: fade);
            Show(kind, PanelX, PanelY - 12, 1, fade);
            Show(name, PanelX, PanelY + 47, 1, fade);
            float cycle = pf % 140;
            foreach (var s in Sparkles)
            {
                float v = cycle - s[0];
                if (v < 0 || v >= 80) continue;
                float k = 1 - Mathf.Abs(v - 39) / 40;
                Put("reward_sparkle", PanelX + s[2], PanelY + s[3], at: true, s: s[1] * Lerp(.435f, 1.196f, k), fade: fade * k);
            }
            // The three words hop in turn.
            const float gap = 8;
            float width = gap * (words.Count - 1);
            foreach (var word in words) width += WidthOf(word);
            float x = 646 - width / 2, hop = pf % 130;
            for (int i = 0; i < words.Count; i++)
            {
                float at = i == 0 ? 0 : i == 1 ? 22 : 40;
                float dy = hop >= at && hop <= at + 20 ? -7.5f * Tri(hop - at, 21) : 0;
                Show(words[i], x + WidthOf(words[i]) / 2, 292 + dy, 1, fade);
                x += WidthOf(words[i]) + gap;
            }
        }

        void DrawCard(float f)
        {
            Put("ending_art", 0, 0);
            if (f < 36) return;
            float fade = Clamp01((f - 36) / 14);
            Put("bond_max_panel", 640, 491, at: true, fade: fade);
            for (int i = 0; i < lines.Count; i++) Show(lines[i], 640, 491 + (i - (lines.Count - 1) / 2f) * 62, 1, fade);
            float k = Tri(f - 36, 120);
            foreach (var t in Twinkles) Put("twinkle", 642 + t.X, 360 + t.Y, at: true, s: t.S, fade: t.Second ? 1 - k : k);
        }
    }
}

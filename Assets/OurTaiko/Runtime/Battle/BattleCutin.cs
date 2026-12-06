using System;
using UnityEngine;
using Art = OurTaiko.Battle.BattleView.Art;
using Layer = OurTaiko.Battle.BattleView.Layer;

namespace OurTaiko.Battle
{
    // A special move's cut-in: the band, the partner's portrait and the move's own effects and
    // sounds. Ported from PyTaikoGreen's enso_battle.lua (draw_cutin, draw_slash) and
    // enso_skills.lua, GPL-3.0: positions are its 1280x720 pixels, `f` its 60 fps frame count.
    internal sealed class BattleCutin
    {
        public const float Length = 2420, In = 450, SlashAt = 1167, Out = 2117;
        const float Frame = 1000f / 60;
        readonly Layer layer;
        readonly Art art;
        readonly Material additive;
        readonly PackAudio audio;
        readonly Texture2D white = Texture2D.whiteTexture;
        int move = -1;
        bool swung, slashed;
        readonly bool[] cued = new bool[2];

        public BattleCutin(Layer layer, Art art, Material additive, PackAudio audio)
        {
            this.layer = layer;
            this.art = art;
            this.additive = additive;
            this.audio = audio;
        }

        // A special has fired: its move (BattleMoves, 0-based).
        public void Start(int fired)
        {
            move = fired;
            swung = slashed = false;
            cued[0] = cued[1] = false;
            audio.Effect(move == 9 ? "se_cutin_10" : "se_cutin");
            audio.Effect("vo_skill");
        }

        // ---------------------------------------------------------------- helpers (enso_skills.lua)

        static float Clamp01(float v) => Mathf.Clamp01(v);
        static float Lerp(float a, float b, float q) => a + (b - a) * Clamp01(q);
        static float Span(float f, float a, float b) => Clamp01((f - a) / (b - a));
        static float EaseOut(float q) => 1 - (1 - q) * (1 - q);
        // 0 -> 1 over [a, b], then 1 -> 0 over [c, d]
        static float Window(float f, float a, float b, float c, float d)
            => f < a || f >= d ? 0 : f < b ? (f - a) / (b - a) : f < c ? 1 : 1 - (f - c) / (d - c);
        // A fixed pseudo-random value in [0, 1) per particle i and property k.
        static float Rnd(int i, int k)
        {
            double v = Math.Sin(i * 12.9898 + k * 78.233) * 43758.5453;
            return (float)(v - Math.Floor(v));
        }
        // Everything leaves with the band.
        static float Leave(float f) => 1 - Span(f, 139, 148);

        // enso_battle.lua spr: drawn about (ax, ay) of the scaled cel, the centre unless given.
        void Spr(string key, float x, float y, float s = 1, float sx = float.NaN, float sy = float.NaN, float rot = 0,
            float fade = 1, int frame = 0, bool add = false, float ax = .5f, float ay = .5f)
        {
            if (fade <= 0) return;
            float kx = float.IsNaN(sx) ? s : sx, ky = float.IsNaN(sy) ? s : sy;
            var crop = art.Read(key, frame).Crop;
            layer.Put(art, key, x + crop.width * kx * (.5f - ax), y + crop.height * ky * (.5f - ay), scaleX: kx, scaleY: ky,
                opacity: Clamp01(fade), frame: frame, angle: -rot, material: add ? additive : null);
        }

        void Cue(int index, float f, float at, string sound)
        {
            if (f < at || cued[index]) return;
            cued[index] = true;
            audio.Effect(sound);
        }

        // ---------------------------------------------------------------- the cut-in (draw_cutin)

        // t: milliseconds since the special fired.
        public void Draw(float t)
        {
            if (move < 0 || t < 0 || t >= Length) return;
            float f = t / Frame + 4;
            if (move == 0)
            {
                if (t >= In && !swung) { swung = true; audio.Effect("se_slash"); }
                if (t >= SlashAt && !slashed) { slashed = true; audio.Effect("se_slash_hit"); }
            }
            Sounds(f);
            if (t < In + 100)
            {
                float veil = Mathf.Min(t / 300, 1) * (1 - Clamp01((t - In) / 100));
                layer.Fill(white, 0, 360, 1280, 360, new Color(1, 1, 1, 90 / 255f * veil));
                Spr("cutin_band", 0, 350, ax: 0, ay: 0, sx: Lerp(.05f, .2f, t / In), fade: veil, add: true);
            }
            float leaving = Clamp01((t - Out) / 300);
            float fade = 1 - leaving;
            Back(f);
            if (t < In) return;
            float bandX = Lerp(-1021, -279, (t - In) / 100);
            float bandScale = Lerp(.859f, 1, leaving);
            float swap = .5f + .5f * Mathf.Sin(t / 1200 * 2 * Mathf.PI);
            Spr("cutin_band", bandX, 350, ax: 0, ay: 0, sx: bandScale, frame: move, fade: fade);
            Spr("cutin_band", bandX, 350, ax: 0, ay: 0, sx: bandScale, frame: move, fade: fade * (1 - swap));
            Spr("cutin_band_alt", bandX, 350, ax: 0, ay: 0, sx: bandScale, frame: move, fade: fade * swap);

            float linesX = t < Out ? Lerp(-651, -241, (t - 517) / 67) : Lerp(-241, -172, leaving);
            bool alt = Mathf.FloorToInt(t / (3 * Frame)) % 2 == 0;
            Spr(alt ? "cutin_lines" : "cutin_lines_alt", linesX, 350, ax: 0, ay: 0, fade: Window(t, 517, 583, Out, Length) * .5f);

            float p = t - In;
            float amitieX = -289 - 15 * (1 - Clamp01(p / 1617)) - 797 * Mathf.Exp(-p / 68);
            if (move == 9) TrueSaberMid(f);
            if (move == 4) HacchakePortrait(f);
            else if (move == 7) BloodyFaustPortrait(f, amitieX, fade);
            else Spr("cutin_amitie", amitieX, 350, ax: 0, ay: 0, fade: fade);
            if (move == 0) Slash(t, "slash_start", "slash", "slash_glow", 0, 0);
            else if (move == 9) Slash(t, "true_slash_start", "true_slash", "true_slash_glow", 15, 50);
            Front(f);
        }

        void Sounds(float f)
        {
            switch (move)
            {
                case 1: Cue(0, f, 64, "se_skill_02"); break;
                case 2: Cue(0, f, 64, "se_skill_03"); break;
                case 3: Cue(0, f, 88, "se_skill_04"); break;
                case 4: Cue(0, f, 88, "se_skill_05"); Cue(1, f, 88, "se_skill_05_hit"); break;
                case 5: Cue(0, f, 39, "se_skill_06"); Cue(1, f, 88, "se_skill_06_hit"); break;
                case 6: Cue(0, f, 51, "se_skill_07"); break;
                case 7: Cue(0, f, 35, "se_skill_08"); Cue(1, f, 88, "se_skill_08_hit"); break;
                case 8: Cue(0, f, 55, "se_skill_09"); Cue(1, f, 88, "se_skill_09_hit"); break;
                case 9: Cue(0, f, 77, "se_skill_10"); break;
            }
        }

        void Back(float f)
        {
            switch (move)
            {
                case 1: LeafStorm(f); break;
                case 2: Thunderbolt(f); break;
                case 3: Earthquake(f); break;
                case 4: HacchakeBack(f); break;
                case 5: BubbleLauncher(f); break;
                case 6: EnergyCannonBack(f); break;
                case 8: HolyRay(f); break;
            }
        }

        void Front(float f)
        {
            switch (move)
            {
                case 4: HacchakeFront(f); break;
                case 6: EnergyCannonFront(f); break;
                case 7: BloodyFaustFront(f); break;
                case 9: TrueSaberFront(f); break;
            }
        }

        // draw_slash: the sword's stroke, `delay` frames after the special lands.
        void Slash(float t, string start, string main, string glow, float delay, float dx)
        {
            const float X = -314, Y = -75, S = .873f, Cx = 186, Cy = 323;
            float f = (t - SlashAt) / Frame - delay;
            if (f < 0) return;
            float drift = 36 * Clamp01((f - 4) / 56);
            float master = Clamp01(f / 3) * Lerp(1, .8f, (f - 4) / 56) * (1 - Clamp01((f - 57) / 17));
            float x = X + drift, cx = Cx + drift + dx;
            if (f < 6) Spr("slash_blur", cx - 179, Cy - 72, s: 1.746f, rot: -4, fade: .91f * (1 - f / 6), add: true);
            if (f < 8) Spr(start, x, Y, ax: 0, ay: 0, s: S, fade: master * Lerp(0, .75f, f / 3));
            if (f >= 4 && f < 26)
            {
                float q = (f - 4) / 22;
                Spr(glow, cx, Cy, s: S * Lerp(1, 1.134f, q), fade: master * .5f * (1 - q), add: true);
            }
            if (f >= 8 && f < 30)
            {
                float q = (f - 8) / 22;
                Spr(glow, cx, Cy, s: S * Lerp(1, 1.223f, q), fade: master * .2f * (1 - q), add: true);
            }
            if (f >= 4 && f < 68)
                Spr(main, x, Y, ax: 0, ay: 0, s: S, fade: master * (f < 50 ? 1 : Lerp(.97f, .34f, (f - 50) / 18)));
        }

        // ---------------------------------------------------------------- the moves (enso_skills.lua)

        static readonly float[][] LeafStreaks = { new float[] { 668, 50 }, new float[] { -177, -1763 } };

        void LeafStorm(float f)
        {
            if (f < 64) return;
            float fade = Leave(f);
            Spr("leaf_glow", 846, 455, sx: 1.65f, fade: .14f * fade);
            foreach (var p in LeafStreaks)
                Spr("leaf_streak", p[0] + 3 * (f - 64), p[1] + 6.5f * (f - 64), s: 2.5f, rot: -25, fade: fade);
            for (int i = 1; i <= 16; i++)
            {
                float q = (f - 72 - 38 * Rnd(i, 5)) / 30;
                if (q >= 0 && q < 1)
                    Spr("leaf_burst", 500 + 780 * Rnd(i, 6), 380 + 330 * Rnd(i, 7) - 20 * q, s: .75f * EaseOut(q), fade: (1 - q) * fade);
            }
            for (int i = 1; i <= 60; i++)
            {
                float age = f - 65 - 15 * Rnd(i, 1);
                if (age < 0) continue;
                bool wind = i % 3 == 0;
                float speed = (wind ? 8 : 4) + 6 * Rnd(i, 2);
                float x = 340 + 1060 * Rnd(i, 3) + .42f * speed * age;
                float y = -130 + 480 * Rnd(i, 4) + .91f * speed * age;
                Spr(wind ? "leaf_wind" : "leaf", x, y, frame: wind ? i % 3 : i % 9, s: .35f + .65f * Rnd(i, 8),
                    rot: i % 4 == 0 ? -15 : -25, fade: (wind ? .6f : 1) * Span(age, 0, 2) * fade);
            }
        }

        static readonly float[][] ThunderBolts =
        {
            new float[] { 72, 926, 85, -60, 1.93f, 152, -156 }, new float[] { 77, 894, 577, 105, 1.68f, -40, -60 },
            new float[] { 89, 586, 540, 32, 1.19f, -78, -63 }, new float[] { 92, 454, 278, -143, 2.35f, -151, -218 },
            new float[] { 93, 963, 672, 145, 1.38f, 0, 0 }, new float[] { 101, 942, 362, 105, 1, 74, -172 },
        };
        static readonly float[][] ThunderCrawl =
        {
            new float[] { 103, 1245, 634, 0, .56f, .37f }, new float[] { 110, 1135, 352, -37, .83f, .45f },
            new float[] { 115, 412, 356, -118, .65f, .45f },
        };

        void Thunderbolt(float f)
        {
            if (f < 64) return;
            float fade = Leave(f);
            float life = Span(f, 64, 149);
            Spr("thunder_glow", 718, 334, s: Lerp(1.6f, 2, life), fade: .93f * Lerp(1, .66f, life) * fade);
            if (f < 67) return;
            float grow = Lerp(.54f, 1, Span(f, 67, 73));
            float strike = .93f * (1 - Span(f, 118, 147));
            float flicker = Mathf.FloorToInt(f / 2) % 2 == 0 ? 1 : .65f;
            Spr("thunder_bolts_glow", 743 + 20 * life, 349, s: grow, fade: strike);
            Spr("thunder_bolts", 763, 349, s: grow, fade: strike * flicker);
            Spr("thunder_bolts", 762, 342, s: grow, fade: .48f * strike, add: true);
            if (f >= 73) Spr("thunder_sparks", 767, 347, fade: strike * flicker);
            if (f >= 77) Spr("thunder_haze", 804, 388, fade: strike);
            for (int i = 0; i < ThunderBolts.Length; i++)
            {
                var b = ThunderBolts[i];
                if (f < b[0]) continue;
                float q = Span(f, b[0], 147);
                float blink = Mathf.FloorToInt(f / 3 + i + 1) % 3 == 0 ? .5f : 1;
                Spr("thunder_bolt", b[1] + b[5] * q, b[2] + b[6] * q, s: b[4], rot: b[3], fade: .93f * blink * (1 - q) * fade);
            }
            if (f >= 74)
            {
                float q = Span(f, 74, 147);
                Spr("thunder_bolt_long", 976 + 162 * q, 87 - 196 * q, sx: Lerp(1, 1.76f, q), rot: -51, fade: .93f * (1 - q));
            }
            foreach (var c in ThunderCrawl)
                if (f >= c[0])
                    Spr("thunder_crawl", c[1], c[2], sx: c[4], sy: c[5], rot: c[3], fade: .93f * (1 - Span(f, c[0], 147)), add: true);
        }

        // key, x, y, the frame it bursts out of the ground
        static readonly (string Key, float X, float Y, float At)[] Rocks =
        {
            ("rocks_back", 1112, 480, 89), ("rocks_right", 997, 426, 95), ("rocks_left", 656, 485, 92), ("rocks_tall", 588, 480, 97),
        };
        static readonly (string Key, float X0, float Y0, float X1, float Y1, float S0, float S1, float Full)[] Dust =
        {
            ("dust_left", 551, 530, 511, 472, .26f, 1.03f, 102), ("dust_right", 950, 636, 1118, 499, .53f, 1.2f, 102),
            ("dust_mid", 762, 550, 762, 441, 1, 1, 112),
        };
        static readonly float[][] Chips =
        {
            new float[] { 103, 264, 70, 575, .93f, 1 }, new float[] { 105, 1262, 144, 459, .92f, 1 },
            new float[] { 111, 417, 94, 203, .71f, .7f }, new float[] { 112, 678, 5, 155, .89f, .7f },
        };
        static readonly float[][] Debris =
        {
            new float[] { 89, 617, 562, 396, 261, .86f, 1 }, new float[] { 91, 997, 536, 1210, 241, 1, 1.37f },
        };

        void Earthquake(float f)
        {
            if (f < 88) return;
            float fade = Leave(f);
            if (f < 94) Spr("rock_burst", 761, 526 - 2.6f * (f - 88), s: 1 + .005f * (f - 88));
            foreach (var d in Dust)
            {
                if (f < 92) continue;
                float q = Span(f, 92, 148);
                float a = .7f * Window(f, 92, d.Full, 140, 148);
                for (int row = 0; row < 2; row++)
                    Spr(d.Key, Lerp(d.X0, d.X1, q), Lerp(d.Y0, d.Y1, q) + 164 * row, s: Lerp(d.S0, d.S1, q), fade: a);
            }
            foreach (var r in Rocks)
            {
                if (f < r.At) continue;
                float q = Span(f, r.At, r.At + 4);
                Spr(r.Key, r.X, r.Y + 40 * (1 - EaseOut(q)) + 10 * Span(f, r.At + 4, 148), sy: Lerp(1.06f, 1, q), fade: fade);
            }
            for (int i = 0; i < Debris.Length; i++)
            {
                var d = Debris[i];
                float q = Span(f, d[0], d[0] + 14);
                if (f >= d[0] && q < 1)
                    Spr("rock_debris", Lerp(d[1], d[3], q), Lerp(d[2], d[4], q), s: Lerp(d[5], d[6], q),
                        rot: i == 0 ? 180 * (1 - q) : 0, fade: 1 - q);
            }
            if (f >= 92)
                Spr("rock_pebbles", 852, Lerp(651, 682, Span(f, 92, 96)), s: Lerp(.35f, 1, Span(f, 92, 96)), fade: Window(f, 92, 96, 120, 148));
            if (f >= 94 && f < 97) Spr("dust_puff", 797, 501);
            if (f >= 99 && f < 114)
            {
                float q = Span(f, 99, 113);
                Spr("dust_ring", 796, Lerp(538, 500, q), sx: Lerp(.88f, 1.43f, q), sy: Lerp(.88f, 1.28f, q), fade: 1 - q);
            }
            foreach (var c in Chips)
                if (f >= c[0])
                    Spr("rock_chips", c[1], Lerp(c[2], c[3], Span(f, c[0], 148)), s: c[4], fade: c[5] * Window(f, c[0], c[0] + 4, 140, 148));
        }

        void BubbleLauncher(float f)
        {
            if (f < 38) return;
            float fade = Leave(f);
            for (int i = 1; i <= 38; i++)
            {
                float born = 38 + 22 * Rnd(i, 1);
                float age = f - born;
                float pop = i % 5 == 0 ? float.PositiveInfinity : 69 + 38 * Rnd(i, 2);
                if (age < 0 || f >= pop + 10) continue;
                float q = EaseOut(Span(age, 0, 40));
                float x = Lerp(380 + 300 * Rnd(i, 3), 560 + 700 * Rnd(i, 4), q) + .6f * age;
                float y = Lerp(300 + 320 * Rnd(i, 5), 80 + 640 * Rnd(i, 6), q) - .3f * age;
                float s = Lerp(.1f, .2f + .75f * Rnd(i, 7), q);
                if (f < pop) Spr("bubble", x, y, frame: i % 4, s: s, fade: Span(age, 0, 3) * fade);
                else
                {
                    float p = Span(f, pop, pop + 10);
                    Spr("bubble_pop", x, y, frame: i % 3, s: s * Lerp(1.6f, 2.2f, p), fade: 1 - p * p);
                }
            }
            if (f < 93) return;
            float grow = Span(f, 93, 148);
            Spr("bubble_sparkles", 724, 350, frame: 0, s: Lerp(.5f, 1, grow), fade: fade, add: true);
            Spr("bubble_sparkles", 1025, 490, frame: 1, s: Lerp(.5f, 1, grow), fade: fade, add: true);
        }

        void EnergyCannonBack(float f)
        {
            if (f >= 86)
            {
                float tint = Window(f, 86, 91, 130, 149);
                float sy = f < 91 ? Lerp(.05f, 1.22f, Span(f, 86, 91)) : Lerp(1.22f, .14f, Span(f, 91, 149));
                Spr("beam_tint", 844, 551, sx: 117.5f, sy: sy, fade: .5f * tint);
                Spr("beam_tint", 648, 134, sx: 171, sy: .95f, fade: .15f * tint);
            }
            if (f < 88) return;
            float grow = Span(f, 88, 94);
            float fade = Leave(f);
            Spr(Mathf.FloorToInt(f / 2) % 2 == 0 ? "beam" : "beam_alt", 286, 532, ax: 0, sx: Lerp(.18f, 1, grow), sy: 1.45f, fade: fade);
            Spr("beam_sparks", Lerp(403, 925, grow), 536, frame: Mathf.FloorToInt(f / 3) % 3, fade: fade);
        }

        void EnergyCannonFront(float f)
        {
            const float X = 409, Y = 548;
            if (f >= 51 && f < 69) { float q = Span(f, 51, 69); Spr("beam_petals", X, Y, s: Lerp(2, .1f, q), fade: 1 - q); }
            if (f >= 52 && f < 64) { float q = Span(f, 52, 63); Spr("beam_charge", X, Y, s: Lerp(3, .01f, q), fade: q); }
            if (f >= 56 && f < 72) { float q = Span(f, 56, 71); Spr("beam_flash", X, Y, s: Lerp(.1f, 6, q), fade: 1 - q, add: true); }
            if (f >= 57 && f < 75) { float q = Span(f, 57, 75); Spr("beam_petals_green", X, Y, s: Lerp(2, .1f, q), fade: 1 - q); }
        }

        void BloodyFaustPortrait(float f, float amitieX, float fade)
        {
            if (f < 88)
            {
                float x = amitieX + 589;
                Spr("cutin_don", x, 540, fade: fade);
                Spr("cutin_don_fist", x + 12, 540, fade: fade);
            }
            else Spr("cutin_don_punch", Lerp(486, 502, Span(f, 88, 148)), 540, fade: fade);
        }

        void BloodyFaustFront(float f)
        {
            if (f >= 39 && f < 59) { float q = Span(f, 39, 58); Spr("faust_ring", Lerp(77, 91, q), 412, s: Lerp(1.8f, .2f, q)); }
            if (f >= 53 && f < 85) { float q = Span(f, 53, 84); Spr("faust_flare", 91, 410, s: Lerp(.2f, 1.5f, q), rot: 120 * q, fade: 1 - q); }
            if (f < 88) return;
            foreach (float from in new[] { 88f, 93f })
            {
                float q = Span(f, from, from + 33);
                if (q < 1) Spr("faust_fire", Lerp(774, 446, q), Lerp(476, 643, q), s: Lerp(.3f, 1.5f, q), fade: 1 - Span(q, .5f, 1));
            }
            float blast = Span(f, 88, 112);
            if (blast < 1)
            {
                float burn = 1 - Span(blast, .5f, 1);
                Spr("faust_flame", Lerp(828, 982, blast), Lerp(445, 338, blast), s: Lerp(.3f, 1.2f, blast), fade: burn);
                Spr("faust_blast", 807, 474, s: Lerp(.4f, 1.5f, blast), fade: burn);
            }
            float sparks = Span(f, 88, 121);
            if (sparks < 1)
            {
                Spr("faust_sparks", 802, 476, s: Lerp(.2f, 2, sparks), fade: 1 - sparks);
                Spr("faust_sparks", 802, 476, s: Lerp(.2f, 1.3f, sparks), rot: 55, fade: 1 - sparks);
            }
        }

        // the frame the ray lands, x, the ground's y, scale
        static readonly float[][] HolyRays = { new float[] { 75, 875, 690, 1 }, new float[] { 101, 1164, 600, .62f }, new float[] { 111, 602, 535, .62f } };

        void HolyRay(float f)
        {
            float fade = Leave(f);
            for (int r = 1; r <= HolyRays.Length; r++)
            {
                var ray = HolyRays[r - 1];
                float x = ray[1], ground = ray[2], k = ray[3];
                float g = f - ray[0];
                if (g >= -20)
                {
                    float bottom = Lerp(-60, ground, Span(g, -20, 0));
                    float beam = k < 1 ? 1 - .83f * Span(g, 0, 18) : 1;
                    if (k == 1 || g < 19)
                    {
                        float sy = (bottom + 60) / 1061;
                        Spr("holy_pillar", x, bottom, ay: 1, sx: 1.24f * k, sy: sy, fade: beam * fade);
                        Spr("holy_pillar_core", x, bottom, ay: 1, sx: 1.3f * k, sy: sy, fade: beam * fade);
                    }
                }
                if (g < 0) continue;
                Spr("holy_glow", x + 22 * k, ground + 48 - 48 * Span(g, 0, 74), s: k * Lerp(1, 1.12f, Span(g, 0, 74)), fade: .5f * fade);
                if (g < 13) Spr("holy_dome", x, ground - 13, frame: Mathf.FloorToInt(g / 2) % 3, s: k * Lerp(.3f, .7f, g / 13));
                else if (g < 18)
                {
                    float q = Span(g, 13, 18);
                    Spr("holy_dome", x, ground - 150 * k * q, frame: 0, s: k * Lerp(1.7f, 2.6f, q), fade: 1 - q * q);
                    Spr("holy_burst", x + 11 * k, ground - 110 * k, s: k * Lerp(.81f, 1.05f, q));
                }
                if (g < 18)
                    Spr("holy_orb", x + 15 * k, ground - 36 - 36 * Span(g, 0, 17), s: k * Lerp(.5f, 2.15f, Span(g, 0, 17)), fade: Window(g, 0, 4, 4, 17));
                float w = Span(g, 13, 40);
                if (g >= 13 && w < 1)
                    Spr("holy_wisps", x - 13 * k, ground - Lerp(171, 428, w) * k, s: k * Lerp(1.18f, 3.23f, w), fade: .5f * Window(g, 13, 24, 24, 40));
                if (g >= 15)
                    Spr("holy_smoke", x, ground - 20, s: k * Lerp(.6f, 1.2f, Span(g, 15, 60)), fade: .8f * Window(g, 15, 20, 40, 60) * fade);
                for (int i = 1; i <= 6; i++)
                {
                    float age = g - (1 + 40 * Rnd(r * 10 + i, 1));
                    if (age >= 0 && age < 38)
                        Spr("holy_sparkles", x + (Rnd(r * 10 + i, 2) - .5f) * 300 * k, ground - 40 - 6.3f * age, frame: i % 2,
                            s: Lerp(.2f, 1, Rnd(r * 10 + i, 3)), fade: Window(age, 0, 6, 26, 38) * fade);
                }
            }
        }

        void TrueSaberMid(float f)
        {
            if (f >= 41 && f < 81) Spr("true_glow", 128, 515, fade: Window(f, 41, 45, 60, 81), add: true);
        }

        static readonly float[] SpeckTurns = { -135, 0, 95, 120, 180 };

        void TrueSaberFront(float f)
        {
            float fade = Leave(f);
            if (f >= 41)
            {
                float q = Span(f, 41, 149);
                Spr("true_sparkle", Lerp(14, 40, q), Lerp(497, 553, q), s: Lerp(.5f, 1.38f, Span(f, 41, 60)), fade: fade, add: true);
            }
            if (f >= 42 && f < 97)
            {
                float q = Span(f, 42, 96);
                Spr("true_flare", 48 + 306 * q, 515 + 149 * q, s: Lerp(1, 2.22f, q), fade: 1 - q);
            }
            if (f >= 48)
            {
                Spr("true_rays", 43, 475, s: Lerp(1, 2.41f, Span(f, 48, 149)), rot: 12 * Span(f, 48, 149), fade: fade);
                for (int i = 1; i <= 3; i++)
                {
                    float age = f - (48 + 40 * Rnd(i, 1));
                    if (age >= 0 && age < 60)
                        Spr("true_specks", -72 + 1033 * Rnd(i, 2), 300 + 400 * Rnd(i, 3) - 2.4f * age, s: Lerp(.61f, 1, Rnd(i, 4)),
                            rot: SpeckTurns[i % 5], fade: .6f * Window(age, 0, 5, 40, 60));
                }
            }
            if (f >= 78)
                Spr(Mathf.FloorToInt(f / 2) % 2 == 0 ? "true_arc" : "true_arc_alt", Lerp(745, 780, Span(f, 78, 148)), 302, s: 2.05f,
                    fade: Window(f, 78, 80, 116, 140));
            if (f >= 93 && f < 139)
            {
                float q = Span(f, 93, 138);
                Spr("true_slash_halo", Lerp(102, 233, q), Lerp(229, 327, q), s: Lerp(1.86f, 2.47f, q), fade: .94f * (1 - q), add: true);
            }
        }

        static readonly float[][] Embers =
        {
            new float[] { 90, 809, 362, 0 }, new float[] { 95, 676, 372, 1 }, new float[] { 104, 649, 401, 0 }, new float[] { 109, 555, 318, 1 },
            new float[] { 118, 939, 251, 0 }, new float[] { 123, 855, 336, 1 }, new float[] { 132, 939, 251, 0 }, new float[] { 137, 690, 187, 1 },
        };

        void HacchakeBack(float f)
        {
            if (f >= 34) Spr("hacchake_haze", 641, 140, sx: 325, fade: .398f * Window(f, 34, 51, 135, 145));
        }

        void HacchakePortrait(float f)
        {
            if (f < 31 || f >= 149) return;
            float g = f - 31;
            Spr("cutin_rulco", 101 - 272 + 812 * EaseOut(Span(f, 31, 128)), 536, frame: g < 35 ? 0 : g < 40 ? 1 : g < 45 ? 2 : 3,
                fade: f < 131 ? 1 : .945f * (1 - Span(f, 131, 148)));
        }

        void HacchakeFront(float f)
        {
            if (f < 85 || f >= 146) return;
            int frame = Mathf.FloorToInt((f - 85) / 3) % 3;
            if (f < 93)
            {
                float q = Span(f, 85, 92);
                Spr("hacchake_fire", 101 + Lerp(313, 750, q), 540 + Lerp(171, -4, q), frame: frame, sx: Lerp(.105f, 1, q), sy: Lerp(.054f, 1, q), fade: q);
            }
            else if (f < 139) Spr("hacchake_fire", 851, 536, frame: frame);
            else
            {
                float q = Span(f, 139, 145);
                Spr("hacchake_fire", 101 + Lerp(762, 838, q), 540 + Lerp(-15, -78, q), frame: frame, sx: Lerp(1.026f, 1.18f, q),
                    sy: Lerp(1.057f, 1.4f, q), fade: Lerp(.855f, 0, q));
            }
            foreach (var e in Embers)
                if (f >= e[0] && f < e[0] + 9)
                    Spr("hacchake_embers", e[1], e[2], frame: (int)e[3], fade: Window(f, e[0], e[0] + 4, e[0] + 6, e[0] + 9));
        }
    }
}

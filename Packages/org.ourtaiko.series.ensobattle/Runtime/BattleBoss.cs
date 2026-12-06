using System;
using System.Collections.Generic;
using UnityEngine;
using static OurTaiko.Battle.BattleMath;

namespace OurTaiko.Battle
{
    // A stage's boss on the field: it comes in, idles, flinches at each hit, is thrown off the screen
    // by a special move and falls back, and once beaten shakes and bursts at the song's end. Ported
    // from PyTaikoGreen's enso_stages.lua (each boss's picture) and enso_battle.lua (draw_boss,
    // boss_knock, draw_boss_dead), GPL-3.0. Times are milliseconds, positions its 1280x720 pixels.
    internal sealed class BattleBoss : IBattleBoss
    {
        const float HurtMs = 117;
        // From the special's start: thrown out, hidden, falling back, landing, settling.
        const float KnockAt = 1300, KnockOut = 350, KnockBack = 767, KnockLand = 1183, KnockSettle = 1317, KnockDone = 1500;

        // What a boss is drawn from this frame (enso_battle.lua's `p`).
        struct Pose
        {
            // Since the boss came in; infinite while it dies.
            public float T;
            // Since it finished coming in; null before.
            public float? Idle;
            public float Dx, Dy, Sy;
            // 0 -> 1 over the flinch after a hit.
            public float? Hurt;
            public bool Knock, Back;
            // 0 -> 1 as it starts to die.
            public float? Dying;
            // The dying burst of a boss without a single picture for it.
            public float S, Fade;
            public bool Add;
        }

        // How a beaten boss goes: it shakes from Hold, then at Burst its picture (Key at X, Y; none:
        // its dying pose) swells from S to Grow and fades, with a glow swelling to Glow.
        sealed class Death
        {
            public float Hold, Burst, X, Y, S = 1, Grow = float.NaN, FadeMs, Glow = float.NaN, GlowMs;
            public string Key, Voice;
        }

        static Death Later(string key, float x, float y, string voice = null) => new Death
        {
            Burst = 617, Key = key, X = x - 8, Y = y + 17, S = .909f, FadeMs = 450, Glow = 1.028f, GlowMs = 400, Voice = voice,
        };

        readonly BattlePainter o;
        readonly int stage;
        readonly float popMs;
        readonly Death death;
        // The bosses that speak, by stage.
        static readonly Dictionary<int, string> Voices = new() { [6] = "scylla", [8] = "phoenix", [10] = "dragon", [11] = "maou" };
        readonly string voice;
        double start = double.NaN, hit = double.NegativeInfinity;
        double? knock, dead;
        readonly HashSet<string> knockPlayed = new(), deadPlayed = new();

        // A special is throwing the boss about: the strikes on it are not drawn meanwhile.
        public bool Knocked { get; private set; }
        // The bosses that speak are the major ones, struck in sparks.
        public bool Sparks => voice != null;
        public string Laugh => voice == null ? null : "vo_" + voice + "_laugh";

        // speaks: the boss says its opening line (in a fight; not where it is only shown).
        public BattleBoss(BattlePainter painter, int stage, bool speaks = true)
        {
            o = painter;
            this.stage = stage;
            Voices.TryGetValue(stage, out voice);
            (popMs, death) = stage switch
            {
                2 => (283f, new Death { Hold = 150, Burst = 867, Key = "boss_ghost_wood", X = 894, Y = 358, S = .909f, FadeMs = 467, Glow = 1.136f, GlowMs = 783 }),
                4 => (433f, Later("boss_basilisk", 902, 285)),
                6 => (433f, Later("boss_scylla_bright", 902, 285, "vo_scylla_vanish")),
                8 => (433f, Later("boss_phoenix", 902, 364, "vo_phoenix_vanish")),
                10 => (767f, new Death { Burst = 1017, Key = "boss_dragon_king", X = 857, Y = 359, S = 1, Grow = 1.168f, FadeMs = 300, Voice = "vo_dragon_vanish" }),
                _ => (300f, new Death { Burst = 883, FadeMs = 417, Glow = 1.144f, GlowMs = 433, Voice = "vo_maou_vanish" }),
            };
            if (speaks && voice != null) o.Play("vo_" + voice + "_begin");
        }

        // The boss as it stands and idles `idle` ms after settling, squashed by sy (a story's reveal).
        public void DrawStanding(float idle, float sy) => DrawPose(new Pose { T = 1e9f, Idle = idle, Sy = sy });
        // The boss's whole picture where its rig is not used yet.
        public void DrawPicture(string key, float x, float y) => o.Spr(key, x, y);

        public void Hit(double ms) => hit = ms;
        // A special fired at `ms`: it lands on the boss a moment later.
        public void Special(double ms) { knock = ms + KnockAt; knockPlayed.Clear(); }
        // The beaten boss dies from `ms` on.
        public void Die(double ms) { dead = ms; deadPlayed.Clear(); }

        public void Draw(double ms)
        {
            if (double.IsNaN(start)) start = ms;
            Knocked = false;
            if (dead.HasValue && ms >= dead.Value) { DrawDead((float)(ms - dead.Value)); return; }
            float t = (float)(ms - start);
            var p = new Pose { T = t, Idle = t >= popMs ? t - popMs : null, Sy = 1 };
            if (ms - hit < HurtMs) p.Hurt = (float)(ms - hit) / HurtMs;
            if (knock.HasValue && ms >= knock.Value)
            {
                float k = (float)(ms - knock.Value);
                o.Cue(knockPlayed, true, "se_boss_knock");
                if (voice != null) o.Cue(knockPlayed, true, "vo_" + voice + "_wazahit");
                o.Cue(knockPlayed, k >= KnockBack, "se_boss_fall");
                o.Cue(knockPlayed, k >= KnockLand, "se_boss_land");
                if (k >= KnockDone) knock = null;
                else
                {
                    Knocked = p.Knock = true;
                    if (k < KnockOut) { p.Dx = Lerp(44, 919, k / KnockOut); p.Dy = Lerp(-23, -487, k / KnockOut); }
                    else if (k < KnockBack) return; // out of sight
                    else if (k < KnockLand)
                    {
                        float q = (k - KnockBack) / (KnockLand - KnockBack);
                        p.Dx = Lerp(117, 0, q); p.Dy = Lerp(-1007, 0, q); p.Back = true;
                    }
                    else if (k < KnockSettle) { p.Sy = Lerp(.99f, .918f, (k - KnockLand) / (KnockSettle - KnockLand)); p.Back = true; }
                    else { p.Sy = Lerp(.926f, 1, (k - KnockSettle) / (KnockDone - KnockSettle)); p.Back = true; }
                }
            }
            DrawPose(p);
        }

        void DrawDead(float k)
        {
            var d = death;
            o.Cue(deadPlayed, k >= d.Hold, "se_boss_shake");
            o.Cue(deadPlayed, k >= d.Burst, d.Voice != null ? "se_major_boss_vanish" : "se_boss_vanish");
            if (d.Voice != null) o.Cue(deadPlayed, k >= d.Burst, d.Voice);
            if (k < d.Burst)
            {
                float dx = k < d.Hold ? 0 : Mathf.FloorToInt((k - d.Hold) / 50) % 2 == 0 ? 10 : -10;
                DrawPose(new Pose { T = float.PositiveInfinity, Idle = 0, Dx = dx, Sy = 1, Dying = d.Hold > 0 ? Clamp01(k / d.Hold) : 1 });
                return;
            }
            void Burst(float s, float fade, bool add)
            {
                if (d.Key != null) o.Spr(d.Key, d.X, d.Y, s: s, fade: fade, add: add);
                else DrawPose(new Pose { T = float.PositiveInfinity, Idle = 0, Sy = 1, Dying = 1, S = s, Fade = fade, Add = add });
            }
            float q = (k - d.Burst) / d.FadeMs;
            if (q < 1) Burst(Lerp(d.S, float.IsNaN(d.Grow) ? d.S : d.Grow, q), 1 - q, false);
            if (!float.IsNaN(d.Glow))
            {
                float g = EaseOut(Clamp01((k - d.Burst) / d.GlowMs));
                Burst(Lerp(d.S, d.Glow, g), 1 - g, true);
            }
        }

        void DrawPose(Pose p)
        {
            switch (stage)
            {
                case 2: GhostWood(p); break;
                case 4: Basilisk(p); break;
                case 6: Scylla(p); break;
                case 8: Phoenix(p); break;
                case 10: DragonKing(p); break;
                default: Maou(p); break;
            }
        }

        // ---------------------------------------------------------------- the bosses (enso_stages.lua)

        void GhostWood(Pose p)
        {
            float dx = 0, sy = 1, fade = 1, glow = 1;
            bool leaves = true;
            float cdx = 0, cdy = 0, cfade = 1;
            if (p.Dying is float dying)
            {
                glow = 1 - dying; leaves = dying < 1;
                cdx = -80 * dying; cdy = -200 * dying; cfade = 1 - dying;
            }
            else if (p.Idle is not float idle)
            {
                float q = p.T / popMs;
                dx = Lerp(94, 5, q); fade = .945f * q; glow = 0; leaves = false;
                cdx = Lerp(80, 0, q); cdy = Lerp(-120, -50, q); cfade = q;
            }
            else
            {
                float u = idle % 767;
                if (u < 333) { sy = 1 - .039f * u / 333; glow = 1 - .79f * u / 333; cdy = 27 * Clamp01(u / 300); }
                else
                {
                    float q = (u - 333) / 434;
                    sy = .961f + .039f * q; glow = .21f + .79f * q; cdy = 27 * (1 - EaseOut(q));
                }
            }
            if (p.Hurt is float hurt) { dx += 10 * (1 - hurt); glow *= Lerp(.38f, 1, hurt); }
            if (p.Knock) { sy = p.Sy; glow = .73f; cdx = p.Dx; cdy = p.Dy; }
            float x = 902 + p.Dx + dx, y = 782 + p.Dy;
            o.Spr("boss_ghost_wood", x, y, ay: 1, sy: sy, fade: fade);
            if (glow > 0) o.Spr("boss_ghost_wood_glow", x, y, ay: 1, sy: sy, fade: fade * glow);
            if (leaves) o.Spr("boss_ghost_wood_leaves", x, y, ay: 1, sy: sy, fade: fade);
            if (cfade > 0) o.Spr("boss_chick", 731 + cdx, 57 + cdy, fade: cfade);
        }

        // The later bosses come in from the upper right and flinch alike; some breathe.
        static (float Dx, float Dy, float Sy, float Fade) LaterPose(Pose p, bool breathes)
        {
            float dx = 0, dy = 0, sy = p.Sy, fade = 1;
            if (p.T < 283)
            {
                float q = p.T / 283;
                dx = Lerp(100, 2, q); dy = Lerp(-290, -3, q); fade = .945f * q;
            }
            else if (p.T < 383)
            {
                float q = (p.T - 283) / 100;
                dx = Lerp(-4, 0, q); dy = Lerp(14, 0, q);
            }
            if (breathes && p.Idle is float idle && !p.Knock && !p.Dying.HasValue)
            {
                float w = Swell(idle % 917 / 917, .33f);
                dy += 4 * w; sy = 1 - .011f * w;
            }
            if (p.Hurt is float hurt)
            {
                float r = 1 - hurt;
                dx += 20 * r; dy += 8 * r; sy *= 1 - .023f * r;
            }
            return (p.Dx + dx, p.Dy + dy, sy, fade);
        }

        // Two purple puffs leave the nostrils at the start of every breath: from, mid, to (x, y, scale).
        static readonly (string Key, float[] From, float[] Mid, float[] To)[] BreathPuffs =
        {
            ("boss_basilisk_breath", new[] { 758f, 693, .32f }, new[] { 808f, 678, .79f }, new[] { 918f, 662, 1.07f }),
            ("boss_basilisk_breath_small", new[] { 624f, 630, .36f }, new[] { 607f, 603, .82f }, new[] { 638f, 503, 1.05f }),
        };

        void Basilisk(Pose p)
        {
            var (dx, dy, sy, fade) = LaterPose(p, true);
            o.Spr("boss_basilisk", 902 + dx, 285 + dy, sy: sy, fade: fade);
            if (p.Idle is not float idle || p.Knock || p.Dying.HasValue || p.Hurt.HasValue) return;
            float f = idle % 917 / FrameMs;
            if (f >= 42) return;
            foreach (var puff in BreathPuffs)
            {
                float[] a = puff.From, b = puff.Mid;
                float q = f / 16;
                if (f >= 16) { a = puff.Mid; b = puff.To; q = (f - 16) / 26; }
                o.Spr(puff.Key, Lerp(a[0], b[0], q), Lerp(a[1], b[1], q), s: Lerp(a[2], b[2], q), fade: f < 16 ? q : 1 - q);
            }
        }

        void Scylla(Pose p)
        {
            var (dx, dy, sy, fade) = LaterPose(p, true);
            float x = 902 + dx, y = 285 + dy;
            o.Spr("boss_scylla", x, y, sy: sy, fade: fade);
            if (p.Hurt.HasValue || p.Knock || p.Dying.HasValue)
            {
                o.Spr("boss_scylla_hurt", x + 85, y + 129 * sy, sy: sy, fade: fade);
                return;
            }
            if (p.Idle is not float idle) return;
            float q = (idle % 917 / FrameMs - 12) / 25;
            if (q >= 0 && q < 1) o.Spr("boss_scylla_bubbles", 1035, Lerp(417, 368, q), s: Lerp(.51f, .81f, q), fade: Lerp(1, .39f, q));
        }

        // Hovers 50 px up and back every 2067 ms; the glow shows at both ends of the hover.
        void Phoenix(Pose p)
        {
            var (dx, dy, sy, fade) = LaterPose(p, false);
            float x = 902 + dx, y = 364 + dy;
            if (p.Hurt.HasValue || p.Knock || p.Dying.HasValue || p.Idle is not float idle)
            {
                o.Spr("boss_phoenix", x, y, sy: sy, fade: fade);
                if (p.T >= 283 && p.T < 383)
                {
                    float q = (p.T - 283) / 100;
                    o.Spr("boss_phoenix", x, y, s: Lerp(1, 1.42f, q), fade: Lerp(.6f, .1f, q), add: true);
                }
                return;
            }
            float u = idle % 2067 / 2067;
            float lift = 25 * (1 - Mathf.Cos(2 * Mathf.PI * u));
            o.Spr("boss_phoenix_glow", x, y - lift, fade: Mathf.Abs(Mathf.Cos(2 * Mathf.PI * u)));
            o.Spr("boss_phoenix", x, y - lift);
        }

        // A rig of head, wing and claw around (648, 363) while idle, one whole picture otherwise.
        void DragonKing(Pose p)
        {
            if (p.Knock && p.Back) { o.Spr("boss_dragon_king_fall", 930 + p.Dx, 318 + p.Dy, sy: p.Sy); return; }
            if (p.Knock || p.Hurt.HasValue || p.Dying.HasValue)
            {
                o.Spr("boss_dragon_king", 857 + p.Dx + (p.Hurt is float hurt ? 16 * hurt : 0), 359 + p.Dy, sy: p.Sy);
                return;
            }
            float q = p.T / popMs;
            float ox = Lerp(614, 648, q), oy = Lerp(381, 363, q);
            float f = (p.Idle ?? 0) % 1983 / FrameMs;
            float w = 1 - Mathf.Abs(f / 59.5f - 1);
            o.Spr("boss_dragon_head_glow", ox + 302 - 22 * w, oy + 18 * w, fade: 1 - .6f * w);
            o.Spr("boss_dragon_head", ox + 302 - 22 * w, oy + 18 * w);
            float wx = ox + 220 + 18 * w, wy = oy - 136 - 40 * w;
            o.Spr("boss_dragon_wing_glow", wx, wy, rot: 8.7f * w, fade: 1 - .5f * w);
            o.Spr("boss_dragon_wing", wx, wy, rot: 8.7f * w);
            if (f >= 32 && f < 70)
            {
                float k = (f - 32) / 38;
                o.Spr("boss_dragon_breath", ox + Lerp(457, 589, k), oy + Lerp(134, 88, k), s: Lerp(.74f, 1, k), fade: Lerp(.16f, 1, k));
            }
            else if (f >= 70)
            {
                float k = (f - 70) / 49;
                o.Spr("boss_dragon_breath", ox + Lerp(589, 810, k), oy + Lerp(88, 2, k), sx: Lerp(1, 1.27f, k), sy: Lerp(1, 1.56f, k), fade: 1 - k);
            }
            o.Spr("boss_dragon_claw_glow", ox + 644 - 66 * w, oy + 272 + 22 * w, fade: 1 - .6f * w);
            o.Spr("boss_dragon_claw", ox + 644 - 66 * w, oy + 272 + 22 * w);
        }

        // The Maou's idle clock runs from its coming in: 195 frames, then frames 1-194 again.
        const float MaouLoop = 194, MaouLoop2 = 91;
        // Its sobbing parts' centres from (707, 501), and how far each bobs.
        static readonly (string Key, float X, float Y, float Bob)[] SobParts =
        {
            ("boss_maou_sob_legs", 134, 109, 2), ("boss_maou_sob_head", 212, -82, 2), ("boss_maou_sob_hand", 316, 83, 4),
        };

        static (float Rot, float X, float Y) MaouThumb(float f)
        {
            if (f >= MaouLoop2) f -= MaouLoop2;
            if (f >= 20 && f < 40) { float q = (f - 20) / 20; return (Lerp(3.8f, 78, q), Lerp(1, 19, q), Lerp(-2, -35, q)); }
            if (f >= 40 && f < 45) { float q = 1 - EaseOut((f - 40) / 5); return (50 * q, 12 * q, -22 * q); }
            return (0, 0, 0);
        }

        static (float X, float Y, float? Spin) MaouHead(float f)
        {
            if (f >= 40 && f < 55) return (0, -15 * EaseOut((f - 40) / 15), null);
            if (f >= 55 && f < 70) return (0, -15 * (1 - EaseOut((f - 55) / 15)), null);
            if (f < 130 || f >= 177) return (0, 0, null);
            float up = f < 153 ? EaseOut((f - 130) / 23) : 1 - EaseOut((f - 153) / 23);
            return (14 * up, -53 * up, 360 * (f - 130) / 47);
        }

        static (float Rot, float Dx) MaouFinger(float f)
        {
            f = (f >= 162 ? f - 92 : f) - 70;
            if (f < 0 || f >= 33) return (0, 0);
            if (f < 8) return (Lerp(0, -25, f / 8), Lerp(-1, -10, f / 8));
            if (f < 17) return (Lerp(-22, -1.5f, (f - 8) / 9), Lerp(-9, 1, (f - 8) / 9));
            if (f < 26) return (Lerp(1, 22, (f - 17) / 9), Lerp(2, 12, (f - 17) / 9));
            return (Lerp(19, 0, (f - 26) / 7), Lerp(10, 0, (f - 26) / 7));
        }

        void Maou(Pose p)
        {
            if (p.Hurt.HasValue || p.Knock || p.Dying.HasValue)
            {
                float dx = p.Hurt is float hurt ? Lerp(6, -21, 2 * hurt) : 0;
                float w = Swell((float.IsPositiveInfinity(p.T) ? 0 : p.T) % 267 / 267, .5f);
                // S and Fade are set only for the dying burst.
                float s = p.S > 0 ? p.S : 1, shown = p.S > 0 ? p.Fade : 1;
                foreach (var part in SobParts)
                    o.Spr(part.Key, 707 + p.Dx + dx + part.X * s, 501 + p.Dy + (part.Y - part.Bob * w) * s, s: s, sy: s * p.Sy, fade: shown, add: p.Add);
                return;
            }
            float slide = p.Idle.HasValue ? 0 : 315 * (1 - p.T / popMs);
            float fade = p.Idle.HasValue ? 1 : p.T / popMs;
            float f = (p.Idle is float idle ? idle + popMs : p.T) / FrameMs;
            if (f >= MaouLoop + 1) f = 1 + (f - 1) % MaouLoop;
            float x = 857 + p.Dx + slide, y = 507 + p.Dy;
            var (rot, tx, ty) = MaouThumb(f);
            var (hx, hy, spin) = MaouHead(f);
            float lift = f >= 32 && f < 61 ? -3 * Swell((f - 32) / 29, .5f) : 0;
            if (f >= 123 && f < 152) lift = -3 * Swell((f - 123) / 29, .5f);
            // The spin turns the head about a point 20 px right of and 31 px below its centre.
            float px = 0, py = 0;
            if (spin is float turn)
            {
                float r = turn * Mathf.Deg2Rad;
                px = 20.5f - 20.5f * Mathf.Cos(r) + 31.2f * Mathf.Sin(r);
                py = 31.2f - 20.5f * Mathf.Sin(r) - 31.2f * Mathf.Cos(r);
            }
            o.Spr("boss_maou_thumb_outline", x - 124 + tx, y + 34 + ty, rot: rot, fade: fade);
            o.Spr("boss_maou_head_outline", x - 24 + hx + px, y - 82 + hy + py, rot: spin ?? 0, fade: fade);
            o.Spr("boss_maou_legs", x - 5, y + 89 + lift, fade: fade);
            o.Spr("boss_maou_thumb", x - 124 + tx, y + 34 + ty, rot: rot, fade: fade);
            o.Spr("boss_maou_head", x - 24 + hx + px, y - 82 + hy + py, rot: spin ?? 0, fade: fade);
            var (frot, fdx) = MaouFinger(f);
            o.Spr("boss_maou_finger", x + 110 + fdx, y - 9, rot: frot, fade: fade);
        }
    }

    // A stage's boss as its reveal shows it (boss.lua's entrances), silent: the ghost wood slams down,
    // the later bosses drop in, the Dragon King stands out of its shadow (the reveal draws the shadow)
    // and Maou springs up before his throne; then it idles in its rig. Frames are the reveal's.
    internal sealed class BattleBossEntrance : IBattleBossEntrance
    {
        static readonly float[] SlamSquash = { .952f, 1, 1, .976f, .927f, .927f, .952f, 1, 1 };

        readonly BattlePainter o;
        readonly int stage;
        readonly BattleBoss boss;
        // From this frame it stands idle.
        readonly float settle;

        public BattleBossEntrance(BattlePainter painter, int stage)
        {
            o = painter;
            this.stage = stage;
            boss = new BattleBoss(painter, stage, speaks: false);
            settle = stage switch { 2 => 164, 4 or 6 or 8 => 170, 10 => 184, _ => 211 };
        }

        public void Draw(float f)
        {
            float idle = Mathf.Max(0, f - settle) * (1000f / 60);
            if (stage == 10)
            {
                if (f < 159) return;
                if (f < 184) boss.DrawPicture("boss_dragon_king", 857, 359);
                else boss.DrawStanding(idle, 1);
                return;
            }
            if (!Entrance(f, out float dx, out float dy, out float sy, out float fade)) return;
            o.Dx += dx; o.Dy += dy; o.Alpha = fade;
            boss.DrawStanding(idle, sy);
        }

        // Its offset from where the reveal stands it, its squash and fade at frame f; false while hidden.
        bool Entrance(float f, out float dx, out float dy, out float sy, out float fade)
        {
            dx = dy = 0; sy = fade = 1;
            switch (stage)
            {
                // Drops straight down left of its spot, bounces, then slides right to make room for the title.
                case 2:
                    if (f < 115) return false;
                    dx = -313;
                    if (f <= 134) { float u = (f - 115) / 19; dx += Lerp(35, 0, u); dy = Lerp(-728, -8, u); sy = Lerp(1, .95f, u); }
                    else if (f <= 147) dy = Lerp(-21, -179, (f - 135) / 12);
                    else if (f <= 154) { float u = (f - 148) / 6; dy = Lerp(-153, 0, u); sy = Lerp(.994f, .927f, u); }
                    else if (f <= 163) sy = SlamSquash[Mathf.Clamp(Mathf.FloorToInt(f) - 155, 0, SlamSquash.Length - 1)];
                    else if (f >= 178) dx = -313 + Lerp(30, 313, EaseOut(Clamp01((f - 178) / 147)));
                    return true;
                // Falls in from the upper right, hops back up and lands.
                case 4: case 6: case 8:
                    if (f < 120) return false;
                    if (f <= 138) { float u = (f - 120) / 18; dx = Lerp(86, -48, u); dy = Lerp(-257, 0, u); fade = u; }
                    else if (f <= 150) { float u = (f - 139) / 11; dx = Lerp(-47, -32, u); dy = Lerp(-4, -48, u); }
                    else { float u = Mathf.Pow(Clamp01((f - 151) / 19), 2); dx = Lerp(-29, 0, u); dy = Lerp(-47, 0, u); }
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
    }
}

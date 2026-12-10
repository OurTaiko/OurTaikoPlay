using System;
using System.Collections.Generic;
using UnityEngine;
using static OurTaiko.Battle.BattleMath;

namespace OurTaiko.Battle
{
    /// <summary>
    /// The battle's counts and what feeds them: the defeated count ticking up with its "+N", the
    /// sparkles a special's kills send to it, the battle power and its best banner, the special gauge,
    /// and the chests a special drops with their count. Ported from PyTaikoGreen's enso_battle.lua
    /// (kill, tick_counters, draw_sparks, draw_kill_add, draw_skill_add, draw_best_banner, draw_gauge,
    /// drop_chest, draw_chest, draw_chest_count), GPL-3.0. Times are milliseconds.
    /// </summary>
    internal sealed class BattleCounters
    {
        const float KillTickMs = 250, KillTickCatchup = 20, DigitPopMs = 67;
        const float AddX = 450, AddY = 92, AddGap = -8;
        const float SparkDelayMs = 250, SparkFlyMs = 650, SparkX = 470, SparkY = 92;
        const int SparksPerKill = 3;
        const float ChestMs = 1900, ChestX = 171.5f, ChestY = 260.4f, BadgeX = 192.5f, BadgeY = 234.4f, OrbBadgeY = 266.4f, ChestCountDelay = 1133;
        const float BestX = 72, BestY = 163, BestOff = -86, BestSlide = 14, BestOut = 136, BestLen = 149;

        sealed class Spark { public double Start; public float X, Y, Lift, Spin; public bool Small; }
        sealed class Add { public int Count, UntilKills; public double Start; public double? Leaving; }

        readonly BattlePainter front, field;
        readonly BattleView.Art art;
        readonly System.Random random;
        /// <summary>The defeated count: what it is heading for, what it shows, and when each digit last changed.</summary>
        int killTarget, killShown;
        double nextKillTick;
        readonly Dictionary<int, double> killPops = new(), powerPops = new();
        /// <summary>Kills a special made, counted once their sparkles arrive.</summary>
        readonly List<(double At, int Count)> incoming = new();
        readonly List<Spark> sparks = new();
        double? puff;
        Add killAdd, skillAdd;
        int power, powerShown;
        readonly int bestPower;
        double? bestBanner;
        readonly List<(double Start, float X, bool Orbs)> chests = new();
        readonly List<(double At, bool Orbs)> chestBumps = new();
        /// <summary>The series' event is on: white chests can drop, and the counter has a badge for them.</summary>
        public bool CountsOrbs;

        /// <param name="bestPower">The player's best battle power before this song; below 0, none is kept.</param>
        public BattleCounters(BattlePainter front, BattlePainter field, BattleView.Art art, System.Random random, int bestPower)
        {
            this.front = front;
            this.field = field;
            this.art = art;
            this.random = random;
            this.bestPower = bestPower;
        }

        float Random() => (float)random.NextDouble();

        /// <summary>An enemy fell at `from` (its feet); a special's kill is counted when its sparkles arrive.</summary>
        public void Kill(double ms, bool special, Vector2? from)
        {
            if (!special)
            {
                killTarget++;
                front.Play("se_defeat");
                return;
            }
            double arrive = ms + SparkDelayMs + SparkFlyMs;
            if (incoming.Count > 0 && incoming[^1].At == arrive) incoming[^1] = (arrive, incoming[^1].Count + 1);
            else incoming.Add((arrive, 1));
            float x = from?.x ?? Mathf.Lerp(480, 1100, Random()), y = from.HasValue ? from.Value.y - 40 : 560;
            for (int i = 0; i < SparksPerKill; i++)
                sparks.Add(new Spark
                {
                    Start = ms + Random() * SparkDelayMs, X = x + (Random() - .5f) * 80, Y = y + (Random() - .5f) * 60,
                    Lift = 80 + Random() * 160, Small = Random() < .5f, Spin = Random() * 360,
                });
        }

        /// <summary>A special leaves a chest where it lands, at `lands`: a white one holds ふしぎ玉.</summary>
        public void DropChest(double lands, bool orbs = false)
        {
            chests.Add((lands, 620 + Random() * 120, orbs));
            chestBumps.Add((lands + ChestCountDelay, orbs));
        }

        /// <summary>Marks the digits that differ between two numbers (counted from the right) to pop.</summary>
        static void PopChanged(Dictionary<int, double> pops, int before, int after, double ms)
        {
            string old = before.ToString(), now = after.ToString();
            for (int i = 1; i <= now.Length; i++)
                if (i > old.Length || old[^i] != now[^i]) pops[i] = ms;
        }

        /// <summary>
        /// Brings the counts up to `ms`: a special's kills whose sparkles have arrived join the target,
        /// the shown defeated count ticks towards it, and the battle power is taken.
        /// </summary>
        public void Tick(double ms, int battlePower)
        {
            power = battlePower;
            while (incoming.Count > 0 && ms >= incoming[0].At)
            {
                int batch = incoming[0].Count;
                incoming.RemoveAt(0);
                killTarget += batch;
                if (skillAdd != null && !skillAdd.Leaving.HasValue) { skillAdd.Count += batch; skillAdd.UntilKills = killTarget; }
                else skillAdd = new Add { Count = batch, Start = ms, UntilKills = killTarget };
                puff = ms;
            }
            int gap = killTarget - killShown;
            if (gap > 0 && ms >= nextKillTick)
            {
                int step = Math.Max(1, Mathf.CeilToInt(gap / KillTickCatchup));
                PopChanged(killPops, killShown, killShown + step, ms);
                killShown += step;
                nextKillTick = ms + KillTickMs;
                if (skillAdd == null) killAdd = new Add { Count = step, Start = ms };
            }
            if (skillAdd != null && !skillAdd.Leaving.HasValue && killShown >= skillAdd.UntilKills) skillAdd.Leaving = ms;
            if (powerShown != power)
            {
                PopChanged(powerPops, powerShown, power, ms);
                powerShown = power;
            }
        }

        /// <summary>draw_number: digits ending at `right`, each popping for a moment after it changed.</summary>
        void Number(string key, int value, float right, float y, float gap, double ms, Dictionary<int, double> pops = null, float s = 1, float fade = 1)
        {
            string digits = value.ToString();
            float step = (art.Read(key, 0).Crop.width + gap) * s;
            float x = right - step * digits.Length + step / 2;
            for (int i = 0; i < digits.Length; i++)
            {
                float scale = s;
                if (pops != null && pops.TryGetValue(digits.Length - i, out double pop)) scale = s * (1 + .4f * (1 - Clamp01((float)(ms - pop) / DigitPopMs)));
                front.Spr(key, x, y, frame: digits[i] - '0', s: scale, fade: fade);
                x += step;
            }
        }

        /// <summary>"+N": the sign is the digit sheet's eleventh cel.</summary>
        void DrawAdd(string key, int count, float x, float y, float fade, float s, double ms)
        {
            float w = (art.Read(key, 0).Crop.width + AddGap) * s;
            front.Spr(key, x + w / 2, y, frame: 10, fade: fade, s: s);
            Number(key, count, x + w * (1 + count.ToString().Length), y, AddGap, ms, null, s, fade);
        }

        /// <summary>The defeated panel with its count, the "+N" beside it and the sparkles flying in.</summary>
        public void DrawKills(double ms)
        {
            front.Layer.Put(art, "kill_panel");
            Number("kill_digits", killShown, 440, 90, -6, ms, killPops);
            if (skillAdd != null) DrawSkillAdd(ms); else DrawKillAdd(ms);
            for (int i = sparks.Count - 1; i >= 0; i--)
            {
                var p = sparks[i];
                float t = (float)(ms - p.Start);
                if (t >= SparkFlyMs) { sparks.RemoveAt(i); continue; }
                if (t < 0) continue;
                float q = t / SparkFlyMs, e = q * q;
                float twinkle = .75f + .25f * Mathf.Sin((float)((ms + p.Spin) / 40));
                front.Spr(p.Small ? "kill_sparkle_small" : "kill_sparkle", p.X + (SparkX - p.X) * e,
                    p.Y + (SparkY - p.Y) * e - p.Lift * Mathf.Sin(q * Mathf.PI), s: Lerp(1.4f, .8f, q) * twinkle, rot: p.Spin + q * 90,
                    fade: Mathf.Min(1, t / 80), add: true);
            }
            if (puff.HasValue)
            {
                float q = (float)(ms - puff.Value) / 500;
                if (q >= 1) puff = null;
                else front.Spr("kill_puff", SparkX + 40, SparkY, s: Lerp(.6f, 1.2f, q), fade: (1 - q) * .9f, add: true);
            }
        }

        /// <summary>The "+N" of one tick of the count: slides in, holds and slides out over 600 ms.</summary>
        void DrawKillAdd(double ms)
        {
            if (killAdd == null) return;
            float t = (float)(ms - killAdd.Start);
            if (t >= 600) { killAdd = null; return; }
            float dx = 0, dy = 0, fade = 1;
            if (t < 83) { float q = t / 83; dx = 10 * (1 - q); dy = 10 * (1 - q); fade = .5f + .5f * q; }
            else if (t >= 500) { float q = (t - 500) / 100; dx = -10 * q; dy = 10 * q; fade = 1 - q; }
            DrawAdd("kill_add_digits", killAdd.Count, AddX + dx, AddY + dy, fade, 1, ms);
        }

        /// <summary>The "+N" of a special's kills: stays until the count has caught up, then shrinks away.</summary>
        void DrawSkillAdd(double ms)
        {
            var a = skillAdd;
            float t = (float)(ms - a.Start);
            float dx = 0, dy = 0, fade = 1, s = 1;
            if (t < 117) dx = 30 * (1 - t / 117);
            else if (t < 467) dy = -Mathf.Sin((t - 117) / 350 * Mathf.PI) * 1.5f;
            if (a.Leaving.HasValue)
            {
                float q = (float)(ms - a.Leaving.Value) / 150;
                if (q >= 1) { skillAdd = null; return; }
                dx = -46 * q; s = .94f - .52f * q; fade = 1 - q;
            }
            DrawAdd("kill_skill_digits", a.Count, AddX + dx, AddY + dy, fade, s, ms);
        }

        /// <summary>The battle power panel, and the banner the first time the song's power passes the best.</summary>
        public void DrawPower(double ms)
        {
            front.Layer.Put(art, "power_panel");
            Number("power_digits", powerShown, 106, 208, -2, ms, powerPops);
            if (bestPower >= 0 && !bestBanner.HasValue && power > bestPower) bestBanner = ms;
            if (!bestBanner.HasValue) return;
            float f = (float)(ms - bestBanner.Value) / FrameMs;
            if (f >= BestLen) return;
            float x = BestX, y = BestY;
            if (f < BestSlide) { float q = f / BestSlide; x = Lerp(BestOff, x, q); y = Lerp(y - 6, y, q); }
            else if (f >= BestOut) x = Lerp(x - 13, BestOff - 15, (f - BestOut) / 12);
            bool glow = f >= BestSlide && f < BestOut;
            float loop = f - BestSlide;
            float pulse = .5f + .5f * Mathf.Cos(2 * Mathf.PI * loop / 60);
            if (glow) front.Spr("kill_puff", BestX + 2, y - .5f, fade: pulse);
            front.Spr("best_banner_cloud", x, y, s: glow ? 1 - .055f * (1 - Mathf.Cos(2 * Mathf.PI * (loop - 1) / 60)) / 2 : 1);
            if (glow) front.Spr("best_banner_glow", BestX, y - 1 - (loop >= 61 ? 5.8f * (1 - Mathf.Abs(loop - 91) / 30) : 0), fade: pulse);
            front.Spr("best_banner_text", x, y);
            if (glow)
            {
                float p = loop % 60, q = p % 30;
                front.Spr(p < 30 ? "kill_sparkle_small" : "kill_sparkle", BestX + 2, y, fade: q < 15 ? q / 15 : .93f * (1 - (q - 15) / 14));
            }
        }

        /// <summary>The special gauge: its fill is the whole bar squeezed to what is charged.</summary>
        public void DrawGauge(double ms, float fill)
        {
            var layer = front.Layer;
            layer.Put(art, "skill_gauge_bubble");
            if (fill > 0) layer.Put(art, "skill_gauge_fill", scaleX: fill);
            layer.Put(art, "skill_gauge_frame");
            if (fill < 1) return;
            layer.Put(art, "skill_gauge_full", opacity: .5f + .5f * Mathf.Sin((float)(ms / 120)), material: front.Additive);
            layer.Put(art, "skill_gauge_glow", frame: Mathf.FloorToInt((float)(ms / 50)) % 5, material: front.Additive);
        }

        /// <summary>The chests on the field: each drops in under a beam, sits in its halo and fades.</summary>
        public void DrawChests(double ms)
        {
            for (int i = chests.Count - 1; i >= 0; i--)
            {
                float t = (float)(ms - chests[i].Start), x = chests[i].X;
                const float y = 660;
                if (t < 0) continue;
                if (t >= ChestMs) { chests.RemoveAt(i); continue; }
                float drop = Clamp01(t / 300);
                float fade = Clamp01((ChestMs - t) / 300);
                if (t < 600) field.Spr("chest_beam", x, y, ay: 1, fade: 1 - t / 600, add: true);
                field.Spr("chest_halo", x, y - 20, fade: fade * .8f, add: true);
                string kind = chests[i].Orbs ? "orb_chest" : "chest";
                field.Spr(kind, x, y - 220 * (1 - EaseOut(drop)), ay: 1, fade: fade);
                if (drop >= 1)
                {
                    float q = Clamp01((t - 300) / 400);
                    field.Spr(kind + "_ring", x, y - 72, s: .5f + q, fade: (1 - q) * fade, add: true);
                }
            }
        }

        /// <summary>The counter's glows: in, dip, back up, out over 100 frames.</summary>
        static float CountGlow(float t)
            => Clamp01(t < 11 ? t / 10 : t < 32 ? Lerp(.98f, .65f, (t - 11) / 20) : t < 52 ? Lerp(.67f, 1, (t - 32) / 19) : Lerp(.98f, 0, (t - 52) / 47));

        /// <summary>
        /// The chest icon and how many this song has dropped, bumping as each one is counted; with
        /// the event on, the white chests have a badge of their own below.
        /// </summary>
        public void DrawChestCount(double ms)
        {
            int n = 0, orbs = 0;
            double? last = null, lastOrb = null;
            foreach (var bump in chestBumps)
            {
                if (ms < bump.At) continue;
                if (bump.Orbs) { orbs++; lastOrb = bump.At; }
                else { n++; last = bump.At; }
            }
            double? latest = last.HasValue && lastOrb.HasValue ? Math.Max(last.Value, lastOrb.Value) : last ?? lastOrb;
            float t = latest.HasValue ? (float)(ms - latest.Value) / FrameMs : -1;
            float s = 1;
            if (t >= 0 && t < 11) s = t < 4 ? Lerp(1.034f, 1.136f, t / 3) : Lerp(1.114f, 1, (t - 4) / 6);
            if (t >= 0 && t < 100) front.Spr("chest_count_icon_glow", ChestX, ChestY, fade: CountGlow(t));
            front.Spr("chest_count_icon", ChestX, ChestY, s: s);
            if (t >= 0 && t < 14)
                front.Spr("chest_count_sparkle", BadgeX, BadgeY - 2, s: t < 4 ? Lerp(.364f, 1, t / 3) : Lerp(1.036f, 1.364f, (t - 4) / 9),
                    fade: t < 4 ? t / 3 : .9f * (1 - (t - 4) / 9));
            DrawChestBadge("chest_count_badge", n, BadgeY, last, ms);
            if (CountsOrbs) DrawChestBadge("chest_count_orb_badge", orbs, OrbBadgeY, lastOrb, ms);
        }

        /// <summary>One badge: the count, popping 1.5 -> 1 with a fading glow and a widening ring when it goes up.</summary>
        void DrawChestBadge(string key, int n, float y, double? bump, double ms)
        {
            float t = bump.HasValue ? (float)(ms - bump.Value) / FrameMs : -1;
            float badge = 1;
            if (t >= 0 && t < 9) badge = t < 5 ? Lerp(1, 1.5f, t / 4) : Lerp(1.375f, 1, (t - 5) / 3);
            if (t >= 0 && t < 110) front.Spr("chest_count_glow", BadgeX, y, fade: CountGlow(t));
            front.Spr(key, BadgeX, y, s: badge);
            front.Spr("chest_count_digits", BadgeX, y, s: badge, frame: Math.Min(n, 6));
            if (t >= 0 && t < 9) front.Spr("chest_count_ring", BadgeX, y, s: Lerp(1, 2.083f, t / 8), fade: 1 - t / 8);
        }
    }
}

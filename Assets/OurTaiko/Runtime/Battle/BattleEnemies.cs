using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static OurTaiko.Battle.BattleMath;

namespace OurTaiko.Battle
{
    /// <summary>
    /// The enemies on the field: each pops in where there is room, bobs, tilts when struck (the first
    /// is the one being fought), is flung away when beaten, and all run off at the song's end. Ported
    /// from PyTaikoGreen's enso_battle.lua (free_spot, pop_enemy, draw_enemy, draw_fallen), GPL-3.0.
    /// Times are milliseconds, positions its 1280x720 pixels: an enemy stands on (X, Y).
    /// </summary>
    internal sealed class BattleEnemies
    {
        const float X0 = 660, X1 = 1220, Y0 = 470, Y1 = 660, Near = .7f, Far = .5f;
        const float PopStaggerMs = 120, PopMs = 550, DeadMs = 450, EscapeMs = 500, HitTiltMs = 67, HitShakeMs = 200, SparkMs = 200;

        sealed class Enemy
        {
            public string Key;
            public float X, Y, S;
            public double Start;
            public double? Hit;
        }

        readonly BattlePainter o;
        readonly BattleView.Art art;
        readonly System.Random random;
        readonly string[] names;
        readonly List<Enemy> alive = new(), fallen = new();
        double nextPop = double.NegativeInfinity;

        public int Count => alive.Count;

        /// <param name="names">The stage's enemy pictures, by kind.</param>
        public BattleEnemies(BattlePainter painter, BattleView.Art art, System.Random random, string[] names)
        {
            o = painter;
            this.art = art;
            this.random = random;
            this.names = names;
        }

        float Random() => (float)random.NextDouble();

        /// <summary>The place, of six tried, furthest from the enemies standing (depth counts double).</summary>
        Vector2 FreeSpot()
        {
            Vector2 best = default;
            float bestGap = -1;
            for (int i = 0; i < 6; i++)
            {
                float x = X0 + Random() * (X1 - X0), y = Y0 + Random() * (Y1 - Y0);
                float gap = float.PositiveInfinity;
                foreach (var e in alive) gap = Mathf.Min(gap, (e.X - x) * (e.X - x) + (e.Y - y) * 2 * ((e.Y - y) * 2));
                if (gap > bestGap) { best = new Vector2(x, y); bestGap = gap; }
            }
            return best;
        }

        /// <summary>An enemy of `kind` joins the line; several at once pop in one after another.</summary>
        public void Pop(double ms, int kind)
        {
            var spot = FreeSpot();
            nextPop = System.Math.Max(ms, nextPop + PopStaggerMs);
            alive.Add(new Enemy
            {
                Key = names[kind < names.Length ? kind : 0], Start = nextPop, X = spot.x, Y = spot.y,
                S = Far + (Near - Far) * (spot.y - Y0) / (Y1 - Y0),
            });
        }

        /// <summary>The line the fight opens with is already standing when the field is first seen.</summary>
        public void Open(double ms, IEnumerable<int> kinds)
        {
            foreach (int kind in kinds) Pop(ms, kind);
            foreach (var e in alive) e.Start -= 60000;
            nextPop = double.NegativeInfinity;
        }

        /// <summary>The enemy being fought is struck.</summary>
        public void Hit(double ms)
        {
            if (alive.Count > 0) alive[0].Hit = ms;
        }

        /// <summary>The enemy being fought is beaten; where it stood, or null where none was on the field.</summary>
        public Vector2? Kill(double ms)
        {
            if (alive.Count == 0) return null;
            var e = alive[0];
            alive.RemoveAt(0);
            if (e.Start <= ms)
            {
                e.Start = ms;
                fallen.Add(e);
            }
            return new Vector2(e.X, e.Y);
        }

        float Middle(Enemy e) => e.Y - art.Read(e.Key, 0).Crop.height * e.S / 2;

        /// <summary>The beaten flying off, then the enemies standing, the furthest first.</summary>
        /// <param name="ended">When the song ended, from which the enemies run off; null while it plays.</param>
        public void Draw(double ms, double? ended)
        {
            for (int i = fallen.Count - 1; i >= 0; i--)
            {
                var e = fallen[i];
                float q = (float)(ms - e.Start) / DeadMs;
                if (q >= 1) { fallen.RemoveAt(i); continue; }
                float mid = Middle(e);
                o.Spr(e.Key, e.X + 570 * q, mid - 190 * EaseOut(q), s: e.S, rot: 30 + 105 * q, fade: 1 - q);
                o.Spr("defeat_flash", e.X, mid, s: .6f + .8f * q, fade: 1 - q, add: true);
            }
            foreach (var e in alive.OrderBy(enemy => enemy.Y))
            {
                float t = (float)(ms - e.Start);
                if (t < 0) continue;
                float x = e.X, y = e.Y, sy = e.S, rot = 0, fade = 1;
                if (t < PopMs)
                {
                    float p = t / PopMs;
                    if (p < .33f)
                    {
                        float q = p / .33f;
                        x += 56 * (1 - q); y -= 27 * (1 - q); fade = q;
                    }
                    else
                    {
                        float q = (p - .33f) / .67f;
                        y -= 26 * Mathf.Sin(q * Mathf.PI);
                        sy = e.S * (1 - .16f * Mathf.Max(0, Mathf.Sin((q - .5f) * 2 * Mathf.PI)));
                    }
                }
                else sy = e.S * (1 - .045f * (1 - Mathf.Cos((t - PopMs) / 650 * Mathf.PI)));
                if (e.Hit is double hit)
                {
                    float h = (float)(ms - hit);
                    if (h < HitTiltMs) { x += 10; rot = 30; }
                    else if (h < HitShakeMs) x += (Random() - .5f) * 2;
                }
                if (ended is double end)
                {
                    float q = Clamp01((float)(ms - end) / EscapeMs);
                    x += 50 * q; fade *= 1 - q;
                }
                o.Spr(e.Key, x, y, ay: 1, sx: e.S, sy: sy, rot: rot, fade: fade);
                if (e.Hit is double struck && ms - struck < SparkMs)
                {
                    float q = (float)(ms - struck) / SparkMs;
                    o.Spr("defeat_flash", e.X, Middle(e), s: .4f + .3f * q, fade: 1 - q, add: true);
                }
            }
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko.Battle
{
    /// <summary>
    /// What a hit sets off in a battle: the burst and the damage number at the judge circle, the
    /// rolls' numbers, the marks on a boss, and the note flying off in an arc.
    /// PyTaikoGreen's enso_battle and note_arc effects use 1280x720 positions and a 60 Hz clock.
    /// </summary>
    internal sealed class BattleHitEffects
    {
        const float FrameSeconds = .01667f;
        const float FlightSeconds = 31 * FrameSeconds;
        const float JudgeLife = .25f, DamageLife = .3f, RollLife = .55f, BossLife = .3f;
        readonly BattleView.Art hud, arcArt;
        readonly BattleView.Layer flight;
        readonly Material additive;
        readonly System.Random random;
        readonly int fireworkFrames;
        readonly Vector2 judgeOrigin;
        readonly List<(float At, string Icon, bool Critical)> strikes = new();
        readonly List<(float At, Vector2 Point, int Value, bool Rise)> rolls = new();
        readonly List<(float At, Vector2 Point)> bossHits = new();
        readonly List<(float At, Vector2 Start, int NoteFrame, bool Big, bool Balloon)> arcs = new();
        (float At, int Value, string Digits) damage;

        public BattleHitEffects(RectTransform foreground, RectTransform judge, Material additive, BattleSeries series,
            BattleView.Art hud, System.Random random)
        {
            this.additive = additive;
            this.hud = hud;
            arcArt = new BattleView.Art(series, "arc");
            this.random = random;
            flight = new BattleView.Layer(foreground, "RPG Note Flights");
            flight.Root.SetSiblingIndex(1);
            var local = (Vector2)flight.Root.InverseTransformPoint(judge.TransformPoint(judge.rect.center));
            judgeOrigin = new Vector2(local.x, -local.y);
            fireworkFrames = arcArt.FrameCount("firework");
        }

        Vector2 Judge(Vector2 shift) => judgeOrigin + shift / 1.5f;

        /// <summary>
        /// A hit at `time` worth `value`: a roll adds a number of its own (14 at most), any other sets
        /// the damage number and a burst at the judge circle; on a boss it also leaves a mark (6 at most).
        /// </summary>
        public void Hit(float time, int value, Judgment judgment, bool critical, bool ka, bool big, bool boss)
        {
            if (judgment == Judgment.Roll)
            {
                if (rolls.Count == 14) rolls.RemoveAt(0);
                rolls.Add((time, new Vector2(425 + Range(-85, 85), 140 + Range(-45, 45)), value, Range(0, 1) < .5f));
            }
            else
            {
                damage = (time, value, critical ? "critical_digits" : judgment == Judgment.Good ? "good_digits" : "ok_digits");
                string kind = critical ? (ka ? "critical_kat" : "critical_don") : judgment == Judgment.Good ? "good" : "ok";
                strikes.Add((time, "hit_" + kind + (big ? "_big" : ""), critical));
            }
            if (boss)
            {
                if (bossHits.Count == 6) bossHits.RemoveAt(0);
                bossHits.Add((time, new Vector2(Range(650, 1000), Range(380, 600))));
            }
        }

        float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

        /// <summary>The bursts and the damage number at the judge circle (moved by `shift`), and the rolls' numbers.</summary>
        public void DrawFront(BattleView.Layer layer, float time, Vector2 shift)
        {
            strikes.RemoveAll(strike => time - strike.At >= JudgeLife);
            var point = Judge(shift);
            for (int i = strikes.Count - 1; i >= 0; i--)
            {
                var strike = strikes[i];
                float progress = Mathf.Clamp01((time - strike.At) / JudgeLife);
                layer.Put(hud, strike.Icon, point.x, point.y, scale: .8f + .4f * progress,
                    opacity: 1 - progress, material: additive);
                if (strike.Critical)
                    layer.Put(hud, "hit_critical_rays", point.x, point.y, scale: .9f + .5f * progress,
                        opacity: 1 - progress, angle: -20 * progress, material: additive);
            }

            float age = time - damage.At;
            if (damage.Value > 0 && age < DamageLife)
            {
                float drop = Mathf.Clamp01(age / .067f);
                float fade = age > DamageLife - .067f ? (DamageLife - age) / .067f : .5f + .5f * drop;
                DrawNumber(layer, damage.Digits, damage.Value, 414, Mathf.Lerp(158, 180, drop), 1, fade);
            }

            rolls.RemoveAll(roll => time - roll.At >= RollLife);
            for (int i = rolls.Count - 1; i >= 0; i--)
            {
                var roll = rolls[i];
                float t = time - roll.At;
                float bg = t < .083f ? Mathf.Lerp(.6f, .8f, t / .083f)
                    : t < .417f ? .8f : Mathf.Lerp(.71f, 0, (t - .417f) / .133f);
                layer.Put(hud, "roll_burst", roll.Point.x, roll.Point.y, scale: .6f, opacity: bg);
                if (t >= .483f) continue;
                float fade = t < .1f ? Mathf.Lerp(.6f, 1, t / .1f) : t < .35f ? 1 : Mathf.Lerp(.89f, 0, (t - .35f) / .133f);
                float rise = !roll.Rise ? 0 : t < .1f ? Mathf.Lerp(0, 20.6f, t / .1f)
                    : t < .35f ? 20.6f : Mathf.Lerp(22, 35.6f, (t - .35f) / .133f);
                DrawNumber(layer, "ok_digits", roll.Value, roll.Point.x, roll.Point.y - rise, .6f, fade);
            }
        }

        void DrawNumber(BattleView.Layer layer, string digits, int value, float x, float y, float scale, float fade)
        {
            float step = (hud.Read(digits, 0).Crop.width - 4) * scale;
            int count = 1;
            for (int rest = value; rest >= 10; rest /= 10) count++;
            layer.Number(hud, digits, value, x + step * (count - 1) / 2, y, step, fade, scale);
        }

        /// <summary>The marks of the hits on the boss: with `sparks` a ring and an animated spark, else the plain mark.</summary>
        public void DrawBoss(BattleView.Layer layer, float time, bool sparks)
        {
            bossHits.RemoveAll(hit => time - hit.At >= BossLife);
            for (int i = bossHits.Count - 1; i >= 0; i--)
            {
                var hit = bossHits[i];
                float t = time - hit.At;
                float x = hit.Point.x, y = hit.Point.y;
                if (!sparks)
                {
                    float fade = t < .083f ? Mathf.Lerp(.89f, 1, t / .083f) : Mathf.Lerp(.91f, 0, (t - .1f) / .167f);
                    layer.Put(hud, "boss_hit", x, y, opacity: fade);
                    continue;
                }
                float frame = t / FrameSeconds;
                if (frame >= 2 && frame < 15)
                {
                    float q = (frame - 2) / 13;
                    layer.Put(hud, "boss_hit_ring", x, y, scale: .3f + 1.02f * (1 - (1 - q) * (1 - q)), opacity: 1 - q);
                }
                if (frame < 4) layer.Put(hud, "boss_hit_spark", x, y, scale: Mathf.Lerp(.5f, 1, frame / 2));
                else if (frame < 12) layer.Put(hud, "boss_hit_spark", x, y, frame: frame < 8 ? 1 : 2);
                else if (frame < 16) layer.Put(hud, "boss_hit_spark", x, y, frame: 3, scale: Mathf.Lerp(1, 1.2f, (frame - 12) / 4), opacity: .852f);
            }
        }

        /// <summary>A struck don or ka sets off from the judge circle; a balloon's draws a rainbow instead of the note.</summary>
        public void SpawnArc(NoteKind note, bool balloon, double time, Vector2 judgeShift)
        {
            int frame = note switch
            {
                NoteKind.Don => 0,
                NoteKind.Ka => 1,
                NoteKind.BigDon => 2,
                NoteKind.BigKa => 3,
                _ => -1,
            };
            if (frame >= 0) arcs.Add(((float)time, Judge(judgeShift), frame, frame >= 2, balloon));
        }

        /// <summary>The flights on their own layer: the note fading along its arc, a big one's fireworks, a balloon's rainbow.</summary>
        public void DrawArcs(float time)
        {
            flight.Begin();
            for (int i = 0; i < arcs.Count; i++)
            {
                var arc = arcs[i];
                float age = time - arc.At;
                float end = FlightSeconds * (arc.Balloon ? 1.5f : 1) + (arc.Big ? fireworkFrames * FrameSeconds : 0);
                if (age >= end) { arcs.RemoveAt(i--); continue; }
                float progress = Mathf.Clamp01(age / FlightSeconds);
                if (arc.Big)
                    for (int spark = 0; spark < 6; spark++)
                    {
                        float start = 6 + spark * 3;
                        int frame = Mathf.FloorToInt(age / FrameSeconds - start);
                        if (frame < 0 || frame >= fireworkFrames) continue;
                        var p = ArcPoint(arc.Start, (start - 3.5f) * FrameSeconds / FlightSeconds);
                        flight.Put(arcArt, "firework", p.x, p.y, frame: frame);
                    }
                if (arc.Balloon)
                {
                    float cropStart = Mathf.Max(0, age / FlightSeconds - .5f);
                    float width = progress - cropStart;
                    if (width > 0)
                    {
                        float croppedX = arcArt.Read("rainbow_angled", 0).Crop.width * cropStart;
                        flight.Put(arcArt, "rainbow_angled", arc.Start.x - 119 + croppedX, arc.Start.y - 433,
                            center: false, fill: width, sourceX: cropStart);
                    }
                }
                else if (progress < 1)
                {
                    var p = ArcPoint(arc.Start, progress);
                    flight.Put(arcArt, "notes_atlas", p.x, p.y, frame: arc.NoteFrame, opacity: 1 - progress);
                }
            }
            flight.End();
        }

        /// <summary>A point of the flight's curve from `origin`, in steps of a hundredth of the way.</summary>
        Vector2 ArcPoint(Vector2 origin, float progress)
        {
            float t = Mathf.Floor(Mathf.Clamp01(progress) * 100) / 100;
            return origin + 2 * (1 - t) * t * new Vector2(323, -364) + t * t * new Vector2(812, -348);
        }
    }
}

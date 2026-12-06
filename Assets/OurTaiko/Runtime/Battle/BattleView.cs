using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Battle
{
    // PyTaikoGreen source coordinates are 1280x720. Reuse the skin's texture cels and atlas crops.
    internal sealed class BattleView : IDisposable
    {
        static readonly string[] Stages = { "plains", "forest", "rocky", "rocky_night", "seaside", "undersea", "volcano", "lava", "lands_end", "final", "maou" };
        static readonly string[][] Enemies =
        {
            new[] { "sprout", "moth", "turtle", "chameleon", "wolf" },
            new[] { "pebble", "cactus", "bandit", "fang_bird", "golem" },
            new[] { "jellyfish", "starfish", "shell_turtle", "crab", "spout_fish", "robo_fish", "seaweed_eye", "wave_croc" },
            new[] { "magma_slime", "hermit", "fire_bird", "fire_bee", "miner_snake", "volcano_bull", "fire_bear" },
            new[] { "poison_slime", "crystal_drop", "shadow_bird", "dark_robo_fish", "dark_beast", "red_golem" },
        };
        const string Root = "EnsoBattle/";
        readonly BattleRound round;
        readonly Art hud = new("hud"), stages = new("stage");
        readonly Layer back, field, front;
        readonly BattleHitEffects hits;
        readonly BattleCutin cutin;
        readonly BattleEnding ending;
        // The stage's boss; null outside a boss fight.
        readonly BattleBoss boss;
        // What the stage's boss throws across the lane; null outside a boss fight.
        readonly BattleIntercept intercept;
        readonly Material additive;
        readonly PackAudio audio = new(key => Resources.Load<TextAsset>(Root + "sound/" + key));
        readonly System.Random random = new();
        readonly Queue<Enemy> alive = new();
        readonly List<Enemy> fallen = new();
        readonly Queue<Vector2> spots = new();
        readonly string[] enemyNames;
        float lastSpawn, hitAt = -100, endAt = float.PositiveInfinity;
        int drawnKills, playedSkill, skillChests;
        bool chestDrop;
        int shownBossHp;
        float gaugeBumped = float.NegativeInfinity;

        sealed class Enemy
        {
            public string Key;
            public Vector2 Position;
            public float Spawn, Scale, Fall, Impact = float.NegativeInfinity;
        }

        public BattleView(RectTransform viewport, RectTransform foreground, RectTransform judge, Material additive, BattleRound round)
        {
            this.round = round;
            this.additive = additive;
            back = new Layer(viewport, "Battle Backdrop");
            back.Root.SetAsFirstSibling();
            field = new Layer(viewport, "Battle Field");
            field.Root.SetSiblingIndex(1);
            front = new Layer(foreground, "Battle HUD");
            front.Root.SetAsFirstSibling();
            hits = new BattleHitEffects(foreground, judge, additive, hud, random);
            var onField = new BattlePainter(field, hud, additive, audio);
            cutin = new BattleCutin(onField);
            ending = new BattleEnding(new BattlePainter(front, hud, additive, audio));
            if (round.IsBoss)
            {
                boss = new BattleBoss(onField, round.Stage);
                intercept = BattleIntercept.Load(round.Stage, hud, additive, audio);
            }
            enemyNames = Enemies[Math.Min((round.Stage - 1) / 2, Enemies.Length - 1)];
            // Space out the opening line, then recycle positions in attack order.
            for (int depth = 0; depth < 2; depth++)
                for (int column = 0; column < 5; column++)
                    spots.Enqueue(new Vector2(665 + column * 130 + random.Next(-24, 24), 502 + depth * 132 + random.Next(-27, 27)));
            lastSpawn = -0.12f;
            foreach (int kind in round.Field) Spawn(kind, 0);
            back.Put(stages, "stage_" + Stages[round.Stage - 1]);
            if (round.Stage == 4) back.Put(stages, "stage_rocky_spires", 463, -159, center: false);
            back.End();
            Draw(0);
        }

        void Spawn(int kind, float time)
        {
            var point = spots.Dequeue();
            lastSpawn = Mathf.Max(lastSpawn + .12f, time);
            alive.Enqueue(new Enemy { Key = "enemy_" + enemyNames[kind], Position = point, Spawn = lastSpawn,
                Scale = Mathf.Lerp(.5f, .7f, Mathf.InverseLerp(470, 660, point.y)) });
        }

        public static Sprite LaneCover(int side)
        {
            var texture = Resources.Load<Texture2D>(Root + "lane/battle_" + (side + 1) + "p_lane_cover");
            return texture == null ? null : Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f));
        }

        public void Hit(float now, int value, Judgment judgment, bool critical, bool ka, bool big)
        {
            if (value == 0) return;
            hitAt = now;
            if (alive.TryPeek(out var enemy)) enemy.Impact = now;
            hits.Hit(now, value, judgment, critical, ka, big, round.IsBoss);
            boss?.Hit(now * 1000.0);
            if (critical) audio.Effect("se_critical");
            UpdateEnemies(now);
        }

        public void SetGogo(float time, bool on) => intercept?.SetGogo(time * 1000.0, on);

        public void SpawnArc(NoteKind kind, bool balloon, double time, Vector2 shift) => hits.SpawnArc(kind, balloon, time, shift);

        public void Draw(float time, Vector2 judgeShift = default)
        {
            if (playedSkill < round.SkillsFired)
            {
                playedSkill = round.SkillsFired;
                chestDrop = round.Chests > skillChests;
                skillChests = round.Chests;
                cutin.Start(round.LastMove);
                boss?.Special(round.LastSkillStarted.Value * 1000);
            }
            UpdateEnemies(time);
            float hitAge = time - hitAt;
            float skillAge = round.LastSkillStarted is double start ? time - (float)start : 99;
            field.Begin();
            field.Put(hud, "amitie", dy: Mathf.Sin(time * 2.5f) * 2, frame: skillAge < BattleRound.SkillImpact ? 2 : skillAge < 2.42f ? 3 : 0);
            if (round.IsBoss)
            {
                boss.Draw(time * 1000.0);
                // The strikes are not drawn on a boss a special is throwing about.
                if (!boss.Knocked) hits.DrawBoss(field, time, BattleBoss.Voices.ContainsKey(round.Stage));
            }
            else
            {
                fallen.RemoveAll(enemy => time - enemy.Fall >= .45f);
                foreach (var enemy in fallen)
                {
                    float p = Mathf.Clamp01((time - enemy.Fall) / .45f);
                    float middle = EnemyCenterY(enemy);
                    field.Put(hud, enemy.Key, enemy.Position.x + 570 * p, middle - 190 * (1 - (1 - p) * (1 - p)),
                        scale: enemy.Scale, opacity: 1 - p, angle: -30 - 105 * p);
                    field.Put(hud, "defeat_flash", enemy.Position.x, middle, scale: .6f + .8f * p,
                        opacity: 1 - p, material: additive);
                }
                foreach (var enemy in alive.OrderBy(enemy => enemy.Position.y))
                {
                    float t = time - enemy.Spawn;
                    float appear = Mathf.Clamp01(t / .18f);
                    float escape = Mathf.Clamp01((time - endAt) / .5f);
                    float lift = 26 * Mathf.Sin(Mathf.PI * Mathf.InverseLerp(.18f, .55f, t));
                    float attackAge = time - enemy.Impact;
                    bool tilt = attackAge < .067f;
                    float shake = !tilt && attackAge < .2f ? Mathf.Sin(attackAge * 140) : 0;
                    field.Put(hud, enemy.Key, enemy.Position.x + 56 * (1 - appear) + (tilt ? 10 : 0) + shake + 50 * escape,
                        enemy.Position.y - lift, bottom: true, scale: enemy.Scale, opacity: appear * (1 - escape),
                        angle: tilt ? -30 : 0);
                    if (attackAge < .2f)
                    {
                        float progress = attackAge / .2f;
                        field.Put(hud, "defeat_flash", enemy.Position.x, EnemyCenterY(enemy),
                            scale: .4f + .3f * progress, opacity: 1 - progress, material: additive);
                    }
                }
            }
            DrawSkill(skillAge);
            field.End();

            front.Begin();
            intercept?.Draw(front, time * 1000.0, time >= endAt);
            hits.DrawFront(front, time, judgeShift);
            if (round.IsBoss)
            {
                DrawBossGauge(time);
            }
            else
            {
                front.Put(hud, "kill_panel");
                front.Number(hud, "kill_digits", round.Kills, 413, 90, 48);
            }
            ending.Draw(time * 1000.0);
            front.Put(hud, "power_panel");
            front.Number(hud, "power_digits", round.Power, 94, 208, 22);
            front.Put(hud, "skill_gauge_bubble");
            front.Put(hud, "skill_gauge_fill", fill: round.SkillFill);
            front.Put(hud, "skill_gauge_frame");
            if (round.SkillFill >= 1) front.Put(hud, "skill_gauge_full", opacity: .6f + .4f * Mathf.Sin(time * 12));
            if (round.Chests > 0)
            {
                front.Put(hud, "chest_count_icon", 172, 260);
                front.Put(hud, "chest_count_badge", 193, 234);
                front.Number(hud, "chest_count_digits", round.Chests, 192, 234, 13);
            }
            front.End();
            hits.DrawArcs(time);
        }

        float EnemyCenterY(Enemy enemy) => enemy.Position.y - hud.Read(enemy.Key, 0).Crop.height * enemy.Scale / 2;

        void UpdateEnemies(float time)
        {
            int newKills = round.Kills - drawnKills;
            if (newKills > 0)
            {
                int remove = Math.Min(newKills, alive.Count);
                for (int i = 0; i < remove; i++)
                {
                    var enemy = alive.Dequeue();
                    enemy.Fall = time;
                    fallen.Add(enemy);
                    spots.Enqueue(enemy.Position);
                }
                foreach (int kind in round.Field.Skip(alive.Count)) Spawn(kind, time);
                drawnKills = round.Kills;
                audio.Effect("se_defeat");
            }
        }

        // The cut-in, and the chest a special may leave behind.
        void DrawSkill(float age)
        {
            cutin.Draw(age * 1000);
            if (!chestDrop || age < BattleRound.SkillImpact || age >= BattleCutin.Length / 1000) return;
            float fade = 1 - Mathf.Clamp01((age - BattleCutin.Out / 1000) / .303f);
            field.Put(hud, "chest", 672, 660 - 67 * Mathf.Sin(Mathf.PI * Mathf.Clamp01((age - 1.167f) / .5f)), bottom: true, opacity: fade);
        }

        // draw_boss_gauge: what is left of the boss's life stands at the right of the bar, over the
        // part lost in earlier songs; it warns under a third and under a tenth.
        void DrawBossGauge(float time)
        {
            if (round.BossHp < shownBossHp) gaugeBumped = time;
            shownBossHp = round.BossHp;
            float dy = time - gaugeBumped < .033f ? -2 : 0;
            float left = round.BossHp / (float)round.BossMax, from = round.InitialBossHp / (float)round.BossMax;
            void Bar(string key, float part) => front.Put(hud, key, fill: part, sourceX: 1 - part, dx: hud.Read(key, 0).Crop.width * (1 - part), dy: dy);
            front.Put(hud, "boss_gauge_back", dy: dy);
            Bar("boss_gauge_lost", from);
            if (left > 0) Bar(left > 2 / 3f ? "boss_gauge_high" : left > 1 / 3f ? "boss_gauge_mid" : "boss_gauge_low", left);
            front.Put(hud, "boss_gauge_frame", dy: dy);
            if (left < .1f)
            {
                front.Put(hud, "boss_gauge_warn", dy: dy);
                front.Put(hud, "boss_gauge_warn_glow", dy: dy, opacity: .5f + .5f * Mathf.Cos(time / .583f * 2 * Mathf.PI));
            }
            else if (left < 1 / 3f) front.Put(hud, "boss_gauge_warn", dy: dy, opacity: .5f + .5f * Mathf.Cos(time / .85f * 2 * Mathf.PI));
            if (from < 1) front.Put(hud, "boss_gauge_needle", dx: 440 * (1 - from), dy: dy);
        }

        // song_end: the banner, or over a beaten boss its finish, a moment after the song.
        public void EndRound(float chartTime, bool fc)
        {
            endAt = chartTime;
            bool beaten = round.IsBoss && round.BossHp == 0;
            ending.Begin(chartTime * 1000.0, fc, beaten, boss?.Voice);
            if (beaten) boss.Die(chartTime * 1000.0 + BattleEnding.Delay);
        }

        public void Dispose() => audio.Dispose();

        internal sealed class Art
        {
            readonly string folder;
            readonly JObject layout;
            readonly Dictionary<string, Texture2D> textures = new();
            public Art(string folder)
            {
                this.folder = Root + folder + "/";
                var metadata = Resources.Load<TextAsset>(this.folder + "layout");
                layout = metadata == null ? new JObject() : JObject.Parse(metadata.text);
            }

            public int FrameCount(string key) => (layout[key]?["crop"] as JArray)?.Count ?? 0;

            public (Texture2D Texture, Rect Crop, float X, float Y) Read(string key, int frame)
            {
                if (!textures.TryGetValue(key, out var texture)) textures[key] = texture = Resources.Load<Texture2D>(folder + key);
                if (texture == null) return default;
                var info = layout[key];
                var crop = info?["crop"] as JArray;
                if (crop?.Count > 0)
                {
                    var c = crop[Mathf.Clamp(frame, 0, crop.Count - 1)];
                    return (texture, new Rect((float)c[0], (float)c[1], (float)c[2], (float)c[3]),
                        (float?)info["x"] ?? 0, (float?)info["y"] ?? 0);
                }
                return (texture, new Rect(0, 0, texture.width, texture.height), (float?)info?["x"] ?? 0, (float?)info?["y"] ?? 0);
            }
        }

        internal sealed class Layer
        {
            readonly List<RawImage> images = new();
            int used;
            public RectTransform Root { get; }
            public float Opacity { get; set; } = 1;
            public Layer(Transform parent, string name)
            {
                Root = SkinUi.Rect(name, parent, 1280, 720);
                Root.pivot = new Vector2(0, 1);
                Root.TopLeft(0, 0);
                Root.localScale = Vector3.one * 1.5f;
            }
            public void Begin() => used = 0;
            public void End()
            {
                for (int i = used; i < images.Count; i++) images[i].enabled = false;
            }

            // A plain rectangle (top-left x, y) in one colour.
            public void Fill(Texture texture, float x, float y, float width, float height, Color color)
            {
                if (color.a <= 0) return;
                var cell = Next("Fill");
                cell.texture = texture;
                cell.material = null;
                cell.uvRect = new Rect(0, 0, 1, 1);
                var rect = cell.rectTransform;
                rect.sizeDelta = new Vector2(width, height);
                rect.localRotation = Quaternion.identity;
                rect.localScale = Vector3.one;
                rect.TopLeft(x, y);
                cell.color = color;
                cell.enabled = true;
            }

            RawImage Next(string name)
            {
                if (used == images.Count)
                {
                    var image = SkinUi.Rect(name, Root).gameObject.AddComponent<RawImage>();
                    image.raycastTarget = false;
                    images.Add(image);
                }
                return images[used++];
            }

            // PyTaikoGreen's spr: a cel drawn about (ax, ay) of its scaled size, turned `rot` degrees clockwise.
            public void Sprite(Art art, string key, float x, float y, float sx, float sy, float rot, float fade, Material material,
                float ax = .5f, float ay = .5f, int frame = 0)
            {
                if (fade <= 0) return;
                var crop = art.Read(key, frame).Crop;
                Put(art, key, x + crop.width * sx * (.5f - ax), y + crop.height * sy * (.5f - ay), scaleX: sx, scaleY: sy,
                    opacity: Mathf.Clamp01(fade), frame: frame, angle: -rot, material: material);
            }

            public void Number(Art art, string key, int value, float right, float y, float step, float opacity = 1, float scale = 1)
            {
                do
                {
                    Put(art, key, right, y, frame: value % 10, opacity: opacity, scale: scale);
                    right -= step;
                    value /= 10;
                } while (value > 0);
            }

            public void Put(Art art, string key, float x = float.NaN, float y = float.NaN, bool center = true, bool bottom = false,
                float scale = 1, float fill = 1, float opacity = 1, float dx = 0, float dy = 0, int frame = 0, float angle = 0, bool mirror = false, float scaleX = 1, float scaleY = 1, Material material = null, float sourceX = 0)
            {
                if (fill <= 0 || opacity <= 0) return;
                var (texture, crop, baseX, baseY) = art.Read(key, frame);
                if (texture == null) return;
                var cell = Next(key);
                cell.color = Color.white;
                cell.texture = texture;
                cell.material = material;
                cell.uvRect = new Rect((crop.x + crop.width * sourceX) / texture.width, 1 - crop.yMax / texture.height,
                    crop.width * fill / texture.width, crop.height / texture.height);
                var rect = cell.rectTransform;
                rect.sizeDelta = new Vector2(crop.width * fill * scaleX, crop.height * scaleY) * scale;
                rect.localRotation = Quaternion.Euler(0, 0, angle);
                rect.localScale = new Vector3(mirror ? -1 : 1, 1, 1);
                if (float.IsNaN(x)) rect.TopLeft(baseX + dx, baseY + dy);
                else if (center) rect.Center(x + dx, y + dy - (bottom ? rect.sizeDelta.y * .5f : 0));
                else rect.TopLeft(x + dx, y + dy);
                cell.Alpha(opacity * Opacity);
            }
        }
    }
}

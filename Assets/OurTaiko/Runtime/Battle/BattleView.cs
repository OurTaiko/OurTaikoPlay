using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Battle
{
    /// <summary>
    /// What a battle draws for one player's round: the stage's backdrop, the field with the partner
    /// and the enemies or the boss, and the counts and effects in front.
    /// PyTaikoGreen source coordinates are 1280x720. Reuse the skin's texture cels and atlas crops.
    /// Public only for Art and Layer, what a series' figures and story players draw with; the view
    /// itself is the engine's.
    /// </summary>
    public sealed class BattleView : IDisposable
    {
        readonly BattleRound round;
        readonly Art hud, stages;
        readonly Layer back, field, front;
        readonly BattleHitEffects hits;
        readonly IBattleCutin cutin;
        readonly BattleEnding ending;
        /// <summary>The stage's boss; null outside a boss fight.</summary>
        readonly IBattleBoss boss;
        readonly IBattlePartner partner;
        readonly BattlePainter onField;
        /// <summary>What the stage's boss throws across the lane; null outside a boss fight.</summary>
        readonly BattleIntercept intercept;
        readonly Material additive;
        readonly PackAudio audio;
        readonly System.Random random = new();
        readonly BattleEnemies enemies;
        readonly BattleCounters counters;
        float endAt = float.PositiveInfinity;
        int drawnKills, playedSkill, skillChests;
        /// <summary>The event's white chests can drop this song (BattleRound's orbs).</summary>
        internal bool CountsOrbs { set => counters.CountsOrbs = value; }
        int shownBossHp;
        float gaugeBumped = float.NegativeInfinity;

        /// <param name="bestPower">
        /// The player's best battle power before this song (below 0: none kept), for the
        /// banner when the song passes it.
        /// </param>
        internal BattleView(RectTransform viewport, RectTransform foreground, RectTransform judge, Material additive, BattleRound round,
            int bestPower = -1)
        {
            this.round = round;
            this.additive = additive;
            var series = round.Series;
            hud = new Art(series, "hud");
            stages = new Art(series, "stage");
            audio = new PackAudio(key => series.Load<TextAsset>("sound/" + key));
            back = new Layer(viewport, "Battle Backdrop");
            back.Root.SetAsFirstSibling();
            field = new Layer(viewport, "Battle Field");
            field.Root.SetSiblingIndex(1);
            front = new Layer(foreground, "Battle HUD");
            front.Root.SetAsFirstSibling();
            hits = new BattleHitEffects(foreground, judge, additive, series, hud, random);
            onField = new BattlePainter(field, hud, additive, audio);
            cutin = series.CreateCutin(onField);
            var onFront = new BattlePainter(front, hud, additive, audio);
            ending = new BattleEnding(onFront);
            counters = new BattleCounters(onFront, onField, hud, random, bestPower);
            if (round.IsBoss)
            {
                boss = series.CreateBoss(onField, round.Stage);
                intercept = BattleIntercept.Load(series, round.Stage, hud, additive, audio);
            }
            partner = series.Partner;
            enemies = new BattleEnemies(onField, hud, random, series.Enemies(round.Stage).Select(name => "enemy_" + name).ToArray());
            enemies.Open(0, round.Field);
            back.Put(stages, "stage_" + series.Backdrop(round.Stage));
            foreach (var part in series.BackdropParts(round.Stage)) back.Put(stages, "stage_" + part.Name, part.X, part.Y, center: false);
            back.End();
            Draw(0);
        }

        /// <summary>The series' cover for `side`'s lane (lane/battle_1p_lane_cover, 2p); null when it has none.</summary>
        internal static Sprite LaneCover(BattleSeries series, int side)
        {
            var texture = series.Load<Texture2D>("lane/battle_" + (side + 1) + "p_lane_cover");
            return texture == null ? null : Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f));
        }

        /// <summary>
        /// A hit that dealt `value` at `now` (seconds): the enemy in front and the boss are struck, its
        /// effects start, and the enemies it beat leave the field.
        /// </summary>
        internal void Hit(float now, int value, Judgment judgment, bool critical, bool ka, bool big)
        {
            if (value == 0) return;
            enemies.Hit(now * 1000.0);
            hits.Hit(now, value, judgment, critical, ka, big, round.IsBoss);
            boss?.Hit(now * 1000.0);
            if (critical) audio.Effect("se_critical");
            UpdateEnemies(now, false);
        }

        internal void SetGogo(float time, bool on) => intercept?.SetGogo(time * 1000.0, on);

        internal void SpawnArc(NoteKind kind, bool balloon, double time, Vector2 shift) => hits.SpawnArc(kind, balloon, time, shift);

        /// <summary>
        /// The battle at the song's `time` (seconds): starts the cut-in (and the chest) of a special
        /// fired since the last frame, then draws the field and what is in front of it.
        /// </summary>
        internal void Draw(float time, Vector2 judgeShift = default)
        {
            if (playedSkill < round.SkillsFired)
            {
                playedSkill = round.SkillsFired;
                int dropped = round.Chests + round.OrbChests;
                if (dropped > skillChests) counters.DropChest(round.LastSkillStarted.Value * 1000 + cutin.LandsAt, round.LastChestOrbs);
                skillChests = dropped;
                cutin.Start(round.LastMove);
                boss?.Special(round.LastSkillStarted.Value * 1000);
            }
            // Kills that no hit of this frame made are the special's.
            UpdateEnemies(time, true);
            double ms = time * 1000.0;
            float skillAge = round.LastSkillStarted is double start ? time - (float)start : 99;
            field.Begin();
            partner.DrawInBattle(onField, time, skillAge);
            if (round.IsBoss)
            {
                boss.Draw(time * 1000.0);
                // The strikes are not drawn on a boss a special is throwing about.
                if (!boss.Knocked) hits.DrawBoss(field, time, boss.Sparks);
            }
            enemies.Draw(ms, time >= endAt ? endAt * 1000.0 : null);
            counters.DrawChests(ms);
            cutin.Draw(skillAge * 1000);
            field.End();

            front.Begin();
            intercept?.Draw(front, ms, time >= endAt);
            counters.DrawChestCount(ms);
            hits.DrawFront(front, time, judgeShift);
            counters.Tick(ms, round.Power);
            if (round.IsBoss) DrawBossGauge(time);
            else counters.DrawKills(ms);
            ending.Draw(ms);
            counters.DrawPower(ms);
            counters.DrawGauge(ms, round.SkillFill);
            front.End();
            hits.DrawArcs(time);
        }

        /// <summary>The round's new kills leave the field and are counted, and those that take their places pop in.</summary>
        void UpdateEnemies(float time, bool special)
        {
            double ms = time * 1000.0;
            for (; drawnKills < round.Kills; drawnKills++) counters.Kill(ms, special, enemies.Kill(ms));
            foreach (int kind in round.Field.Skip(enemies.Count).ToArray()) enemies.Pop(ms, kind);
        }

        /// <summary>
        /// draw_boss_gauge: what is left of the boss's life stands at the right of the bar, over the
        /// part lost in earlier songs; it warns under a third and under a tenth.
        /// </summary>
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

        /// <summary>song_end: the banner, or over a beaten boss its finish, a moment after the song.</summary>
        internal void EndRound(float chartTime, bool fc)
        {
            endAt = chartTime;
            bool beaten = round.IsBoss && round.BossHp == 0;
            ending.Begin(chartTime * 1000.0, fc, beaten, boss?.Laugh);
            if (beaten) boss.Die(chartTime * 1000.0 + BattleEnding.Delay);
        }

        public void Dispose() => audio.Dispose();

        /// <summary>
        /// A folder of the series' pictures (`folder` under its ResourceRoot) with its layout.json: each
        /// picture's frames as crops of it ("crop": [[x, y, width, height], ...]) and its place in the
        /// 1280x720 screen ("x", "y"). A picture without crops is one frame, the whole texture.
        /// </summary>
        public sealed class Art
        {
            readonly string folder;
            readonly JObject layout;
            readonly Dictionary<string, Texture2D> textures = new();
            internal Art(BattleSeries series, string folder)
            {
                this.folder = series.ResourceRoot + folder + "/";
                var metadata = Resources.Load<TextAsset>(this.folder + "layout");
                layout = metadata == null ? new JObject() : JObject.Parse(metadata.text);
            }

            /// <summary>How many crops the layout gives the picture; 0 for one without.</summary>
            public int FrameCount(string key) => (layout[key]?["crop"] as JArray)?.Count ?? 0;

            /// <summary>
            /// The picture's texture, the crop of `frame` (kept within those it has) and its place in the
            /// screen; default when the folder has no such picture.
            /// </summary>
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

        /// <summary>
        /// What a screen draws on, in 1280x720 pixels from the top left (scaled to the 1920x1080 stage):
        /// between Begin and End each frame, whatever is drawn is kept, the rest of the last frame hidden.
        /// </summary>
        public sealed class Layer
        {
            readonly List<RawImage> images = new();
            int used;
            public RectTransform Root { get; }
            public float Opacity { get; set; } = 1;
            internal Layer(Transform parent, string name)
            {
                Root = SkinUi.Rect(name, parent, 1280, 720);
                Root.pivot = new Vector2(0, 1);
                Root.TopLeft(0, 0);
                Root.localScale = Vector3.one * 1.5f;
            }
            internal void Begin() => used = 0;
            internal void End()
            {
                for (int i = used; i < images.Count; i++) images[i].enabled = false;
            }

            /// <summary>A plain rectangle (top-left x, y) in one colour.</summary>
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

            /// <summary>The next image of this frame, made when no frame before drew as many.</summary>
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

            /// <summary>PyTaikoGreen's spr: a cel drawn about (ax, ay) of its scaled size, turned `rot` degrees clockwise.</summary>
            public void Sprite(Art art, string key, float x, float y, float sx, float sy, float rot, float fade, Material material,
                float ax = .5f, float ay = .5f, int frame = 0)
            {
                if (fade <= 0) return;
                // A picture's own place in the skin's layout adds to where it is put.
                var (_, crop, baseX, baseY) = art.Read(key, frame);
                Put(art, key, baseX + x + crop.width * sx * (.5f - ax), baseY + y + crop.height * sy * (.5f - ay), scaleX: sx, scaleY: sy,
                    opacity: Mathf.Clamp01(fade), frame: frame, angle: -rot, material: material);
            }

            /// <summary>A sprite about its centre at (cx, cy), scaled and faded.</summary>
            public void Picture(Sprite sprite, float cx, float cy, float sx, float sy, float fade, Material material = null, bool mirror = false)
            {
                if (sprite == null || fade <= 0) return;
                var cell = Next(sprite.name);
                cell.color = Color.white;
                cell.texture = sprite.texture;
                cell.material = material;
                var crop = sprite.rect;
                cell.uvRect = new Rect(crop.x / sprite.texture.width, crop.y / sprite.texture.height, crop.width / sprite.texture.width, crop.height / sprite.texture.height);
                var rect = cell.rectTransform;
                rect.sizeDelta = new Vector2(crop.width * sx, crop.height * sy);
                rect.localRotation = Quaternion.identity;
                rect.localScale = new Vector3(mirror ? -1 : 1, 1, 1);
                rect.Center(cx, cy);
                cell.Alpha(Mathf.Clamp01(fade) * Opacity);
            }

            /// <summary>A number in the digit cels of `key`: its last digit at `right`, each one before it `step` further left.</summary>
            public void Number(Art art, string key, int value, float right, float y, float step, float opacity = 1, float scale = 1)
            {
                do
                {
                    Put(art, key, right, y, frame: value % 10, opacity: opacity, scale: scale);
                    right -= step;
                    value /= 10;
                } while (value > 0);
            }

            /// <summary>
            /// A cel of the picture `key`. Without x it goes to its own place in the layout; else its
            /// centre is at (x, y) (with `bottom`, its lower edge), or with `center` off its top-left.
            /// dx and dy move it; `fill` shows that part of its width, from `sourceX` of the way across.
            /// </summary>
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

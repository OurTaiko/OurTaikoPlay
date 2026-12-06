using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    // A stage's or a boss's reveal: a scene with a player of its own, not pages of layers. Ported
    // from PyTaikoGreen's battle_story.lua (the helpers here) with stage.lua and boss.lua (the two
    // players, StoryStageReveal and StoryBossReveal), GPL-3.0. Positions are its 1280x720 pixels,
    // `f` its 60 fps frame count. The scene's own table comes in story.json as "scene", with the
    // pictures' places in the skin's layout as "layout" and the skin's words as "words".
    internal abstract class StoryReveal : IStoryPresenter
    {
        protected static readonly Color White = Color.white, Black = Color.black;
        protected readonly StoryPack pack;
        protected readonly JObject scene;
        protected readonly string language;
        // Pictures below, words above them.
        protected readonly BattleView.Layer pictures;
        // Where Put draws: `pictures` unless a scene has layers of its own in between.
        protected BattleView.Layer target;
        readonly List<BattleView.Layer> layers = new List<BattleView.Layer>();
        protected readonly BattleView.Art stages = new BattleView.Art("stage");
        protected readonly Material additive;
        readonly JObject layout, words;
        readonly RectTransform wordRoot;
        readonly List<TextMeshProUGUI> texts = new List<TextMeshProUGUI>();
        readonly List<Material> materials = new List<Material>();
        readonly List<Graphic> boxes = new List<Graphic>();
        readonly PackAudio audio;
        readonly List<(float At, string Sound)> cues = new List<(float, string)>();
        RectTransform hint;
        string hintShown;
        int cued;
        float frames;

        public bool Done { get; protected set; }
        public virtual bool Ready => !Done && frames >= Hold;
        public string Text { get; protected set; } = "";
        // The frame from which the player may end the scene.
        protected virtual float Hold => 0;
        protected float Frame => frames;

        // The reveal of a pack whose story is one; null for any other story.
        public static IStoryPresenter For(RectTransform parent, StoryPack pack, string language)
        {
            var script = pack.Script;
            if (script.Scene == null) return null;
            return script.Kind switch
            {
                "stage" => new StoryStageReveal(parent, pack, language),
                "boss" => new StoryBossReveal(parent, pack, language),
                "intro" => new StoryIntro(parent, pack, language),
                "reward" => new StoryReward(parent, pack, language),
                "chat" => new StoryChat(parent, pack, language),
                _ => null,
            };
        }

        protected StoryReveal(RectTransform parent, StoryPack pack, string language)
        {
            this.pack = pack;
            this.language = language == "zh-Hans" ? "zh" : language;
            scene = pack.Script.Scene;
            layout = pack.Script.Raw["layout"] as JObject ?? new JObject();
            words = pack.Script.Raw["words"] as JObject ?? new JObject();
            additive = Resources.Load<Material>("EnsoBattle/Additive");
            audio = new PackAudio(pack.Sound);
            pictures = target = new BattleView.Layer(parent, "Reveal");
            layers.Add(pictures);
            wordRoot = SkinUi.Rect("Reveal Words", parent, 1280, 720);
            wordRoot.pivot = new Vector2(0, 1);
            wordRoot.TopLeft(0, 0);
            wordRoot.localScale = Vector3.one * 1.5f;
        }

        // ---------------------------------------------------------------- what the players use

        // Another layer of pictures over the ones before it, under the words; clip: only this part of
        // the stage (x, y, width, height) shows.
        protected BattleView.Layer AddLayer(string name, Rect? clip = null)
        {
            Transform parent = wordRoot.parent;
            if (clip is Rect area)
            {
                var mask = SkinUi.Rect(name + " Clip", parent, area.width * 1.5f, area.height * 1.5f);
                mask.pivot = new Vector2(0, 1);
                mask.TopLeft(area.x * 1.5f, area.y * 1.5f);
                mask.gameObject.AddComponent<RectMask2D>();
                mask.SetSiblingIndex(wordRoot.GetSiblingIndex());
                parent = mask;
            }
            var layer = new BattleView.Layer(parent, name);
            if (clip is Rect shown) layer.Root.anchoredPosition = new Vector2(-shown.x * 1.5f, shown.y * 1.5f);
            else layer.Root.SetSiblingIndex(wordRoot.GetSiblingIndex());
            layers.Add(layer);
            return layer;
        }

        // The skin's names for its music, as the files are called.
        protected void MusicNamed(string name)
        {
            if (name == "stop") audio.StopMusic();
            else Music(name == "main" ? "bgm" : "bgm_" + name);
        }

        // A plain rectangle on the pictures (top-left x, y).
        protected void Fill(float x, float y, float width, float height, Color colour) => target.Fill(Texture2D.whiteTexture, x, y, width, height, colour);

        // A rounded box with a line round it, of any size.
        protected static void ShowBox((Image Back, Image Line) box, float left, float top, float w, float h, Color back, Color line, float fade = 1)
            => ShowBadge(box, left + w / 2, top + h / 2, w, h, back, line, fade);

        // Words whose left edge is at x.
        protected static void ShowFrom(TMP_Text text, float left, float cy, float fade = 1) => Show(text, left + WidthOf(text) / 2, cy, 1, fade);

        protected static float Clamp01(float v) => Mathf.Clamp01(v);
        protected static float Lerp(float a, float b, float u) => a + (b - a) * Mathf.Clamp01(u);
        protected static Color Colour(JToken rgba) => new Color32((byte)(int)rgba[0], (byte)(int)rgba[1], (byte)(int)rgba[2], 255);

        // pick: the player's language, then English, then Japanese.
        protected string Pick(JToken byLanguage) => (string)byLanguage?[language] ?? (string)byLanguage?["en"] ?? (string)byLanguage?["ja"] ?? "";
        protected string Pick(string ja, string en) => language == "ja" ? ja : en;
        // The skin's own words (its text_config.json), by key.
        protected string Word(string key) => Pick(words[key]);

        protected void Music(string key) => audio.Music(key);
        protected void Cue(float at, string sound) { if (!string.IsNullOrEmpty(sound)) cues.Add((at, sound)); }
        protected void Sound(string sound) { if (!string.IsNullOrEmpty(sound)) audio.Effect(sound); }
        // The skin marks a colour as <c=#rrggbb>…</c>.
        protected static string Marked(string value) => value.Replace("<c=", "<color=").Replace("</c>", "</color>");

        // text: words in a fill colour with an outline of another (none: the UI face's black one).
        protected TextMeshProUGUI Words(string value, float size, Color fill, Color? outline = null)
        {
            var text = SkinUi.Text("Words", wordRoot, size);
            text.color = fill;
            text.richText = true;
            text.text = Marked(value);
            text.UseUiFont();
            if (outline.HasValue && outline.Value != Black && UiFonts.IsOutlined(text))
            {
                var face = UiFonts.FaceFor(value);
                var material = new Material(face.outline);
                material.SetColor(ShaderUtilities.ID_OutlineColor, outline.Value);
                materials.Add(material);
                text.font = face.font;
                text.fontSharedMaterial = material;
                text.UpdateMeshPadding();
            }
            text.enabled = false;
            texts.Add(text);
            return text;
        }

        // The largest words up to `size` that fit `width`.
        protected TextMeshProUGUI Fit(string value, float size, float width, Color fill, Color? outline = null)
        {
            var text = Words(value, size, fill, outline);
            if (text.preferredWidth > width) text.fontSize = Mathf.Max(10, Mathf.Floor(size * width / text.preferredWidth));
            return text;
        }

        protected static float WidthOf(TMP_Text text) => text.preferredWidth;

        // Words centred on (cx, cy), scaled about their centre.
        protected static void Show(TMP_Text text, float cx, float cy, float s = 1, float fade = 1)
        {
            if (text == null || fade <= 0) return;
            text.enabled = true;
            text.alpha = Mathf.Clamp01(fade);
            text.rectTransform.Center(cx, cy);
            text.rectTransform.localScale = new Vector3(s, s, 1);
        }

        // A rounded box with a line round it, behind the words.
        protected (Image Back, Image Line) Badge()
        {
            var back = SettingsShapes.Box("Badge", wordRoot, Black, 6);
            var line = SettingsShapes.Box("Badge Line", wordRoot, White, 6, outlined: true);
            back.transform.SetAsFirstSibling();
            line.transform.SetSiblingIndex(1);
            back.raycastTarget = line.raycastTarget = false;
            boxes.Add(back); boxes.Add(line);
            return (back, line);
        }

        protected static void ShowBadge((Image Back, Image Line) badge, float cx, float cy, float w, float h, Color back, Color line, float fade)
        {
            foreach (var (image, colour) in new[] { (badge.Back, back), (badge.Line, line) })
            {
                image.enabled = fade > 0;
                image.color = new Color(colour.r, colour.g, colour.b, Mathf.Clamp01(fade));
                image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(0, 1);
                image.rectTransform.sizeDelta = new Vector2(w, h);
                image.rectTransform.Center(cx, cy);
            }
        }

        // put: a story picture. Without `at` it sits at its place in the skin's layout moved by (dx, dy);
        // with it (dx, dy) is where its anchor (ax, ay) goes. It scales about the anchor.
        protected void Put(string key, float dx, float dy, float s = 1, float sx = float.NaN, float sy = float.NaN, float fade = 1,
            bool at = false, bool add = false, bool mirror = false, float ax = .5f, float ay = .5f)
        {
            var sprite = string.IsNullOrEmpty(key) ? null : pack.Picture(key);
            if (sprite == null || fade <= 0) return;
            float kx = float.IsNaN(sx) ? s : sx, ky = float.IsNaN(sy) ? s : sy;
            float w = sprite.rect.width, h = sprite.rect.height;
            float x = at ? dx : dx + w * ax, y = at ? dy : dy + h * ay;
            if (layout[key] is JArray place) { x += (float)place[0]; y += (float)place[1]; }
            target.Picture(sprite, x + w * kx * (.5f - ax), y + h * ky * (.5f - ay), kx, ky, fade, add ? additive : null, mirror);
        }

        // A battle stage's backdrop, whole.
        protected void Backdrop(string key, float fade = 1)
        {
            if (!string.IsNullOrEmpty(key)) target.Put(stages, key, opacity: Mathf.Clamp01(fade));
        }

        // The "hit to end" pill at the bottom, once the scene may be ended.
        protected void ShowHint() => ShowPill(690, ("hint_face", "battle_story_end"));

        // A black pill of hints centred at y: each a drum picture and the skin's words for it.
        protected void ShowPill(float y, params (string Icon, string Word)[] parts)
        {
            string key = y + string.Join("|", System.Array.ConvertAll(parts, p => p.Word));
            if (key != hintShown)
            {
                if (hint != null) Object.Destroy(hint.gameObject);
                hintShown = key;
                const float pad = 10, icon = 40, gap = 8;
                var pill = SettingsShapes.Box("Hint", wordRoot, Black, 18);
                pill.raycastTarget = false;
                hint = pill.rectTransform;
                hint.anchorMin = hint.anchorMax = new Vector2(0, 1);
                float x = pad;
                foreach (var part in parts)
                {
                    var face = SkinUi.Image("Icon", hint, pack.Picture(part.Icon), icon, icon);
                    face.rectTransform.anchorMin = face.rectTransform.anchorMax = new Vector2(0, .5f);
                    face.rectTransform.anchoredPosition = new Vector2(x + icon / 2, 0);
                    x += icon + gap;
                    var label = Words(Word(part.Word), 20, White);
                    texts.Remove(label);
                    label.transform.SetParent(hint, false);
                    label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0, .5f);
                    label.rectTransform.anchoredPosition = new Vector2(x + label.preferredWidth / 2, 0);
                    label.enabled = true;
                    x += label.preferredWidth + 16;
                }
                hint.sizeDelta = new Vector2(x - 16 + pad + 8, 36);
                hint.Center(640, y);
            }
            hint.gameObject.SetActive(true);
        }

        // A small round dot (a page marker), drawn over the pictures.
        protected Image Dot(float size)
        {
            var dot = SettingsShapes.Box("Dot", wordRoot, White, size / 2);
            dot.raycastTarget = false;
            dot.rectTransform.anchorMin = dot.rectTransform.anchorMax = new Vector2(0, 1);
            dot.rectTransform.sizeDelta = new Vector2(size, size);
            boxes.Add(dot);
            return dot;
        }

        // ---------------------------------------------------------------- the presenter

        public void Tick(double seconds)
        {
            if (Done) return;
            frames += Mathf.Max(0, (float)seconds * 60);
            for (; cued < cues.Count && frames >= cues[cued].At; cued++) audio.Effect(cues[cued].Sound);
            foreach (var layer in layers) layer.Begin();
            target = pictures;
            foreach (var text in texts) text.enabled = false;
            foreach (var box in boxes) box.enabled = false;
            if (hint != null) hint.gameObject.SetActive(false);
            Draw(frames);
            foreach (var layer in layers) layer.End();
        }

        protected abstract void Draw(float f);

        // The drum's face ends the scene once it may be ended; the rim does nothing unless a scene turns pages.
        public virtual void Decide()
        {
            if (Ready) Done = true;
        }

        public virtual void Advance(int direction = 1) { }

        public void Dispose()
        {
            audio.Dispose();
            foreach (var material in materials) Object.Destroy(material);
        }
    }

    // A new stage: the old backdrop gives way to the new one behind speed lines and a headline, the
    // stage's enemies jump in, and its name comes up on the left. stage.lua.
    internal sealed class StoryStageReveal : StoryReveal
    {
        const float LoopAt = 250, LoopLength = 81, BadgeX = 108, BadgeW = 152, BadgeH = 47, NameDy = 80;
        static readonly Color HeadlineFill = new Color32(236, 247, 175, 255), HeadlineLine = new Color32(40, 90, 0, 255);
        static readonly Color BadgeBack = new Color32(20, 18, 10, 255);
        // The speed lines pulse bigger on these frames.
        static readonly float[] Pulses = { 39, 47, 55, 63 };

        readonly TextMeshProUGUI headline, halo, badgeText, name;
        readonly (Image, Image) badge;
        readonly Color accent;
        readonly string key, from, to, haze, glow;
        readonly float titleY, shadow;

        protected override float Hold => LoopAt;

        public StoryStageReveal(RectTransform parent, StoryPack pack, string language) : base(parent, pack, language)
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
            Cue(200, (string)scene["ambience"]);
            Cue(222, "vo_stage_amt");
            Cue(237, "se_stage_enemies");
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

        // The enemies jump in from below, squashed, and bob each loop.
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

using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    /// <summary>
    /// Makes the player of a story of a kind a series plays itself (BattleSeries.StoryPlayers): on
    /// `parent`, in `language` (L10n's), for `series` (whose pictures and Additive material it uses).
    /// </summary>
    public delegate StoryReveal StoryRevealFactory(RectTransform parent, StoryPack pack, string language, BattleSeries series);

    /// <summary>
    /// A scene with a player of its own, not pages of layers. The helpers here are ported from
    /// PyTaikoGreen's battle_story.lua, GPL-3.0. Positions are its 1280x720 pixels, `f` its 60 fps frame
    /// count. The scene's own table comes in its script as "scene", with the pictures' places in the
    /// skin's layout as "layout", the skin's words as "words" and the sounds played on its frames as
    /// "cues" ([frame, sound], cued here for every player).
    /// The game plays the kinds chat, intro, stage, boss and reward for every series with the players
    /// beside this one (GamePlayers); a series may play a kind with a player of its own, which comes
    /// first, and add kinds. A player derives from this, draws each frame in Draw with the helpers below
    /// and sets Text (what the scene says, for the story log) and Done.
    /// </summary>
    public abstract class StoryReveal : IStoryPresenter
    {
        protected static readonly Color White = Color.white, Black = Color.black;
        protected readonly StoryPack pack;
        protected readonly JObject scene;
        protected readonly string language;
        /// <summary>The scene's layer of pictures. Pictures below, words above them.</summary>
        private protected readonly BattleView.Layer pictures;
        /// <summary>Where Put draws: `pictures` unless a scene has layers of its own in between.</summary>
        protected BattleView.Layer target;
        readonly List<BattleView.Layer> layers = new List<BattleView.Layer>();
        /// <summary>The series' stage backdrops (Backdrop).</summary>
        private protected readonly BattleView.Art stages;
        private protected readonly Material additive;
        readonly JObject layout, words;
        readonly RectTransform wordRoot;
        readonly List<TextMeshProUGUI> texts = new List<TextMeshProUGUI>();
        readonly List<Material> materials = new List<Material>();
        readonly List<Graphic> boxes = new List<Graphic>();
        readonly PackAudio audio;
        readonly List<(float At, string Sound)> cues = new List<(float, string)>();
        /// <summary>The script's "twinkles": stars on one of its pictures, at a centre plus each star's offset.</summary>
        readonly List<(float S, float X, float Y, bool Second)> twinkles = new List<(float, float, float, bool)>();
        RectTransform hint;
        string hintShown;
        int cued;
        float frames;

        public bool Done { get; protected set; }
        public virtual bool Ready => !Done && frames >= Hold;
        public string Text { get; protected set; } = "";
        /// <summary>The frame from which the player may end the scene.</summary>
        protected virtual float Hold => 0;
        protected float Frame => frames;

        /// <summary>The kinds the game plays for every series, each as PyTaikoGreen's skin plays its scenes of that kind.</summary>
        static readonly Dictionary<string, StoryRevealFactory> GamePlayers = new()
        {
            ["chat"] = (parent, pack, language, series) => new StoryChat(parent, pack, language, series),
            ["intro"] = (parent, pack, language, series) => new StoryIntro(parent, pack, language, series),
            ["stage"] = (parent, pack, language, series) => new StoryStageReveal(parent, pack, language, series),
            ["boss"] = (parent, pack, language, series) => new StoryBossReveal(parent, pack, language, series),
            ["reward"] = (parent, pack, language, series) => new StoryReward(parent, pack, language, series),
        };

        /// <summary>
        /// The player of a pack whose story has a scene: the series' own for its kind, else the game's;
        /// null for a story without a scene or of a kind neither plays, which plays as its pages.
        /// </summary>
        internal static StoryReveal For(RectTransform parent, StoryPack pack, string language, BattleSeries series)
        {
            var script = pack.Script;
            if (script.Scene == null) return null;
            if (!series.StoryPlayers.TryGetValue(script.Kind, out var make) && !GamePlayers.TryGetValue(script.Kind, out make)) return null;
            return make(parent, pack, language, series);
        }

        /// <summary>
        /// Reads what every player uses from the script (layout, words, cues, twinkles) and makes the
        /// layer of pictures and, over it, the root of the words: the skin's 1280x720 at 1.5 times.
        /// </summary>
        protected StoryReveal(RectTransform parent, StoryPack pack, string language, BattleSeries series)
        {
            this.pack = pack;
            this.language = language == "zh-Hans" ? "zh" : language;
            scene = pack.Script.Scene;
            layout = pack.Script.Raw["layout"] as JObject ?? new JObject();
            words = pack.Script.Raw["words"] as JObject ?? new JObject();
            stages = new BattleView.Art(series, "stage");
            additive = series.Load<Material>("Additive");
            audio = new PackAudio(pack.Sound);
            foreach (var cue in pack.Script.Raw["cues"] as JArray ?? new JArray()) Cue((float)cue[0], (string)cue[1]);
            if (pack.Script.Raw["twinkles"] is JObject stars)
            {
                float x = (float)stars["x"], y = (float)stars["y"];
                foreach (var star in stars["spots"]) twinkles.Add(((float)star[0], x + (float)star[1], y + (float)star[2], (int)star[3] != 0));
            }
            pictures = target = new BattleView.Layer(parent, "Reveal");
            layers.Add(pictures);
            wordRoot = SkinUi.Rect("Reveal Words", parent, 1280, 720);
            wordRoot.pivot = new Vector2(0, 1);
            wordRoot.TopLeft(0, 0);
            wordRoot.localScale = Vector3.one * 1.5f;
        }

        // ---------------------------------------------------------------- what the players use

        /// <summary>
        /// Another layer of pictures over the ones before it, under the words.
        /// </summary>
        /// <param name="clip">Only this part of the stage (x, y, width, height) shows.</param>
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

        /// <summary>
        /// Plays music by the skin's name for it, or stops it ("stop"). The skin's names for its music, as
        /// the files are called: "main" is bgm, any other bgm_&lt;name>.
        /// </summary>
        protected void MusicNamed(string name)
        {
            if (name == "stop") audio.StopMusic();
            else Music(name == "main" ? "bgm" : "bgm_" + name);
        }

        /// <summary>A plain rectangle on the pictures (top-left x, y).</summary>
        protected void Fill(float x, float y, float width, float height, Color colour) => target.Fill(Texture2D.whiteTexture, x, y, width, height, colour);

        /// <summary>A rounded box with a line round it, of any size.</summary>
        protected static void ShowBox((Image Back, Image Line) box, float left, float top, float w, float h, Color back, Color line, float fade = 1)
            => ShowBadge(box, left + w / 2, top + h / 2, w, h, back, line, fade);

        /// <summary>Words whose left edge is at x.</summary>
        protected static void ShowFrom(TMP_Text text, float left, float cy, float fade = 1) => Show(text, left + WidthOf(text) / 2, cy, 1, fade);

        protected static float Clamp01(float v) => Mathf.Clamp01(v);
        protected static float Lerp(float a, float b, float u) => a + (b - a) * Mathf.Clamp01(u);
        /// <summary>An opaque colour from the script's [r, g, b] (0 to 255).</summary>
        protected static Color Colour(JToken rgba) => new Color32((byte)(int)rgba[0], (byte)(int)rgba[1], (byte)(int)rgba[2], 255);

        /// <summary>pick: the player's language, then English, then Japanese.</summary>
        protected string Pick(JToken byLanguage) => (string)byLanguage?[language] ?? (string)byLanguage?["en"] ?? (string)byLanguage?["ja"] ?? "";
        protected string Pick(string ja, string en) => language == "ja" ? ja : en;
        /// <summary>The skin's own words (its text_config.json), by key.</summary>
        protected string Word(string key) => Pick(words[key]);

        protected void Music(string key) => audio.Music(key);
        /// <summary>Plays `sound` once the scene reaches frame `at`.</summary>
        protected void Cue(float at, string sound)
        {
            if (string.IsNullOrEmpty(sound)) return;
            int i = cues.Count;
            while (i > 0 && cues[i - 1].At > at) i--;
            cues.Insert(i, (at, sound));
        }
        protected void Sound(string sound) { if (!string.IsNullOrEmpty(sound)) audio.Effect(sound); }
        /// <summary>The skin marks a colour as &lt;c=#rrggbb>…&lt;/c>: here as TMP's &lt;color> tags.</summary>
        protected static string Marked(string value) => value.Replace("<c=", "<color=").Replace("</c>", "</color>");

        /// <summary>text: words in a fill colour with an outline of another (none: the UI face's black one).</summary>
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

        /// <summary>The largest words up to `size` that fit `width`.</summary>
        protected TextMeshProUGUI Fit(string value, float size, float width, Color fill, Color? outline = null)
        {
            var text = Words(value, size, fill, outline);
            if (text.preferredWidth > width) text.fontSize = Mathf.Max(10, Mathf.Floor(size * width / text.preferredWidth));
            return text;
        }

        protected static float WidthOf(TMP_Text text) => text.preferredWidth;

        /// <summary>Words centred on (cx, cy), scaled about their centre.</summary>
        protected static void Show(TMP_Text text, float cx, float cy, float s = 1, float fade = 1)
        {
            if (text == null || fade <= 0) return;
            text.enabled = true;
            text.alpha = Mathf.Clamp01(fade);
            text.rectTransform.Center(cx, cy);
            text.rectTransform.localScale = new Vector3(s, s, 1);
        }

        /// <summary>A rounded box with a line round it, behind the words.</summary>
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

        /// <summary>Shows a badge's two boxes w by h centred on (cx, cy), in their colours; a fade of 0 hides them.</summary>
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

        /// <summary>
        /// put: a story picture. Without `at` it sits at its place in the skin's layout moved by (dx, dy);
        /// with it (dx, dy) is where its anchor (ax, ay) goes. It scales about the anchor.
        /// </summary>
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

        /// <summary>
        /// The script's twinkling stars: k (0 to 1) is how bright those in the first phase are, the
        /// others the opposite.
        /// </summary>
        protected void DrawTwinkles(float k)
        {
            foreach (var star in twinkles) Put("twinkle", star.X, star.Y, at: true, s: star.S, fade: star.Second ? 1 - k : k);
        }

        /// <summary>A battle stage's backdrop, whole.</summary>
        protected void Backdrop(string key, float fade = 1)
        {
            if (!string.IsNullOrEmpty(key)) target.Put(stages, key, opacity: Mathf.Clamp01(fade));
        }

        /// <summary>The "hit to end" pill at the bottom, once the scene may be ended.</summary>
        protected void ShowHint() => ShowPill(690, (StoryPack.FaceHint, "battle_story_end"));

        /// <summary>
        /// Whether the scenes say which part of the drum does what. A player with no drum (a touch
        /// screen without a keyboard) is told how to go on by the screen instead (StoryScene).
        /// </summary>
        public static bool DrumHints = true;

        /// <summary>A black pill of hints centred at y: each a drum picture and the skin's words for it.</summary>
        protected void ShowPill(float y, params (string Icon, string Word)[] parts)
        {
            if (!DrumHints) { if (hint != null) hint.gameObject.SetActive(false); return; }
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

        /// <summary>A small round dot (a page marker), drawn over the pictures.</summary>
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

        /// <summary>
        /// Moves the scene on by `seconds` at 60 frames a second: sounds the cues reached, hides what the
        /// last frame showed, and has the player draw this one.
        /// </summary>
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

        /// <summary>
        /// Draws the scene at frame f. Every text, box and hint is hidden before it; only what it shows
        /// this frame is seen.
        /// </summary>
        protected abstract void Draw(float f);

        /// <summary>The drum's face ends the scene once it may be ended; the rim does nothing unless a scene turns pages.</summary>
        public virtual void Decide()
        {
            if (Ready) Done = true;
        }

        public virtual void Advance(int direction = 1) { }
        public virtual bool HasNext => false;
        public virtual bool HasPrevious => false;

        public void Dispose()
        {
            audio.Dispose();
            foreach (var material in materials) Object.Destroy(material);
        }
    }
}

using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    /// <summary>
    /// An explanation: an opening (a told story with pictures, or the world twinkling: the script's
    /// twinkles), then pages of rules the rim turns back and forth, each playing its own little
    /// animation; the face ends it on the last page. intro.lua.
    /// </summary>
    internal sealed class StoryIntro : StoryReveal
    {
        const float InputWait = 30, ReadFrames = 20, StoryEnd = 370, WorldAt = 329, StoryWidth = 700;
        const float LeadEnd = 142, TwinkleAt = 36;
        const float DotStep = 25, DotY = 608, DotSize = 13, PillY = 641, ArrowX = 96, ArrowY = 370;
        static readonly Color Ink = new Color32(32, 32, 32, 255), TabLight = new Color32(0, 90, 180, 255), DotOff = new Color32(183, 194, 208, 255);
        /// <summary>The card's sparkles: picture, how it shimmers, scale, x, y around the card's sparkle origin.</summary>
        static readonly (string Key, string Motion, float S, float X, float Y)[] Sparkles =
        {
            ("rules_sparkle_purple", "fade", .465f, -415.95f, 132), ("rules_sparkle_purple", "fade", .756f, 343.6f, -145.5f),
            ("rules_sparkle_teal", null, 1, 416.35f, 57.35f), ("rules_sparkle_teal", null, .581f, 286.35f, -121.6f),
            ("rules_sparkle_teal", null, .605f, -416.6f, -77.65f), ("rules_sparkle_teal", null, 1, -359.6f, 97.35f),
            ("rules_sparkle_blue", "glow", .721f, 395, -104.05f), ("rules_sparkle_blue", "glow", 1, -323.95f, -124.95f),
            ("rules_sparkle_blue", "glow", .651f, 361, 112.9f), ("rules_sparkle_blue", "glow", .465f, -437, 34),
        };

        /// <summary>One page of rules: its definition in the script, and the texts made for it.</summary>
        sealed class Page
        {
            public JObject Def;
            public Color Dot;
            public float TabRight;
            public List<TextMeshProUGUI> Title;
            public TextMeshProUGUI Tab, Header;
            /// <summary>Each item's words, row by row; null for an item without any.</summary>
            public List<TextMeshProUGUI>[] Texts;
            public bool Sounded;
        }

        readonly JObject told;
        readonly List<(float At, float Frames)> holds = new List<(float, float)>();
        readonly List<TextMeshProUGUI> lines = new List<TextMeshProUGUI>();
        readonly List<Page> pages = new List<Page>();
        readonly List<Image> dots = new List<Image>();
        int page;
        float pageAt, skipAt = -1;

        public override bool Ready => !Done && page == pages.Count && Frame - pageAt >= InputWait;

        public StoryIntro(RectTransform parent, StoryPack pack, string language, BattleSeries series)
            : base(parent, pack, language, series)
        {
            told = scene["story"] as JObject;
            if (told != null)
            {
                foreach (var hold in told["holds"]) holds.Add(((float)hold[0], (float)hold[1] * ReadFrames));
                foreach (var line in told["lines"])
                    lines.Add(Fit(Pick(line["text"]), (float?)line["size"] ?? 38, StoryWidth, White, new Color32(20, 20, 40, 255)));
            }
            foreach (var def in scene["pages"] as JArray ?? new JArray()) pages.Add(MakePage((JObject)def));
            for (int i = 0; i < pages.Count; i++) dots.Add(Dot(DotSize));
            Text = pages.Count > 0 && pages[0].Title != null ? string.Join("\n", pages[0].Title.ConvertAll(t => t.text)) : pack.Script.Id;
            Music((string)pack.Script.Raw["music"]);
        }

        List<TextMeshProUGUI> Rows(string value, float size, Color fill, Color outline)
        {
            var rows = new List<TextMeshProUGUI>();
            foreach (string row in value.Split('\n')) rows.Add(Words(row, size, fill, outline));
            return rows;
        }

        /// <summary>
        /// A page's texts from its definition: title, tab, header and each item's words, in its theme's
        /// colours (pink, else blue).
        /// </summary>
        Page MakePage(JObject def)
        {
            bool pink = (string)def["theme"] == "pink";
            Color title = pink ? new Color32(170, 60, 200, 255) : new Color32(30, 140, 230, 255);
            var made = new Page
            {
                Def = def, Dot = pink ? new Color32(200, 90, 220, 255) : new Color32(79, 172, 255, 255), TabRight = pink ? 535 : 452,
            };
            if (def["title"] != null) made.Title = Rows(Pick(def["title"]), 64, title, White);
            if (def["tab_span"] is JArray span) made.Tab = Fit(Pick(def["tab"]), 24, (float)span[1] - (float)span[0], White, TabLight);
            else if (def["tab"] != null) made.Tab = Fit(Pick(def["tab"]), 22, made.TabRight - 160, title, White);
            if (def["header"] != null) made.Header = Fit(Pick(def["header"]), 42, 1000, White);
            var items = def["items"] as JArray ?? new JArray();
            made.Texts = new List<TextMeshProUGUI>[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item["text"] == null) continue;
                bool light = (string)item["style"] == "light";
                Color fill = light ? White : item["color"] != null ? Colour(item["color"]) : Ink;
                Color outline = light ? Black : item["outline"] != null ? Colour(item["outline"]) : Ink;
                float size = (float?)item["size"] ?? 24;
                string value = Pick(item["text"]);
                made.Texts[i] = item["width"] != null
                    ? new List<TextMeshProUGUI> { Fit(value, size, (float)item["width"], fill, outline) } : Rows(value, size, fill, outline);
            }
            return made;
        }

        /// <summary>Rows of words centred on (cx, cy), `gap` apart.</summary>
        static void ShowRows(List<TextMeshProUGUI> rows, float cx, float cy, float gap, float fade = 1)
        {
            float top = cy - (rows.Count - 1) * gap / 2;
            for (int i = 0; i < rows.Count; i++) Show(rows[i], cx, top + i * gap, 1, fade);
        }

        /// <summary>The told story's own clock: it waits at each line for as long as the line takes to read.</summary>
        float StoryFrame(float f)
        {
            if (skipAt >= 0) return WorldAt + f - skipAt;
            float l = f;
            foreach (var hold in holds)
            {
                if (l <= hold.At) return l;
                if (l <= hold.At + hold.Frames) return hold.At;
                l -= hold.Frames;
            }
            return l;
        }

        void Turn(int to, float f) { page = to; pageAt = f; }
        public override bool HasNext => !Done && page < pages.Count;
        public override bool HasPrevious => !Done && page > 1;

        /// <summary>The rim turns the pages; on the opening any press moves it on.</summary>
        public override void Advance(int direction = 1)
        {
            float f = Frame;
            if (Done || f - pageAt < InputWait) return;
            if (page == 0) { Skip(f); return; }
            if (direction < 0 && page > 1) Turn(page - 1, f);
            else if (direction > 0 && page < pages.Count) Turn(page + 1, f);
        }

        /// <summary>The face: moves the opening on, and on the last page ends the explanation.</summary>
        public override void Decide()
        {
            float f = Frame;
            if (Done || f - pageAt < InputWait) return;
            if (page == 0) Skip(f);
            else if (page == pages.Count) Done = true;
        }

        /// <summary>
        /// Leaves the opening: without a told story, to page 1; a told story jumps, once, to its world
        /// picture (WorldAt) and plays out from there.
        /// </summary>
        void Skip(float f)
        {
            if (told == null) Turn(1, f);
            else if (skipAt < 0 && StoryFrame(f) < WorldAt) skipAt = f;
        }

        protected override void Draw(float f)
        {
            if (page == 0 && pages.Count > 0 && (told != null ? StoryFrame(f) >= StoryEnd : f >= LeadEnd)) Turn(1, f);
            if (page == 0) { if (told != null) DrawStory(f); else DrawLead(f); return; }
            var current = pages[page - 1];
            if (current.Def["sound"] is JArray cue && !current.Sounded && f - pageAt >= (float)cue[0])
            {
                current.Sounded = true;
                Sound((string)cue[1]);
            }
            DrawPage(current, f);
        }

        /// <summary>
        /// The told story on StoryFrame's clock: its lines and pictures fading in at their frames, then
        /// the world from WorldAt.
        /// </summary>
        void DrawStory(float f)
        {
            float l = StoryFrame(f);
            Put("prologue_frame", 0, 0);
            var told = (JArray)this.told["lines"];
            for (int i = 0; i < told.Count; i++)
                Show(lines[i], (float?)told[i]["x"] ?? 640, (float)told[i]["y"], 1, Clamp01((l - (float)told[i]["at"]) / 30));
            foreach (var pic in this.told["pics"]) Put((string)pic["key"], 0, 0, fade: Clamp01((l - (float)pic["at"]) / 28));
            if (l >= WorldAt)
            {
                float u = (l - WorldAt) / (StoryEnd - WorldAt);
                Put("prologue_world", 0, Lerp(10, 0, u), fade: Clamp01(u));
            }
        }

        /// <summary>
        /// The opening without a told story: the world, its twinkles swelling and fading every 120 frames
        /// from TwinkleAt.
        /// </summary>
        void DrawLead(float f)
        {
            Put("prologue_world", 0, 0);
            if (f < TwinkleAt) return;
            float c = (f - TwinkleAt) % 120;
            float fade = c <= 60 ? c / 60 : 1 - (c - 61) / 58;
            DrawTwinkles(fade);
        }

        /// <summary>
        /// A page at its own time (looping where the script says): the panel, title, sparkles, tab,
        /// header and items, then the page dots, the hint pill and the arrows to the pages beside it.
        /// </summary>
        void DrawPage(Page current, float f)
        {
            var def = current.Def;
            float t = f - pageAt, pf = t;
            // The page plays once, then repeats its loop.
            if (def["loop"] is JArray loop && t > (float)loop[1]) pf = (float)loop[0] + (t - (float)loop[0]) % ((float)loop[1] - (float)loop[0] + 1);
            Put("prologue_world", 0, 0);
            Put((string)def["panel"], 0, 0);
            if (current.Title != null) ShowRows(current.Title, 640, (float?)def["title_y"] ?? 365, 78);
            if (def["sparkles"] is JArray origin)
            {
                float c = t % 100;
                foreach (var s in Sparkles)
                {
                    float fade = s.Motion == "fade" ? (c <= 50 ? 1 - c / 50 : Lerp(.02f, 1, (c - 51) / 48))
                        : s.Motion == "glow" ? (c <= 50 ? Lerp(.4f, 1, c / 50) : Lerp(.99f, .4f, (c - 51) / 48)) : 1;
                    Put(s.Key, (float)origin[0] + s.X, (float)origin[1] + s.Y, at: true, s: s.S, fade: fade);
                }
            }
            if (current.Tab != null)
            {
                var span = def["tab_span"] as JArray;
                float a = span != null ? (float)span[0] : 136, b = span != null ? (float)span[1] : current.TabRight;
                Show(current.Tab, (a + b) / 2, span != null ? (float)span[2] : 89);
            }
            if (current.Header != null) Show(current.Header, 640, 167);
            var items = def["items"] as JArray ?? new JArray();
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                float at = (float?)item["at"] ?? 0;
                if (pf < at || (item["to"] != null && pf > (float)item["to"])) continue;
                float fade = item["fade"] != null ? Clamp01((pf - at) / (float)item["fade"]) : 1;
                if (item["dim"] != null) fade = Lerp(1, (float)item["dim"], (pf - at) / (float)item["fade"]);
                if (item["wave"] != null) fade = .7f + .3f * Mathf.Cos((pf / 60 + (float)item["wave"]) * 2 * Mathf.PI);
                if (item["pop"] is JObject pop) DrawPop(pop, t - at);
                else if (item["key"] != null)
                {
                    float dx = item["slide"] != null ? Lerp((float)item["slide"], 0, (pf - at) / (float)item["fade"]) : 0;
                    Put((string)item["key"], ((float?)item["dx"] ?? 0) + dx, 0, s: (float?)item["scale"] ?? 1, fade: fade);
                }
                var rows = current.Texts[i];
                if (rows == null) continue;
                float x = (float)item["x"];
                // An icon stands left of the words, the pair centred on x.
                if (item["icon"] is JArray icon)
                {
                    var sprite = pack.Picture((string)icon[0]);
                    float w = (sprite != null ? sprite.rect.width : 0) * (float)icon[1];
                    float left = x - (w + 8 + WidthOf(rows[0])) / 2;
                    Put((string)icon[0], left + w / 2, (float)item["y"], at: true, s: (float)icon[1], fade: fade);
                    x = left + w + 8 + WidthOf(rows[0]) / 2;
                }
                ShowRows(rows, x, (float)item["y"], (float?)item["gap"] ?? 30, fade);
            }
            for (int i = 0; i < dots.Count; i++)
            {
                dots[i].enabled = true;
                dots[i].color = i + 1 == page ? current.Dot : DotOff;
                dots[i].rectTransform.Center(640 + DotStep * (i + 1 - (dots.Count + 1) / 2f), DotY);
            }
            if (page == pages.Count) ShowPill(PillY, (StoryPack.RimHint, "battle_story_page"), (StoryPack.FaceHint, "battle_story_end"));
            else ShowPill(PillY, (StoryPack.RimHint, "battle_story_page"));
            float beat = f % 60;
            float slide = beat >= 30 ? -30 - 10 * (beat - 30) / 29 : -29.65f * beat / 29, shown = beat >= 30 ? .965f * (1 - (beat - 30) / 29) : 1;
            if (page > 1) Put("page_arrow", ArrowX + slide, ArrowY, at: true, fade: shown);
            if (page < pages.Count) Put("page_arrow", 1280 - ArrowX - slide, ArrowY, at: true, fade: shown, mirror: true);
        }

        /// <summary>
        /// A chest that jumps, opens and gives what it holds (the magic stone page's: +1), its pictures
        /// as the item names them (chest, glow, open, plus).
        /// </summary>
        /// <param name="t">Frames since it appeared.</param>
        void DrawPop(JObject pop, float t)
        {
            if (t < 41)
            {
                float dy = 0, s = 1;
                if (t > 34) { dy = Lerp(-17.65f, 2.35f, (t - 35) / 5); s = Lerp(1.034f, .977f, (t - 35) / 5); }
                else if (t > 20) { dy = Lerp(-1.2f, -21.65f, (t - 21) / 13); s = Lerp(1.003f, 1.045f, (t - 21) / 13); }
                Put((string)pop["chest"], 0, dy, s: s);
                return;
            }
            float glow = t <= 113 ? Lerp(1, .578f, (t - 41) / 72) : t <= 165 ? Lerp(.586f, 1, (t - 114) / 51) : Lerp(.992f, .578f, (t - 166) / 56);
            Put((string)pop["glow"], 0, 0, fade: glow);
            Put((string)pop["open"], 0, 0);
            if (t < 46) return;
            float y = t <= 78 ? Lerp(8, -8, (t - 46) / 32) : t <= 170 ? -8 - 6 * (1 - Mathf.Pow(1 - (t - 79) / 91, 2)) : Lerp(-14, -11, (t - 171) / 51);
            Put((string)pop["plus"], 0, y, fade: Clamp01((t - 46) / 32));
        }
    }
}

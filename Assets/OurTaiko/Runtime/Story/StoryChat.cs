using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    /// <summary>
    /// A talk: over its stage's backdrop (as its battle has it) the route with the stage's talks, the
    /// marker walking to this one, then the talk window where a cast on each side (in 演奏バトル, Don
    /// on the left and Amitie or a guest on the right) speaks line by line in speech bubbles.
    /// The rim goes to the next line, the face ends the last. chat.lua.
    /// What is the story's comes in its script: who stands on each side in which pose and the bubbles
    /// ("cast", which a line names), the route's pictures and the places of its nodes ("route"; a talk
    /// without one has no route), whether the stage's name is on a banner ("banner"), and where the
    /// ending's picture sparkles ("endingSparkles"). The rest is the look of every talk.
    /// </summary>
    internal sealed class StoryChat : StoryReveal
    {
        /// <summary>Frames: the route waits, the marker moves to the talk's node, the window fades in and stays empty a moment.</summary>
        const float Wait = 60, Move = 75, Open = 26, Hush = 30, SkipWait = 30, ForcedSkip = 1200, LineGap = 40;
        /// <summary>The "continued at bond level" card on a talk's last line.</summary>
        const float NextAt = 100, NextFade = 50;
        /// <summary>The route's strip along the bottom: where its marker, streak, rings, titles and cursor ride, and the seal at its end.</summary>
        const float RouteY = 569, StreakY = 625.3f, RingY = 593.5f, TitleY = 660, TitleWidth = 172, CursorY = 483.4f;
        const float SealX = 1108, SealY = 557, CastClip = 466, SecondHalfHop = 26;
        /// <summary>The epilogue's talk sits further left.</summary>
        const float EpilogueBubbleDx = -85, EpilogueRightDx = -59;
        static readonly Color Ink = new Color32(32, 32, 32, 255), Dark = new Color32(30, 30, 30, 255);
        static readonly float[][] RingSparkles = { new[] { 74.6f, -51.7f, .867f }, new[] { -48.4f, -94.7f, .867f }, new[] { 47.6f, -81.3f, .667f },
            new[] { -87.4f, -59.9f, .667f }, new[] { 15.6f, -65.7f, 1 } };

        /// <summary>The left-hand cast's motions: from, to, y-scale from, to, y from, to (frames).</summary>
        static readonly float[][] Hop =
        {
            new[] { 0f, 3, 1, .988f, 0, 2 }, new[] { 4f, 6, .992f, 1, 1.3f, 0 }, new[] { 7f, 16, 1, 1, -7.8f, -78 },
            new[] { 17f, 27, 1, 1, -70.9f, 0 }, new[] { 28f, 30, .996f, .988f, .65f, 2 }, new[] { 31f, 33, .992f, 1, 1.3f, 0 },
        };
        static readonly float[][] Jump = { new[] { 0f, 9, 1, 1, 0, -95 }, new[] { 10f, 18, 1, 1, -85.5f, -9.5f } };
        /// <summary>The left-hand cast's shake: frame, x, y.</summary>
        static readonly float[][] Shake = { new[] { 0f, 0, 0 }, new[] { 4f, 10, -9 }, new[] { 5f, 5, -5 }, new[] { 9f, -16, 8 },
            new[] { 10f, -16, 4 }, new[] { 14f, -19, -13 }, new[] { 15f, -14, -9 }, new[] { 18f, 0, 0 } };

        readonly int stage, node;
        readonly bool epilogue, second, final;
        readonly string backdrop;
        readonly JArray said;
        /// <summary>The script's cast (the poses of each side and the bubbles), route, and the ending's sparkles.</summary>
        readonly JObject right, left, bubbles;
        readonly JArray endingSparkles;
        /// <summary>
        /// The route's pictures (null: the talk has no route) and its nodes along the strip, 0..5 (0: off
        /// the left edge): the marker's x, the streak's x and width; and per talk 1..5 the ring's and the
        /// title's x, and the cursor's at the first and the step to the next.
        /// </summary>
        readonly JObject route;
        readonly string path, marker, islands, islandsTop;
        readonly bool barrier;
        readonly float[] markerX, streakX, streakScale, ringX, titleX, cursor;
        readonly BattleView.Layer castLayer, over;
        readonly List<TextMeshProUGUI> titles = new List<TextMeshProUGUI>();
        readonly List<List<TextMeshProUGUI>> lines = new List<List<TextMeshProUGUI>>();
        readonly TextMeshProUGUI pill, stageLabel, stageNumber, stageName, barrierText, hintNext, hintEnd, nextBond;
        readonly (Image, Image) bannerBox, nextBox;
        /// <summary>The line shown (0: none yet), and who wears which pose on each side since when.</summary>
        int phrase;
        float phraseAt, rightAt, leftAt, castFade = 1;
        string rightPose, leftPose;
        bool nextPlayed;

        public override bool Ready => !Done && phrase > 0 && Frame - phraseAt >= SkipWait;
        bool Last => phrase == said.Count;
        public override bool HasNext => !Done && !Last;
        float TalkAt => route == null ? 0 : Wait + Move + Open;

        public StoryChat(RectTransform parent, StoryPack pack, string language, BattleSeries series)
            : base(parent, pack, language, series)
        {
            stage = (int?)scene["stage"] ?? 1;
            node = (int?)scene["node"] ?? 1;
            epilogue = (bool?)scene["epilogue"] ?? false;
            string half = (string)scene["half"];
            second = half == "second"; final = half == "final";
            said = (JArray)scene["lines"];
            string field = series.Backdrop(stage);
            backdrop = string.IsNullOrEmpty(field) ? null : "stage_" + field;
            var cast = pack.Script.Raw["cast"] as JObject ?? new JObject();
            right = cast["right"] as JObject ?? new JObject();
            left = cast["left"] as JObject ?? new JObject();
            bubbles = cast["bubbles"] as JObject ?? new JObject();
            route = epilogue ? null : pack.Script.Raw["route"] as JObject;
            if (route != null)
            {
                path = (string)route["path"]; marker = (string)route["marker"];
                islands = (string)route["islands"]; islandsTop = (string)route["islandsTop"];
                barrier = (bool?)route["barrier"] ?? false;
                static float[] Numbers(JToken list) => list?.Values<float>().ToArray() ?? new float[0];
                markerX = Numbers(route["markerX"]); streakX = Numbers(route["streakX"]); streakScale = Numbers(route["streakScale"]);
                ringX = Numbers(route["ringX"]); titleX = Numbers(route["titleX"]); cursor = Numbers(route["cursor"]);
            }
            endingSparkles = pack.Script.Raw["endingSparkles"] as JArray ?? new JArray();
            castLayer = AddLayer("Cast", new Rect(640, 0, 640, CastClip));
            over = AddLayer("Talk");
            bool latin = this.language != "ja" && this.language != "zh";

            if (route != null && pack.Script.Raw["nodeTitles"] is JArray names)
                foreach (var name in names) titles.Add(Fit(Pick(name), 18, TitleWidth, White));
            bannerBox = Badge();
            // The part pill ("Stage 5-1 First Half", "Epilogue"), or the stage's name on a banner.
            if (epilogue) pill = Words(Word("battle_story_epilogue"), 24, White);
            else if (final) pill = Words(Word("battle_story_final"), 24, White);
            else if ((bool?)pack.Script.Raw["banner"] == true)
            {
                stageLabel = Words(Word("battle_story_stage"), 18, White);
                stageNumber = Words(stage.ToString(), 30, White);
                stageName = Words(Word("battle_stage_" + stage), 28, new Color32(226, 255, 64, 255), new Color32(40, 110, 20, 255));
            }
            else
            {
                string part = half != null ? Word("battle_story_" + half + "_half") : "";
                pill = Words(Word("battle_story_stage") + " " + stage + "-" + node + (part != "" ? "  " + part : ""), 24, White);
            }
            barrierText = Words(Word("battle_story_barrier"), 18, White);
            hintNext = Words(Word("battle_story_next"), 22, White);
            hintEnd = Words(Word("battle_story_end"), 22, White);
            if (scene["next_bond"] != null)
            {
                nextBox = Badge();
                nextBond = Words(Word("battle_story_next_bond").Replace("{bond}", ((int)scene["next_bond"]).ToString()), 26, White);
            }
            foreach (var line in said)
            {
                string card = (string)line["card"], value = Pick(line["text"]);
                var rows = new List<TextMeshProUGUI>();
                foreach (string row in value.Split('\n'))
                    rows.Add(card == "the_end" ? Words(row, 72, White, new Color32(60, 60, 60, 255))
                        : card == "ending" ? Words(row, latin ? 30 : 34, White, new Color32(20, 40, 110, 255))
                        : Words(row, latin ? 26 : 30, Ink));
                lines.Add(rows);
            }
            Music((string)pack.Script.Raw["music"]);
        }

        /// <summary>0 -> 1 -> 0 over `period` frames.</summary>
        static float Triangle(float f, float period) => 1 - Mathf.Abs(2 * (f % period) / period - 1);

        /// <summary>Rows whose left edges line up, the widest centred on cx.</summary>
        static void ShowRows(List<TextMeshProUGUI> rows, float cx, float cy, float gap, float fade = 1)
        {
            float width = 0;
            foreach (var row in rows) width = Mathf.Max(width, WidthOf(row));
            float topY = cy - (rows.Count - 1) * gap / 2;
            for (int i = 0; i < rows.Count; i++) ShowFrom(rows[i], cx - width / 2, topY + i * gap, fade);
        }

        /// <summary>
        /// Moves the talk to line n (counted from 1) at frame f, with the line's music and sounds.
        /// show: the line said now; a pose's motion plays again when the pose changes (a hop each time
        /// it is named). A side a line does not name keeps its pose.
        /// </summary>
        void Say(int n, float f)
        {
            var line = said[n - 1];
            string wasRight = rightPose, wasLeft = leftPose;
            rightPose = (string)line["right"] ?? rightPose;
            leftPose = (string)line["left"] ?? leftPose;
            if (rightPose != wasRight || (bool?)line["right_again"] == true) rightAt = f;
            bool leftSet = line["left"] != null && (leftPose != wasLeft || (string)left[leftPose]?["motion"] == "hop");
            if (leftSet || (bool?)line["left_again"] == true || wasLeft == null) leftAt = f;
            castFade = (float?)line["fade"] ?? (rightPose == wasRight ? castFade : 1);
            phrase = n; phraseAt = f;
            Text = Pick(line["text"]);
            if (line["bgm"] != null) MusicNamed((string)line["bgm"]);
            if (line["se"] is JArray several) foreach (var name in several) Sound("se_" + (string)name);
            else if (line["se"] != null) Sound("se_" + (string)line["se"]);
        }

        /// <summary>The line after the one said, or the end after the last.</summary>
        void Next(float f)
        {
            if (phrase < said.Count) Say(phrase + 1, f);
            else Done = true;
        }

        /// <summary>The rim: the next line.</summary>
        public override void Advance(int direction = 1)
        {
            if (Ready && !Last) Next(Frame);
        }

        /// <summary>The face: the end, on the last line.</summary>
        public override void Decide()
        {
            if (Ready && Last) Next(Frame);
        }

        protected override void Draw(float f)
        {
            if (phrase == 0 && f >= TalkAt + Hush) Say(1, f);
            if (phrase > 0 && f - phraseAt >= ForcedSkip) Next(f);
            if (Done) return;
            if (nextBond != null && Last && !nextPlayed && f - phraseAt >= NextAt) { nextPlayed = true; Sound("se_nextlevel"); }

            Backdrop(backdrop);
            DrawBanner();
            if (route != null) DrawRoute(f);
            DrawTalk(f);
        }

        /// <summary>
        /// Top left: the part pill, or the stage's label, number and name on a banner over a white band
        /// that fades out to the right.
        /// </summary>
        void DrawBanner()
        {
            if (pill != null)
            {
                float w = Mathf.Max(220, WidthOf(pill) + 48);
                ShowBox(bannerBox, 36, 32, w, 56, Dark, White);
                Show(pill, 36 + w / 2, 60);
                return;
            }
            for (int i = 0; i < 32; i++) Fill(i * 20, 36, 20, 54, new Color(1, 1, 1, 110 / 255f * (1 - i / 32f)));
            ShowBox(bannerBox, 59, 46, 156, 39, Dark, White);
            float x = 137 - (WidthOf(stageLabel) + WidthOf(stageNumber) + 6) / 2;
            ShowFrom(stageLabel, x, 65.5f);
            ShowFrom(stageNumber, x + WidthOf(stageLabel) + 6, 65.5f);
            ShowFrom(stageName, 236, 66);
        }

        /// <summary>
        /// The route along the bottom: the path, the streak reaching this talk's node, the islands, the
        /// ring on the node, the seal at the end, the talks' titles, the marker walking in from the node
        /// before (a second half hops in place), then the cursor over the node.
        /// </summary>
        void DrawRoute(float f)
        {
            float m = f - Wait;
            Put(path, 0, 0);
            float u = m < 0 && !second ? 0 : second ? 1 : Lerp(0, 1, Mathf.Pow(m / 17, 2));
            if (node > 1 || m >= 0 || second)
                Put("route_streak", Lerp(streakX[node - 1], streakX[node], u), StreakY, at: true, sx: Lerp(streakScale[node - 1], streakScale[node], u), sy: 1);
            Put(islands, 0, 0);
            if (second) DrawRing(f + 60);
            else if (m >= 24) DrawRing(m - 24);
            Put(islandsTop, 0, 0);
            float sf = f % 120, q = sf % 60 / 60;
            bool rise = sf < 60;
            Put("route_seal_aura", SealX, rise ? Lerp(734, 589, q) : Lerp(589, 520, q), at: true, sx: .971f,
                sy: rise ? Lerp(.164f, .67f, q) : Lerp(.66f, .14f, q), fade: .6f * (rise ? q : 1 - q));
            Put("route_seal", SealX, SealY - 9 * Triangle(f, 60), at: true);
            if (barrier) Show(barrierText, SealX, 661);
            for (int n = 0; n < titles.Count && n < titleX.Length; n++) Show(titles[n], titleX[n], TitleY);
            // A first half (or a whole talk) moves the marker in from the last node; a second half hops it in place.
            float x = second ? markerX[node] : markerX[node - 1], lift = 0, squash = 1;
            if (m >= 40)
            {
                float h = m - 40;
                if (!second) x = Lerp(markerX[node - 1], markerX[node], h / 28);
                if (h < 28) lift = (second ? SecondHalfHop : node == 1 ? 60 : 36) * Mathf.Sin(Mathf.PI * h / 28);
                else if (h < 34) squash = 1 - .048f * Triangle(h - 28, 6);
            }
            Put(marker, x, RouteY + 84 - lift, at: true, ay: 1, sx: 1, sy: squash);
            if (f < Wait + Move) return;
            float c = f - Wait - Move, fade = 1, y = CursorY;
            if (c < 5) { fade = .86f * c / 5; y = 513.4f - 3 * c / 5; }
            else if (c < 15) { fade = Lerp(.875f, 1, (c - 5) / 10); y = Lerp(510.4f, CursorY, (c - 5) / 10); }
            else fade = 1 - .41f * Triangle(c - 15, 90);
            Put("route_cursor", cursor[0] + cursor[1] * (node - 1), y, at: true, fade: fade);
        }

        /// <summary>
        /// The ring on the talk's node, r frames after it lights: its pulse, a pillar of light rising
        /// every 60 frames, and its sparkles.
        /// </summary>
        void DrawRing(float r)
        {
            float x = ringX[node - 1];
            float pulse = r < 12 ? 1 + .162f * Triangle(r, 24) : 1 + .087f * Triangle(r - 12, 60);
            float p = r % 60 / 60;
            bool up = p < .5f;
            Put("route_pillar", x, up ? Lerp(683, 570, p * 2) : Lerp(570, 527, p * 2 - 1), at: true, sx: 1,
                sy: up ? Lerp(.4f, 1, p * 2) : Lerp(1, .393f, p * 2 - 1), fade: up ? p * 2 : 2 - p * 2);
            Put("route_ring", x, RingY, at: true, s: pulse);
            float twinkle = Triangle(r, 60);
            foreach (var s in RingSparkles) Put("route_sparkle", x + s[0], RingY + s[1], at: true, s: s[2], fade: 1 - twinkle);
        }

        /// <summary>
        /// The talk window, fading in once the marker has arrived: the band, the floor, both casts, the
        /// line's bubble with its rows, on the last line the bond card, and the hint. A line that is a
        /// card shows the card instead.
        /// </summary>
        void DrawTalk(float f)
        {
            float fade = route == null ? 1 : Clamp01((f - Wait - Move) / Open);
            if (fade <= 0) return;
            Put("talk_band", 0, 0, fade: fade);
            if (phrase == 0) return;
            var line = said[phrase - 1];
            var rows = lines[phrase - 1];
            if (line["card"] != null)
            {
                DrawCard((string)line["card"], rows, f);
                DrawHint(f);
                return;
            }
            Put("talk_floor", 0, 0);
            DrawRight(f);
            target = over;
            DrawLeft(f);
            // A picture of the line's own (harpies swarming) bobs over the cast.
            if (line["fx"] != null) Put((string)line["fx"], 0, 8 * Mathf.Sin((f - phraseAt) * Mathf.PI / 30));
            float bdx = epilogue ? EpilogueBubbleDx : 0;
            if ((string)line["bubble"] is string name && bubbles[name] is JObject bubble)
            {
                Put((string)bubble["key"], ((float?)bubble["dx"] ?? 0) + bdx, (float?)bubble["dy"] ?? 0, mirror: (bool?)bubble["mirror"] ?? false);
                ShowRows(rows, (float)bubble["x"] + bdx, (float)bubble["y"], LineGap);
            }
            if (nextBond != null && Last)
            {
                float shown = Clamp01((f - phraseAt - NextAt) / NextFade);
                if (shown > 0)
                {
                    float w = WidthOf(nextBond) + 60;
                    ShowBox(nextBox, 640 - w / 2, 373 - 28, w, 56, new Color32(40, 40, 40, 255), White, shown * 200 / 255f);
                    Show(nextBond, 640, 373, 1, shown);
                }
            }
            DrawHint(f);
        }

        /// <summary>
        /// The right-hand cast shows only above the floor, on its half of the stage. A pose rises from
        /// behind the floor by its hop when it comes on, or floats; one in pieces ("blast": each
        /// piece's picture and its dx, dy a frame) flies apart.
        /// </summary>
        void DrawRight(float f)
        {
            if (rightPose == null || right[rightPose] is not JObject pose) return;
            target = castLayer;
            float af = f - rightAt, dx = epilogue ? EpilogueRightDx : 0;
            if (pose["blast"] is JArray pieces)
            {
                float t = Mathf.Min(af, 40);
                foreach (var piece in pieces)
                    Put((string)piece[0], (float)piece[1] * t, (float)piece[2] * t + .35f * t * t, fade: Clamp01(1 - (af - 20) / 20));
            }
            else
            {
                float hop = (float?)pose["hop"] ?? 0, bob = (float?)pose["float"] ?? 0;
                float dy = hop > 0 ? (af < 11 ? -hop * af / 11 : -hop * Mathf.Max(0, 1 - (af - 11) / 11)) : 0;
                if (bob > 0) dy = bob * Mathf.Sin(af * Mathf.PI / 60);
                Put((string)pose["key"], dx, dy, fade: castFade);
            }
            target = pictures;
        }

        /// <summary>The left-hand cast: a pose may hop, jump or shake as it comes on, stand moved by dx, or turned round.</summary>
        void DrawLeft(float f)
        {
            if (leftPose == null || left[leftPose] is not JObject pose) return;
            string motion = (string)pose["motion"];
            float df = f - leftAt, dx = (float?)pose["dx"] ?? 0, dy = 0, sy = 1;
            if (motion == "hop" || motion == "jump")
            {
                foreach (var r in motion == "hop" ? Hop : Jump)
                {
                    if (df > r[1]) continue;
                    float u = r[1] > r[0] ? (df - r[0]) / (r[1] - r[0]) : 1;
                    sy = Lerp(r[2], r[3], u); dy = Lerp(r[4], r[5], u);
                    break;
                }
            }
            else if (motion == "shake")
                for (int i = 1; i < Shake.Length; i++)
                {
                    float[] a = Shake[i - 1], b = Shake[i];
                    if (df > b[0]) continue;
                    float u = (df - a[0]) / Mathf.Max(1, b[0] - a[0]);
                    dx += Lerp(a[1], b[1], u); dy = Lerp(a[2], b[2], u);
                    break;
                }
            Put((string)pose["key"], dx, dy, ay: 1, sx: 1, sy: sy, mirror: (bool?)pose["mirror"] ?? false);
        }

        /// <summary>
        /// A line that is a card: "the_end" is its words alone, any other the ending's picture, panel and
        /// sparkles under its words.
        /// </summary>
        void DrawCard(string card, List<TextMeshProUGUI> rows, float f)
        {
            float fade = Clamp01((f - phraseAt) / 15);
            if (card == "the_end") { ShowRows(rows, 650, 270, 80, fade); return; }
            Put("ending_art", 0, 0, fade: fade);
            Put("ending_panel", 0, 0, fade: fade);
            for (int i = 0; i < endingSparkles.Count; i++)
            {
                float twinkle = Triangle(f + (i + 1) * 13, 50);
                Put("ending_sparkle", (float)endingSparkles[i][0] + 33, (float)endingSparkles[i][1] + 38, at: true, s: .6f + .6f * twinkle, fade: fade * twinkle);
            }
            ShowRows(rows, 654, 512, 46, fade);
        }

        /// <summary>Which drum goes on, top right: the rim for the next line, the face to end.</summary>
        void DrawHint(float f)
        {
            float fade = Clamp01((f - phraseAt - (Last ? 9 : 45)) / 15);
            if (fade <= 0 || !DrumHints) return;
            var text = Last ? hintEnd : hintNext;
            Put(Last ? StoryPack.FaceHint : StoryPack.RimHint, 0, 0, fade: fade);
            Show(text, 1157 - WidthOf(text) / 2, 70, 1, fade);
        }
    }
}

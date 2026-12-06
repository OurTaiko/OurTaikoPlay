using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Story
{
    // A talk: over the stage's backdrop the route with its five talks, the marker walking to this
    // one, then the talk window where Don (left) and Amitie or a guest (right) speak line by line in
    // speech bubbles. The rim goes to the next line, the face ends the last. chat.lua.
    internal sealed class StoryChat : StoryReveal
    {
        // Frames: the route waits, the marker moves to the talk's node, the window fades in and stays empty a moment.
        const float Wait = 60, Move = 75, Open = 26, Hush = 30, SkipWait = 30, ForcedSkip = 1200, LineGap = 40;
        // The "continued at bond level" card on a talk's last line.
        const float NextAt = 100, NextFade = 50;
        const float RouteY = 569, StreakY = 625.3f, RingY = 593.5f, TitleY = 660, TitleWidth = 172;
        const float CursorX = 205.7f, CursorStep = 180.4f, CursorY = 483.4f, SealX = 1108, SealY = 557, AmitieClip = 466, SecondHalfHop = 26;
        const float EpilogueBubbleDx = -85, EpilogueAmitieDx = -59;
        static readonly Color Ink = new Color32(32, 32, 32, 255), Dark = new Color32(30, 30, 30, 255);
        // Route nodes 0..5 (0: off the left edge): the marker's x, the streak's x and width.
        static readonly float[] MarkerX = { -165, 191.5f, 373.5f, 550.5f, 732.5f, 904.4f };
        static readonly float[] StreakX = { -418.5f, -228.5f, 6.5f, 174.5f, 238.5f, 284.5f };
        static readonly float[] StreakSx = { 1, 1, 1, 1, 1.246f, 1.627f };
        static readonly float[] RingX = { 198.4f, 380.4f, 561.4f, 738.4f, 919.4f }, TitleX = { 199.4f, 380.1f, 560.8f, 741.5f, 922.4f };
        static readonly float[][] RingSparkles = { new[] { 74.6f, -51.7f, .867f }, new[] { -48.4f, -94.7f, .867f }, new[] { 47.6f, -81.3f, .667f },
            new[] { -87.4f, -59.9f, .667f }, new[] { 15.6f, -65.7f, 1 } };
        static readonly float[][] EndingSparkles = { new[] { 807f, 257 }, new[] { 308f, 430 }, new[] { 930f, 436 }, new[] { 413f, 263 }, new[] { 145f, 115 } };

        // The right-hand cast (Amitie's place): a pose rises from behind the floor by Hop px when it comes on, or floats.
        static readonly Dictionary<string, (string Key, float Hop, float Float)> Amitie = new Dictionary<string, (string, float, float)>
        {
            ["bust"] = ("amitie_bust", 0, 0), ["bust_worried"] = ("amitie_bust_worried", 0, 0), ["mic"] = ("amitie_mic", 0, 0),
            ["smile"] = ("amitie_smile", 84, 0), ["worried"] = ("amitie_worried", 84, 0), ["joy"] = ("amitie_joy", 114, 0),
            ["think"] = ("amitie_think", 78, 0), ["spin"] = ("amitie_spin", 113, 0), ["sword"] = ("amitie_sword", 35, 0),
            ["lakis"] = ("lakis", 36, 0), ["katsu"] = ("katsu", 11, 0), ["katsu_caught"] = ("katsu_caught", 10, 0),
            ["scylla"] = ("scylla", 0, 18), ["dragon_shadow"] = ("dragon_shadow", 0, 6), ["phoenix"] = ("phoenix", 0, 10),
            ["phoenix_shadow"] = ("phoenix_shadow", 0, 10),
        };
        // katsu_blast's pieces fly apart: dx, dy a frame.
        static readonly float[][] Blast = { new[] { -6f, -9 }, new[] { 7f, -11 }, new[] { -9f, -3 }, new[] { 10f, -5 }, new[] { 2f, -13 } };
        // The left-hand cast (Don's place).
        static readonly Dictionary<string, (string Key, string Motion, float Dx, bool Mirror)> Don = new Dictionary<string, (string, string, float, bool)>
        {
            ["normal"] = ("don_normal", null, 0, false), ["hop"] = ("don_normal", "hop", 0, false), ["angry"] = ("don_angry", "shake", 0, false),
            ["cheer"] = ("don_cheer", "jump", 0, false), ["shock"] = ("don_shock", "shake", 0, false), ["katsu"] = ("katsu", null, -890, true),
        };
        // The words' centre per bubble; the `_r` ones are mirrored (the tail on Amitie's side) and moved.
        static readonly Dictionary<string, (string Key, bool Mirror, float Dx, float Dy, float X, float Y)> Bubbles
            = new Dictionary<string, (string, bool, float, float, float, float)>
        {
            ["don"] = ("bubble_don", false, 0, 0, 640, 272), ["don_r"] = ("bubble_don", true, 1, 0, 640, 272),
            ["amitie"] = ("bubble_amitie", false, 0, 0, 639, 272), ["shout"] = ("bubble_shout", false, 0, 0, 642, 252),
            ["shout_r"] = ("bubble_shout", true, 49, 16, 650, 270), ["shout_amitie"] = ("bubble_shout_amitie", false, 0, 0, 639, 270),
            ["cloud"] = ("bubble_cloud", false, 0, 0, 591, 265), ["cloud_r"] = ("bubble_cloud", true, 48, 9, 660, 272),
            ["cloud_big"] = ("bubble_cloud_big", false, 0, 0, 621, 251), ["cloud_big_r"] = ("bubble_cloud_big", true, 17, 21, 640, 272),
            ["think"] = ("bubble_think", false, 0, 0, 628, 272), ["spike"] = ("bubble_spike", false, 0, 0, 631, 272),
            ["spike_yellow"] = ("bubble_spike_yellow", false, 0, 0, 631, 272), ["cloud_yellow"] = ("bubble_cloud_yellow", false, 0, 0, 635, 272),
            ["wide"] = ("bubble_wide", false, 0, 0, 639, 272), ["wide_r"] = ("bubble_wide", true, 32, 0, 639, 272),
            ["burst"] = ("bubble_burst", false, 0, 0, 615, 272), ["burst_r"] = ("bubble_burst", true, 0, 0, 615, 272),
            ["burst_big"] = ("bubble_burst_big", false, 0, 0, 609, 264), ["burst_big_r"] = ("bubble_burst_big", true, 0, 0, 609, 264),
            ["arrow"] = ("bubble_arrow", false, 0, 0, 658, 272), ["arrow_r"] = ("bubble_arrow", true, -28, 0, 639, 272),
            ["box"] = ("bubble_box", false, 0, 0, 639, 272), ["box_r"] = ("bubble_box", true, 0, 0, 639, 272),
        };
        // Don's motions: from, to, y-scale from, to, y from, to (frames).
        static readonly float[][] DonHop =
        {
            new[] { 0f, 3, 1, .988f, 0, 2 }, new[] { 4f, 6, .992f, 1, 1.3f, 0 }, new[] { 7f, 16, 1, 1, -7.8f, -78 },
            new[] { 17f, 27, 1, 1, -70.9f, 0 }, new[] { 28f, 30, .996f, .988f, .65f, 2 }, new[] { 31f, 33, .992f, 1, 1.3f, 0 },
        };
        static readonly float[][] DonJump = { new[] { 0f, 9, 1, 1, 0, -95 }, new[] { 10f, 18, 1, 1, -85.5f, -9.5f } };
        // frame, x, y
        static readonly float[][] DonShake = { new[] { 0f, 0, 0 }, new[] { 4f, 10, -9 }, new[] { 5f, 5, -5 }, new[] { 9f, -16, 8 },
            new[] { 10f, -16, 4 }, new[] { 14f, -19, -13 }, new[] { 15f, -14, -9 }, new[] { 18f, 0, 0 } };

        readonly int stage, node;
        readonly bool epilogue, second, final, top, barrier;
        readonly string backdrop, path, marker;
        readonly JArray said;
        readonly BattleView.Layer castLayer, over;
        readonly List<TextMeshProUGUI> titles = new List<TextMeshProUGUI>();
        readonly List<List<TextMeshProUGUI>> lines = new List<List<TextMeshProUGUI>>();
        readonly TextMeshProUGUI pill, stageLabel, stageNumber, stageName, barrierText, hintNext, hintEnd, nextBond;
        readonly (Image, Image) bannerBox, nextBox;
        readonly bool[] routeSounded = new bool[3];
        // The line shown (0: none yet), and who wears which pose since when.
        int phrase;
        float phraseAt, amitieAt, donAt, castFade = 1;
        string amitie, don;
        bool nextPlayed;

        public override bool Ready => !Done && phrase > 0 && Frame - phraseAt >= SkipWait;
        bool Last => phrase == said.Count;
        float TalkAt => epilogue ? 0 : Wait + Move + Open;

        public StoryChat(RectTransform parent, StoryPack pack, string language, BattleSeries series)
            : base(parent, pack, language, series)
        {
            stage = (int?)scene["stage"] ?? 1;
            node = (int?)scene["node"] ?? 1;
            epilogue = (bool?)scene["epilogue"] ?? false;
            string half = (string)scene["half"];
            second = half == "second"; final = half == "final";
            said = (JArray)scene["lines"];
            backdrop = stage switch { 3 => "stage_rocky", 5 => "stage_seaside", 7 => "stage_volcano", 9 => "stage_lands_end", _ => "stage_plains" };
            path = stage == 9 ? "route_path_final" : "route_path";
            marker = stage == 9 ? "route_marker_final" : "route_marker";
            top = barrier = stage != 9;
            castLayer = AddLayer("Cast", new Rect(640, 0, 640, AmitieClip));
            over = AddLayer("Talk");
            bool latin = this.language != "ja" && this.language != "zh";

            if (!epilogue && pack.Script.Raw["nodeTitles"] is JArray names)
                foreach (var name in names) titles.Add(Fit(Pick(name), 18, TitleWidth, White));
            bannerBox = Badge();
            // The part pill ("Stage 5-1 First Half", "Epilogue"), or stages 1 and 3's banner.
            if (epilogue) pill = Words(Word("battle_story_epilogue"), 24, White);
            else if (final) pill = Words(Word("battle_story_final"), 24, White);
            else if (stage >= 5)
            {
                string part = half != null ? Word("battle_story_" + half + "_half") : "";
                pill = Words(Word("battle_story_stage") + " " + stage + "-" + node + (part != "" ? "  " + part : ""), 24, White);
            }
            else
            {
                stageLabel = Words(Word("battle_story_stage"), 18, White);
                stageNumber = Words(stage.ToString(), 30, White);
                stageName = Words(Word("battle_stage_" + stage), 28, new Color32(226, 255, 64, 255), new Color32(40, 110, 20, 255));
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

        static float Triangle(float f, float period) => 1 - Mathf.Abs(2 * (f % period) / period - 1);

        // Rows whose left edges line up, the widest centred on cx.
        static void ShowRows(List<TextMeshProUGUI> rows, float cx, float cy, float gap, float fade = 1)
        {
            float width = 0;
            foreach (var row in rows) width = Mathf.Max(width, WidthOf(row));
            float topY = cy - (rows.Count - 1) * gap / 2;
            for (int i = 0; i < rows.Count; i++) ShowFrom(rows[i], cx - width / 2, topY + i * gap, fade);
        }

        // show: the line said now; a pose's motion plays again when the pose changes.
        void Say(int n, float f)
        {
            var line = said[n - 1];
            string wasAmitie = amitie, wasDon = don;
            amitie = (string)line["amitie"] ?? amitie ?? "bust";
            don = (string)line["don"] ?? don ?? "normal";
            if (amitie != wasAmitie || (bool?)line["amitie_again"] == true) amitieAt = f;
            bool donSet = line["don"] != null && ((string)line["don"] != wasDon || (string)line["don"] == "hop");
            if (donSet || (bool?)line["don_again"] == true || wasDon == null) donAt = f;
            castFade = (float?)line["fade"] ?? (amitie == wasAmitie ? castFade : 1);
            phrase = n; phraseAt = f;
            Text = Pick(line["text"]);
            if (line["bgm"] != null) MusicNamed((string)line["bgm"]);
            if (line["se"] is JArray several) foreach (var name in several) Sound("se_" + (string)name);
            else if (line["se"] != null) Sound("se_" + (string)line["se"]);
        }

        void Next(float f)
        {
            if (phrase < said.Count) Say(phrase + 1, f);
            else Done = true;
        }

        // The rim: the next line.
        public override void Advance(int direction = 1)
        {
            if (Ready && !Last) Next(Frame);
        }

        // The face: the end, on the last line.
        public override void Decide()
        {
            if (Ready && Last) Next(Frame);
        }

        protected override void Draw(float f)
        {
            float m = f - Wait;
            if (!epilogue)
                for (int i = 0; i < 3; i++)
                    if (m >= (i == 0 ? 0 : i == 1 ? 24 : 40) && !routeSounded[i]) { routeSounded[i] = true; Sound("se_route" + (i + 1)); }
            if (phrase == 0 && f >= TalkAt + Hush) Say(1, f);
            if (phrase > 0 && f - phraseAt >= ForcedSkip) Next(f);
            if (Done) return;
            if (nextBond != null && Last && !nextPlayed && f - phraseAt >= NextAt) { nextPlayed = true; Sound("se_nextlevel"); }

            Backdrop(backdrop);
            DrawBanner();
            if (!epilogue) DrawRoute(f);
            DrawTalk(f);
        }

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

        void DrawRoute(float f)
        {
            float m = f - Wait;
            Put(path, 0, 0);
            float u = m < 0 && !second ? 0 : second ? 1 : Lerp(0, 1, Mathf.Pow(m / 17, 2));
            if (node > 1 || m >= 0 || second)
                Put("route_streak", Lerp(StreakX[node - 1], StreakX[node], u), StreakY, at: true, sx: Lerp(StreakSx[node - 1], StreakSx[node], u), sy: 1);
            Put("route_islands_" + stage, 0, 0);
            if (second) DrawRing(f + 60);
            else if (m >= 24) DrawRing(m - 24);
            if (top) Put("route_islands_top_" + stage, 0, 0);
            float sf = f % 120, q = sf % 60 / 60;
            bool rise = sf < 60;
            Put("route_seal_aura", SealX, rise ? Lerp(734, 589, q) : Lerp(589, 520, q), at: true, sx: .971f,
                sy: rise ? Lerp(.164f, .67f, q) : Lerp(.66f, .14f, q), fade: .6f * (rise ? q : 1 - q));
            Put("route_seal", SealX, SealY - 9 * Triangle(f, 60), at: true);
            if (barrier) Show(barrierText, SealX, 661);
            for (int n = 0; n < titles.Count && n < 5; n++) Show(titles[n], TitleX[n], TitleY);
            // A first half (or a whole talk) moves the marker in from the last node; a second half hops it in place.
            float x = second ? MarkerX[node] : MarkerX[node - 1], lift = 0, squash = 1;
            if (m >= 40)
            {
                float h = m - 40;
                if (!second) x = Lerp(MarkerX[node - 1], MarkerX[node], h / 28);
                if (h < 28) lift = (second ? SecondHalfHop : node == 1 ? 60 : 36) * Mathf.Sin(Mathf.PI * h / 28);
                else if (h < 34) squash = 1 - .048f * Triangle(h - 28, 6);
            }
            Put(marker, x, RouteY + 84 - lift, at: true, ay: 1, sx: 1, sy: squash);
            if (f < Wait + Move) return;
            float c = f - Wait - Move, fade = 1, y = CursorY;
            if (c < 5) { fade = .86f * c / 5; y = 513.4f - 3 * c / 5; }
            else if (c < 15) { fade = Lerp(.875f, 1, (c - 5) / 10); y = Lerp(510.4f, CursorY, (c - 5) / 10); }
            else fade = 1 - .41f * Triangle(c - 15, 90);
            Put("route_cursor", CursorX + CursorStep * (node - 1), y, at: true, fade: fade);
        }

        void DrawRing(float r)
        {
            float x = RingX[node - 1];
            float pulse = r < 12 ? 1 + .162f * Triangle(r, 24) : 1 + .087f * Triangle(r - 12, 60);
            float p = r % 60 / 60;
            bool up = p < .5f;
            Put("route_pillar", x, up ? Lerp(683, 570, p * 2) : Lerp(570, 527, p * 2 - 1), at: true, sx: 1,
                sy: up ? Lerp(.4f, 1, p * 2) : Lerp(1, .393f, p * 2 - 1), fade: up ? p * 2 : 2 - p * 2);
            Put("route_ring", x, RingY, at: true, s: pulse);
            float twinkle = Triangle(r, 60);
            foreach (var s in RingSparkles) Put("route_sparkle", x + s[0], RingY + s[1], at: true, s: s[2], fade: 1 - twinkle);
        }

        void DrawTalk(float f)
        {
            float fade = epilogue ? 1 : Clamp01((f - Wait - Move) / Open);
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
            if ((string)line["fx"] == "harpies") Put("harpies", 0, 8 * Mathf.Sin((f - phraseAt) * Mathf.PI / 30));
            if (!Bubbles.TryGetValue((string)line["bubble"] ?? "don", out var bubble) && (string)line["bubble"] != "none") bubble = Bubbles["don"];
            float bdx = epilogue ? EpilogueBubbleDx : 0;
            if (bubble.Key != null)
            {
                Put(bubble.Key, bubble.Dx + bdx, bubble.Dy, mirror: bubble.Mirror);
                ShowRows(rows, bubble.X + bdx, bubble.Y, LineGap);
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

        // The right-hand cast shows only above the floor, on its half of the stage.
        void DrawRight(float f)
        {
            target = castLayer;
            float af = f - amitieAt, dx = epilogue ? EpilogueAmitieDx : 0;
            if (amitie == "katsu_blast")
            {
                float t = Mathf.Min(af, 40);
                for (int i = 0; i < Blast.Length; i++)
                    Put("katsu_blast_" + (i + 1), Blast[i][0] * t, Blast[i][1] * t + .35f * t * t, fade: Clamp01(1 - (af - 20) / 20));
            }
            else if (amitie != null && Amitie.TryGetValue(amitie, out var pose))
            {
                float dy = pose.Hop > 0 ? (af < 11 ? -pose.Hop * af / 11 : -pose.Hop * Mathf.Max(0, 1 - (af - 11) / 11)) : 0;
                if (pose.Float > 0) dy = pose.Float * Mathf.Sin(af * Mathf.PI / 60);
                Put(pose.Key, dx, dy, fade: castFade);
            }
            target = pictures;
        }

        void DrawLeft(float f)
        {
            if (don == null || !Don.TryGetValue(don, out var pose)) return;
            float df = f - donAt, dx = pose.Dx, dy = 0, sy = 1;
            if (pose.Motion == "hop" || pose.Motion == "jump")
            {
                foreach (var r in pose.Motion == "hop" ? DonHop : DonJump)
                {
                    if (df > r[1]) continue;
                    float u = r[1] > r[0] ? (df - r[0]) / (r[1] - r[0]) : 1;
                    sy = Lerp(r[2], r[3], u); dy = Lerp(r[4], r[5], u);
                    break;
                }
            }
            else if (pose.Motion == "shake")
                for (int i = 1; i < DonShake.Length; i++)
                {
                    float[] a = DonShake[i - 1], b = DonShake[i];
                    if (df > b[0]) continue;
                    float u = (df - a[0]) / Mathf.Max(1, b[0] - a[0]);
                    dx += Lerp(a[1], b[1], u); dy = Lerp(a[2], b[2], u);
                    break;
                }
            Put(pose.Key, dx, dy, ay: 1, sx: 1, sy: sy, mirror: pose.Mirror);
        }

        void DrawCard(string card, List<TextMeshProUGUI> rows, float f)
        {
            float fade = Clamp01((f - phraseAt) / 15);
            if (card == "the_end") { ShowRows(rows, 650, 270, 80, fade); return; }
            Put("ending_art", 0, 0, fade: fade);
            Put("ending_panel", 0, 0, fade: fade);
            for (int i = 0; i < EndingSparkles.Length; i++)
            {
                float twinkle = Triangle(f + (i + 1) * 13, 50);
                Put("ending_sparkle", EndingSparkles[i][0] + 33, EndingSparkles[i][1] + 38, at: true, s: .6f + .6f * twinkle, fade: fade * twinkle);
            }
            ShowRows(rows, 654, 512, 46, fade);
        }

        // Which drum goes on, top right: the rim for the next line, the face to end.
        void DrawHint(float f)
        {
            float fade = Clamp01((f - phraseAt - (Last ? 9 : 45)) / 15);
            if (fade <= 0) return;
            var text = Last ? hintEnd : hintNext;
            Put(Last ? "hint_face" : "hint_rim", 0, 0, fade: fade);
            Show(text, 1157 - WidthOf(text) / 2, 70, 1, fade);
        }
    }
}

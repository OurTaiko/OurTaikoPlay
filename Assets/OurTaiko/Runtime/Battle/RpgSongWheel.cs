using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Item = OurTaiko.SongSelectManager.WheelItem;
using Kind = OurTaiko.SongSelectManager.ItemKind;
using State = OurTaiko.SongSelectManager.State;

namespace OurTaiko.Battle
{
    /// <summary>PyTaikoGreen's horizontal Navigator and yellow-box difficulty layout.</summary>
    internal sealed class RpgSongWheel : System.IDisposable
    {
        static readonly Difficulty[] Courses = { Difficulty.Easy, Difficulty.Normal, Difficulty.Hard, Difficulty.Oni };
        static readonly string[] CourseKeys = { "easy", "normal", "hard", "oni", "ura" };
        readonly SongSelectManager manager;
        readonly Material[] categoryMaterials = new Material[9];
        /// <summary>A category title's outline in its genre's colour, one per UI face it has been drawn in.</summary>
        readonly Dictionary<(Material, int), Material> titleMaterials = new Dictionary<(Material, int), Material>();
        static readonly Color32[] TitleColors =
        {
            new(101,0,82,255), new(0,77,104,255), new(156,64,2,255),
            new(79,40,134,255), new(148,24,0,255), new(134,88,0,255),
            new(60,104,0,255), new(153,4,46,255), new(84,101,126,255),
        };
        static readonly Color32[] CategoryColors =
        {
            new(142,212,30,255), new(32,160,186,255), new(255,152,0,255),
            new(156,117,189,255), new(255,90,19,255), new(209,162,19,255),
            new(142,212,30,255), new(255,82,134,255), new(222,235,245,255),
        };
        readonly BattleView.Art art, battleArt;
        readonly BattleView.Layer wheel;
        readonly BattleView.Art guide;
        readonly string guideText;
        readonly Newtonsoft.Json.Linq.JObject difficultyNames;
        readonly TextMeshProUGUI[] labels = new TextMeshProUGUI[100];
        readonly Image[] taps = new Image[13];
        readonly WheelSwipe swipe;
        /// <summary>The Oni／Ura switch on the yellow box's lower-right corner: the Oni tower's drum fills the space under it.</summary>
        readonly UraSwitchButton uraSwitch;
        float uraSwitchOpacity; // 0 while hidden
        readonly RpgSkillPicker skills;
        readonly RpgSupportPicker support;
        readonly string side, lang;
        int labelCount, tapCount, previousFocus = -1, previousCount;
        float drawTime;
        float moveAt, moveDuration, expansion = 150, phaseAt, contentFade, labelOpacity = 1;
        Item previousItem;
        readonly System.Collections.Generic.Dictionary<Item, float> positions = new();
        System.Collections.Generic.Dictionary<Item, float> fromPositions = new();
        State previousPhase;
        public bool Moving { get; private set; }

        public RpgSongWheel(RectTransform viewport, SongSelectManager manager, Side seat)
        {
            this.manager = manager;
            var series = BattleProgress.For(seat).Series;
            art = new BattleView.Art(series, "wheel");
            battleArt = new BattleView.Art(series, "select");
            guide = new BattleView.Art(series, "guide");
            difficultyNames = Newtonsoft.Json.Linq.JObject.Parse(series.Load<TextAsset>("wheel/labels").text);
            for (int i = 0; i < categoryMaterials.Length; i++)
            {
                categoryMaterials[i] = new Material(Resources.Load<Shader>("RpgFolder"));
                categoryMaterials[i].SetVector("_Target", (Vector4)(Color)CategoryColors[i]);
            }
            var translations = Newtonsoft.Json.Linq.JObject.Parse(series.Load<TextAsset>("guide/labels").text);
            guideText = (string)translations[L10n.Language == "zh-Hans" ? "zh" : L10n.Language] ?? (string)translations["en"];
            side = seat.Index() == 1 ? "2p" : "1p";
            lang = L10n.Language == "ja" ? "ja" : "en";
            wheel = new BattleView.Layer(viewport, "RPG Song Wheel");
            var catcher = HitArea("Wheel Input", wheel.Root, 0, 35, 1280, 540);
            swipe = catcher.gameObject.AddComponent<WheelSwipe>();
            swipe.horizontal = true;
            swipe.pitch = 150;
            swipe.CanSwipe = () => manager.Phase == State.Browsing && manager.AcceptsInput();
            // Board click targets and the drag surface share a parent so drags bubble up.
            var input = SkinUi.Rect("RPG Wheel Hit Areas", catcher.transform, 1280, 720);
            input.TopLeft(0, -35);
            for (int i = 0; i < taps.Length; i++) taps[i] = HitArea("Select", input, 0, 0, 0, 0);
            for (int i = 0; i < labels.Length; i++) labels[i] = SkinUi.Text("Wheel Label", wheel.Root, 20);
            // Its own layer above the wheel's artwork and input, below the support and skill pickers.
            var buttons = SkinUi.Rect("RPG Ura Switch", viewport, 1280, 720);
            buttons.pivot = new Vector2(0, 1);
            buttons.TopLeft(0, 0);
            buttons.localScale = Vector3.one * 1.5f;
            uraSwitch = new UraSwitchButton(buttons, 140, 42, manager.SwitchUra);
            uraSwitch.Root.Center(965, 557);
            support = new RpgSupportPicker(viewport, manager, seat, series);
            skills = new RpgSkillPicker(viewport, seat);
        }

        public void Dispose()
        {
            foreach (var material in categoryMaterials) Object.Destroy(material);
            foreach (var material in titleMaterials.Values) Object.Destroy(material);
        }

        static int Genre(Item item) => item.Genre >= 0 && item.Genre < CategoryColors.Length ? item.Genre : 0;
        Material Category(Item item) => categoryMaterials[Genre(item)];

        public void OpenSkills() => skills.Open();
        /// <summary>Whether the support levels or the move picker is open and took the frame's input.</summary>
        public bool HandleSkillInput() => support.HandleInput() || skills.HandleInput();

        /// <summary>An unseen image that takes presses.</summary>
        static Image HitArea(string name, Transform parent, float x, float y, float w, float h)
        {
            var image = SkinUi.Image(name, parent, null, w, h);
            image.rectTransform.TopLeft(x, y);
            image.color = Color.clear;
            image.raycastTarget = true;
            image.gameObject.AddComponent<PointerRelay>();
            return image;
        }

        /// <summary>
        /// One frame at `time` (seconds): takes the swipe, follows the focus when it moves, then draws the
        /// boards while browsing or the wide yellow box while a course is chosen, the guide under them and
        /// the two pickers.
        /// </summary>
        public void Draw(float time)
        {
            drawTime = time;
            bool browsing = manager.Phase == State.Browsing;
            if (previousPhase != manager.Phase)
            {
                if (previousPhase == State.Browsing || browsing) phaseAt = time;
                previousPhase = manager.Phase;
                if (browsing) { moveAt = time; moveDuration = 0; }
            }
            bool modal = manager.IsOptionPanelOpen || manager.SearchDialogOpen || skills.IsOpen || support.IsChoosing;
            swipe.Tick();
            int steps = Mathf.RoundToInt((float)swipe.Momentum.Offset);
            if (steps != 0 && browsing && !modal)
            {
                swipe.Momentum.Shift(steps);
                manager.Scroll(steps);
            }
            if (previousItem != manager.FocusedItem || previousFocus != manager.Focused || previousCount != manager.BoardCount)
            {
                bool sameList = previousItem != null && previousCount == manager.BoardCount;
                fromPositions = sameList ? new System.Collections.Generic.Dictionary<Item, float>(positions) : new();
                positions.Clear();
                moveDuration = sameList ? .166f : 0;
                previousItem = manager.FocusedItem;
                previousCount = manager.BoardCount;
                previousFocus = manager.Focused;
                moveAt = time;
            }
            float age = time - moveAt;
            Moving = browsing && (age < moveDuration || swipe.Momentum.Active);
            float slide = -100 * (float)swipe.Momentum.Offset;
            // BaseBox starts the folder expansion immediately, but open_fade only after
            // movement finishes. The shared yellow-box timeline also starts at that point.
            expansion = 150 * Mathf.Clamp01((age - .133f) / .233f);
            contentFade = Mathf.Clamp01((age - moveDuration - .133f) / .200f);
            wheel.Opacity = labelOpacity = 1;
            labelCount = tapCount = 0;
            uraSwitchOpacity = 0;
            wheel.Begin();
            Item focused = manager.FocusedItem;
            if (focused != null)
            {
                if (browsing) Browse(focused, slide, modal);
                else Choose(focused, modal);
            }
            wheel.Opacity = labelOpacity = 1;
            wheel.Put(battleArt, "footer", 0, 568, center: false);
            wheel.Put(guide, "background", 396, 575, center: false);
            wheel.Put(guide, "drum_face", 456, 571, center: false);
            wheel.Put(guide, "drum_face", 670, 571, center: false);
            float pulse = .5f + .5f * Mathf.Sin(time * 5);
            wheel.Put(guide, "drum_kat", 460, 571, center: false, opacity: pulse);
            wheel.Put(guide, "drum_kat", 484, 571, center: false, mirror: true, opacity: pulse);
            wheel.Put(guide, "drum_don", 670, 571, center: false, opacity: pulse);
            wheel.Put(guide, "blue_arrow", 445, 587, center: false);
            wheel.Put(guide, "blue_arrow", 499, 587, center: false, mirror: true);
            Label(guideText, 660, 597, 26, 350);
            wheel.Put(art, (browsing ? "song_select_" : "difficulty_select_") + lang);
            wheel.End();
            for (int i = labelCount; i < labels.Length; i++) labels[i].enabled = false;
            for (int i = tapCount; i < taps.Length; i++) taps[i].raycastTarget = false;
            uraSwitch.Show(uraSwitchOpacity > 0, manager.Cursor?.IsUra == true, uraSwitchOpacity);
            swipe.GetComponent<Image>().raycastTarget = browsing && !modal;
            // Input sits above artwork and underneath the option/search modals.
            swipe.transform.SetAsLastSibling();
            for (int i = 0; i < labelCount; i++) labels[i].rectTransform.SetAsLastSibling();
            support.Draw();
            skills.Draw();
        }

        string Title(Item item) => item.Kind switch
        {
            Kind.Song => item.Info.Title,
            Kind.Folder => manager.Folders[item.Folder].Title,
            Kind.Search => manager.SearchFolderTitle,
            _ => SongSelectManager.BackLabel,
        };

        /// <summary>
        /// The wheel while browsing: up to five closed boards either side, and the focused one, which opens
        /// once the move has ended (a folder's cover, else the yellow box with a song's courses).
        /// </summary>
        void Browse(Item focused, float shift, bool modal)
        {
            int count = manager.BoardCount;
            // Only visit the neighbouring slots the 1280-wide stage can display.
            int left = Mathf.Min(5, (count - 1) / 2);
            int right = Mathf.Min(5, count / 2);
            for (int offset = -left; offset <= right; offset++)
            {
                if (offset == 0) continue;
                Item item = manager.Items[(count + manager.Focused + offset) % count];
                Closed(item, Position(item, offset) + shift, modal);
            }

            float focusX = Position(focused, 0) + shift;
            float age = drawTime - moveAt;
            if (age < moveDuration)
            {
                Closed(focused, focusX, modal);
                return;
            }

            float songOpen = Mathf.Clamp01((age - moveDuration - .13333f) / .08333f);
            float leftEdge = focused.Kind == Kind.Folder ? focusX - expansion : Mathf.Lerp(595, 443, songOpen);
            float rightEdge = focused.Kind == Kind.Folder ? focusX + 96 + expansion : Mathf.Lerp(690, 835, songOpen);
            Shadow(leftEdge, rightEdge - leftEdge - 96);
            if (focused.Kind == Kind.Folder)
            {
                const int texture = 0;
                var material = Category(focused);
                if (expansion >= 100)
                {
                wheel.Put(art, "folder_top_edge_" + texture, 483, 189 - expansion, center: false, mirror: true, material: material);
                wheel.Put(art, "folder_top_" + texture, 530, 189 - expansion, center: false, scaleX: 28.625f, material: material);
                wheel.Put(art, "folder_top_edge_" + texture, 751, 189 - expansion, center: false, material: material);
                }
                wheel.Put(art, "folder_texture_left_" + texture, leftEdge, 95, center: false, material: material);
                wheel.Put(art, "folder_texture_" + texture, leftEdge + 32, 95, center: false, scaleX: (rightEdge - leftEdge - 64) / 8, material: material);
                wheel.Put(art, "folder_texture_right_" + texture, rightEdge - 32, 95, center: false, material: material);
                labelOpacity = contentFade;
                if (expansion > 100) Label(Title(focused), 642, 219 - expansion, 38, 300);
                labelOpacity = 1;
            }
            else
            {
                Box(leftEdge, 96, rightEdge, 571);
                if (focused.Kind == Kind.Song)
                {
                    // The title travels with the right edge while the details fade in.
                    SongTitle(focused, rightEdge, 96);
                }
            }
            wheel.Opacity = labelOpacity = contentFade;
            if (focused.Kind == Kind.Song)
            {
                for (int i = 0; i < Courses.Length; i++)
                {
                    var course = focused.Info.Course(Courses[i]);
                    float dx = i * 60;
                    wheel.Put(art, "difficulty_bar_" + i, dx: dx);
                    if (course == null) wheel.Put(art, "difficulty_bar_shadow_" + i, dx: dx, opacity: .25f);
                    else
                    {
                        wheel.Put(art, "s_crown_outline", dx: dx, opacity: .25f);
                        DrawCrown(SongScores.Get(focused.Song, Courses[i])?.crown ?? Crown.None, true, dx, 0);
                        for (int star = 0; star < Mathf.Min(course.Level, 10); star++)
                            wheel.Put(art, "star", dx: dx, dy: -17 * star);
                    }
                    if (course?.IsBranching == true && (int)drawTime % 2 == 0)
                    {
                        wheel.Put(art, "branch_indicator_bg", dx: dx);
                        wheel.Put(art, "branch_indicator", dx: dx);
                    }
                    DifficultyLabel(Courses[i], 494 + dx, 256, 26, 96);
                }
            }
            else if (focused.Kind == Kind.Folder)
            {
                var folder = manager.Folders[focused.Folder];
                wheel.Put(art, "folder_graphic_" + Genre(focused));
                wheel.Put(art, "song_count_back", opacity: .5f);
                Label(string.Format(L10n.Get("Menu", "select.folderSongs"), folder.SongCount, "").Trim(), 560, 145, 35, 184);
            }
            else if (focused.Kind == Kind.Back) wheel.Put(art, "back_icon_highlight", 640, 327, scale: 2);

            wheel.Put(art, "arrow", 412, 290, center: false);
            wheel.Put(art, "arrow", 776, 290, center: false, mirror: true, dx: 54);
            if (!modal) Tap(443, 96, 392, 475, () => manager.SelectItem(focused));
        }

        /// <summary>
        /// Where the board `offset` places from the focus stands, on its way from where it stood before the
        /// focus moved; those beside the focus keep 150 clear of it.
        /// </summary>
        float Position(Item item, int offset)
        {
            float target = 594 + offset * 100 + Mathf.Sign(offset) * (offset == 0 ? 0 : 150);
            if (!fromPositions.TryGetValue(item, out float from) || Mathf.Abs(from - target) >= 1280) from = target;
            float value = Mathf.Lerp(from, target, moveDuration <= 0 ? 1 : (drawTime - moveAt) / moveDuration);
            positions[item] = value;
            return value;
        }

        /// <summary>
        /// A closed board at `x` in its genre's colour: its title down it, and for a song the crown of the
        /// hardest course it has a record on.
        /// </summary>
        void Closed(Item item, float x, bool modal)
        {
            Shadow(x, 0);
            int frame = 0;
            var material = Category(item);
            wheel.Put(art, "folder_texture_left_" + frame, x, 95, center: false, material: material);
            wheel.Put(art, "folder_texture_" + frame, x + 32, 95, center: false, scaleX: 4, material: material);
            wheel.Put(art, "folder_texture_right_" + frame, x + 64, 95, center: false, material: material);
            if (item.Kind == Kind.Folder) wheel.Put(art, "folder_clip_" + frame, x + 4, 89, center: false, material: material);
            if (item.Kind == Kind.Back) wheel.Put(art, "back_icon", x + 23, 129, center: false);
            CategoryTitle(item, x + 47, item.Kind == Kind.Back ? 195 : 129);
            if (item.Song != null)
                for (int d = 4; d >= 0; d--)
                    if (SongScores.Get(item.Song, (Difficulty)d) is { } record)
                    {
                        DrawCrown(record.crown, false, x, 0, d);
                        break;
                    }
            if (!modal) Tap(x, 95, 96, 480, () => manager.SelectItem(item));
        }

        void DrawCrown(Crown crown, bool small, float dx, float dy, int frame = 0)
        {
            string suffix = (int)crown switch { 1 => "clear", 2 => "fc", 3 => "dfc", _ => null };
            if (suffix != null) wheel.Put(art, (small ? "s_crown_" : "crown_") + suffix, dx: dx, dy: dy, frame: frame);
        }

        /// <summary>A song's title and subtitle down the yellow box, placed from the box's right edge and top.</summary>
        void SongTitle(Item item, float right, float top)
        {
            Label(Title(item), right - 60, top + 33 + 417 * .5f, 40, 417, vertical: true);
            labels[labelCount - 1].alignment = TextAlignmentOptions.Top;
            if (!string.IsNullOrEmpty(item.Info.Subtitle))
            {
                Label(item.Info.Subtitle, right - 107, top + 449 - 410 * .5f, 30, 410, vertical: true);
                labels[labelCount - 1].alignment = TextAlignmentOptions.Bottom;
            }
        }

        /// <summary>A closed board's title, outlined in its genre's colour.</summary>
        void CategoryTitle(Item item, float x, float top)
        {
            Label(Title(item), x, top + 417 * .5f, 40, 417, vertical: true);
            var label = labels[labelCount - 1];
            label.alignment = TextAlignmentOptions.Top;
            var face = UiFonts.FaceFor(label.text);
            int genre = Genre(item);
            if (!titleMaterials.TryGetValue((face.outline, genre), out var material))
            {
                material = new Material(face.outline);
                material.SetColor(ShaderUtilities.ID_OutlineColor, TitleColors[genre]);
                titleMaterials.Add((face.outline, genre), material);
            }
            label.font = face.font;
            label.fontSharedMaterial = material;
            label.UpdateMeshPadding();
        }

        /// <summary>A board's shadow, to its right and below; `extra` is how much wider than a closed board it is.</summary>
        void Shadow(float x, float extra)
        {
            wheel.Put(art, "shadow_bottom_left", x + 10, 546, center: false);
            wheel.Put(art, "shadow_bottom", x + 42, 546, center: false, scaleX: (28 + extra) / 8);
            wheel.Put(art, "shadow_bottom_right", x + 70 + extra, 546, center: false);
            wheel.Put(art, "shadow_right", x + 70 + extra, 132, center: false, scaleY: 414f / 8);
            wheel.Put(art, "shadow_top_right", x + 70 + extra, 100, center: false);
        }

        /// <summary>
        /// The yellow box widening for the choice of a course: back, options and the moves' box, the four
        /// towers (the last 裏 when switched to) with their stars and crowns, and the player's cursor.
        /// </summary>
        void Choose(Item focused, bool modal)
        {
            if (focused.Info == null || manager.Cursor == null) return;
            float age = drawTime - phaseAt;
            Box(Mathf.Lerp(443, 230, age / .25f), Mathf.Lerp(96, 34, (age - .25f) / .25f),
                Mathf.Lerp(835, 1046, age / .25f), 571);
            SongTitle(focused, Mathf.Lerp(835, 1046, age / .25f), Mathf.Lerp(96, 34, (age - .25f) / .25f));
            wheel.Opacity = labelOpacity = Mathf.Clamp01((age - .5f) / .2f);
            wheel.Put(art, "back_" + lang);
            wheel.Put(art, "option_" + lang);
            wheel.Put(battleArt, "skill_box");
            bool active = manager.Phase == State.CourseSelect && !modal;
            if (active && manager.HasUraSwitch) uraSwitchOpacity = labelOpacity;
            if (active)
            {
                Tap(243, 110, 70, 320, () => manager.SelectCourse(Difficulty.Back));
                Tap(313, 110, 70, 320, () => manager.SelectCourse(Difficulty.Modifier));
                Tap(383, 110, 70, 320, () => manager.SelectCourse(Difficulty.Neiro));
            }
            for (int i = 0; i < Courses.Length; i++)
            {
                Difficulty target = i == 3 && manager.Cursor.IsUra ? Difficulty.Ura : Courses[i];
                var course = focused.Info.Course(target);
                float dx = i * 115;
                wheel.Put(art, "diff_tower_" + (int)target, dx: dx);
                if (course == null) wheel.Put(art, "diff_tower_shadow_" + i, dx: dx, opacity: .25f);
                else
                    for (int star = 0; star < Mathf.Min(course.Level, 10); star++)
                        wheel.Put(art, "star_ura", dx: dx, dy: -20 * star);
                if (course != null)
                {
                    wheel.Put(art, "s_crown_outline", dx: dx + 8, dy: -120, opacity: .25f);
                    DrawCrown(SongScores.Get(focused.Song, target)?.crown ?? Crown.None, true, dx + 8, -120);
                }
                if (target == Difficulty.Ura) wheel.Put(art, "ura_oni_plate");
                if (course?.IsBranching == true && (int)drawTime % 2 == 0)
                    wheel.Put(art, target == Difficulty.Ura ? "branch_indicator_ura" : "branch_indicator_diff", dx: dx);
                DifficultyLabel(target, 501.5f + dx, 158, 53, 152);
                if (active && course != null)
                    Tap(450 + dx, 132, 104, 400, () => manager.SelectCourse(target));
            }
            Difficulty selected = manager.Cursor.Selected;
            if (selected >= Difficulty.Easy)
            {
                float dx = Mathf.Min((int)selected, 3) * 115;
                wheel.Put(art, side + "_outline", dx: dx);
                wheel.Put(art, side + "_balloon", dx: dx);
            }
            else wheel.Put(art, side + "_outline_back", dx: selected == Difficulty.Neiro ? 140 : selected == Difficulty.Modifier ? 70 : 0);
        }

        /// <summary>
        /// A course's name written downwards. Fit the whole set to the same size, then place upright
        /// glyphs at a fixed advance. The tower's label box starts below the difficulty icon (YataiDON
        /// box_song.lua).
        /// </summary>
        void DifficultyLabel(Difficulty difficulty, float x, float top, float width, float height)
        {
            int longest = 1;
            for (int i = 0; i < CourseKeys.Length; i++)
                longest = Mathf.Max(longest, new System.Globalization.StringInfo(CourseName((Difficulty)i)).LengthInTextElements);
            float size = Mathf.Floor(Mathf.Min(width - 4, (height - 4) / (1 + (longest - 1) * .9f)) + (width > 30 ? 5 : 7));
            var face = UiFonts.Default.faceInfo;
            float baseline = top + 2 + face.ascentLine * size / face.pointSize * face.scale;
            var characters = System.Globalization.StringInfo.GetTextElementEnumerator(CourseName(difficulty));
            int index = 0;
            while (characters.MoveNext())
            {
                Label(characters.GetTextElement(), x, baseline + index * size * .9f,
                    size, width, ink: difficulty != Difficulty.Ura);
                // Preserve the font's baseline and bearings. Centring each glyph independently
                // makes lowercase letters and dotted i jump within the vertical text.
                labels[labelCount - 1].alignment = TextAlignmentOptions.Baseline;
                index++;
            }
        }

        string CourseName(Difficulty difficulty)
        {
            var names = difficultyNames["diff_tower_" + CourseKeys[(int)difficulty]];
            return (string)names[L10n.Language == "zh-Hans" ? "zh" : L10n.Language] ?? (string)names["en"];
        }

        /// <summary>The yellow box from (x, y) to (right, bottom): corners, and edges and a centre stretched from 8-pixel tiles.</summary>
        void Box(float x, float y, float right, float bottom)
        {
            const float edge = 32, tile = 8;
            float w = (right - x - edge * 2) / tile;
            float h = (bottom - y - edge * 2) / tile;
            wheel.Put(art, "yellow_box_center", x + edge, y + edge, center: false, scaleX: w, scaleY: h);
            wheel.Put(art, "yellow_box_top", x + edge, y, center: false, scaleX: w);
            wheel.Put(art, "yellow_box_bottom", x + edge, bottom - edge, center: false, scaleX: w);
            wheel.Put(art, "yellow_box_left", x, y + edge, center: false, scaleY: h);
            wheel.Put(art, "yellow_box_right", right - edge, y + edge, center: false, scaleY: h);
            wheel.Put(art, "yellow_box_top_left", x, y, center: false);
            wheel.Put(art, "yellow_box_top_right", right - edge, y, center: false);
            wheel.Put(art, "yellow_box_bottom_left", x, bottom - edge, center: false);
            wheel.Put(art, "yellow_box_bottom_right", right - edge, bottom - edge, center: false);
        }

        /// <summary>
        /// The next of the frame's labels, centred on (x, y): squeezed to `maxWidth`, or with `vertical`
        /// one character to a line and pressed into a height of `maxWidth`.
        /// </summary>
        void Label(string value, float x, float y, float size, float maxWidth, bool vertical = false, bool ink = false)
        {
            if (vertical)
            {
                var characters = new System.Collections.Generic.List<string>();
                var iterator = System.Globalization.StringInfo.GetTextElementEnumerator(value);
                while (iterator.MoveNext()) characters.Add(iterator.GetTextElement());
                // YataiDON BaseBox lowers the base font only for names of 30+ codepoints.
                // Fitting the resulting texture to the board must not reduce glyph widths.
                int codepoints = 0;
                foreach (char ch in value) if (!char.IsLowSurrogate(ch)) codepoints++;
                if (codepoints >= 30) size -= 10;
                value = "<line-height=" + size.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ">" + string.Join("\n", characters);
            }
            var label = labels[labelCount++];
            var rect = label.rectTransform;
            label.alignment = TextAlignmentOptions.Center;
            label.UseUiFont();
            if (label.color != (ink ? Color.black : Color.white))
            {
                label.color = ink ? Color.black : Color.white;
                label.UseUiFont();
            }
            label.text = value;
            label.fontSize = size;
            rect.localScale = Vector3.one;
            if (vertical)
            {
                // FolderBox::draw_closed: y2 = min(texture.height, 417) - texture.height.
                // Keep a full-height text rect, then compress only Y. Its displayed rect stays
                // the size of the board's text box, preserving top/bottom alignment on reuse.
                rect.sizeDelta = new Vector2(60, maxWidth);
                float height = Mathf.Max(maxWidth, label.preferredHeight);
                rect.sizeDelta = new Vector2(60, height);
                rect.localScale = new Vector3(1, maxWidth / height, 1);
            }
            else
            {
                rect.sizeDelta = new Vector2(1200, size * 1.6f);
                label.Squeeze(maxWidth);
            }
            rect.localRotation = Quaternion.identity;
            rect.Center(x, y);
            label.alpha = labelOpacity;
            label.enabled = true;
        }

        /// <summary>The next of the frame's touch areas, with what a press on it does.</summary>
        void Tap(float x, float y, float w, float h, System.Action press)
        {
            var tap = taps[tapCount++];
            tap.rectTransform.sizeDelta = new Vector2(w, h);
            tap.rectTransform.TopLeft(x, y);
            tap.raycastTarget = true;
            tap.GetComponent<PointerRelay>().Clicked = press;
        }
    }
}

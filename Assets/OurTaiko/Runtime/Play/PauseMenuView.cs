using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using V = OurTaiko.SettingsOverlayView;

namespace OurTaiko
{
    /// <summary>A setup row's value between its two arrows.</summary>
    public sealed class PauseStepper
    {
        public Button previous, next;
        public TMP_Text value;
    }

    /// <summary>What practice's range rows show (PauseMenuView.ShowPracticeRange). Measures are 1-based.</summary>
    public struct PracticeRangeRows
    {
        public PracticeScope Scope;
        public int Section, Sections;
        public int First, Last;
        public bool Repeats;
    }

    /// <summary>
    /// The pause menu: a drawer that slides in from the left over the HUD column and is as wide as it,
    /// so the lane, the judge circle and the soul gauge stay in view. It is drawn in code with the
    /// settings overlay's shapes, colours and focus ring. A modal menu: only its own buttons and
    /// logical keyboard inputs are active while shown.
    /// </summary>
    /// <remarks>
    /// Rows from the top: in practice the setup rows (what is practised, with its measure, section or
    /// first and last measure (UsePracticeRange), the speed and, for a chart with branches, the route),
    /// then the actions Resume, Restart, the mode switch, in practice the song options (UseOptions),
    /// the background movie and picture the song has (UseBackdrops) and, last, Back. Practice names its
    /// Resume "Start Practice", or "Practice Again" with a range chosen: it is what leaves the menu for
    /// the play there. The rows scroll between the header and the footer as the settings
    /// overlay's page does: the focused row is kept in view, and a wheel or a drag moves the list.
    ///
    /// Ka moves the focus and don chooses. On a setup row don starts adjusting (the ring turns amber):
    /// ka changes the value, don keeps it (the focus stays on the row), the pause key puts the old
    /// value back. Ka never changes a value that don has not opened.
    /// The arrow keys change a setup row's value directly and move the focus on the other rows.
    /// A mouse or finger tap first gives a row the focus; on the focused row a tap acts like don
    /// (an action is chosen, a setup row opens) and the arrows and routes change the value at once.
    /// An arrow held on the focused row keeps stepping, faster the longer it is held.
    /// In practice the unshaded lane beside the drawer can be dragged left and right (UseLaneDrag).
    /// </remarks>
    public sealed class PauseMenuView : MonoBehaviour
    {
        /// <summary>Closing takes this long before the play goes on, so the player has time to get ready.</summary>
        public const float FadeDuration = 0.5f;
        /// <summary>Opening, and the drawer's slide either way.</summary>
        public const float OpenDuration = 0.18f;
        /// <summary>The HUD column's width in the 1920x1080 stage.</summary>
        public const float Width = 498;
        /// <summary>The band practice leaves unshaded: the soul gauge, the lane and the practice strip under it.</summary>
        const float BandTop = 240, BandBottom = 588;
        const float HeaderHeight = 108, FooterHeight = 90, Pad = 30, RowGap = 12, SectionHeight = 34;

        public CanvasGroup group;
        /// <summary>The menu sounds every other menu uses: ka when the selection moves, don when an action is taken.</summary>
        public AudioClip don, ka;

        /// <summary>The actions, in drawn order; `buttons` is all four.</summary>
        public Button resume => Built.resumeRow.Button;
        public Button restart => Built.restartRow.Button;
        public Button modeSwitch => Built.modeRow.Button;
        public Button back => Built.backRow.Button;
        public Button[] buttons => Built.actionButtons;
        /// <summary>Practice's setup rows: this, `speed` and `routes`.</summary>
        public PauseStepper measure => Built.measureStepper;
        public PauseStepper speed => Built.speedStepper;
        public Button[] routes => Built.routeButtons;

        /// <summary>
        /// The range rows' steppers, once UsePracticeRange has made them; else null. Which of them show
        /// goes by the scope (ShowPracticeRange).
        /// </summary>
        public PauseStepper scope => scopeStepper;
        public PauseStepper section => sectionStepper;
        public PauseStepper rangeFirst => firstStepper;
        public PauseStepper rangeLast => lastStepper;
        public PauseStepper repeat => repeatStepper;

        /// <summary>The background movie's and picture's rows (UseBackdrops): their value is On or Off.</summary>
        public PauseStepper movieToggle => Built.movieStepper;
        public PauseStepper pictureToggle => Built.pictureStepper;

        /// <summary>The lane beside the drawer, once UseLaneDrag has made it draggable; else null.</summary>
        public PracticeLaneDrag LaneDrag => laneDrag;
        PracticeLaneDrag laneDrag;

        /// <summary>A song option's row, once UseOptions has made it; else null.</summary>
        public PauseStepper Option(OptionRow row) => optionRows.Find(o => o.Kind == row)?.Stepper;

        /// <summary>The focused row among the rows shown, from the top.</summary>
        public int SelectedIndex { get; private set; }
        public bool IsClosing { get; private set; }
        /// <summary>A setup row is being changed by ka.</summary>
        public bool Adjusting { get; private set; }
        /// <summary>Adjusting began on the focused row (its owner notes the values) / was given up (it puts them back).</summary>
        public event Action AdjustBegan, AdjustCancelled;

        /// <summary>
        /// The menu's sounds live on their own scene object: Hide deactivates this panel, which would cut a
        /// don still ringing (AudioBus.OnDisable stops everything), and the scene's hitAudio stays silent under pause.
        /// Made on first use: the scene may sound these before this inactive panel receives Awake.
        /// </summary>
        public AudioSource Sfx => sfx != null ? sfx : sfx = NewSfx();
        AudioSource sfx;

        sealed class Row
        {
            public RectTransform Root;
            public Image Box;
            /// <summary>An action row's own button; null on a setup row.</summary>
            public Button Button;
            public TextMeshProUGUI Label, Detail;
            /// <summary>A setup row's change by one step.</summary>
            public Action<int> Step;
            public float Height, Top;
            public Color Rest;
            public bool Shown = true;
            public bool Enabled => Button == null || Button.interactable;
        }

        bool built, practice, routeShown;
        /// <summary>Whether the mode switch leads back to a normal play (it is offered in practice).</summary>
        bool switchesToNormal;
        int shownRoute = -1;
        float slide, bumpAt = -10, bumpDirection;
        bool ringPlaced;
        Rect ringRect;
        Coroutine opening;
        RectTransform stageArea, drawer, viewport, list, ring, glow, footer;
        Image shadeAbove, shadeBelow, ringImage, glowImage;
        TextMeshProUGUI heading, songLabel, setupTitle, playTitle, optionsTitle, backdropTitle, moveHint, donHint, backHint;
        RectTransform moveIcon, donIcon, backIcon;
        Row measureRow, speedRow, routeRow, resumeRow, restartRow, modeRow, backRow, movieRow, pictureRow;
        PauseStepper measureStepper, speedStepper, movieStepper, pictureStepper;
        bool movieOn, pictureOn;
        /// <summary>Practice's range rows, null until UsePracticeRange, and what they show.</summary>
        Row scopeRow, sectionRow, firstRow, lastRow, repeatRow;
        PauseStepper scopeStepper, sectionStepper, firstStepper, lastStepper, repeatStepper;
        TextMeshProUGUI sectionMeasures;
        PracticeRangeRows range;
        /// <summary>A section or the player's own measures are practised, not the song from the cursor.</summary>
        bool Ranged => scopeRow != null && range.Scope != PracticeScope.Free;
        Button[] actionButtons, routeButtons;
        TextMeshProUGUI[] routeLabels;
        readonly List<Row> rows = new List<Row>();
        readonly List<Row> shown = new List<Row>();
        sealed class OptionRowView
        {
            public OptionRow Kind;
            public Row Row;
            public PauseStepper Stepper;
        }
        readonly List<OptionRowView> optionRows = new List<OptionRowView>();
        /// <summary>
        /// The list's scroll (0: its top at the viewport's), where it is heading, and how far it can go.
        /// It follows the focus until a wheel or drag moves it, and again once the focus moves.
        /// </summary>
        float scroll, scrollTarget, listHeight;
        bool following = true;
        string song = "";
        /// <summary>Where Back leads, as its label says: the song select, unless the scene names another place.</summary>
        (string table, string key) backLabel = ("Play", "pause.backToSelect");

        PauseMenuView Built { get { if (!built) Build(); return this; } }

        static string T(string key) => L10n.Get("Play", key);
        static Color Alpha(Color color, float alpha) { color.a = alpha; return color; }

        /// <summary>The selection moved / an action was chosen.</summary>
        public void PlayMove() => Sfx.PlayAudioOneShot(ka);
        public void PlayConfirm() => Sfx.PlayAudioOneShot(don);

        AudioSource NewSfx()
        {
            var host = new GameObject("PauseMenuAudio");
            if (gameObject.scene.IsValid()) SceneManager.MoveGameObjectToScene(host, gameObject.scene);
            var source = host.AddComponent<AudioSource>();
            source.PrepareAudioEffects(don, ka);
            return source;
        }

        void Awake()
        {
            if (!built) Build();
            if (sfx == null) sfx = NewSfx();
        }

        void OnDestroy()
        {
            if (sfx != null) Destroy(sfx.gameObject);
        }

        // -- Building ---------------------------------------------------------------------------

        /// <summary>Builds the drawer: the blocker, the shades, the header, every row, the footer and the focus ring.</summary>
        void Build()
        {
            built = true;
            var root = (RectTransform)transform;
            // Everything under the menu is out of reach, the unshaded lane too.
            var blocker = SkinUi.Image("Blocker", root, null, 0, 0);
            blocker.color = Color.clear;
            blocker.raycastTarget = true;
            V.Stretch(blocker.rectTransform, 0, 0, 0, 0);

            stageArea = V.Node(PlayfieldMask.ViewportName, root);
            stageArea.anchorMin = stageArea.anchorMax = stageArea.pivot = new Vector2(0.5f, 0.5f);
            stageArea.sizeDelta = new Vector2(1920, 1080);
            // The project blends in linear space, where a dark layer hides less than its alpha suggests.
            var shadeColor = new Color(0.027f, 0.047f, 0.094f, 0.8f);
            shadeAbove = SkinUi.Image("ShadeAbove", stageArea, null, 0, 0);
            shadeBelow = SkinUi.Image("ShadeBelow", stageArea, null, 0, 0);
            shadeAbove.color = shadeBelow.color = shadeColor;

            drawer = V.Node("Drawer", stageArea);
            drawer.anchorMin = Vector2.zero; drawer.anchorMax = new Vector2(0, 1); drawer.pivot = new Vector2(0, 0.5f);
            drawer.sizeDelta = new Vector2(Width, 0);
            // Only the right corners are round: the box runs on past the stage's left edge. It is
            // opaque, as the HUD it covers would otherwise show through its rows.
            var box = SettingsShapes.Box("Box", drawer, new Color(0.051f, 0.078f, 0.141f, 1), 36);
            V.Stretch(box.rectTransform, -36, 0, 0, 0);
            box.raycastTarget = true;

            heading = V.Label("Title", drawer, "", 40, V.Ink, TextAlignmentOptions.MidlineLeft);
            V.Top(heading.rectTransform, 36, 16, -36, 52);
            songLabel = V.Label("Song", drawer, "", 22, V.Muted, TextAlignmentOptions.MidlineLeft);
            V.Top(songLabel.rectTransform, 36, 66, -36, 30);
            songLabel.overflowMode = TextOverflowModes.Ellipsis;
            Line("HeaderLine", drawer, HeaderHeight - 2);

            // The rows scroll between the header and the footer, clipped to them.
            viewport = V.Node("Rows", drawer);
            viewport.gameObject.AddComponent<RectMask2D>();
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            viewport.gameObject.AddComponent<SettingsScroll>().Scrolled = delta =>
            {
                following = false;
                scroll = scrollTarget = ClampScroll(scroll + delta);
            };
            list = V.Node("List", viewport);
            list.anchorMin = new Vector2(0, 1); list.anchorMax = Vector2.one; list.pivot = new Vector2(0.5f, 1);
            list.sizeDelta = Vector2.zero;

            setupTitle = Section("Setup");
            measureRow = AddRow("Measure", 96);
            measureStepper = AddStepper(measureRow);
            speedRow = AddRow("Speed", 96);
            speedStepper = AddStepper(speedRow);
            routeRow = AddRow("Route", 96);
            AddRoutes(routeRow);
            playTitle = Section("Play");
            resumeRow = AddAction("Resume");
            resumeRow.Detail = V.Label("Detail", resumeRow.Root, "", 22, V.Muted, TextAlignmentOptions.MidlineLeft);
            resumeRow.Detail.overflowMode = TextOverflowModes.Ellipsis;
            restartRow = AddAction("Restart");
            modeRow = AddAction("ModeSwitch");
            // Greyed until the play scene offers it.
            modeRow.Button.interactable = false;
            backRow = AddAction("Back");
            backRow.Rest = Color.clear;
            backRow.Label.color = V.Muted;
            actionButtons = new[] { resumeRow.Button, restartRow.Button, modeRow.Button, backRow.Button };

            optionsTitle = Section("Options");
            // Hidden until UseBackdrops offers them.
            backdropTitle = Section("Background");
            movieRow = AddRow("Movie", 96);
            // On or off: an arrow held down turns them once, not over and over.
            movieStepper = AddStepper(movieRow, false);
            pictureRow = AddRow("Picture", 96);
            pictureStepper = AddStepper(pictureRow, false);
            movieRow.Shown = pictureRow.Shown = false;

            BuildFooter();
            V.Stretch(viewport, 0, HeaderHeight, 0, footer.gameObject.activeSelf ? FooterHeight : 0);
            // The ring scrolls with the rows, over them, and is clipped with them.
            glow = SettingsShapes.Box("FocusGlow", list, Alpha(V.Cyan, 0.25f), 30, true).rectTransform;
            glowImage = glow.GetComponent<Image>();
            ring = SettingsShapes.Box("Focus", list, V.Cyan, 30, true).rectTransform;
            ringImage = ring.GetComponent<Image>();
            // Anchored at the list's pivot, so a position in the list's space is the anchored one.
            foreach (var r in new[] { ring, glow }) r.anchorMin = r.anchorMax = new Vector2(0.5f, 1);

            foreach (var child in GetComponentsInChildren<Transform>(true)) child.gameObject.layer = gameObject.layer;
            Relabel();
            Layout();
            SetSlide(0);
        }

        static void Line(string name, Transform parent, float top)
        {
            var line = SkinUi.Image(name, parent, null, 0, 0);
            line.color = new Color(1, 1, 1, 0.07f);
            V.Top(line.rectTransform, 0, top, 0, 2);
        }

        TextMeshProUGUI Section(string name)
        {
            var title = V.Label("Section " + name, list, "", 22, V.Section, TextAlignmentOptions.MidlineLeft);
            title.fontStyle = FontStyles.UpperCase;
            title.SpaceLetters(6);
            return title;
        }

        /// <summary>A row's box and label; Layout gives it its place.</summary>
        Row AddRow(string name, float height)
        {
            var box = SettingsShapes.Box(name, list, V.RowColor, 24);
            box.raycastTarget = true;
            var row = new Row { Root = box.rectTransform, Box = box, Height = height, Rest = V.RowColor };
            row.Label = V.Label("Label", box.transform, "", 34, V.Ink, TextAlignmentOptions.MidlineLeft);
            // A long word in a narrow row is drawn smaller, never cut.
            row.Label.enableAutoSizing = true;
            row.Label.fontSizeMin = 18; row.Label.fontSizeMax = 34;
            V.Stretch(row.Label.rectTransform, Pad, 0, 16, 0);
            rows.Add(row);
            return row;
        }

        /// <summary>A row that is one button.</summary>
        Row AddAction(string name)
        {
            var row = AddRow(name, 102);
            row.Button = MakeButton(row.Box, row);
            // Keyboard and drum confirmation invoke onClick too, so every way of choosing an action sounds once.
            row.Button.onClick.AddListener(PlayConfirm);
            return row;
        }

        /// <summary>
        /// A PauseMenuButton on a row's graphic; `repeats` for an arrow that keeps stepping while held.
        /// InputManager owns navigation, so uGUI must not move a selection of its own.
        /// </summary>
        Button MakeButton(Image target, Row row, bool repeats = false)
        {
            var button = target.gameObject.AddComponent<PauseMenuButton>();
            button.Focus = () => TapFocus(row);
            button.Repeats = repeats;
            button.targetGraphic = target;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            return button;
        }

        const float Arrow = 64, ValueWidth = 126, Inner = 4, Edge = 16, LabelGap = 6;

        /// <summary>A setup row's two arrows around its value, at the row's right; held, they keep stepping where `repeats`.</summary>
        PauseStepper AddStepper(Row row, bool repeats = true)
        {
            TapToConfirm(row);
            var stepper = new PauseStepper
            {
                next = ArrowButton(row, "Next", "›", Edge, 1, repeats),
                previous = ArrowButton(row, "Previous", "‹", Edge + Arrow + Inner + ValueWidth + Inner, -1, repeats),
            };
            var value = V.Label("Value", row.Root, "", 32, V.Ink, TextAlignmentOptions.Center);
            Right(value.rectTransform, Edge + Arrow + Inner, ValueWidth, Arrow);
            value.enableAutoSizing = true;
            value.fontSizeMin = 18; value.fontSizeMax = 32;
            stepper.value = value;
            V.Stretch(row.Label.rectTransform, Pad, 0, Edge + Arrow * 2 + Inner * 2 + ValueWidth + LabelGap, 0);
            return stepper;
        }

        Button ArrowButton(Row row, string name, string glyph, float right, int direction, bool repeats)
        {
            var box = SettingsShapes.Box(name, row.Root, V.Button, 16);
            box.raycastTarget = true;
            Right(box.rectTransform, right, Arrow, Arrow);
            var text = V.Label("Glyph", box.transform, glyph, 44, V.Ink, TextAlignmentOptions.Center);
            V.Stretch(text.rectTransform, 0, 0, 0, 0);
            var button = MakeButton(box, row, repeats);
            button.onClick.AddListener(() => Tap(row, direction));
            return button;
        }

        const float RouteWidth = 88, RouteHeight = 56, RouteGap = 4;

        /// <summary>The route row's three buttons in their groove; a tap steps from the shown route to the tapped one.</summary>
        void AddRoutes(Row row)
        {
            TapToConfirm(row);
            float width = RouteWidth * 3 + RouteGap * 2 + Inner * 2;
            var groove = SettingsShapes.Box("Routes", row.Root, V.Groove, 18);
            Right(groove.rectTransform, Edge, width, RouteHeight + Inner * 2);
            routeButtons = new Button[3];
            routeLabels = new TextMeshProUGUI[3];
            for (int i = 0; i < 3; i++)
            {
                int route = i;
                var box = SettingsShapes.Box("Route" + i, groove.transform, Color.clear, 12);
                box.raycastTarget = true;
                box.rectTransform.anchorMin = box.rectTransform.anchorMax = box.rectTransform.pivot = new Vector2(0, 0.5f);
                box.rectTransform.sizeDelta = new Vector2(RouteWidth, RouteHeight);
                box.rectTransform.anchoredPosition = new Vector2(Inner + i * (RouteWidth + RouteGap), 0);
                routeLabels[i] = V.Label("Text", box.transform, "", 24, V.Muted, TextAlignmentOptions.Center);
                routeLabels[i].enableAutoSizing = true;
                routeLabels[i].fontSizeMin = 14; routeLabels[i].fontSizeMax = 24;
                V.Stretch(routeLabels[i].rectTransform, 4, 0, 4, 0);
                routeButtons[i] = MakeButton(box, row);
                routeButtons[i].onClick.AddListener(() => Tap(row, route - shownRoute));
            }
            V.Stretch(row.Label.rectTransform, Pad, 0, Edge + width + 10, 0);
        }

        /// <summary>A box `width` wide whose right edge is `right` from its parent's, centred vertically.</summary>
        static void Right(RectTransform rect, float right, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(-right, 0);
        }

        void BuildFooter()
        {
            footer = V.Node("Footer", drawer);
            footer.anchorMin = Vector2.zero; footer.anchorMax = new Vector2(1, 0); footer.pivot = new Vector2(0.5f, 0);
            footer.sizeDelta = new Vector2(0, FooterHeight);
            var line = SkinUi.Image("FooterLine", footer, null, 0, 0);
            line.color = new Color(1, 1, 1, 0.07f);
            V.Top(line.rectTransform, 0, 0, 0, 2);
            moveIcon = SettingsShapes.Dot("Ka", footer, V.Cyan, 28, ring: true).rectTransform;
            donIcon = SettingsShapes.Dot("Don", footer, V.Don, 28).rectTransform;
            var cap = SettingsShapes.Box("Key Esc", footer, V.Ink, 10);
            var capText = V.Label("Text", cap.transform, "Esc", 19, V.Dark, TextAlignmentOptions.Center);
            cap.rectTransform.sizeDelta = new Vector2(Mathf.Max(48, capText.GetPreferredValues("Esc").x + 22), 38);
            V.Stretch(capText.rectTransform, 0, 0, 0, 0);
            backIcon = cap.rectTransform;
            moveHint = V.Label("Hint Move", footer, "", 22, V.Ink, TextAlignmentOptions.MidlineLeft);
            donHint = V.Label("Hint Don", footer, "", 22, V.Ink, TextAlignmentOptions.MidlineLeft);
            backHint = V.Label("Hint Back", footer, "", 22, V.Ink, TextAlignmentOptions.MidlineLeft);
            // Phones and tablets are touched; their drums are on screen.
            footer.gameObject.SetActive(!Application.isMobilePlatform);
        }

        // -- What the play scene sets -----------------------------------------------------------

        /// <summary>The song under the menu's title.</summary>
        public void ShowSong(string title)
        {
            song = title ?? "";
            if (built) songLabel.text = song;
        }

        /// <summary>Back's label where it does not lead to the song select (段位道場: the course select).</summary>
        public void LabelBack(string table, string key)
        {
            backLabel = (table, key);
            if (built) Relabel();
        }

        /// <summary>
        /// The play scene offers the switch to the other single-player mode; the row stays greyed where
        /// it is not offered (段位道場, two players, a practice chart missing #E/#M).
        /// </summary>
        public void OfferModeSwitch(bool fromPractice)
        {
            switchesToNormal = fromPractice;
            modeSwitch.interactable = true;
            Relabel();
        }

        /// <summary>
        /// Practice: the setup rows above the actions, each changed through its callback, and Resume as
        /// "Start Practice". The menu opens on the measure. The lane band stays unshaded, as moving
        /// the measure previews it.
        /// </summary>
        public void UsePractice(bool route, Action<int> stepMeasure, Action<int> stepSpeed, Action<int> stepRoute)
        {
            if (!built) Build();
            practice = true;
            routeShown = route;
            measureRow.Step = stepMeasure;
            speedRow.Step = stepSpeed;
            routeRow.Step = stepRoute;
            Relabel();
            Layout();
        }

        /// <summary>
        /// Practice's range: the scope row first in the setup, then by scope the measure (Free), the section
        /// and repeat (Preset) or the first and last measure and repeat (Custom). With a range chosen,
        /// Resume reads "Practice Again" and the menu opens on it.
        /// </summary>
        public void UsePracticeRange(Action<int> stepScope, Action<int> stepSection, Action<int> stepFirst, Action<int> stepLast, Action<int> stepRepeat)
        {
            if (!built) Build();
            // Few choices: only the ends of the player's own range are worth holding an arrow for.
            (scopeRow, scopeStepper) = AddRangeRow("Scope", stepScope, false);
            (sectionRow, sectionStepper) = AddRangeRow("Section", stepSection, false);
            (firstRow, firstStepper) = AddRangeRow("First", stepFirst, true);
            (lastRow, lastStepper) = AddRangeRow("Last", stepLast, true);
            (repeatRow, repeatStepper) = AddRangeRow("Repeat", stepRepeat, false);
            // The section's measures stand under its number, between the arrows.
            var number = sectionStepper.value.rectTransform;
            number.sizeDelta = new Vector2(ValueWidth, 40);
            number.anchoredPosition += new Vector2(0, 14);
            sectionMeasures = V.Label("Measures", sectionRow.Root, "", 22, V.Muted, TextAlignmentOptions.Center);
            sectionMeasures.enableAutoSizing = true;
            sectionMeasures.fontSizeMin = 14; sectionMeasures.fontSizeMax = 22;
            Right(sectionMeasures.rectTransform, Edge + Arrow + Inner, ValueWidth, 30);
            sectionMeasures.rectTransform.anchoredPosition += new Vector2(0, -20);
            RowsAdded();
        }

        (Row, PauseStepper) AddRangeRow(string name, Action<int> step, bool repeats)
        {
            var row = AddRow(name, 96);
            row.Step = step;
            return (row, AddStepper(row, repeats));
        }

        /// <summary>
        /// The range rows' values. A new scope changes which rows are shown; the focus stays on its row,
        /// or goes to the scope if that row went.
        /// </summary>
        public void ShowPracticeRange(PracticeRangeRows rows)
        {
            if (scopeRow == null) return;
            bool rearranged = rows.Scope != range.Scope;
            range = rows;
            WriteRange();
            if (!rearranged) return;
            var focused = Focused;
            Layout();
            int index = shown.IndexOf(focused);
            if (index < 0) Adjusting = false;
            SelectedIndex = index >= 0 ? index : shown.IndexOf(scopeRow);
        }

        /// <summary>The range rows' values, and the first action's name, which goes by the scope.</summary>
        void WriteRange()
        {
            resumeRow.Label.text = T(Ranged ? "practice.again" : practice ? "practice.start" : "pause.resume");
            if (scopeRow == null) return;
            scopeStepper.value.text = T(range.Scope switch
            {
                PracticeScope.Preset => "practice.scope.preset",
                PracticeScope.Custom => "practice.scope.custom",
                _ => "practice.scope.free",
            });
            sectionStepper.value.text = L10n.Format("Play", "practice.section.value", range.Section, range.Sections);
            sectionMeasures.text = range.First == range.Last
                ? L10n.Format("Play", "practice.range.one", range.First)
                : L10n.Format("Play", "practice.range", range.First, range.Last);
            firstStepper.value.text = L10n.Format("Play", "practice.range.one", range.First);
            lastStepper.value.text = L10n.Format("Play", "practice.range.one", range.Last);
            repeatStepper.value.text = L10n.Get("Settings", range.Repeats ? "value.on" : "value.off");
        }

        /// <summary>
        /// Practice: the unshaded lane beside the drawer can be dragged by a finger or the mouse.
        /// `dragged` is told how far it went to the right, in stage units; `dropped`, that it was let go.
        /// </summary>
        public void UseLaneDrag(Action<float> dragged, Action dropped)
        {
            if (!built) Build();
            var band = SkinUi.Image("LaneDrag", stageArea, null, 0, 0);
            band.color = Color.clear;
            band.raycastTarget = true;
            band.gameObject.layer = gameObject.layer;
            V.Stretch(band.rectTransform, Width, BandTop, 0, 1080 - BandBottom);
            // Under the drawer, which slides over it.
            band.transform.SetSiblingIndex(drawer.GetSiblingIndex());
            laneDrag = band.gameObject.AddComponent<PracticeLaneDrag>();
            // As a tap elsewhere does, it keeps a value being adjusted.
            laneDrag.Dragged = distance => { if (IsClosing) return; Adjusting = false; dragged(distance); };
            laneDrag.Dropped = () => { if (!IsClosing) dropped(); };
        }

        /// <summary>
        /// Practice's song options: a setup row for each of `kinds`, in that order, in their own group
        /// between the actions and Back. `step` changes one by a step; ShowOption writes its value.
        /// </summary>
        public void UseOptions(IReadOnlyList<OptionRow> kinds, Action<OptionRow, int> step)
        {
            if (!built) Build();
            foreach (var kind in kinds)
            {
                var row = AddRow("Option " + kind, 96);
                row.Step = direction => step(kind, direction);
                optionRows.Add(new OptionRowView { Kind = kind, Row = row, Stepper = AddStepper(row) });
            }
            RowsAdded();
        }

        /// <summary>Rows made after the drawer was built: on its layer, under the ring (the list made it first), labelled and placed.</summary>
        void RowsAdded()
        {
            foreach (var child in list.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = gameObject.layer;
            glow.SetAsLastSibling();
            ring.SetAsLastSibling();
            Relabel();
            Layout();
        }

        /// <summary>
        /// The rows that turn the song's background movie and picture on or off for this song, in
        /// their own group above Back: only those the song has (`movie`, `picture`). `stepMovie` and
        /// `stepPicture` turn one, any step either way; ShowBackdrops writes their values.
        /// </summary>
        public void UseBackdrops(bool movie, bool picture, Action<int> stepMovie, Action<int> stepPicture)
        {
            if (!built) Build();
            movieRow.Shown = movie;
            pictureRow.Shown = picture;
            movieRow.Step = stepMovie;
            pictureRow.Step = stepPicture;
            Relabel();
            Layout();
        }

        /// <summary>Whether the background movie and picture are on, as their rows say.</summary>
        public void ShowBackdrops(bool movie, bool picture)
        {
            movieOn = movie;
            pictureOn = picture;
            if (built) Relabel();
        }

        /// <summary>A song option's value as written.</summary>
        public void ShowOption(OptionRow kind, string value)
        {
            var stepper = Option(kind);
            if (stepper != null) stepper.value.text = value;
        }

        /// <summary>Practice's values: the measure and speed as written, the route 0-2, and the line under Start.</summary>
        public void ShowPractice(string measureText, string speedText, int route, string detail)
        {
            measureStepper.value.text = measureText;
            speedStepper.value.text = speedText;
            resumeRow.Detail.text = detail;
            if (route == shownRoute) return;
            shownRoute = route;
            for (int i = 0; i < 3; i++)
            {
                routeButtons[i].targetGraphic.color = i == route ? V.Cyan : Color.clear;
                V.Recolor(routeLabels[i], i == route ? V.Dark : V.Muted);
            }
        }

        /// <summary>
        /// Every label for the mode and language now. Set in code, not by LocalizedText components: the
        /// drawer is built at run time.
        /// </summary>
        void Relabel()
        {
            heading.text = T(practice ? "practice.title" : "pause.title");
            songLabel.text = song;
            setupTitle.text = T("practice.section.setup");
            playTitle.text = T("pause.section.play");
            measureRow.Label.text = T("practice.measure");
            speedRow.Label.text = T("practice.speed");
            routeRow.Label.text = T("practice.branch");
            routeLabels[0].text = T("practice.branch.normal");
            routeLabels[1].text = T("practice.branch.expert");
            routeLabels[2].text = T("practice.branch.master");
            if (scopeRow != null)
            {
                scopeRow.Label.text = T("practice.scope");
                sectionRow.Label.text = T("practice.section");
                firstRow.Label.text = T("practice.first");
                lastRow.Label.text = T("practice.last");
                repeatRow.Label.text = T("practice.repeat");
            }
            WriteRange();
            restartRow.Label.text = T("pause.restart");
            modeRow.Label.text = T(switchesToNormal ? "pause.switchToNormal" : "pause.switchToPractice");
            backRow.Label.text = L10n.Get(backLabel.table, backLabel.key);
            optionsTitle.text = L10n.Get("Menu", "options.title");
            foreach (var option in optionRows) option.Row.Label.text = OptionLabel(option.Kind);
            // The settings' own names (Settings > Display).
            backdropTitle.text = L10n.Get("Settings", "display.group.background");
            movieRow.Label.text = L10n.Get("Settings", "display.movie");
            pictureRow.Label.text = L10n.Get("Settings", "display.picture");
            movieStepper.value.text = L10n.Get("Settings", movieOn ? "value.on" : "value.off");
            pictureStepper.value.text = L10n.Get("Settings", pictureOn ? "value.on" : "value.off");
        }

        /// <summary>
        /// The select screen's names, except the scroll speed: the drawer has the practice speed too,
        /// so it says which speed it is.
        /// </summary>
        static string OptionLabel(OptionRow kind) => kind switch
        {
            OptionRow.Speed => T("practice.scrollSpeed"),
            OptionRow.Auto => L10n.Get("Menu", "options.auto"),
            OptionRow.Display => L10n.Get("Menu", "options.vanish"),
            OptionRow.Inverse => L10n.Get("Menu", "options.inverse"),
            OptionRow.Random => L10n.Get("Menu", "options.random"),
            OptionRow.Neiro => L10n.Get("Menu", "options.drumSound"),
            _ => L10n.Get("Menu", "options.skip"),
        };

        /// <summary>
        /// Stacks the rows this play shows in the list. Back closes it, at the viewport's bottom while
        /// everything fits and under the last row once the list scrolls.
        /// </summary>
        void Layout()
        {
            measureRow.Shown = practice && !Ranged;
            speedRow.Shown = practice;
            routeRow.Shown = practice && routeShown;
            setupTitle.gameObject.SetActive(practice);
            // Practice's seven rows share the height the four actions have alone.
            resumeRow.Height = practice ? 96 : 102;
            restartRow.Height = modeRow.Height = backRow.Height = practice ? 84 : 102;
            resumeRow.Detail.gameObject.SetActive(practice);
            if (practice)
            {
                V.Stretch(resumeRow.Label.rectTransform, Pad, 10, 16, 40);
                V.Stretch(resumeRow.Detail.rectTransform, Pad, 54, 16, 10);
            }
            else V.Stretch(resumeRow.Label.rectTransform, Pad, 0, 16, 0);

            shown.Clear();
            float y = 24;
            if (practice)
            {
                V.Top(setupTitle.rectTransform, Pad + 12, y, -Pad, SectionHeight);
                y += SectionHeight + RowGap;
            }
            // Outside practice the setup rows are not shown, so Place only hides them.
            if (scopeRow != null)
            {
                sectionRow.Shown = range.Scope == PracticeScope.Preset;
                firstRow.Shown = lastRow.Shown = range.Scope == PracticeScope.Custom;
                repeatRow.Shown = Ranged;
                foreach (var row in new[] { scopeRow, sectionRow, firstRow, lastRow, repeatRow }) Place(row, ref y);
            }
            foreach (var row in new[] { measureRow, speedRow, routeRow }) Place(row, ref y);
            if (practice) y += 22;
            V.Top(playTitle.rectTransform, Pad + 12, y, -Pad, SectionHeight);
            y += SectionHeight + RowGap;
            foreach (var row in new[] { resumeRow, restartRow, modeRow }) Place(row, ref y);
            bool options = optionRows.Count > 0;
            optionsTitle.gameObject.SetActive(options);
            if (options)
            {
                y += 22;
                V.Top(optionsTitle.rectTransform, Pad + 12, y, -Pad, SectionHeight);
                y += SectionHeight + RowGap;
                foreach (var option in optionRows) Place(option.Row, ref y);
            }
            bool backdrops = movieRow.Shown || pictureRow.Shown;
            backdropTitle.gameObject.SetActive(backdrops);
            if (backdrops)
            {
                y += 22;
                V.Top(backdropTitle.rectTransform, Pad + 12, y, -Pad, SectionHeight);
                y += SectionHeight + RowGap;
            }
            // Rows the song lacks are not shown, so Place only hides them.
            foreach (var row in new[] { movieRow, pictureRow }) Place(row, ref y);
            float bottom = Mathf.Max(y + 22 - RowGap, ViewHeight - Pad - backRow.Height);
            Place(backRow, ref bottom);
            listHeight = bottom - RowGap + Pad;
            scroll = scrollTarget = ClampScroll(scrollTarget);

            // The whole stage is shaded, or all of it but the lane band.
            V.Stretch(shadeAbove.rectTransform, 0, 0, 0, practice ? 1080 - BandTop : 0);
            V.Stretch(shadeBelow.rectTransform, 0, BandBottom, 0, 0);
            shadeBelow.gameObject.SetActive(practice);
        }

        /// <summary>Shows or hides a row; a shown one goes at `y`, which moves on past it.</summary>
        void Place(Row row, ref float y)
        {
            row.Root.gameObject.SetActive(row.Shown);
            if (!row.Shown) return;
            V.Top(row.Root, Pad, y, -Pad, row.Height);
            row.Top = y;
            y += row.Height + RowGap;
            shown.Add(row);
        }

        /// <summary>The height the rows have between the header and the footer.</summary>
        float ViewHeight => 1080 - HeaderHeight - (footer.gameObject.activeSelf ? FooterHeight : 0);

        float ClampScroll(float value) => Mathf.Clamp(value, 0, Mathf.Max(0, listHeight - ViewHeight));

        /// <summary>The settings page's scroll: the focused row stays in view with a margin, unless the list was moved by hand.</summary>
        void Scroll(Row focused, float dt)
        {
            if (following && focused != null) Follow(focused);
            scrollTarget = ClampScroll(scrollTarget);
            scroll = Mathf.Lerp(scroll, scrollTarget, 1 - Mathf.Exp(-dt * 22));
            if (Mathf.Abs(scroll - scrollTarget) < 0.5f) scroll = scrollTarget;
            list.anchoredPosition = new Vector2(0, scroll);
        }

        /// <summary>Heads the scroll to where the row is in view.</summary>
        void Follow(Row row)
        {
            const float margin = 24;
            if (row.Top - scrollTarget < margin) scrollTarget = row.Top - margin;
            if (row.Top + row.Height - scrollTarget > ViewHeight - margin) scrollTarget = row.Top + row.Height - ViewHeight + margin;
        }

        // -- Showing ----------------------------------------------------------------------------

        /// <summary>Opens the menu above its siblings, relabelled and laid out, the focus on its first row.</summary>
        public void Show()
        {
            if (!built) Build();
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            IsClosing = false;
            drumQuietAt = double.NegativeInfinity;
            group.alpha = 0;
            group.blocksRaycasts = true;
            group.interactable = true;
            // Navigation and submit are handled once through InputManager; the UI input module
            // remains responsible for mouse/touch clicks, without a second keyboard submit.
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            Relabel();
            Layout();
            // A row that cannot be chosen keeps its place in the list and shows greyed with its label.
            foreach (var row in rows) row.Label.alpha = row.Enabled ? 1 : .5f;
            FocusFirst();
            if (opening != null) StopCoroutine(opening);
            opening = StartCoroutine(Animate(1, OpenDuration));
        }

        /// <summary>Where the menu opens: on Resume, or in practice without a range on the measure. The row is in view at once.</summary>
        public void FocusFirst()
        {
            ringPlaced = false;
            Adjusting = false;
            var row = practice && !Ranged ? measureRow : resumeRow;
            Select(shown.IndexOf(row));
            scrollTarget = 0;
            if (!built) return;
            Follow(row);
            scroll = scrollTarget = ClampScroll(scrollTarget);
            list.anchoredPosition = new Vector2(0, scroll);
        }

        /// <summary>Closes the menu. The drawer slides away at once; the shade takes `seconds` to lift.</summary>
        public IEnumerator Hide(float seconds = FadeDuration)
        {
            if (opening != null) { StopCoroutine(opening); opening = null; }
            IsClosing = true;
            Adjusting = false;
            group.interactable = false;
            // Keep the blocker until the last frame of the fade, including transparent areas.
            group.blocksRaycasts = true;
            yield return Animate(0, seconds);
            group.blocksRaycasts = false;
            gameObject.SetActive(false);
            IsClosing = false;
        }

        /// <summary>Fades the group to `target` over `seconds` while the drawer slides there in OpenDuration.</summary>
        IEnumerator Animate(float target, float seconds)
        {
            float alphaFrom = group.alpha, slideFrom = slide;
            double began = GameTimeline.FrameTime;
            while (true)
            {
                float elapsed = (float)(GameTimeline.FrameTime - began);
                if (elapsed >= seconds && elapsed >= OpenDuration) break;
                group.alpha = Mathf.Lerp(alphaFrom, target, Mathf.Clamp01(elapsed / seconds));
                SetSlide(Mathf.Lerp(slideFrom, target, Mathf.Clamp01(elapsed / OpenDuration)));
                yield return null;
            }
            group.alpha = target;
            SetSlide(target);
        }

        /// <summary>The drawer's slide. 0: out of sight past the left edge; 1: in place.</summary>
        void SetSlide(float open)
        {
            slide = open;
            drawer.anchoredPosition = new Vector2(-(Width + 36) * (1 - (float)SkinUi.CubicOut(open)), 0);
        }

        // -- Input ------------------------------------------------------------------------------

        /// <summary>How long the drum has to be silent before a menu that opened under it takes it (WaitForDrum).</summary>
        const double DrumQuietSeconds = 0.4;
        double drumQuietAt = double.NegativeInfinity;

        /// <summary>
        /// The menu has opened by itself, not by the pause key: the player may still be striking, and the
        /// next don would choose its first action at once. Until it is shown again it takes the drum only
        /// after DrumQuietSeconds without a strike; every other input acts as always.
        /// </summary>
        public void WaitForDrum() => drumQuietAt = GameTimeline.FrameTime + DrumQuietSeconds;

        /// <summary>This frame's first menu press: ka and up/down move, left/right change a value, don chooses.</summary>
        public void HandleInput()
        {
            if (IsClosing || !group.interactable) return;
            // One menu action per frame, preserving the order captured by InputManager.
            foreach (var press in InputManager.PlayerPresses)
            {
                if (press.Key.IsDrum() && GameTimeline.FrameTime < drumQuietAt) { WaitForDrum(); continue; }
                switch (press.Key)
                {
                    case InputKey.LeftKa: Ka(-1); return;
                    case InputKey.RightKa: Ka(1); return;
                    case InputKey.MenuUp: Adjusting = false; Move(-1); return;
                    case InputKey.MenuDown: Adjusting = false; Move(1); return;
                    case InputKey.MenuLeft: Side(-1); return;
                    case InputKey.MenuRight: Side(1); return;
                    case InputKey.Confirm:
                    case InputKey.LeftDon:
                    case InputKey.RightDon:
                        Confirm();
                        return;
                }
            }
        }

        Row Focused => SelectedIndex >= 0 && SelectedIndex < shown.Count ? shown[SelectedIndex] : null;

        /// <summary>Ka changes the row being adjusted, or else moves the focus.</summary>
        void Ka(int direction)
        {
            if (Adjusting) Focused.Step(direction);
            else Move(direction);
        }

        /// <summary>The arrow keys change a setup row's value where it stands.</summary>
        void Side(int direction)
        {
            if (Focused?.Step != null) Focused.Step(direction);
            else Move(direction);
        }

        /// <summary>Don on the focused row: an action is chosen, a setup row starts or ends adjusting.</summary>
        void Confirm()
        {
            var row = Focused;
            if (row == null) return;
            if (row.Step == null)
            {
                if (row.Enabled) row.Button.onClick.Invoke();
                return;
            }
            PlayConfirm();
            // Don opens the row for ka to change, and don again keeps the value where the focus is.
            Adjusting = !Adjusting;
            if (Adjusting) AdjustBegan?.Invoke();
        }

        /// <summary>The pause key on a row being adjusted puts its old value back instead of leaving the menu.</summary>
        /// <returns>True when an adjustment was given up.</returns>
        public bool CancelAdjust()
        {
            if (!Adjusting || IsClosing) return false;
            Adjusting = false;
            PlayMove();
            AdjustCancelled?.Invoke();
            return true;
        }

        /// <summary>A tap on a setup row's body: the first gives it the focus, the next opens it like don.</summary>
        void TapToConfirm(Row row)
        {
            row.Box.gameObject.AddComponent<PointerRelay>().Clicked = () => { if (TapFocus(row)) Confirm(); };
        }

        /// <summary>
        /// A tap on a row gives it the focus, keeping a value being adjusted elsewhere; it says whether
        /// the row had the focus already, so the tap may act on it.
        /// </summary>
        bool TapFocus(Row row)
        {
            if (IsClosing || !group.interactable || !row.Enabled) return false;
            if (Focused == row) return true;
            int index = shown.IndexOf(row);
            if (index < 0) return false;
            Adjusting = false;
            Select(index);
            PlayMove();
            return false;
        }

        /// <summary>A tap on the focused setup row's arrow or route changes it at once.</summary>
        void Tap(Row row, int direction)
        {
            if (IsClosing || !group.interactable || row.Step == null || direction == 0 || Focused != row) return;
            Adjusting = false;
            row.Step(direction);
        }

        /// <summary>To the next row that can be chosen; the list stops at either end, where the ring bumps.</summary>
        void Move(int direction)
        {
            int next = SelectedIndex + direction;
            while (next >= 0 && next < shown.Count && !shown[next].Enabled) next += direction;
            if (next < 0 || next >= shown.Count)
            {
                bumpAt = Time.unscaledTime;
                bumpDirection = direction;
                return;
            }
            Select(next);
            PlayMove();
        }

        /// <summary>Focuses a row; the list follows the focus again.</summary>
        void Select(int index)
        {
            SelectedIndex = Mathf.Clamp(index, 0, Mathf.Max(0, shown.Count - 1));
            following = true;
        }

        // -- Focus ring and hints ---------------------------------------------------------------

        void LateUpdate()
        {
            if (!built) return;
            var focused = Focused;
            foreach (var row in shown)
                row.Box.color = row != focused ? row.Rest : Adjusting ? Alpha(V.Amber, 0.14f) : V.RowFocus;
            Scroll(focused, Time.unscaledDeltaTime);
            PlaceRing(focused, Time.unscaledTime, Time.unscaledDeltaTime);
            ShowHints(focused);
        }

        /// <summary>The settings overlay's ring: it runs to the focused row, breathes, and bumps at a list's end.</summary>
        void PlaceRing(Row focused, float now, float dt)
        {
            ring.gameObject.SetActive(focused != null);
            glow.gameObject.SetActive(focused != null);
            if (focused == null) return;
            var corners = new Vector3[4];
            focused.Root.GetWorldCorners(corners);
            Vector2 min = list.InverseTransformPoint(corners[0]), max = list.InverseTransformPoint(corners[2]);
            var goal = Rect.MinMaxRect(min.x - 6, min.y - 6, max.x + 6, max.y + 6);
            float k = ringPlaced ? 1 - Mathf.Exp(-dt * 30) : 1;
            ringPlaced = true;
            ringRect = new Rect(Vector2.Lerp(ringRect.position, goal.position, k), Vector2.Lerp(ringRect.size, goal.size, k));
            float since = now - bumpAt;
            float bump = since < 0.2f ? bumpDirection * 14 * Mathf.Sin(since / 0.2f * Mathf.PI) * (1 - since / 0.2f) : 0;
            var center = ringRect.center + new Vector2(0, -bump);
            float pulse = 0.5f + 0.5f * Mathf.Sin(now * Mathf.PI * 2 / 1.3f);
            var color = Adjusting ? V.Amber : V.Cyan;
            ringImage.color = Color.Lerp(color, Color.white, 0.35f * pulse);
            ring.anchoredPosition = center; ring.sizeDelta = ringRect.size;
            float spread = 6 + 9 * (1 - pulse);
            glow.anchoredPosition = center; glow.sizeDelta = ringRect.size + Vector2.one * spread * 2;
            glowImage.color = Alpha(color, 0.28f * (1 - pulse));
            ringImage.pixelsPerUnitMultiplier = 64f / 30;
            glowImage.pixelsPerUnitMultiplier = 64f / (30 + spread);
        }

        string hintState;

        /// <summary>What ka, don and the pause key do on the focused row.</summary>
        void ShowHints(Row focused)
        {
            if (!footer.gameObject.activeSelf) return;
            bool setup = focused?.Step != null;
            string state = (Adjusting ? "a" : setup ? "s" : "r") + (Ranged ? "g" : practice ? "p" : "n") + L10n.Language;
            if (state == hintState) return;
            hintState = state;
            moveHint.text = T(Adjusting ? "pause.hint.change" : "pause.hint.move");
            donHint.text = T(Adjusting ? "pause.hint.keep" : setup ? "pause.hint.adjust" : "pause.hint.select");
            backHint.text = T(Adjusting ? "pause.hint.revert" : Ranged ? "practice.hint.again" : practice ? "practice.hint.start" : "pause.hint.resume");
            float x = 36;
            foreach (var (icon, label) in new[] { (moveIcon, moveHint), (donIcon, donHint), (backIcon, backHint) })
            {
                icon.anchorMin = icon.anchorMax = icon.pivot = new Vector2(0, 0.5f);
                icon.anchoredPosition = new Vector2(x, 0);
                x += icon.sizeDelta.x + 10;
                float width = label.GetPreferredValues(label.text).x;
                var rect = label.rectTransform;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 0.5f);
                rect.sizeDelta = new Vector2(width, 40);
                rect.anchoredPosition = new Vector2(x, 0);
                x += width + 24;
            }
        }
    }
}

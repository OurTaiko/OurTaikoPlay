using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using State = OurTaiko.SongSelectManager.State;
using ItemKind = OurTaiko.SongSelectManager.ItemKind;
using WheelItem = OurTaiko.SongSelectManager.WheelItem;

namespace OurTaiko
{
    /// <summary>
    /// Nijiiro single-player song select (scenes/song_select.cpp + Scripts/song_select/song_select.lua):
    /// the vertical song-board wheel, the course-select panel and the 演奏オプション panel behind the option
    /// button. The servers' categories follow the local songs as closed genre folders; a folder opens
    /// inline (Navigator::load_current_directory without child folders): its board turns into もどる,
    /// its songs follow with a もどる every seven songs, and opening another folder closes it first.
    /// A root もどる ends the list (the wheel wraps, so it sits above the first song) and leaves for
    /// Entry like the back key.
    /// The standalone neiro panel and dan boards are not ported.
    ///
    /// This is the view: SongSelectManager holds the wheel, focus, phase, cursor and options and runs
    /// every command; this component draws it from the saved layout, animates its events (board
    /// slides, select_on/off, genre fades, the course panel, the Ura flip, the option panel) and plays
    /// the sounds, voices, BGM and preview.
    /// </summary>
    public sealed partial class SongSelectScene : MonoBehaviour, ISettledScreen
    {
        [Header("Stage")]
        public RectTransform wheel, coursePanel;
        public SongSelectView view;
        public Image[] backgroundTiles; // previous genre x2, current genre x2

        [Header("Wheel art")]
        public Sprite[] genreBackgrounds, boards;
        public const string GenreFolder = "song_select/box/background/";
        [HideInInspector] public SkinBinder genreBinder;
        public Sprite cursorGlow, branch;
        public Sprite[] plates, levels, stars, crownClear, crownFullCombo, crownDonderful;

        [Header("Folder art")]
        [Tooltip("folder_graphic 0..12 (open folder board), indexed like boards.")]
        public Sprite[] folderBoards;
        [Tooltip("box_chara 0..9, left and right 960x480 halves.")]
        public Sprite[] charaLeft, charaRight;
        public Sprite backBoard;
        /// <summary>ランダム's board: the もどる board's shape in a rainbow (Documentation/random-board-art.swift).</summary>
        public Sprite randomBoard;
        [Tooltip("song_count_balloon (864x144, pointer down): rests on an open board's top edge.")]
        public Sprite boardBalloon;
        [Tooltip("score_table (Tools/score-table/build_sheet.py): the score table's six boards on one sheet.")]
        public Sprite scoreTableSheet;
        [Tooltip("score_number frames 0-9: the score table's numbers.")]
        public Sprite[] scoreTableDigits;

        [Header("Course select art")]
        public Sprite[] backboards, courseBoards, courseMarks, smallCrowns, smallStars;
        public Sprite courseFrame, playerBalloon, backButton, optionButton, buttonGlow, levelBar, levelDot, courseBranch, autoIcon;
        public Texture2D uraChangeToUra, uraChangeToOni;
        [Tooltip("global/course_guide: the guide at the panel's foot. Not set in the 演奏バトル select, which draws its own.")]
        public CourseGuideArt courseGuide;

        [Header("Play options")]
        public OptionPanelArt optionArt;

        [Header("Player")]
        public NameplateView nameplatePrefab;

        [Header("Global chrome")]
        public ArcadeOverlayArt overlay;

        [Header("Timelines")]
        public TextAsset songBoardTimeline, cursorGlowTimeline, uraLoopTimeline, folderBoardTimeline;

        [Header("Audio")]
        public AudioSource bgm, preview, sfx, voice;
        public AudioClip don, ka, uraSwitch, skip, voiceEnter, voiceStartSong;
        [Tooltip("voice_start_song_2p, voice_options_2p and entry_2p_add (2P joins).")]
        public AudioClip voiceStartSong2P, voiceOptions2P, secondJoined;

        const double MoveMs = 120, OpenHoldMs = 250, OpenGrowMs = 233, CloseMs = 13 / 0.06, FolderCloseMs = 8 / 0.06;
        const double CourseExitMoveMs = 500, CourseEnterMoveMs = 800, BoardFadeMs = 166;
        const double CourseFadeDelayMs = 400, CourseFadeMs = 483, GenreFadeMs = 200, BackgroundLoopMs = 15000;
        const double GuideFadeDelayMs = 33, GuideFadeMs = 33;
        const double UraChangeMs = 1500, UraSwapMs = 450;
        const int UraCells = 90;
        /// <summary>Course card names, in Difficulty order from Easy.</summary>
        static readonly string[] ChipNames = { "difficulty.easy", "difficulty.normal", "difficulty.hard", "difficulty.oni", "select.courseUra" };
        static string ChipName(Difficulty difficulty)
        {
            string key = ChipNames[(int)difficulty];
            return L10n.Get(difficulty == Difficulty.Ura ? "Menu" : "Common", key);
        }

        public SongSelectManager Manager { get; private set; }
        public CoinOverlayView Coins { get; private set; }
        /// <summary>The top-left control guide's select loop (song_select.lua: GuidePanel.Loop.ALL); null in the 演奏バトル select, which draws its own screen.</summary>
        public ControlGuideView Guide { get; private set; }
        /// <summary>The guide at the foot of the course panel: ka selects, don decides. Null in the 演奏バトル select.</summary>
        public CourseGuideView CourseGuide { get; private set; }
        /// <summary>The guide shows while browsing and goes with the header as the courses come up (panel_fade, animations 3 and 4).</summary>
        float GuideFade => Manager.Phase == State.Browsing ? 1 : (float)(1 - Clamp01((Now - courseEnteredAt - GuideFadeDelayMs) / GuideFadeMs));
        /// <summary>How far the course panel has faded in (0..1): CourseFadeMs long, CourseFadeDelayMs after it was entered.</summary>
        public double CourseFade => Manager.Phase == State.Browsing ? 0 : Clamp01((Now - courseEnteredAt - CourseFadeDelayMs) / CourseFadeMs);
        public bool IsPreviewPlaying => preview != null && preview.IsAudioPlaying();

        sealed class Plate { public Difficulty Difficulty; public CanvasGroup Group; }
        /// <summary>A board view and its authored sizes/positions before any song changed them.</summary>
        sealed class Slot
        {
            public SongBoardView View;
            public Vector2 PanelSize, GlowSize, TitlePosition, OriginPosition, CrownPosition, CrownSize, RankPosition, RootOffset;
            public Vector2[] PlateBase;
            public bool Saved;
        }
        // Only boards on screen hold a view (Slot): the authored songs keep their saved scene
        // boards, the rest share pooled SongBoard prefab instances, so a long online catalog costs
        // a dozen board objects instead of one per song.

        /// <summary>A pooled folder board view (folder, もどる, search, ランダム) and its authored sizes/positions.</summary>
        sealed class FolderSlot
        {
            public FolderBoardView View;
            public Vector2 PanelSize, GlowSize, TitlePosition, CountPosition;
        }
        /// <summary>How one wheel item is drawn: its bound view and its slide, select_on/off and fade timing.</summary>
        sealed class Board
        {
            public WheelItem Item;
            /// <summary>The line in the balloon on the open board's top edge; empty for none.</summary>
            public string Balloon = "";
            public ItemKind Kind => Item.Kind;
            public int Folder => Item.Folder;
            public int Genre => Item.Genre;
            public SongDefinition Song => Item.Song;
            public SongInfo Info => Item.Info;
            /// <summary>
            /// Info.Courses(), made once per info: the crown and the rank are drawn from it every
            /// frame for each board on screen, and making the list is not free.
            /// </summary>
            public List<TjaBlock> Courses
            {
                get
                {
                    if (courses == null || !ReferenceEquals(coursesOf, Info)) { courses = Info != null ? Info.Courses() : new List<TjaBlock>(); coursesOf = Info; }
                    return courses;
                }
            }
            List<TjaBlock> courses;
            SongInfo coursesOf;
            public FolderSlot FolderSlot;
            public Slot Slot;
            public SongBoardView View;
            public Vector2 PanelSize, GlowSize, TitlePosition, CrownPosition, CrownSize, RankPosition, RootOffset;
            public RectTransform Root;
            public CanvasGroup Group;
            public Image Glow, Panel, Crown;
            public TextMeshProUGUI Title, Subtitle;
            public CanvasGroup Contents;
            public readonly List<Plate> Plates = new List<Plate>();
            public double Position, MoveFrom, MoveTo, MoveStart = -1, MoveDuration;
            public double Cross, CrossFrom, CrossTo;
            public double OpenStart = -1, CloseStart = -1, Hold;
            /// <summary>This frame's select_on / select_off clip frame (-1 closed) and how far open it has the board (0..1).</summary>
            public double Frame = -1, Open;
            public double FadeStart = -1, FadeFrom = 1, FadeTo = 1;
        }
        sealed class CourseCard
        {
            public Image Board, Crown, Star, Level, Bar, Branch;
            public ScoreRankView Rank;
            public Image[] Dots;
            public TextMeshProUGUI Name;
        }

        readonly Dictionary<WheelItem, Board> visuals = new Dictionary<WheelItem, Board>();
        readonly Stack<Slot> boardPool = new Stack<Slot>();
        readonly Stack<FolderSlot> folderPool = new Stack<FolderSlot>();
        LumenClip folderClip;
        bool restackBoards;
        readonly CourseCard[] cards = new CourseCard[4];
        static readonly Vector2 UraSwitchSize = new Vector2(250, 64);
        const float UraSwitchDrop = 40;
        UraSwitchButton uraButton;
        public UraSwitchButton UraButton => uraButton;
        LumenClip songBoard, glowClip, uraLoop;
        SceneSwitcher switcher;
        double startedAt, genreChangedAt = -10000, courseEnteredAt, uraChangedAt = -1;
        int previousGenre, currentGenre;
        bool uraChangeToUraSide, started;
        Sprite[] uraToUraCells, uraToOniCells;
        Image mark, backboard, back, option, auto, frame, glow, balloon, uraChange;
        TextMeshProUGUI header, headerSub, headerOrigin;
        OptionPanel optionPanel, optionPanel2P;
        /// <summary>Each seat's 3D Don beside its nameplate (YataiDON SongSelectPlayer's chara).</summary>
        Chara.DonView don1P, don2P;
        Chara.DonEntrance.Arrival arrival2P;
        bool secondLeapt;
        /// <summary>When 2P joined on this screen (its plate fades in); -inf when it came in already joined.</summary>
        double secondJoinedAt = double.NegativeInfinity;
        Vector2 frame2PPosition, balloon2PPosition, glow2PPosition;
        Vector2 framePosition, glowPosition, balloonPosition;
        Vector2[] backgroundPositions;
        Func<bool> courseReady, wheelScrolling;
        /// <summary>When the last ka, arrow or tap started the wheel sliding.</summary>
        double scrolledAt = double.NegativeInfinity;
        /// <summary>
        /// The last time the wheel, a folder or the course panel moved (Now); the screen is settled
        /// once the longest of those animations is over (a folder opening and its boards fading in).
        /// </summary>
        double movedAt;
        const double SettleMs = OpenHoldMs + OpenGrowMs + BoardFadeMs;
        /// <summary>
        /// The screen is at rest: browsing, no search dialog in the way, SettleMs since anything
        /// moved. Picking for a room is never settled: the room's clock runs.
        /// </summary>
        public bool IsSettled => Manager != null && Manager.Phase == State.Browsing && (view.search == null || !view.search.BlocksInput)
            && Now - movedAt >= SettleMs && !(SceneSwitcher.Instance?.MultiPick ?? false);

        /// <summary>
        /// The open boards' gaps this frame (row, 0..1), and the room the focused board keeps for
        /// itself (the gapReserve fields below).
        /// </summary>
        readonly List<(double At, double Weight)> gaps = new List<(double At, double Weight)>();
        double gapReserveFrom = 1, gapReserveTo = 1, gapReserveStart = double.NegativeInfinity;

        double Now => GameTimeline.FrameTime * 1000 - startedAt;
        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
        Board BoardOf(WheelItem item) => visuals[item];
        Board FocusedBoard => visuals[Manager.FocusedItem];

        Battle.BattleSelectView battleSelect;
        Battle.RpgSongWheel rpgWheel;
        /// <summary>The focused song's jacket, opposite the lone player; the battle select has none.</summary>
        SongJacketView jacket;
        /// <summary>The open boards' balloons (song count, charter); the battle select has none.</summary>
        public BoardBalloons Balloons { get; private set; }
        public SongJacketView Jacket => jacket;
        SongDefinition jacketSong;
        /// <summary>The folder's bests by rank and crown, on the player's side; the battle select has none.</summary>
        public ScoreTableView ScoreTable { get; private set; }
        /// <summary>The count the table shows or is waiting for, and what the score stores and the player were when it began.</summary>
        FolderScoreTally tally;
        int tallyLocal, tallySeat;
        long tallyOnline;
        /// <summary>How long a frame may spend counting a folder's bests.</summary>
        const double TallyBudgetMs = 2;

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            startedAt = GameTimeline.FrameTime * 1000;
            songBoard = LumenClip.Parse(songBoardTimeline.text);
            glowClip = LumenClip.Parse(cursorGlowTimeline.text);
            uraLoop = LumenClip.Parse(uraLoopTimeline.text);
            folderClip = folderBoardTimeline != null ? LumenClip.Parse(folderBoardTimeline.text) : LumenClip.Empty;
            switcher.SceneChanging += OnSceneChanging;
            if (view == null) throw new InvalidOperationException("SongSelect requires its saved layout (SongSelectScene.view).");
            wheel.gameObject.SetActive(true);
            Manager = SongSelectManager.EnsureInstance();
            Manager.Load(optionArt.hitSounds != null ? optionArt.hitSounds.Count : 0);
            Manager.CourseReady = courseReady = () => CourseFade >= 1;
            Manager.WheelScrolling = wheelScrolling = () => Now - scrolledAt < MoveMs;
            Manager.SoundRequested += OnSound;
            Manager.VoiceRequested += OnVoice;
            Manager.FolderChanged += OnFolderChanged;
            Manager.WheelRebuilt += OnWheelRebuilt;
            Manager.SearchRequested += OnSearchRequested;
            Manager.FocusChanged += OnFocusChanged;
            Manager.PhaseChanged += OnPhaseChanged;
            Manager.UraToggled += OnUraToggled;
            Manager.SecondJoined += OnSecondJoined;
            Manager.OptionsOpened += OnOptionsOpened;
            Manager.OptionChanged += OnOptionChanged;
            Manager.OptionsClosing += OnOptionsClosing;
            BindBoards();
            BindSwipe();
            backgroundPositions = backgroundTiles.Select(tile => tile.rectTransform.anchoredPosition).ToArray();
            currentGenre = previousGenre = Manager.FocusedItem.Genre;
            BindCoursePanel();
            Coins = new CoinOverlayView(view.overlays, overlay);
            if (gameObject.scene.name == SceneSwitcher.RpgSelectScene && PlayfieldMask.FindViewport(gameObject.scene) is RectTransform viewport)
                BindRpgView(viewport);
            if (rpgWheel == null && overlay.selectClip != null)
            {
                // The skin's place for it, (0,12), as on Entry.
                var guide = SkinUi.Image("ControlGuide", view.overlays.transform, null, 352, 276);
                guide.rectTransform.TopLeft(0, 12);
                Guide = new ControlGuideView(guide, overlay.selectClip);
            }
            if (rpgWheel == null) CourseGuide = new CourseGuideView(view.overlays.transform, courseGuide);
            // Over the wheel's boards, under the course panel, the option boards and the search.
            if (rpgWheel == null) Balloons = new BoardBalloons((RectTransform)wheel.parent, wheel.GetSiblingIndex() + 1, boardBalloon);
            if (rpgWheel == null) jacket = new SongJacketView((RectTransform)wheel.parent, wheel.GetSiblingIndex() + 1);
            // Over the course panel too: its course mark (CourseMark) is a large see-through picture
            // on the player's side, and the table stays up, whole, while a course is chosen.
            if (rpgWheel == null && scoreTableSheet != null)
                ScoreTable = new ScoreTableView((RectTransform)wheel.parent, coursePanel.GetSiblingIndex() + 1, scoreTableSheet, scoreTableDigits);
            view.ShowPlayMode(switcher.PracticeMode);
            // Slice the 90-cell Oni/Ura change sheets up front so the first flip does not hitch.
            UraFrames(ref uraToUraCells, uraChangeToUra);
            UraFrames(ref uraToOniCells, uraChangeToOni);
            SetPositions(true, 0);
            // SecondLoading: the initially focused board opens at once, without the pre-growth hold.
            OpenFocused(holdMs: 0);
            coursePanel.gameObject.SetActive(false);
            DrawOverlays(0);
            if (view.search != null) view.search.Bind(Manager);
            PlaceDons();
        }

        /// <summary>
        /// The 演奏バトル select (RpgSelectScene): the wheel, course panel, overlays, best score and
        /// 2P's plate are made invisible, and Battle.RpgSongWheel and BattleSelectView draw the same
        /// manager in the playfield viewport, with the nameplate, option board and search over them.
        /// </summary>
        void BindRpgView(RectTransform viewport)
        {
            foreach (var tile in backgroundTiles) tile.gameObject.SetActive(false);
            foreach (var part in new Component[] { wheel, coursePanel, view.overlays, view.bestScore, view.nameplate2P })
            {
                if (part == null) continue;
                var group = part.GetComponent<CanvasGroup>();
                if (group == null) group = part.gameObject.AddComponent<CanvasGroup>();
                group.alpha = 0;
                group.blocksRaycasts = false;
            }
            if (view.options != null) view.options.transform.SetParent(viewport, true);
            rpgWheel = new Battle.RpgSongWheel(viewport, Manager, switcher.Lead);
            Manager.BattleSkillsRequested += rpgWheel.OpenSkills;
            battleSelect = new Battle.BattleSelectView(viewport, switcher.Lead);
            if (view.nameplate != null)
            {
                view.nameplate.transform.SetParent(viewport, false);
                view.nameplate.RectTransform.localScale = Vector3.one;
                view.nameplate.RectTransform.TopLeft(48, 966);
                view.nameplate.transform.SetAsLastSibling();
                // The player's own Don, as on the other song select: upstream's battle select has no
                // Don of its own, and draws the partner and her card over the screen's.
                int lead = switcher.Lead.Index();
                don1P = Chara.DonStage.Place(view.nameplate, "Don1P", battleSelect.DonSpot,
                    lead, lead == 1, Chara.DonAnim.SelectLoop, useSkinPose: true);
                if (don1P != null) don1P.transform.SetSiblingIndex(battleSelect.Front.GetSiblingIndex());
            }
            if (view.options != null) view.options.transform.SetAsLastSibling();
            if (view.search != null) view.search.transform.SetAsLastSibling();
            Manager.WheelScrolling = wheelScrolling = () => rpgWheel.Moving;
        }

        void PlaceDons()
        {
            // The battle select has placed its one Don, behind the partner (BindRpgView).
            if (rpgWheel != null) return;
            if (view.nameplate != null)
                don1P = Chara.DonStage.Place(view.nameplate, "Don1P", Chara.DonStage.SongSelect1P, 0, false, Chara.DonAnim.SelectLoop);
            if (view.nameplate2P != null)
            {
                don2P = Chara.DonStage.Place(view.nameplate2P, "Don2P", Chara.DonStage.SongSelect2P, 1, true, Chara.DonAnim.SelectLoop);
                if (don2P != null) don2P.Alpha = 0;
            }
        }

        /// <summary>The battle select has one Don, the leading player's, whichever seat that is.</summary>
        Chara.DonView DonOf(int seat) => rpgWheel != null ? don1P : seat == 1 ? don2P : don1P;

        void Start()
        {
            bgm.SetAudioGroup(AudioGroup.Bgm);
            voice.SetAudioGroup(AudioGroup.Voice);
            sfx.PrepareAudioEffects(don, ka, uraSwitch, skip);
            voice.PrepareAudioTracks(voiceEnter, voiceStartSong, optionArt.voice, voiceStartSong2P, voiceOptions2P, secondJoined);
            bgm.loop = true;
            UpdateBgmMute();
            bgm.PlayAudio();
            PlayVoice(voiceEnter);
            started = true;
        }

        void OnDisable() => StopPreview();

        void OnDestroy()
        {
            StopPreview();
            ScoreTable?.Dispose();
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
            if (Manager == null) return;
            Manager.SoundRequested -= OnSound;
            Manager.VoiceRequested -= OnVoice;
            Manager.FolderChanged -= OnFolderChanged;
            Manager.WheelRebuilt -= OnWheelRebuilt;
            Manager.SearchRequested -= OnSearchRequested;
            Manager.FocusChanged -= OnFocusChanged;
            Manager.PhaseChanged -= OnPhaseChanged;
            Manager.UraToggled -= OnUraToggled;
            if (rpgWheel != null) Manager.BattleSkillsRequested -= rpgWheel.OpenSkills;
            rpgWheel?.Dispose();
            Manager.SecondJoined -= OnSecondJoined;
            Manager.OptionsOpened -= OnOptionsOpened;
            Manager.OptionChanged -= OnOptionChanged;
            Manager.OptionsClosing -= OnOptionsClosing;
            // A newer song select may already have bound itself.
            if (Manager.CourseReady == courseReady) Manager.CourseReady = null;
            if (Manager.WheelScrolling == wheelScrolling) Manager.WheelScrolling = null;
        }

        void OnSceneChanging(string scene)
        {
            StopPreview();
            bgm.StopAudio(); preview.StopAudio();
        }

        void Update()
        {
            if (!started) return;
            double now = Now;
            if (view.search != null) view.search.Tick();
            if ((view.search == null || !view.search.BlocksInput) && rpgWheel?.HandleSkillInput() != true) Manager.HandleInput();
            if (Manager.Phase == State.Decided && !voice.IsAudioPlaying() && !switcher.IsSwitching) Manager.StartSong();
            StepSwipe(now);
            UpdatePreview(now);
            if (rpgWheel == null) DrawBackground(now);
            var items = Manager.Items;
            for (int i = 0; i < items.Count; i++) AdvanceBoard(BoardOf(items[i]), i == Manager.Focused, now);
            LayOutGaps(now);
            for (int i = 0; i < items.Count; i++) DrawBoard(BoardOf(items[i]), i == Manager.Focused, now);
            if (restackBoards) RestackBoards();
            if (rpgWheel == null && Manager.Phase != State.Browsing) DrawCoursePanel(now);
            if (optionPanel.Draw(now)) Manager.OptionsHidden(0);
            if (optionPanel2P != null && optionPanel2P.Draw(now)) Manager.OptionsHidden(1);
            DrawSecondPlayer(now);
            DrawJacket(now);
            DrawScoreTable(now);
            DrawOverlays(now);
            if (view.bestScore != null)
                view.bestScore.Show(Manager.FocusedSong, Manager.FocusedKind == ItemKind.Song ? Manager.FocusedItem.Info : null,
                    Manager.IsOptionPanelOpen ? 0 : 1, GameTimeline.FrameTime);
        }

        // ---------------------------------------------------------------- manager events

        void OnSound(SongSelectManager.Sound sound)
        {
            var clip = sound switch
            {
                SongSelectManager.Sound.Don => don,
                SongSelectManager.Sound.Ka => ka,
                SongSelectManager.Sound.Skip => skip != null ? skip : ka,
                _ => uraSwitch,
            };
            sfx.PlayAudioOneShot(clip);
        }

        void OnVoice(SongSelectManager.Voice clip)
            => PlayVoice(clip switch
            {
                SongSelectManager.Voice.StartSong => voiceStartSong,
                SongSelectManager.Voice.StartSong2P => voiceStartSong2P,
                SongSelectManager.Voice.Options2P => voiceOptions2P,
                SongSelectManager.Voice.SecondJoined => secondJoined,
                _ => optionArt.voice,
            });

        void PlayVoice(AudioClip clip)
        {
            voice.StopAudio();
            voice.clip = clip;
            if (clip != null) voice.PlayAudio();
        }

        /// <summary>
        /// Boards leaving the wheel release their views; new ones start on the anchor's slot, songs
        /// fading in as they slide to their rows (もどる and the folder board appear at once).
        /// </summary>
        void OnFolderChanged(SongSelectManager.FolderChange change)
        {
            movedAt = Now;
            CancelSwipe();
            var anchor = BoardOf(change.Anchor);
            foreach (var item in change.Removed)
            {
                ReleaseView(BoardOf(item));
                visuals.Remove(item);
            }
            foreach (var item in change.Added)
            {
                double fadeFrom = item.Kind == ItemKind.Song ? 0 : 1;
                visuals[item] = new Board
                {
                    Item = item, Position = anchor.Position, Cross = anchor.Cross,
                    FadeFrom = fadeFrom, FadeTo = 1, FadeStart = fadeFrom < 1 ? Now : -1,
                };
            }
        }

        void OnSearchRequested() => view.search?.Open();

        /// <summary>
        /// The manager replaced the whole wheel: every board is made anew and snaps to its row, the
        /// focused one opening at once.
        /// </summary>
        void OnWheelRebuilt()
        {
            CancelSwipe();
            StopPreview();
            foreach (var board in visuals.Values) ReleaseView(board);
            visuals.Clear();
            foreach (var item in Manager.Items) visuals[item] = new Board { Item = item };
            SetPositions(true, 0); OpenFocused(0); ChangeGenre(Manager.FocusedItem.Genre);
            UpdateBgmMute();
            if (view.search != null) view.search.RefreshSummary();
        }

        void OnFocusChanged(WheelItem previous, SongSelectManager.FocusReason reason)
        {
            UpdateBgmMute();
            // A swipe walking the focus lays the boards out itself and opens the board it rests on.
            if (swipeStepping)
            {
                ChangeGenre(Manager.FocusedItem.Genre);
                return;
            }
            CancelSwipe();
            movedAt = Now;
            if (reason == SongSelectManager.FocusReason.Navigate) scrolledAt = Now;
            if (reason == SongSelectManager.FocusReason.Navigate && visuals.TryGetValue(previous, out var left) && left.OpenStart >= 0)
                CloseBoard(left, Now);
            SetPositions(false, MoveMs);
            // A folder enter or exit snaps the new focus open (no pre-growth hold).
            OpenFocused(reason == SongSelectManager.FocusReason.Navigate ? OpenHoldMs : 0);
            if (reason != SongSelectManager.FocusReason.FolderClosed) ChangeGenre(Manager.FocusedItem.Genre);
            StopPreview();
        }

        void OnPhaseChanged(State previous)
        {
            movedAt = Now;
            CancelSwipe();
            if (Manager.Phase == State.CourseSelect) EnterCourseSelect();
            else if (Manager.Phase == State.Browsing && previous != State.Browsing) ExitCourseSelect();
        }

        void OnUraToggled()
        {
            uraChangedAt = Now; uraChangeToUraSide = Manager.Cursor.IsUra;
        }

        OptionPanel PanelOf(int seat) => seat == 1 ? optionPanel2P : optionPanel;

        void OnOptionsOpened(int seat, OptionMenu menu)
        {
            PanelOf(seat)?.Open(menu, Now);
            DonOf(seat)?.Chara?.SetAnim(Chara.DonAnim.SelectPanelUp);
        }

        void OnOptionChanged(int seat, int direction)
        {
            PanelOf(seat)?.Changed(direction, Now);
            // OneShot prepares and caches only the dons actually previewed. 無音 plays nothing.
            var menu = Manager.OptionMenuOf(seat);
            if (menu.Current == OptionRow.Neiro && optionArt.hitSounds != null
                && optionArt.hitSounds.TryGet(menu.Options.neiro, out var neiro, out _))
                sfx.PlayAudioOneShot(neiro, AudioGroup.Drum);
        }

        void OnOptionsClosing(int seat)
        {
            PanelOf(seat)?.Close(Now);
            DonOf(seat)?.Chara?.SetAnim(Chara.DonAnim.SelectPanelDown);
        }

        void OnSecondJoined()
        {
            secondJoinedAt = Now;
            // From the login panel's pedestal, when 2P picked their Don there.
            arrival2P = Chara.DonEntrance.Arrival.Begin(don2P, 1, Chara.DonStage.SongSelect2P, secondJoinedAt);
        }

        /// <summary>2P's plate (fading in like Entry's when 2P joins here).</summary>
        void DrawSecondPlayer(double now)
        {
            if (view.nameplateGroup2P == null) return;
            view.nameplateGroup2P.alpha = switcher.Seated.Count < 2 ? 0
                : (float)Clamp01((now - secondJoinedAt) / EntryFlow.NameplateFadeMs);
            if (don2P == null) return;
            // A Don that leaps in is there from the start; one that does not fades in with the plate.
            if (arrival2P != null && !arrival2P.Update(now)) { arrival2P = null; secondLeapt = true; }
            don2P.Alpha = arrival2P != null || (secondLeapt && switcher.Seated.Count >= 2) ? 1 : view.nameplateGroup2P.alpha;
        }

        /// <summary>
        /// The focused song's jacket stands where a second player would: only while one player
        /// chooses (a room's roster and 2P's Don, plate and option board take that side). Like the
        /// preview it waits for the board to finish opening, so a wheel that is only passing by
        /// asks for nothing; once up it stays through the song's course select and back.
        /// </summary>
        void DrawJacket(double now)
        {
            if (jacket == null) return;
            var board = FocusedBoard;
            var song = switcher.Seated.Count < 2 && !switcher.MultiPick && !switcher.BattlePick ? board.Song : null;
            if (song != null && song != jacketSong && !SongOpened(board, now)) song = null;
            jacketSong = song;
            jacket.Show(song != null ? SongJackets.Get(song) : null, now);
        }

        /// <summary>
        /// The score table counts the folder the player is in (SongSelectManager.CurrentFolder):
        /// every song in it and in the folders inside it, wherever the focus is; at the root, every
        /// song there is. A player whose settings say so (ScoreTallyScope.All) has every song
        /// counted whatever folder is open (SongSelectManager.RootFolder), so the board stays as
        /// it is while they go in and out of folders. It counts the leading player's bests on the
        /// courses chosen in the settings, again whenever a score store changes, and comes up once
        /// the folder is counted. 1P's option board takes its place.
        /// While a search that asks for a level shows, it is the level board: the charts of that
        /// level in the folder counted (of a search, its results), on the difficulty the search
        /// asks for or else on the settings' courses, by the crown each has.
        /// </summary>
        void DrawScoreTable(double now)
        {
            if (ScoreTable == null) return;
            var query = Manager.SearchActive ? Manager.SearchQuery : null;
            int level = query?.Level ?? 0;
            int local = ScoreStore.Shared.Revision, seat = InputManager.Lead.Index();
            // The board is the leading player's: what it counts and on which courses are their
            // own, where their account has set them.
            var folder = PlayerDefaults.ScoreTableScope(seat) == ScoreTallyScope.All ? Manager.RootFolder : Manager.CurrentFolder;
            var courses = level > 0 && query.Difficulty.HasValue ? ScoreTally.CoursesOf(query.Difficulty.Value)
                : PlayerDefaults.ScoreTableCourses(seat);
            long online = Online.OnlineManager.Instance?.Client.Revision ?? -1;
            if (folder == null) tally = null;
            else if (tally == null || tally.Folder != folder || tally.Courses != courses || tally.Level != level
                || tallyLocal != local || tallyOnline != online || tallySeat != seat)
            {
                tally = new FolderScoreTally(folder, courses, level: level);
                tallyLocal = local; tallyOnline = online; tallySeat = seat;
            }
            bool counted = tally != null && tally.Step(TallyBudgetMs);
            ScoreTable.Show(counted && !Manager.IsOptionPanelOpen ? tally.Tally : null, courses, now, level);
        }

        // ---------------------------------------------------------------- wheel animation

        void ChangeGenre(int genre)
        {
            previousGenre = currentGenre; currentGenre = genre; genreChangedAt = Now;
        }

        /// <summary>Starts the focused board's select_on, after holdMs of staying closed.</summary>
        void OpenFocused(double holdMs)
        {
            var board = FocusedBoard;
            board.OpenStart = Now; board.Hold = holdMs; board.CloseStart = -1;
        }

        /// <summary>
        /// Navigator::set_positions (vertical gallery): pitch 135, each row 40 px further right; a jump
        /// of a whole screen snaps instead of sliding. The +-120 around the open board follows how far
        /// the boards are open (LayOutGaps).
        /// </summary>
        void SetPositions(bool snap, double duration)
        {
            var items = Manager.Items;
            int count = items.Count, focused = Manager.Focused;
            for (int i = 0; i < count; i++)
            {
                double offset = i - focused;
                if (offset > count / 2.0) offset -= count;
                else if (offset < -count / 2.0) offset += count;
                double position = view.wheelCentre.y + offset * view.rowPitch;
                double cross = view.wheelCentre.x + offset * view.rowCurve;
                var board = BoardOf(items[i]);
                // A board that goes round the wheel (more than half of it in one move) appears at
                // the other end; it does not slide across the boards between.
                double moved = Math.Abs(position - board.Position);
                if (snap || moved >= 1080 || moved > count * view.rowPitch / 2) { board.Position = position; board.Cross = cross; board.MoveStart = -1; }
                else MoveBoard(board, position, cross, duration);
            }
        }

        void MoveBoard(Board board, double position, double cross, double duration)
        {
            board.MoveFrom = board.Position; board.MoveTo = position;
            board.CrossFrom = board.Cross; board.CrossTo = cross;
            board.MoveStart = Now; board.MoveDuration = duration;
        }

        void FadeBoard(Board board, double to)
        {
            board.FadeFrom = BoardFade(board, Now); board.FadeTo = to; board.FadeStart = Now;
        }

        static double BoardFade(Board board, double now)
            => board.FadeStart < 0 ? board.FadeTo : board.FadeFrom + (board.FadeTo - board.FadeFrom) * Clamp01((now - board.FadeStart) / BoardFadeMs);

        // ---------------------------------------------------------------- course select

        void EnterCourseSelect()
        {
            var board = FocusedBoard;
            courseEnteredAt = Now;
            uraChangedAt = -1;
            // Navigator::enter_diff_select: the other on-screen boards leave by 150 px and fade out.
            var items = Manager.Items;
            for (int i = 0; i < items.Count; i++)
            {
                var other = BoardOf(items[i]);
                if (i == Manager.Focused || other.Position < -100 || other.Position > 1180) continue;
                MoveBoard(other, other.Position < view.wheelCentre.y ? -150 : 1080 + 150, other.Cross, CourseEnterMoveMs);
                FadeBoard(other, 0);
            }
            FillCoursePanel(board);
            coursePanel.gameObject.SetActive(true);
        }

        void ExitCourseSelect()
        {
            coursePanel.gameObject.SetActive(false);
            SetPositions(false, CourseExitMoveMs);
            foreach (var board in visuals.Values) FadeBoard(board, 1);
            // Course back replays select_on immediately on the focused board.
            OpenFocused(holdMs: 0);
        }

        // ---------------------------------------------------------------- preview / bgm

        SongPreview songPreview;
        SongPreview Preview => songPreview ??= new SongPreview(this, preview, bgm);

        /// <summary>The focused board is a song's and has finished opening (select_on).</summary>
        static bool SongOpened(Board board, double now)
            => board.Song != null && board.OpenStart >= 0 && now - board.OpenStart >= board.Hold + OpenGrowMs;

        void UpdatePreview(double now)
        {
            var board = FocusedBoard;
            bool open = Manager.Phase == State.Browsing && SongOpened(board, now);
            bool remote = board.Song != null && Online.OnlineManager.Instance?.IsOnline(board.Song) == true;
            if (open && !Preview.Started && (remote || board.Song.music != null || !string.IsNullOrEmpty(board.Song.audioPath)))
                Preview.Play(board.Song, board.Info.DemoStart);
        }

        void StopPreview() => Preview.Stop();

        /// <summary>
        /// The exit board (the top-level back board that leaves song select) is silent: the
        /// selection BGM keeps running underneath and comes back as soon as the focus moves on.
        /// Called wherever the focus can land: the first focus, FocusChanged and WheelRebuilt.
        /// </summary>
        void UpdateBgmMute()
        {
            var item = Manager.FocusedItem;
            bgm.SetAudioFade(item != null && item.Kind == ItemKind.Back && item.Folder < 0 ? 0 : 1);
        }
    }
}

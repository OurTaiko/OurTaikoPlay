using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// 段位道場 course select, reached from Entry's board (YataiDON DanSelectScreen with Nijiiro's
    /// dan_select art and PyTaikoGreen's dan_select.lua layout). The courses are read here: the
    /// site's packs, and each song library root's Dan/*.otdan.json, the pack of local courses. The
    /// ribbon of course chips runs along the top, the selected course's songs and exams sit on the
    /// yellow board, and a don opens the confirmation (オプション / はい / いいえ). Courses that cannot
    /// be played (a song not found, a broken file) are listed greyed out with the reason. The 段位道場
    /// doors (DanIntroView) open over it first, the whole intro after Entry, and the screen takes input
    /// once they have. The music and the welcome voice start as the board shows from under the dojo
    /// picture (DanIntroView.Reveal; YataiDON starts them with the screen; issue #39). No timer (user decision: the simulator does not limit the player's time).
    /// The back button in the corner left of the ribbon is the back key for a player without one
    /// (a touch screen; issue #240).
    /// One pack is on the ribbon at a time (DanPackShelf), the newest formal one to begin with. The
    /// ribbon ends with 「更多」, which opens the pack list (DanPackBoard): another pack is chosen there,
    /// or a course's code typed (GET /api/v2/game/dans/{code}), whose course then joins the ribbon.
    /// </summary>
    public sealed class DanSelectScene : MonoBehaviour, ISettledScreen
    {
        /// <summary>
        /// The ribbon, as the arcade lays it out: every course of the pack in order from the left, the
        /// first chip's centre at RibbonLeft and each next one RibbonPitch to the right; the selected
        /// chip stands SelectedDrop lower. The arcade's chips are 63×157 px, the folder art's 69×162
        /// (opaque), so the chips are drawn at ChipScale. A ribbon of more than RibbonChips courses
        /// shows RibbonChips of them and scrolls to keep the selected one in view.
        /// </summary>
        public const float RibbonLeft = 220, RibbonPitch = 68, ChipScale = 0.92f, SelectedDrop = 24;
        public const int RibbonChips = 20;
        /// <summary>The middle of the details board's yellow box.</summary>
        const float BoardCenterY = 617;
        /// <summary>The arrows stand ArrowOffset either side of the selected chip's centre.</summary>
        const float ArrowOffset = 55;
        /// <summary>Yellow board (animations 13–18): left/right/width over 116.67 ms, then top/height over 133.33 ms.</summary>
        const double BoxOutMs = 116.67, BoxUpMs = 133.33, ContentsDelayMs = 116.67 + 16.67 + 133.33, ContentsMs = 116.67;
        const double ConfirmDelayMs = 183.33, ConfirmFadeMs = 183.33;
        static readonly int[] GenreBannerOrder = { 0, 0, 1, 2, 3, 4, 5, 6, 7 };

        public DanSelectView view;
        public OptionPanelArt optionArt;
        public DanIntroView intro;

        [Header("Audio")]
        public AudioSource bgm;
        public AudioSource sfx, voice;
        public AudioClip don, ka, cancel, confirmBox, confirmVoice, enterVoice, optionsVoice;
        [Tooltip("song_select/dan_intro: the stamps of the whole door intro.")]
        public AudioClip introSound;

        public DanSelectFlow Flow { get; private set; }
        /// <summary>The packs and which one is open.</summary>
        public DanPackShelf Shelf { get; private set; }
        /// <summary>The ribbon: the open pack's courses, then 「更多」.</summary>
        public IReadOnlyList<DanCourseEntry> Courses => Shelf.Courses;
        /// <summary>The pack list and the code entry on it.</summary>
        public DanPackBoard Board { get; private set; }
        public DanPackLabel PackLabel { get; private set; }
        public bool HasLeft { get; private set; }
        public OptionMenu Options { get; private set; }
        /// <summary>The back button: a tap on it is the back key (Back).</summary>
        public DanBackButton BackButton { get; private set; }
        /// <summary>
        /// Whether the whole door intro plays (coming from Entry) or only the opening. The doors play
        /// once the cover has opened; the screen takes input after them (IntroDone).
        /// </summary>
        public bool FullIntro { get; private set; }
        public bool IntroDone => intro == null || !intro.IsPlaying && !double.IsNaN(introStartedAt);
        /// <summary>The doors have opened and the pack list is not over the screen.</summary>
        public bool IsSettled => IntroDone && !HasLeft && !Board.IsOpen;
        /// <summary>
        /// Whether the music and the welcome voice have started: they wait for the board to show
        /// (issue #39).
        /// </summary>
        public bool MusicStarted { get; private set; }
        bool introSoundPlayed;

        /// <summary>
        /// The courses fetched by code since the player came from Entry, by pack: they are on the ribbon
        /// again after a play.
        /// </summary>
        static Dictionary<string, List<DanCourseEntry>> byCode = new Dictionary<string, List<DanCourseEntry>>();
        readonly Dictionary<SongDefinition, SongInfo> displayInfo = new Dictionary<SongDefinition, SongInfo>();
        SceneSwitcher switcher;
        OptionPanel optionPanel;
        /// <summary>The player's 3D Don beside the nameplate.</summary>
        Chara.DonView playerDon;
        DanCourseResolver resolver;
        ExamBestLines bestLines;
        /// <summary>The code lookup under way.</summary>
        Task<JObject> lookup;
        CancellationTokenSource lookupCancel;
        string lookupCode;
        /// <summary>The site's answer the shelf was built from, and whether the player has done anything on it yet.</summary>
        JArray shownPacks;
        /// <summary>What was last known of the site's packs when 「更多」 and the pack list were written.</summary>
        Online.OnlineClient.DanPacksState shownState;
        bool touched;
        /// <summary>
        /// ribbonFrom/To: the first course shown (fractional while the ribbon scrolls); dropFrom: the
        /// course selected before the last move, rising back into line.
        /// </summary>
        double ribbonFrom, ribbonTo, ribbonMovedAt = double.NegativeInfinity, boardShownAt, introStartedAt = double.NaN;
        int dropFrom = -1;
        /// <summary>The cursor's and the arrows' saved heights (the chip's top, the chip's middle), unscaled.</summary>
        float cursorY, arrowY, errorY;
        int shownCourse = -1;
        string language = "ja";

        public double Now => GameTimeline.FrameTime * 1000;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => byCode = new Dictionary<string, List<DanCourseEntry>>();

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            // 段位道場 is single-player: Entry keeps 2P off its board, and the course plays one seat.
            switcher.SeatLeadAlone();
            language = SettingManager.EnsureInstance().Settings.general.Language;
            FullIntro = switcher.FromScene == SceneSwitcher.EntryScene;
            if (FullIntro) byCode.Clear();
            Load();
            AskForPacks();
            shownState = PacksState;
            // Back from a course: its pack and chip again.
            bool back = !FullIntro && switcher.SelectedDan != null;
            OpenRibbon(back ? Shelf.Return(switcher.SelectedDanPack, switcher.SelectedDan) : 0);
            touched = back;
            Bind();
            // YataiDON DanSelectScreen draws the player's Don at song select's 1P spot. As there it is
            // just above the nameplate, under the confirmation and the option panel.
            if (view.nameplate != null)
                playerDon = Chara.DonStage.Place(view.nameplate, "Don", Chara.DonStage.SongSelect1P, switcher.Lead.Index(), false, Chara.DonAnim.Normal, beside: true);
            switcher.SceneChanging += OnSceneChanging;
            if (intro != null) intro.Show(DanIntroView.Frame(FullIntro, 0));
            Show(Now);
        }

        void Start()
        {
            bgm.SetAudioGroup(AudioGroup.Bgm);
            voice.SetAudioGroup(AudioGroup.Voice);
            sfx.PrepareAudioEffects(don, ka, cancel, confirmBox, introSound);
            voice.PrepareAudioTracks(confirmVoice, enterVoice, optionsVoice);
        }

        void StartMusic()
        {
            if (MusicStarted) return;
            MusicStarted = true;
            if (bgm.clip != null) { bgm.loop = true; bgm.PlayAudio(); }
            Play(voice, enterVoice);
        }

        void OnDestroy()
        {
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
            CancelLookup();
        }

        void OnSceneChanging(string scene)
        {
            MusicStarted = true;
            bgm.StopAudio(); voice.StopAudio();
        }

        /// <summary>Reads every course and puts the packs on the shelf: the site's, and the local courses of every library root.</summary>
        void Load()
        {
            var library = LocalSongLibrary.EnsureInstance();
            var songs = library.Songs.Concat(library.Folders.SelectMany(f => f.AllSongs())).Distinct().ToList();
            var online = Online.OnlineManager.EnsureInstance();
            resolver = new DanCourseResolver(songs, online.SourceSong);
            shownPacks = online.Client?.DanPacks;
            var local = new DanPack { Id = DanPack.LocalId };
            local.Titles[""] = DanText.LocalPackTitle;
            local.Courses.AddRange(DanCourseLoader.LoadLocal(library.Roots, resolver));
            Shelf = new DanPackShelf(DanCourseLoader.LoadPacks(shownPacks, resolver), local, DanText.MoreTitle, byCode,
                entry => DanCourseLoader.Reread(entry, resolver));
            foreach (var entry in Shelf.Packs.SelectMany(p => p.Courses))
            {
                if (entry.Error != null) Log.Warn("Dan", $"Dan course {entry.Path}: {entry.Error}");
                foreach (string warning in entry.Course.Warnings) Log.Warn("Dan", $"Dan course {entry.Path}: {warning}");
            }
        }

        Online.OnlineClient.DanPacksState PacksState => Online.OnlineManager.EnsureInstance().Client?.DanPacksNow ?? Online.OnlineClient.DanPacksState.None;

        /// <summary>
        /// Asks the site for its packs when there are none though it is connected: the request made with
        /// the song lists failed. TakeNewPacks puts them on the shelf.
        /// </summary>
        void AskForPacks()
        {
            var client = Online.OnlineManager.EnsureInstance().Client;
            if (client != null && client.DanPacks == null) _ = client.LoadDanPacksAsync();
        }

        /// <summary>「更多」 and the pack list say how it stands with the site's packs, as that changes.</summary>
        void ShowPacksState()
        {
            Board.Note = PacksState switch
            {
                Online.OnlineClient.DanPacksState.Loading => L10n.Get("Dan", "pack.loading"),
                Online.OnlineClient.DanPacksState.Failed => L10n.Get("Dan", "pack.failed"),
                _ => "",
            };
            if (PacksState == shownState) return;
            shownState = PacksState;
            if (Courses[Flow.Selected].IsMore) shownCourse = -1;
        }

        /// <summary>
        /// The site's packs can arrive, or change, while the screen is up: nothing waits for them when the
        /// song lists are read, and they are asked for again here (AskForPacks). They are put on the shelf
        /// once their songs are in as well: the player stays on the course they are on, or, having done
        /// nothing yet, gets the newest formal pack.
        /// </summary>
        void TakeNewPacks()
        {
            var online = Online.OnlineManager.EnsureInstance();
            if (Flow.State != DanSelectFlow.Phase.Browsing || online.IsBusy || ReferenceEquals(online.Client?.DanPacks, shownPacks)) return;
            string pack = Shelf.Current?.Id;
            var selected = Courses[Flow.Selected];
            Load();
            OpenRibbon(touched ? Shelf.Return(pack, selected) : 0);
            Board.Refresh(Shelf.Packs, Shelf.Current, language);
        }

        /// <summary>Shows the open pack's ribbon with its chip at `selected` under the cursor.</summary>
        void OpenRibbon(int selected)
        {
            Flow = new DanSelectFlow(Courses.Count, i => Courses[i].IsPlayable, selected);
            ribbonFrom = ribbonTo = FirstShown(Flow.Selected, 0, Courses.Count, RibbonChips);
            ribbonMovedAt = double.NegativeInfinity; dropFrom = -1;
            shownCourse = -1;
            PackLabel?.Show(Shelf.Current, language);
        }

        /// <summary>
        /// Wires taps and swipes to the same actions as the drum, saves the cursor's and arrows'
        /// heights, and builds the option panel, the best lines, the pack label, the back button and the
        /// pack list (last: it lies over the others).
        /// </summary>
        void Bind()
        {
            for (int i = 0; i < view.chips.Length; i++)
            {
                var chip = view.chips[i];
                chip.hit.Clicked = () => TapChip(chip);
            }
            view.ribbonSwipe.Swiped = d => Ka(d);
            view.shade.Clicked = () => { if (Flow.State == DanSelectFlow.Phase.Confirm) Back(); };
            view.yesHit.Clicked = () => TapChoice(DanSelectFlow.Choice.Yes);
            view.noHit.Clicked = () => TapChoice(DanSelectFlow.Choice.No);
            view.optionHit.Clicked = () => TapChoice(DanSelectFlow.Choice.Option);
            optionPanel = new OptionPanel(view.options, optionArt);
            optionPanel.RowTapped += TapOptionRow;
            optionPanel.OutsideTapped += CloseOptions;
            view.confirm.gameObject.SetActive(false);
            cursorY = view.cursor.rectTransform.anchoredPosition.y;
            arrowY = view.arrowLeft.rectTransform.anchoredPosition.y;
            errorY = view.error.rectTransform.anchoredPosition.y;
            var canvas = view.board.parent as RectTransform;
            // The chips name the rank in two big characters, stacked tightly as the arcade does.
            foreach (var chip in view.chips) DanPlateText.StyleChip(chip.name);
            // The plate reads top to bottom; the old horizontal line and the record under it are gone
            // (the arcade shows the bests under each exam instead).
            DanPlateText.StylePlate(view.horiName, DanPlateText.SelectPlateCenter);
            if (view.record != null) view.record.gameObject.SetActive(false);
            bestLines = new ExamBestLines(view);
            PackLabel = new DanPackLabel(canvas, OpenBoard);
            PackLabel.Show(Shelf.Current, language);
            BackButton = new DanBackButton(canvas, Back);
            Board = new DanPackBoard(canvas)
            {
                Chosen = ChoosePack, CodeSent = SubmitCode, CodeLeft = CancelLookup,
                Moved = () => Play(sfx, ka, true), Taken = () => Play(sfx, don, true), WentBack = () => Play(sfx, cancel, true),
            };
        }

        void Update()
        {
            double now = Now;
            ShowIntro(now);
            if (!HasLeft) { TakeNewPacks(); ShowPacksState(); }
            if (!switcher.IsInputBlocked && !HasLeft && IntroDone) HandleInput(now);
            Show(now);
        }

        /// <summary>
        /// Plays the doors from the frame the cover has opened on, with the whole intro's sound, and
        /// starts the music at DanIntroView.Reveal (at once when no doors play).
        /// </summary>
        void ShowIntro(double now)
        {
            if (intro == null || !intro.IsPlaying) { StartMusic(); return; }
            if (double.IsNaN(introStartedAt))
            {
                if (switcher.IsInputBlocked) return;
                introStartedAt = now;
            }
            // The stamps' sound starts so that its hits fall on the kanji (DanIntroView.Hits).
            if (FullIntro && !introSoundPlayed && now - introStartedAt >= DanIntroView.SoundDelayMs)
            {
                introSoundPlayed = true;
                Play(sfx, introSound, true);
                // The doors follow the sound from the frame it actually started on.
                introStartedAt = now - DanIntroView.SoundDelayMs;
            }
            double frame = DanIntroView.Frame(FullIntro, now - introStartedAt);
            if (frame >= DanIntroView.Reveal) StartMusic();
            intro.Show(frame);
        }

        void HandleInput(double now)
        {
            // The press that opens or closes the list is read once, by whichever is up as the frame begins.
            if (Board.IsOpen) { Board.ReadKeys(); return; }
            if (Flow.State == DanSelectFlow.Phase.Options)
            {
                if (Options == null || Options.IsConfirmed) return;
                if (Pressed(InputKey.Back)) { Back(); return; }
                if (Pressed(InputKey.LeftKa, InputKey.MenuLeft)) ChangeOption(-1);
                else if (Pressed(InputKey.RightKa, InputKey.MenuRight)) ChangeOption(+1);
                else if (Pressed(InputKey.MenuUp)) { if (Options.Move(-1)) Play(sfx, ka, true); }
                else if (Pressed(InputKey.MenuDown)) { if (Options.Move(+1)) Play(sfx, ka, true); }
                else if (Pressed(InputKey.LeftDon, InputKey.RightDon, InputKey.Confirm)) { Play(sfx, don, true); Options.Confirm(); }
                return;
            }
            if (Pressed(InputKey.Back)) { Back(); return; }
            if (Pressed(InputKey.LeftDon, InputKey.RightDon, InputKey.Confirm)) Don();
            else if (Pressed(InputKey.LeftKa, InputKey.MenuLeft)) Ka(-1);
            else if (Pressed(InputKey.RightKa, InputKey.MenuRight)) Ka(1);
            else if (Pressed(InputKey.MenuUp, InputKey.MenuDown)) OpenBoard();
        }

        static bool Pressed(params InputKey[] keys) => keys.Any(InputManager.PlayerKeyDown);

        /// <summary>A drum face hit: the confirmation opens on a playable course, or decides there; on 「更多」 the pack list opens.</summary>
        public void Don()
        {
            if (switcher.IsInputBlocked || HasLeft || !IntroDone || Board.IsOpen) return;
            double now = Now;
            if (Flow.State == DanSelectFlow.Phase.Browsing)
            {
                if (Courses[Flow.Selected].IsMore) { OpenBoard(); return; }
                if (!Flow.Open(now)) { Play(sfx, cancel, true); return; }
                // As for a song: a course starts from the player's default options.
                PlayerDefaults.ResetOptions();
                Play(sfx, don, true);
                Play(sfx, confirmBox, true);
                Play(voice, confirmVoice);
                return;
            }
            var choice = Flow.Decide(now);
            if (choice == null) return;
            switch (choice.Value)
            {
                case DanSelectFlow.Choice.Option:
                    Play(sfx, don, true);
                    Options = new OptionMenu(PlayOptions.ForSeat(switcher.Lead.Index()), optionArt.hitSounds != null ? optionArt.hitSounds.Count : 0);
                    optionPanel.Open(Options, now, playerDon);
                    Play(voice, optionsVoice);
                    break;
                case DanSelectFlow.Choice.Yes:
                    Play(sfx, don, true);
                    Begin(Courses[Flow.Selected]);
                    break;
                default:
                    Play(sfx, cancel, true);
                    break;
            }
        }

        /// <summary>A rim hit: the ribbon moves (wrapping), or the confirmation's cursor does.</summary>
        public void Ka(int delta)
        {
            if (switcher.IsInputBlocked || HasLeft || !IntroDone || Board.IsOpen) return;
            double now = Now;
            if (Flow.State == DanSelectFlow.Phase.Browsing)
            {
                double at = Ribbon(now);
                int before = Flow.Selected;
                if (!Flow.Move(delta, now)) return;
                touched = true;
                Play(sfx, ka, true);
                ribbonFrom = at; ribbonTo = FirstShown(Flow.Selected, (int)ribbonTo, Courses.Count, RibbonChips);
                ribbonMovedAt = now; dropFrom = before;
            }
            else if (Flow.MoveChoice(delta, now)) Play(sfx, ka, true);
        }

        /// <summary>
        /// Back (the key or the back button): closes the option panel or the
        /// confirmation, else leaves for Entry.
        /// </summary>
        public void Back()
        {
            if (switcher.IsInputBlocked || HasLeft || !IntroDone || Board.IsOpen) return;
            if (Flow.State == DanSelectFlow.Phase.Options) { CloseOptions(); return; }
            if (!Flow.Back()) return;
            Play(sfx, cancel, true);
            if (Flow.State != DanSelectFlow.Phase.Left) return;
            HasLeft = true;
            switcher.SwitchScene(SceneSwitcher.EntryScene);
        }

        /// <summary>A tap on a chip: a don on the selected course, else the ribbon moves to that one.</summary>
        void TapChip(DanSelectView.ChipView chip)
        {
            int index = Array.IndexOf(view.chips, chip);
            if (index < 0 || index >= chipCourse.Length || chipCourse[index] < 0 || Flow.State != DanSelectFlow.Phase.Browsing) return;
            int course = chipCourse[index];
            if (course == Flow.Selected) { Don(); return; }
            Ka(course - Flow.Selected);
        }

        /// <summary>A tap on a choice of the confirmation: a don on the one under the cursor, else the cursor moves to it.</summary>
        void TapChoice(DanSelectFlow.Choice choice)
        {
            double now = Now;
            if (Flow.Cursor == choice) Don();
            else if (Flow.Point(choice, now)) Play(sfx, ka, true);
        }

        void ChangeOption(int direction)
        {
            if (!(direction < 0 ? Options.Left() : Options.Right())) return;
            Play(sfx, ka, true);
            optionPanel.Changed(direction, Now);
        }

        /// <summary>
        /// A tap on an option row (direction 0: selects it, or confirms the one already selected) or on
        /// one of its arrows (-1 / +1: selects it and changes its value).
        /// </summary>
        void TapOptionRow(int row, int direction)
        {
            if (Options == null || Options.IsConfirmed) return;
            if (direction == 0)
            {
                if (Options.Index == row) { Play(sfx, don, true); Options.Confirm(); }
                else { Play(sfx, ka, true); Options.Select(row); }
                return;
            }
            Options.Select(row);
            ChangeOption(direction);
        }

        void CloseOptions()
        {
            if (Options == null || Options.IsConfirmed) return;
            Play(sfx, don, true);
            Options.ConfirmAll();
        }

        /// <summary>
        /// はい: starts the course with the seat's play options as the panel left them. When the play scene cannot be
        /// entered the screen goes back to browsing on the same course.
        /// </summary>
        void Begin(DanCourseEntry entry)
        {
            switcher.SelectedDan = entry;
            switcher.SelectedDanPack = Shelf.Current?.Id;
            switcher.DanIndexMax = Shelf.DanIndexMax;
            if (!Application.CanStreamedLevelBeLoaded(SceneSwitcher.DanPlayScene))
            {
                Log.Warn("Dan", "DanPlayScene is not in the build.");
                Flow = new DanSelectFlow(Courses.Count, i => Courses[i].IsPlayable, Flow.Selected);
                return;
            }
            if (switcher.PlayDan(entry)) HasLeft = true;
            else Flow = new DanSelectFlow(Courses.Count, i => Courses[i].IsPlayable, Flow.Selected);
        }

        // ---------------------------------------------------------------- the pack list, and a course by its code

        /// <summary>
        /// The pack list over the ribbon: a don on 「更多」, or a tap on the pack's name. Packs that could
        /// not be had are asked for again.
        /// </summary>
        public void OpenBoard()
        {
            if (switcher.IsInputBlocked || HasLeft || !IntroDone || Board.IsOpen || Flow.State != DanSelectFlow.Phase.Browsing) return;
            touched = true;
            Play(sfx, don, true);
            AskForPacks();
            ShowPacksState();
            Board.Open(Shelf.Packs, Shelf.Current, language);
        }

        void ChoosePack(DanPack pack)
        {
            Shelf.Open(pack);
            OpenRibbon(0);
        }

        /// <summary>Asks the site for the course; the answer is taken in Update (PollLookup).</summary>
        void SubmitCode(string typed)
        {
            if (lookup != null) return;
            string code = DanPackShelf.CleanCode(typed);
            if (code == null) { Board.Say(L10n.Get("Dan", "code.invalid")); return; }
            var client = Online.OnlineManager.EnsureInstance().Client;
            if (client == null || !client.Endpoints.Any(e => e.IsConnected)) { Board.Say(L10n.Get("Dan", "code.notConnected")); return; }
            Play(sfx, don, true);
            Board.Wait(L10n.Get("Dan", "code.searching"));
            lookupCode = code;
            lookupCancel = new CancellationTokenSource();
            lookup = client.DanByCodeAsync(code, lookupCancel.Token);
        }

        void CancelLookup()
        {
            lookupCancel?.Cancel();
            lookupCancel = null;
            lookup = null;
        }

        /// <summary>
        /// Takes the code lookup's answer once it is in: the course joins the ribbon and is selected, or
        /// the code entry says why not (404: no course has that code).
        /// </summary>
        void PollLookup()
        {
            if (lookup == null || !lookup.IsCompleted) return;
            var task = lookup;
            lookup = null;
            DanCourseEntry entry;
            try { entry = DanCourseLoader.LoadCode(task.GetAwaiter().GetResult(), lookupCode, resolver); }
            catch (Online.HttpStatusException error) when (error.Status == 404) { Board.Say(L10n.Format("Dan", "code.notFound", lookupCode)); return; }
            catch (Exception error) { Board.Say(L10n.Format("Dan", "code.failed", error.Message)); return; }
            Board.Close(false);
            Play(sfx, confirmBox, true);
            OpenRibbon(Shelf.Insert(entry));
        }

        /// <summary>Plays a clip on a source: a one-shot over what it plays, or in place of it.</summary>
        static void Play(AudioSource source, AudioClip clip, bool oneShot = false)
        {
            if (source == null || clip == null) return;
            if (oneShot) { source.PlayAudioOneShot(clip); return; }
            source.StopAudio();
            source.clip = clip;
            source.PlayAudio();
        }

        // ---------------------------------------------------------------- drawing

        int[] chipCourse = Array.Empty<int>();

        /// <summary>
        /// The first course shown so the selected one is in view: the current first if it already is,
        /// else as little a scroll as brings it in.
        /// </summary>
        public static int FirstShown(int selected, int first, int count, int shown)
        {
            if (count <= shown) return 0;
            first = Math.Max(Math.Min(first, selected), selected - shown + 1);
            return Math.Max(0, Math.Min(count - shown, first));
        }

        /// <summary>A course's chip centre with `first` the first course shown.</summary>
        public static float ChipX(int index, double first) => RibbonLeft + (float)((index - first) * RibbonPitch);

        /// <summary>How far the ribbon is through its slide after the last move, 0..1.</summary>
        double Slide(double now) => Math.Min(1, Math.Max(0, (now - ribbonMovedAt) / DanSelectFlow.SlideMs));

        /// <summary>The first course shown (fractional while sliding).</summary>
        double Ribbon(double now) => ribbonFrom + (ribbonTo - ribbonFrom) * Slide(now);

        /// <summary>How far below the row a course's chip stands: the selected one drops as the previous rises.</summary>
        float Drop(int course, double now)
        {
            float t = (float)Slide(now);
            return course == Flow.Selected ? SelectedDrop * t : course == dropFrom ? SelectedDrop * (1 - t) : 0;
        }

        void Show(double now)
        {
            PollLookup();
            if (optionPanel.Draw(now)) { Options = null; Flow.OptionsClosed(); }
            Board.Draw();
            ShowRibbon(now);
            if (shownCourse != Flow.Selected) { shownCourse = Flow.Selected; boardShownAt = now; ShowCourse(Courses[shownCourse]); }
            ShowBoard(now - boardShownAt);
            ShowConfirm(now);
        }

        /// <summary>
        /// Places the chips of the courses in view (chipCourse remembers which course each shows), the
        /// cursor on the selected one and the arrows either side of it.
        /// </summary>
        void ShowRibbon(double now)
        {
            if (chipCourse.Length != view.chips.Length) chipCourse = new int[view.chips.Length];
            int n = Courses.Count, used = 0;
            double first = Ribbon(now);
            for (int i = 0; i < n && used < view.chips.Length; i++)
            {
                float x = ChipX(i, first);
                // Only the RibbonChips places of the row; while it scrolls, a chip leaving or coming in
                // is shown until it is a whole place outside them.
                if (x <= RibbonLeft - RibbonPitch || x >= RibbonLeft + RibbonChips * RibbonPitch) continue;
                var chip = view.chips[used];
                chipCourse[used++] = i;
                chip.root.gameObject.SetActive(true);
                chip.root.anchoredPosition = new Vector2(x, -Drop(i, now));
                chip.root.localScale = new Vector3(ChipScale, ChipScale, 1);
                var entry = Courses[i];
                chip.folder.sprite = view.folders[Mathf.Clamp(entry.Course.Color, 0, view.folders.Length - 1)];
                chip.folder.color = entry.IsPlayable ? Color.white : new Color(0.45f, 0.45f, 0.45f, 1);
                if (entry.IsMore) DanPlateText.WriteMore(chip.name, entry.Course.Title(language), DanPlateText.ChipLinePitch, DanPlateText.ChipMoreMargin);
                else DanPlateText.Write(chip.name, ChipLabel(entry), DanPlateText.ChipLinePitch);
            }
            for (int i = used; i < view.chips.Length; i++) { view.chips[i].root.gameObject.SetActive(false); chipCourse[i] = -1; }

            float cx = ChipX(Flow.Selected, first), drop = Drop(Flow.Selected, now);
            // The cursor lies on the selected chip, scaled and dropped with it.
            view.cursor.rectTransform.localScale = new Vector3(ChipScale, ChipScale, 1);
            view.cursor.rectTransform.anchoredPosition = new Vector2(cx, cursorY * ChipScale - drop);
            view.cursor.Alpha(CursorAlpha(now));
            // box/arrow_r, arrow_l (80×96) either side of the chip's middle. The arrows drift 10 px outward over a second after a move and fade out over its second half.
            double af = double.IsInfinity(ribbonMovedAt) ? 60 : (now - ribbonMovedAt) * 0.06;
            float drift = (float)(Math.Min(60, af) / 60 * 10);
            float aa = af > 60 ? 0 : af <= 30 ? 1 : (float)(1 - (af - 30) / 30);
            float ay = arrowY * ChipScale - drop;
            view.arrowRight.rectTransform.anchoredPosition = new Vector2(cx + ArrowOffset + drift, ay);
            view.arrowLeft.rectTransform.anchoredPosition = new Vector2(cx - ArrowOffset - drift, ay);
            view.arrowRight.Alpha(aa);
            view.arrowLeft.Alpha(aa);
        }

        /// <summary>DanNavigator dan_cursor_alpha: the cursor's breathing loop, one arcade second.</summary>
        static readonly float[] CursorTable = { 1.000f, 0.977f, 0.910f, 0.801f, 0.645f, 0.441f, 0.301f, 0.520f, 0.699f, 0.836f, 0.934f, 0.988f };

        /// <summary>The cursor's alpha `ms` into the loop: CursorTable, an entry every 5 frames at 60 fps, interpolated.</summary>
        public static float CursorAlpha(double ms)
        {
            double f = (ms * 0.06) % 60;
            if (f < 0) f += 60;
            double t = f / 5;
            int i = (int)t;
            float u = (float)(t - i);
            return CursorTable[i % 12] * (1 - u) + CursorTable[(i + 1) % 12] * u;
        }

        /// <summary>
        /// What a chip says: 「更多」, the rank a server's course awards (五級 .. 達人, two characters), else
        /// the course's own name (a local or unranked course). The plate carries the full name.
        /// </summary>
        public string ChipLabel(DanCourseEntry entry)
        {
            if (entry.IsMore) return DanText.MoreTitle;
            int rank = entry.Course.DanIndex;
            return rank >= 0 ? DanText.RankName(rank) : entry.Course.Title(language);
        }

        /// <summary>The yellow board opens like the song wheel's (animations 13–18); its contents fade in last.</summary>
        void ShowBoard(double t)
        {
            double p = Math.Min(1, Math.Max(0, t / BoxOutMs));
            double q = Math.Min(1, Math.Max(0, (t - BoxOutMs) / BoxUpMs));
            float left = (float)(960 - 630 * p), right = (float)(960 + 834 * p), width = (float)(1384 * p);
            float top = (float)(540 - 358 * q), height = (float)(712 * q), bottom = top + 80 + height;
            var b = view.yellowBox;
            Place(b[0], left, top, 80, 80); Place(b[1], left + 80, top, width, 80); Place(b[2], right, top, 80, 80);
            Place(b[3], left, top + 80, 80, height); Place(b[4], left + 80, top + 80, width, height); Place(b[5], right, top + 80, 80, height);
            Place(b[6], left, bottom, 80, 80); Place(b[7], left + 80, bottom, width, 80); Place(b[8], right, bottom, 80, 80);
            view.contents.alpha = (float)Math.Min(1, Math.Max(0, (t - ContentsDelayMs) / ContentsMs));
        }

        /// <summary>Puts an image's corner at (x, y) in top-left pixels; one without area is hidden.</summary>
        static void Place(Image image, float x, float y, float width, float height)
        {
            var rect = image.rectTransform;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            image.enabled = width > 0.01f && height > 0.01f;
        }

        /// <summary>
        /// Fills the board for a course: its plate, its song rows, then its exams with the recorded
        /// bests, or the reason it cannot be played. 「更多」 shows only what it is for.
        /// </summary>
        void ShowCourse(DanCourseEntry entry)
        {
            var course = entry.Course;
            view.frame.sprite = view.frames[Mathf.Clamp(course.Color, 0, view.frames.Length - 1)];
            // What cannot be played says why under its songs; 「更多」, alone on the board, in its middle.
            view.error.rectTransform.anchoredPosition = new Vector2(view.error.rectTransform.anchoredPosition.x, entry.IsMore ? -BoardCenterY : errorY);
            if (entry.IsMore)
            {
                DanPlateText.WriteMore(view.horiName, course.Title(language), DanPlateText.PlateLinePitch, DanPlateText.PlateMoreMargin);
                // No songs or exams: the hint where the course list would be.
                foreach (var row in view.songs) row.root.gameObject.SetActive(false);
                view.exams.gameObject.SetActive(false);
                view.error.gameObject.SetActive(true);
                view.error.text = L10n.Get("Dan", MoreText());
                return;
            }
            DanPlateText.Write(view.horiName, course.Title(language), DanPlateText.PlateLinePitch);
            for (int i = 0; i < view.songs.Length; i++)
            {
                var row = view.songs[i];
                bool shown = i < course.Songs.Count;
                row.root.gameObject.SetActive(shown);
                if (shown) ShowSong(row, i, course.Songs[i], entry.IsPlayable ? entry.Songs[i] : null);
            }
            view.error.gameObject.SetActive(!entry.IsPlayable);
            view.error.text = entry.Error ?? "";
            view.exams.gameObject.SetActive(entry.IsPlayable);
            if (entry.IsPlayable) ShowExams(course, DanRecordStore.Shared != null ? DanRecordStore.Shared.ExamBests(entry) : null);
        }

        /// <summary>The text (Dan) 「更多」 shows: what it opens, or why the site's packs are not there.</summary>
        string MoreText()
        {
            switch (PacksState)
            {
                case Online.OnlineClient.DanPacksState.Loading: return "select.loading";
                case Online.OnlineClient.DanPacksState.Failed: return "select.failed";
            }
            if (Shelf.Packs.Count > 0) return "select.moreHint";
            return Online.OnlineManager.EnsureInstance().Client?.DanPacks != null ? "select.none" : "select.empty";
        }

        void ShowSong(DanSelectView.SongRowView row, int index, DanSongRef reference, DanResolvedSong resolved)
        {
            int genre = resolved?.Song != null ? resolved.Song.genre : 0;
            row.banner.sprite = view.genreBanners[GenreBannerOrder[Mathf.Clamp(genre, 0, GenreBannerOrder.Length - 1)]];
            row.label.sprite = view.songLabels[Math.Min(index, view.songLabels.Length - 1)];
            row.difficulty.sprite = view.difficulties[Mathf.Clamp((int)reference.Difficulty, 0, view.difficulties.Length - 1)];
            // The cabinet's own "★N" picture (the Nijiiro skin's difficulty_level), upright as the
            // arcade's: the star and the level drawn as one, not a star and the slanted digits.
            row.level.enabled = resolved != null && resolved.Level > 0;
            if (row.level.enabled) row.level.sprite = view.levels[LevelPicture(resolved.Level, view.levels.Length)];
            string title = reference.Title, subtitle = reference.Subtitle;
            if (resolved?.Song != null)
            {
                // Read once per song: scrolling the ribbon would otherwise read every chart again.
                if (!displayInfo.TryGetValue(resolved.Song, out var info)) displayInfo[resolved.Song] = info = resolved.Song.ReadDisplayInfo();
                title = info.Title; subtitle = info.Subtitle;
            }
            row.title.text = reference.Hidden ? "？？？" : title;
            row.subtitle.text = reference.Hidden ? "" : subtitle;
            row.title.Squeeze(1140);
            row.subtitle.Squeeze(1140);
        }

        /// <summary>The difficulty_level picture for a level: ★1 .. ★10, the last (★10+) for anything higher.</summary>
        public static int LevelPicture(int level, int pictures) => Math.Min(Math.Max(level, 1), pictures) - 1;

        /// <summary>
        /// PyTaikoGreen draw_exam_grid (Nijiiro sets dan_exam_grid): the first gauge exam on the left,
        /// up to three more on the right, each with one segment for the course or one per song.
        /// </summary>
        /// <param name="bests">DanRecordStore.ExamBests, or null when nothing is recorded.</param>
        void ShowExams(DanCourse course, int?[][] bests)
        {
            var gauge = course.Exams.FirstOrDefault(e => e.Type == DanExamType.Gauge);
            int gaugeIndex = course.Exams.IndexOf(gauge);
            view.gauge.gameObject.SetActive(gauge != null);
            if (gauge != null)
            {
                view.gaugeIcon.sprite = view.examIcons[(int)DanExamType.Gauge];
                view.gaugeCaption.text = Caption(gauge, gauge.Course.Red);
                bestLines.ShowGauge(BestText(gauge, bests, gaugeIndex, 0));
            }
            var rest = course.Exams.Where(e => e != gauge).Take(view.examRows.Length).ToList();
            for (int i = 0; i < view.examRows.Length; i++)
            {
                var row = view.examRows[i];
                bool shown = i < rest.Count;
                row.root.gameObject.SetActive(shown);
                if (!shown) continue;
                var exam = rest[i];
                int examIndex = course.Exams.IndexOf(exam);
                row.icon.sprite = view.examIcons[(int)exam.Type];
                int segments = exam.PerSong ? Math.Min(course.Songs.Count, row.segments.Length) : 1;
                for (int k = 0; k < row.segments.Length; k++)
                {
                    bool on = k < segments;
                    row.segments[k].gameObject.SetActive(on);
                    row.captions[k].gameObject.SetActive(on);
                    bestLines.ShowRow(i, k, on ? BestText(exam, bests, examIndex, k) : null);
                    if (!on) continue;
                    row.segments[k].sprite = view.segmentLabels[exam.PerSong ? Math.Min(k + 1, view.segmentLabels.Length - 1) : 0];
                    var border = exam.BorderFor(exam.PerSong ? k : -1);
                    row.captions[k].text = border is DanBorder b ? Caption(exam, b.Red) : "―";
                }
            }
        }

        /// <summary>
        /// The 自己ベスト under an exam's segment: the recorded best, "0" where no attempt counted it
        /// (as the arcade shows), the gauge with its ％.
        /// </summary>
        static string BestText(DanExam exam, int?[][] bests, int exam_index, int segment)
        {
            int value = bests != null && exam_index >= 0 && exam_index < bests.Length && segment < bests[exam_index].Length ? bests[exam_index][segment] ?? 0 : 0;
            return exam.Type == DanExamType.Gauge ? value + " %" : value.ToString();
        }

        /// <summary>An exam's border as its caption. skin_config dan_exam_text_*: "100 ％以上", "5 未満".</summary>
        static string Caption(DanExam exam, int red) => exam.Caption(red);

        void ShowConfirm(double now)
        {
            // Still shown under the curtain once はい starts the course.
            bool open = Flow.State == DanSelectFlow.Phase.Confirm || Flow.State == DanSelectFlow.Phase.Options || Flow.State == DanSelectFlow.Phase.Started;
            view.confirm.gameObject.SetActive(open);
            if (!open) return;
            view.confirm.alpha = (float)Math.Min(1, Math.Max(0, (now - Flow.ConfirmOpenedAt - ConfirmDelayMs) / ConfirmFadeMs));
            float pulse = CursorAlpha(now);
            var cursor = Flow.Cursor;
            // SkinUi.Alpha enables what it fades: only the chosen one's highlight pulses.
            view.yesHighlight.Alpha(cursor == DanSelectFlow.Choice.Yes ? pulse : 0);
            view.noHighlight.Alpha(cursor == DanSelectFlow.Choice.No ? pulse : 0);
            view.optionHighlight.Alpha(cursor == DanSelectFlow.Choice.Option ? pulse : 0);
            view.yesOutline.enabled = cursor == DanSelectFlow.Choice.Yes;
            view.noOutline.enabled = cursor == DanSelectFlow.Choice.No;
        }
    }
}

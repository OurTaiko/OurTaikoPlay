using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace OurTaiko
{
    /// <summary>
    /// How a switch covers the screen: the default dark fade, the Nijiiro song-loading curtain, or
    /// 段位道場's loading cover (DanLoadingCover).
    /// </summary>
    public enum TransitionStyle { Fade, Curtain, Dan }

    /// <summary>
    /// One seat's part of a finished play, for the result screen: its result and the record saved and
    /// uploaded with it (null: not kept, as a ghost's lane).
    /// </summary>
    public readonly struct SeatResult
    {
        public readonly PlayResult Result;
        public readonly Online.PlayRecord Record;

        public SeatResult(PlayResult result, Online.PlayRecord record)
        {
            Result = result;
            Record = record;
        }
    }

    /// <summary>Global UI control, created before the first scene and retained across every load.</summary>
    public sealed partial class SceneSwitcher : MonoBehaviour
    {
        public const string GameScene = "Play.Single";
        public const string PracticeScene = "Play.Practice";
        /// <summary>Both seats play here once 2P has joined (issue #5).</summary>
        public const string DoublePlayScene = "Play.Double";
        public bool PracticeMode { get; set; }
        /// <summary>
        /// The sides with a player this credit: 1P, 2P (a player who joined alone with the 2P drum on
        /// Entry) or both. Entry seats them as it is left, and 2P may join a lone 1P in song select. A
        /// switcher that never passed Entry (a scene opened directly) has one player, on 1P.
        /// </summary>
        public IReadOnlyCollection<Side> Seated => seated;
        readonly HashSet<Side> seated = new HashSet<Side> { Side.P1 };
        public bool IsSeated(Side side) => seated.Contains(side);
        /// <summary>
        /// The side that leads what there is one of: a lone player's own side, 1P when two play. Its
        /// drum works the menus and every single-player mode, and its options, account and nameplate
        /// are the lone player's. InputManager.Lead follows it.
        /// </summary>
        public Side Lead => seated.Contains(Side.P1) ? Side.P1 : Side.P2;

        /// <summary>Seats these sides, and only these (1P alone when none is given).</summary>
        public void SetSeats(params Side[] sides)
        {
            seated.Clear();
            foreach (var side in sides) seated.Add(side);
            if (seated.Count == 0) seated.Add(Side.P1);
            InputManager.Lead = Lead;
        }

        /// <summary>A side joins the players already seated.</summary>
        public void Seat(Side side)
        {
            seated.Add(side);
            InputManager.Lead = Lead;
        }

        /// <summary>A single-player mode: the leading player stays, the other leaves (a lone 2P stays 2P).</summary>
        public void SeatLeadAlone() => SetSeats(Lead);
        public string SelectedPlayScene => PlaysBattle ? RpgPlayScene : PracticeMode ? PracticeScene : seated.Count == 2 || PlaysGhost || PlaysRemotePair ? DoublePlayScene : GameScene;
        /// <summary>
        /// Whether the play is a ghost battle; PlaysMulti below likewise for a room's round. The
        /// request's mode, where the scene it is played in has it (practice has neither).
        /// </summary>
        public bool PlaysGhost => Request?.Ghost != null && !PracticeMode;
        public bool PlaysMulti => Request?.Multi != null && !PracticeMode;
        public bool PlaysRemote => Request?.Remote != null && !PracticeMode;
        /// <summary>A remote play with a partner, who has a lane here; a player alone at a cabinet has a single play's.</summary>
        public bool PlaysRemotePair => PlaysRemote && !Request.Remote.IsAlone;
        /// <summary>How the last remote two-player song ended, for the result; null after any other play.</summary>
        public Remote.RemoteOutcome RemoteOutcome { get; internal set; }
        public static bool IsPlayScene(string scene) => scene == GameScene || scene == PracticeScene || scene == DoublePlayScene || scene == RpgPlayScene;
        public const string SongSelectScene = "CourseSelect.Enso", ResultScene = "Result.Enso", EntryScene = "Entry";
        /// <summary>The first scene and where Back falls back to.</summary>
        public const string MenuScene = EntryScene;
        public const string SongLoadingScene = "SongLoadingScene";
        /// <summary>The ゲーム設定 board's scene value in Entry; the board opens the settings overlay.</summary>
        public const string SettingScene = "GlobalSettingScene";
        /// <summary>The first scene: the title card shown while the built-in servers connect.</summary>
        public const string PresentedScene = "Presented";
        /// <summary>段位道場: Entry's board opens the course select; a course is played in Play.Dan.</summary>
        public const string DanSelectScene = "CourseSelect.Dan", DanPlayScene = "Play.Dan";
        public const string GhostSelectScene = "CourseSelect.Ghost";
        /// <summary>The course chosen on CourseSelect.Dan, for Play.Dan and the dan result; the ribbon returns to it.</summary>
        public DanCourseEntry SelectedDan { get; set; }
        /// <summary>The pack it was picked from (DanPack.Id), which the select opens on again; null before any was.</summary>
        public string SelectedDanPack { get; set; }
        /// <summary>
        /// The highest rank among that pack's courses (DanCourse.DanIndex), -1 for none; the select sets
        /// it as it starts a course. Passing that one first shows the result's 祝 popup.
        /// </summary>
        public int DanIndexMax { get; set; } = -1;
        /// <summary>The course being played: SongLoadingScene fills its charts, Play.Dan plays it.</summary>
        public DanRun CurrentDan { get; private set; }
        bool danLoadPending;
        public static SceneSwitcher Instance { get; private set; }
        public static Camera MainCamera { get; private set; }
        public static string CurrentScene { get; private set; } = "";
        public static string LastScene { get; private set; } = "";
        /// <summary>Raised once Unity has made another scene the active one.</summary>
        public static event EventHandler<(string NewScene, string OldScene)> OnSceneChanged;
        /// <summary>The scene the last switch left (CourseSelect.Dan plays its whole door intro only after Entry).</summary>
        public string FromScene { get; private set; } = "";

        [SerializeField] CanvasGroup transition;
        [SerializeField] TMP_Text loadingText;
        [SerializeField] SongTransition songTransition;
        [SerializeField] DanLoadingCover danCover;
        [SerializeField, Min(0.01f)] float closeDuration = 0.9f;
        [SerializeField, Min(0.01f)] float openDuration = 0.8f;

        /// <summary>
        /// What the play scenes play (PlayRequest): set by Play, PlayDan and the play mode switch, or by
        /// Select for a play scene opened directly. It stays for restarts; null before the first.
        /// </summary>
        public PlayRequest Request { get; private set; }
        /// <summary>Scene that started the current song; Back and the result screen return there.</summary>
        public string ReturnScene { get; private set; } = MenuScene;
        /// <summary>
        /// Each seat's result of the last play, in its board's place: 1P's first (a ghost battle: the
        /// lane above first). Null for a seat the play did not have.
        /// </summary>
        public PlayResult ResultOf(int seat) => seat < lastResults.Length ? lastResults[seat] : null;
        PlayResult[] lastResults = Array.Empty<PlayResult>();
        /// <summary>
        /// The song of the play that just ended, with each seat's record in completedRecords.
        /// Consumed once by ResultScene; reopening a result must not save or upload it again.
        /// </summary>
        SongDefinition completedSong;
        Online.PlayRecord[] completedRecords = Array.Empty<Online.PlayRecord>();
        /// <summary>global_data.last_difficulty for each seat (the course its cursor starts on).</summary>
        public int[] LastDifficulty { get; } = { -1, -1 };
        public bool IsSwitching { get; private set; }
        /// <summary>The whole screen is hidden: a closed curtain or dan cover, or the fade at full.</summary>
        public bool IsCovered => IsCurtainClosed || (transition != null && transition.alpha >= 0.999f);
        public bool IsCurtainClosed => songTransition != null && songTransition.IsClosed || danCover != null && danCover.IsClosed;
        public SongTransition Curtain => songTransition;
        public DanLoadingCover DanCover => danCover;
        /// <summary>
        /// Whether the scene must leave input alone: during a switch or a cover's animation, while
        /// covered, and while something over it has the keys.
        /// The settings overlay, and any layer over the scene (ModalLayers), take the keys while up.
        /// </summary>
        public bool IsInputBlocked => IsSwitching || IsCovered || (transitionTask != null && !transitionTask.IsCompleted) || SettingsOverlay.BlocksInput
            || ModalLayers.BlocksInput;
        /// <summary>Raised with the next scene's name as a switch begins, before the cover closes.</summary>
        public event Action<string> SceneChanging;

        Task switchTask, transitionTask;
        CancellationTokenSource transitionCancellation;
        /// <summary>Charts parsed by SongLoadingScene for the next play scene, one per seat, taken once.</summary>
        readonly TaikoChart[] preparedCharts = new TaikoChart[2];
        readonly SongDefinition[] preparedSongs = new SongDefinition[2];
        readonly string[] preparedCourses = new string[2];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null; MainCamera = null;
            CurrentScene = LastScene = "";
            OnSceneChanged = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap() => EnsureInstance();

        /// <summary>The switcher, made from the Resources/SceneSwitcher prefab when there is none yet.</summary>
        public static SceneSwitcher EnsureInstance()
        {
            if (Instance != null) return Instance;
            // Also handles entering Play mode with scene/domain reload disabled.
            var existing = FindAnyObjectByType<SceneSwitcher>();
            if (existing != null) { existing.Initialize(); return Instance; }
            var prefab = Skin.Load<SceneSwitcher>(nameof(SceneSwitcher));
            if (prefab == null) throw new InvalidOperationException("The global Resources/SceneSwitcher prefab is missing.");
            Skin.Instantiate(prefab).name = nameof(SceneSwitcher);
            return Instance;
        }

        void Awake() => Initialize();

        void Initialize()
        {
            if (Instance == this) return;
            if (Instance != null) { Destroy(gameObject); return; }
            if (transition == null || loadingText == null)
                throw new InvalidOperationException("SceneSwitcher requires its transition CanvasGroup and loading text.");
            Instance = this;
            DontDestroyOnLoad(gameObject);
            PlayerDefaults.NewRun();
            GameLanguages.NewRun();
            InputManager.Lead = Lead;
            SceneManager.activeSceneChanged -= OnUnitySceneChanged;
            SceneManager.activeSceneChanged += OnUnitySceneChanged;
            CurrentScene = SceneManager.GetActiveScene().name;
            MainCamera = Camera.main;
            SetTransitionState(false);
            if (songTransition != null) songTransition.Hide();
            if (danCover != null) danCover.Hide();
            var settings = SettingManager.EnsureInstance();
            settings.Changed -= ApplyDisplay;
            settings.Changed += ApplyDisplay;
            ApplyDisplay(settings.Settings);
        }

        /// <summary>VSync, frame interval and target frame rate come from Display settings (120 FPS default).</summary>
        static void ApplyDisplay(GameSettings settings) => settings.display.Apply();

        void OnUnitySceneChanged(Scene previous, Scene next)
        {
            LastScene = CurrentScene;
            CurrentScene = next.name;
            if (CurrentScene != RpgResultScene) ClearBattleResult();
            MainCamera = Camera.main;
            DisplayRefreshRate.Report();
            EventSystem.current?.SetSelectedGameObject(null);
            OnSceneChanged?.Invoke(this, (CurrentScene, LastScene));
        }

        /// <summary>
        /// Plays the request: SongLoadingScene prepares it under the curtain, then the play scene opens.
        /// A ghost battle, a room's round and a 演奏バトル song have one player, the leading one (a lone 2P stays 2P),
        /// and are never practice. A room's round returns to the room, any other play to the scene it
        /// was started from.
        /// </summary>
        public bool Play(PlayRequest request)
        {
            if (IsInputBlocked || request?.Song == null || request.Ghost is { Record: null }) return false;
            if (request.Ghost != null || request.Multi != null || request.Battle != null || request.Remote != null) { SeatLeadAlone(); PracticeMode = false; }
            if (request.Multi != null) MultiPick = false;
            // Each round, also of the same song loaded again, is drawn with a seed of its own.
            if (request.Remote != null) stagedSong = null;
            Select(request);
            ResetPendingPlay();
            if (request.Multi != null) ReturnScene = MultiRoomScene;
            else if (!IsPlayScene(CurrentScene) && CurrentScene != ResultScene && CurrentScene != SongLoadingScene && !string.IsNullOrEmpty(CurrentScene))
                ReturnScene = CurrentScene;
            LoadSelectedPlay();
            return true;
        }

        /// <summary>
        /// song_select.cpp select_song: the rainbow curtain closes, SongLoadingScene parses the chart and
        /// decodes the audio under it, then opens the selected play scene.
        /// </summary>
        void LoadSelectedPlay()
        {
            if (songTransition == null || !Application.CanStreamedLevelBeLoaded(SongLoadingScene)) { SwitchScene(SelectedPlayScene); return; }
            ShowSongOnCurtain(Request.Song);
            SwitchScene(SongLoadingScene, TransitionStyle.Curtain, false);
        }

        /// <summary>
        /// Nothing of an earlier play reaches the one about to load: no pending course load, no result
        /// still to be saved, no chart prepared for another play.
        /// </summary>
        void ResetPendingPlay()
        {
            danLoadPending = false;
            completedSong = null; completedRecords = Array.Empty<Online.PlayRecord>();
            RemoteOutcome = null;
            Array.Clear(preparedCharts, 0, preparedCharts.Length);
            Array.Clear(preparedSongs, 0, preparedSongs.Length);
            Array.Clear(preparedCourses, 0, preparedCourses.Length);
        }

        /// <summary>
        /// 段位道場: the loading cover closes over the course select (with the course's plaque) and
        /// SongLoadingScene prepares every song (downloading a server's first) before Play.Dan opens it.
        /// </summary>
        public bool PlayDan(DanCourseEntry entry)
        {
            if (IsInputBlocked || entry == null || !entry.IsPlayable) return false;
            CurrentDan?.Release();
            SelectedDan = entry;
            CurrentDan = new DanRun(entry);
            SeatLeadAlone(); PracticeMode = false;
            Select(new PlayRequest(entry.Songs[0].Song, entry.Songs[0].Course, PlayOptions.ForSeat(Lead.Index()).auto));
            ResetPendingPlay();
            ReturnScene = DanSelectScene;
            if (songTransition == null && danCover == null || !Application.CanStreamedLevelBeLoaded(SongLoadingScene)) { SwitchScene(DanPlayScene); return true; }
            danLoadPending = true;
            string language = GameLanguages.Interface;
            if (danCover != null) danCover.SetCourse(entry.Course.Title(language), entry.Course.Color);
            else songTransition.SetSong(entry.Course.Title(language), "");
            SwitchScene(SongLoadingScene, danCover != null ? TransitionStyle.Dan : TransitionStyle.Curtain, false);
            return true;
        }

        /// <summary>
        /// Result.Dan (P4) shows the last course played (LastDan below); without that scene the course
        /// select follows.
        /// </summary>
        public const string DanResultScene = "Result.Dan";
        public DanPlayResult LastDan { get; private set; }

        public void ShowDanResult(DanPlayResult result)
        {
            if (result == null || IsSwitching) return;
            LastDan = result;
            SwitchScene(Application.CanStreamedLevelBeLoaded(DanResultScene) ? DanResultScene : DanSelectScene);
        }

        /// <summary>SongLoadingScene asks once whether it is loading a course.</summary>
        public DanRun TakeDanLoad()
        {
            if (!danLoadPending) return null;
            danLoadPending = false;
            return CurrentDan;
        }

        /// <summary>
        /// Makes `request` what the play scenes play next, replacing everything of the one before (its
        /// mode, its folders' backdrops, practice's hand-over), without loading it. Each seat's side
        /// is decided here, alone or two together as the seats stand now.
        /// </summary>
        public void Select(PlayRequest request)
        {
            Request = request ?? throw new ArgumentNullException(nameof(request));
            request.DecideSides(Lead, seated.Count == 2);
            practiceEntry = request.PracticeEntry;
        }

        /// <summary>Writes the song's title and subtitle on the curtain.</summary>
        public void ShowSongOnCurtain(SongDefinition song)
        {
            if (songTransition == null || song == null) return;
            // The play scene reports an unreadable chart; the curtain just falls back to the asset name.
            try
            {
                var info = song.ReadDisplayInfo();
                songTransition.SetSong(info.Title, info.Subtitle);
            }
            catch (Exception) { songTransition.SetSong(song.name, ""); }
        }

        /// <summary>Shows the curtain parked on its title frame without the close (SongLoadingScene run directly).</summary>
        public void ParkCurtain()
        {
            if (songTransition == null || IsCovered) return;
            songTransition.Park();
        }

        /// <summary>The same for a course: its loading cover, closed at once.</summary>
        public void ParkDanCover()
        {
            if (IsCovered) return;
            if (danCover != null) danCover.Park();
            else ParkCurtain();
        }

        /// <summary>Download progress and errors on whichever cover is up.</summary>
        public void SetCoverStatus(string text, Color color)
        {
            if (danCover != null && danCover.IsVisible) danCover.SetStatus(text, color);
            else songTransition?.SetStatus(text, color);
        }

        /// <summary>Leaves the chart SongLoadingScene parsed for a seat's play scene.</summary>
        public void SetPreparedChart(SongDefinition song, string course, TaikoChart chart, int seat = 0)
        {
            preparedSongs[seat] = song; preparedCourses[seat] = course; preparedCharts[seat] = chart;
        }

        /// <summary>Takes a seat's prepared chart, once; null when it was prepared for another song or course.</summary>
        public TaikoChart TakePreparedChart(SongDefinition song, string course, int seat = 0)
        {
            var chart = preparedSongs[seat] == song && preparedCourses[seat] == course ? preparedCharts[seat] : null;
            preparedCharts[seat] = null; preparedSongs[seat] = null; preparedCourses[seat] = null;
            return chart;
        }
        /// <summary>
        /// The backdrop SongLoadingScene prepared for the song (its files are here to draw). It is
        /// kept, not taken: a restart of the same song plays on the same backdrop.
        /// </summary>
        SongDefinition stagedSong;
        StageChoice stagedChoice;

        public void SetPreparedStage(SongDefinition song, StageChoice choice)
        {
            stagedSong = song; stagedChoice = choice;
        }

        /// <summary>The backdrop prepared for the song; null when none was, or it was for another song.</summary>
        public StageChoice? PreparedStage(SongDefinition song) => song != null && stagedSong == song ? stagedChoice : (StageChoice?)null;

        /// <summary>The backdrop mode of the scene a play of the selected song is in.</summary>
        public StageMode SelectedStageMode => PracticeMode ? StageMode.Practice : SelectedPlayScene == DoublePlayScene ? StageMode.Double : StageMode.Single;

        public void Restart() => SwitchScene(SelectedPlayScene);
        public void ReturnToMenu() => SwitchScene(Application.CanStreamedLevelBeLoaded(ReturnScene) ? ReturnScene : MenuScene);
        /// <summary>A result with nothing to save (a result screen opened on its own).</summary>
        public void ShowResult(PlayResult result) => ShowResult(null, new SeatResult(result, null));

        /// <summary>The play of `song` has ended: each seat's result in its board's place, 1P's first.</summary>
        public void ShowResult(SongDefinition song, params SeatResult[] seats)
        {
            if (seats == null || seats.Length == 0 || seats[0].Result == null || IsSwitching) return;
            lastResults = Array.ConvertAll(seats, seat => seat.Result);
            completedSong = song; completedRecords = Array.ConvertAll(seats, seat => seat.Record);
            SwitchScene(ResultScene);
        }

        /// <summary>The records to keep with each seat's result (ResultOf), once.</summary>
        internal bool TakeCompletedPlay(out SongDefinition song, out IReadOnlyList<Online.PlayRecord> records)
        {
            song = completedSong; records = completedRecords;
            completedSong = null; completedRecords = Array.Empty<Online.PlayRecord>();
            return song != null;
        }

        /// <summary>Switches to a scene under the default fade cover.</summary>
        /// <param name="skipCover">The fade cover goes up over the old scene at once instead of fading.</param>
        /// <param name="skipReveal">The fade cover goes away from the new scene at once instead of fading.</param>
        /// <remarks>
        /// For a scene whose first
        /// picture is already black (CourseSelect.Dan's whole door intro after Entry), a fade-out
        /// would only fade black off black while the scene waits for it. Only the plain fade cuts:
        /// the song curtain and the dan doors always play.
        /// </remarks>
        public void SwitchScene(string sceneName, bool autoFadeOut = true, bool skipCover = false, bool skipReveal = false)
            => SwitchScene(sceneName, TransitionStyle.Fade, autoFadeOut, skipCover, skipReveal);
        /// <summary>The same under the cover of `style`; a failed switch is logged, not thrown.</summary>
        public async void SwitchScene(string sceneName, TransitionStyle style, bool autoFadeOut = true, bool skipCover = false, bool skipReveal = false)
        {
            try { await BeginSwitch(sceneName, Task.CompletedTask, autoFadeOut, style, null, skipCover, skipReveal); }
            catch (OperationCanceledException) { }
            catch (Exception error) { Log.Exception("Scene", error, this); }
        }

        public Task SwitchSceneAsync(string sceneName, bool autoFadeOut = true)
            => BeginSwitch(sceneName, Task.CompletedTask, autoFadeOut, TransitionStyle.Fade);

        /// <summary>
        /// Switches once `taskToRun` has finished under the closed cover; if it fails, the cover
        /// opens on the old scene again and the switch fails with it.
        /// </summary>
        public Task SwitchSceneAfterTaskAsync(string sceneName, Task taskToRun, bool autoFadeOut = true)
            => BeginSwitch(sceneName, taskToRun, autoFadeOut, TransitionStyle.Fade);

        public async Task<T> SwitchSceneAfterTaskAsync<T>(string sceneName, Task<T> taskToRun, bool autoFadeOut = true)
        {
            if (IsSwitching) throw new InvalidOperationException("A scene switch is already in progress.");
            await BeginSwitch(sceneName, taskToRun, autoFadeOut, TransitionStyle.Fade);
            return await taskToRun;
        }

        /// <summary>
        /// Loads the current scene anew behind the fade, for what it reads once: its texts' language, Entry's boards.
        /// A switch already under way stands: it loads its scene as things now are anyway.
        /// </summary>
        public async void Reload()
        {
            if (IsSwitching) return;
            try { await SwitchSceneAsync(CurrentScene); }
            catch (Exception error) { Log.Warn("Scene", error.Message); }
        }

        /// <summary>Runs `prepare` once the cover has closed, then loads the scene.</summary>
        public Task SwitchSceneAfterFadeAsync(string sceneName, Func<Task> prepare)
            => BeginSwitch(sceneName, Task.CompletedTask, true, TransitionStyle.Fade, prepare);

        /// <summary>
        /// Starts a switch, or returns the one already running. Fails for a scene that is not in
        /// Build Settings, or one this game does not offer (Offers).
        /// </summary>
        Task BeginSwitch(string sceneName, Task preparation, bool autoFadeOut, TransitionStyle style, Func<Task> afterFade = null,
            bool skipCover = false, bool skipReveal = false)
        {
            if (IsSwitching) return switchTask;
            if (preparation == null) return Task.FromException(new ArgumentNullException(nameof(preparation)));
            if (string.IsNullOrWhiteSpace(sceneName) || !Application.CanStreamedLevelBeLoaded(sceneName))
                return Task.FromException(new ArgumentException("Scene is not enabled in Build Settings: " + sceneName, nameof(sceneName)));
            if (!Offers(sceneName))
                return Task.FromException(new InvalidOperationException("This game does not offer " + sceneName + ": its mode is switched off, or no battle series is installed"));
            IsSwitching = true;
            var completion = new TaskCompletionSource<bool>();
            switchTask = completion.Task;
            _ = CompleteSwitchAsync(completion, sceneName, preparation, autoFadeOut, style, afterFade, skipCover, skipReveal);
            return switchTask;
        }

        async Task CompleteSwitchAsync(TaskCompletionSource<bool> completion, string sceneName, Task preparation, bool autoFadeOut, TransitionStyle style, Func<Task> afterFade,
            bool skipCover, bool skipReveal)
        {
            try { await SwitchSceneInternalAsync(sceneName, preparation, autoFadeOut, style, afterFade, skipCover, skipReveal); completion.TrySetResult(true); }
            catch (OperationCanceledException) { completion.TrySetCanceled(); }
            catch (Exception error) { completion.TrySetException(error); }
        }

        /// <summary>
        /// The switch itself: announces it (SceneChanging), closes the cover, waits for the
        /// preparation, loads the scene and opens the cover again unless `autoFadeOut` is off.
        /// </summary>
        async Task SwitchSceneInternalAsync(string sceneName, Task preparation, bool autoFadeOut, TransitionStyle style, Func<Task> afterFade,
            bool skipCover, bool skipReveal)
        {
            var lifetime = destroyCancellationToken;
            try
            {
                EventSystem.current?.SetSelectedGameObject(null);
                SceneChanging?.Invoke(sceneName);
                SetLoadingText("");
                await StartTransitionAsync(true, style, skipCover);
                GameLanguages.EnterScene(sceneName);
                while (!preparation.IsCompleted) await Awaitable.NextFrameAsync(lifetime);
                await preparation;
                if (afterFade != null) await afterFade();
                lifetime.ThrowIfCancellationRequested();
                FromScene = CurrentScene;
                Log.Info("Scene", FromScene + " → " + sceneName);
                var operation = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
                if (operation == null) throw new InvalidOperationException("Could not load scene: " + sceneName);
                while (!operation.isDone) await Awaitable.NextFrameAsync(lifetime);
                // MajdataPlay waits for target initialization, then another 50 ms before opening.
                await Awaitable.NextFrameAsync(lifetime);
                double openAt = GameTimeline.FrameTime + 0.05f;
                while (GameTimeline.FrameTime < openAt) await Awaitable.NextFrameAsync(lifetime);
                if (autoFadeOut) await StartTransitionAsync(false, cut: skipReveal);
            }
            catch
            {
                // A failed/cancelled preparation must not strand the old scene behind the cover.
                if (!lifetime.IsCancellationRequested) await StartTransitionAsync(false);
                throw;
            }
            finally { IsSwitching = false; }
        }

        /// <summary>Naming matches MajdataPlay: FadeIn closes the cover; FadeOut reveals the scene.</summary>
        public async void FadeIn() => await ObserveTransitionAsync(FadeInAsync());
        public async void FadeOut() => await ObserveTransitionAsync(FadeOutAsync());
        public async Task FadeInAsync()
        {
            if (IsSwitching) await switchTask;
            SetLoadingText("");
            await StartTransitionAsync(true, TransitionStyle.Fade);
        }
        public async Task FadeOutAsync()
        {
            if (IsSwitching) await switchTask;
            await StartTransitionAsync(false);
        }
        async Task ObserveTransitionAsync(Task task)
        {
            try { await task; }
            catch (OperationCanceledException) { }
            catch (Exception error) { Log.Exception("Scene", error, this); }
        }

        public void SetLoadingText(string text) => SetLoadingText(text, Color.white);
        public void SetLoadingText(string text, Color color)
        {
            loadingText.text = text;
            loadingText.color = color;
        }

        /// <summary>
        /// Closes or opens the cover, in the given style when closing; `cut` sets the plain fade at
        /// once instead of animating it.
        /// A cover keeps its style until it opens: a parked curtain stays closed for the next
        /// switch and is the one that opens over the new scene.
        /// </summary>
        Task StartTransitionAsync(bool closing, TransitionStyle style = TransitionStyle.Fade, bool cut = false)
        {
            if (closing && IsCurtainClosed) return transitionTask = Task.CompletedTask;
            transitionCancellation?.Cancel();
            transitionCancellation?.Dispose();
            transitionCancellation = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            bool dan = danCover != null && (closing ? style == TransitionStyle.Dan : danCover.IsVisible);
            if (dan) return transitionTask = danCover.PlayAsync(closing, transitionCancellation.Token);
            bool curtain = songTransition != null && (closing ? style == TransitionStyle.Curtain : songTransition.IsVisible);
            if (!curtain && cut)
            {
                SetTransitionState(closing);
                return transitionTask = Task.CompletedTask;
            }
            // The curtain's own full-screen raycast target blocks clicks while it is shown.
            return transitionTask = curtain ? songTransition.PlayAsync(closing, transitionCancellation.Token)
                : AnimateTransitionAsync(closing, transitionCancellation.Token);
        }

        async Task AnimateTransitionAsync(bool closing, CancellationToken cancellation)
        {
            transition.gameObject.SetActive(true);
            transition.blocksRaycasts = true;
            float from = transition.alpha, to = closing ? 1 : 0;
            float duration = closing ? closeDuration : openDuration;
            double started = GameTimeline.FrameTime;
            while (!Mathf.Approximately(from, to) && GameTimeline.FrameTime - started < duration)
            {
                float progress = Mathf.Clamp01((float)((GameTimeline.FrameTime - started) / duration));
                // The same OutQuint curve and real-time durations as MajdataPlay, in pure C#.
                transition.alpha = Mathf.Lerp(from, to, 1 - Mathf.Pow(1 - progress, 5));
                await Awaitable.NextFrameAsync(cancellation);
            }
            SetTransitionState(closing);
        }

        void SetTransitionState(bool closed)
        {
            transition.alpha = closed ? 1 : 0;
            transition.interactable = false;
            transition.blocksRaycasts = closed;
            transition.gameObject.SetActive(closed);
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            SceneManager.activeSceneChanged -= OnUnitySceneChanged;
            if (SettingManager.Instance != null) SettingManager.Instance.Changed -= ApplyDisplay;
            transitionCancellation?.Cancel();
            transitionCancellation?.Dispose();
            Instance = null; MainCamera = null;
            InputManager.Lead = Side.P1;
        }
    }
}

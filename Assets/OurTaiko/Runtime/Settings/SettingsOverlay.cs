using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace OurTaiko
{
    /// <summary>
    /// The settings overlay, opened over the current scene (Entry's ゲーム設定 board) and kept across
    /// loads like SceneSwitcher. While it is open SceneSwitcher.IsInputBlocked is true, so the scene
    /// underneath ignores its keys. Drum keys and the menu keys drive SettingsNavigator; held keys
    /// repeat, faster the longer they are held. Each change is saved at once through SettingManager,
    /// except in the middle of a gesture (a slider drag, a held stepper or arrow key): those apply at
    /// once and are written when the gesture ends, so a drag is not a file write per frame.
    /// Closing applies pending audio device changes by reloading the scene behind the fade, like the
    /// old settings scene did on its way back to Entry.
    /// </summary>
    public sealed class SettingsOverlay : MonoBehaviour
    {
        public const string ResourceName = "SettingsOverlay";
        public const float RepeatDelay = 0.35f;
        /// <summary>Seconds between repeats after a key or stepper has been held this long.</summary>
        public static float RepeatInterval(float heldFor) => heldFor > 1.5f ? 0.025f : heldFor > 0.8f ? 0.05f : 0.09f;

        public static SettingsOverlay Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.Navigator != null;
        /// <summary>
        /// Whether the overlay takes the keys: while open, and also the frame it closed on, so the
        /// key that closed it does not act in the scene below.
        /// </summary>
        public static bool BlocksInput => IsOpen || Time.frameCount <= closedFrame;
        static int closedFrame = -1;
        /// <summary>The settings being edited while the overlay is open, else the saved ones.</summary>
        public static GameSettings CurrentSettings => Instance?.Navigator?.Settings ?? SettingManager.EnsureInstance().Settings;
        public static SettingRow CurrentRow(int index)
        {
            var page = Instance?.Navigator?.Page;
            return page != null && index >= 0 && index < page.Rows.Count ? page.Rows[index] : null;
        }

        public AudioClip don, ka, previewVoice;
        [Tooltip("The play scenes' touch drum picture, shown over the overlay while the Drumpad Layout or Size row is focused.")]
        public Sprite touchDrum;

        public SettingsNavigator Navigator { get; private set; }
        public SettingsOverlayView View { get; private set; }
        /// <summary>The footer's message: how an action went, or why the audio device could not change.</summary>
        public string Status => status;
        public event Action Closed;

        AudioSource sfx;
        string status = "";
        int openFrame = -1;
        InputKey? held;
        float heldAt, nextRepeat;
        /// <summary>A change applied during a gesture, to be written when the gesture ends.</summary>
        bool writePending;
        /// <summary>The row of the running settings action (by id: rows are rebuilt on every change); closing cancels it.</summary>
        string runningId;
        CancellationTokenSource actionCancel;

        /// <summary>What the game's files take, for the Storage page; null until they are measured, once each time the overlay is open.</summary>
        public StorageUsage Storage { get; private set; }
        CancellationTokenSource measuring;
        /// <summary>Don was pressed once on Clear Cache; the next press clears it.</summary>
        bool clearAsked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Instance = null; closedFrame = -1; }

        public static SettingsOverlay EnsureInstance()
        {
            if (Instance != null) return Instance;
            var prefab = Skin.Load<SettingsOverlay>(ResourceName);
            var overlay = prefab != null ? Skin.Instantiate(prefab) : new GameObject().AddComponent<SettingsOverlay>();
            overlay.name = nameof(SettingsOverlay);
            return overlay;
        }

        /// <summary>Opens over the current scene; does nothing while already open.</summary>
        public static SettingsOverlay Open()
        {
            var overlay = EnsureInstance();
            if (overlay.Navigator == null) overlay.Show();
            return overlay;
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.activeSceneChanged += OnSceneChanged;
            L10n.LanguageChanged += OnLanguageChanged;
            SiteLines.Changed += OnServerLineChanged;
            sfx = GetComponent<AudioSource>() ?? gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            var canvas = new GameObject("Canvas", typeof(RectTransform));
            canvas.transform.SetParent(transform, false);
            View = canvas.AddComponent<SettingsOverlayView>();
            View.TouchDrum = touchDrum;
            View.Build();
            View.TapPage = i => Run(() => Navigator.TapPage(i));
            View.TapRow = i => Run(() => Navigator.TapRow(i));
            View.OpenRow = i => Run(() => Navigator.OpenRow(i));
            View.SetRow = (i, value) => Run(() => Navigator.SetRow(i, value));
            View.DragRow = (i, value) => Run(() => Navigator.SetRow(i, value), continuous: true);
            View.TapSheet = i => Run(() => Navigator.TapSheet(i));
            View.TapShade = () => { if (Navigator != null && Navigator.Zone is SettingsZone.Sheet or SettingsZone.Capture) Run(() => Navigator.Back()); };
        }

        /// <summary>
        /// A scene loaded underneath (not through the overlay) takes the overlay with the old scene,
        /// closing it like Close() does; pending device changes apply once that switch is over.
        /// </summary>
        void OnSceneChanged(Scene from, Scene to)
        {
            if (Navigator != null) Dismiss();
        }

        /// <summary>
        /// A new language (the System Language row) redraws the open overlay in it at once: the pages
        /// read their text again on refresh, and the view rebuilds rows whose text changed.
        /// </summary>
        void OnLanguageChanged()
        {
            if (Navigator == null) return;
            Navigator.Refresh();
            View.Relabel();
            ShowAccounts();
            Refresh();
        }

        /// <summary>The server line's row says which one is in use, which an automatic choice settles later.</summary>
        void OnServerLineChanged()
        {
            if (Navigator == null) return;
            Navigator.Refresh();
            ShowAccounts();
            Refresh();
        }

        void OnDestroy()
        {
            SceneManager.activeSceneChanged -= OnSceneChanged;
            L10n.LanguageChanged -= OnLanguageChanged;
            SiteLines.Changed -= OnServerLineChanged;
            if (Instance == this) Instance = null;
            actionCancel?.Cancel();
            measuring?.Cancel();
        }

        /// <summary>The language when the overlay opened; closing it in another language reloads the scene.</summary>
        string openedLanguage;
        /// <summary>Whether Entry had the boards of what is not announced then; closing it otherwise reloads Entry.</summary>
        (bool Remote, bool World) openedBoards;
        static (bool, bool) BoardsOf(GameSettings settings) => (settings.general.remoteTwoPlayer, settings.general.worldMode);

        void Show()
        {
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            LinuxAudioDevices.Forget();
#endif
            Navigator = new SettingsNavigator(SettingsCatalog.Pages(SoundSettings.Platform), SettingManager.EnsureInstance().Settings);
            openedLanguage = L10n.Language;
            openedBoards = BoardsOf(Navigator.Settings);
            ResetCodes();
            status = "";
            clearAsked = false;
            openFrame = Time.frameCount;
            held = null;
            View.Open();
            if (don != null && ka != null) sfx.PrepareAudioEffects(don, ka);
            ShowAccounts();
            Refresh();
        }

        void Refresh()
        {
            if (Navigator == null) return;
            ShowStorage();
            bool pending = false;
            string banner = Navigator.Page?.Banner switch
            {
                SettingBanner.AudioOutput => OutputBanner(out pending),
                SettingBanner.Accounts => SettingsCatalog.AccountNotice(SeatName(0), SeatName(1)),
                _ => null,
            };
            View.Show(Navigator, status, banner, pending);
        }

        /// <summary>The Sound page's banner: the output in use, and whether a change of it waits for the overlay to close.</summary>
        static string OutputBanner(out bool pending)
        {
            var engine = AudioEngine.Instance;
            pending = engine != null && engine.HasPendingDeviceChanges;
            if (engine == null) return null;
            string sound = !engine.Available ? T("audio.none", engine.Failure)
                : engine.Silent ? T("audio.silent", engine.Failure)
                : SettingsCatalog.OutputStatus(engine.Backend, engine.ExclusiveDevice, engine.ExclusiveFailure);
            return pending ? sound + "   ·   " + T("audio.pending") : sound;
        }

        /// <summary>What the account signed in at a seat is called; null for a guest's seat.</summary>
        static string SeatName(int seat)
        {
            var account = OnlineManager.EnsureInstance().Accounts.Seats[seat];
            return !account.IsSignedIn ? null : account.Nickname.Length > 0 ? account.Nickname : account.Username;
        }

        /// <summary>The sign-out rows show who is signed in; the header shows both seats.</summary>
        void ShowAccounts()
        {
            View.ShowSeats(SeatName(0), SeatName(1));
            foreach (var row in Navigator.AllPages.SelectMany(p => p.Rows))
                if (row.ActionId != null && row.ActionId.StartsWith(SettingsCatalog.SignOut) && row.Id != runningId)
                {
                    string name = SeatName(row.ActionId[SettingsCatalog.SignOut.Length] - '0');
                    row.Status = name != null ? T("status.signedIn", name) : T("status.notSignedIn");
                }
        }

        /// <summary>
        /// The Clear Cache row shows how much it would free. The files are measured the first time
        /// the page is shown.
        /// </summary>
        void ShowStorage()
        {
            if (Navigator.Page?.Id != SettingsCatalog.Storage) return;
            if (measuring == null) MeasureStorage();
            var row = RowById(SettingsCatalog.ClearCache);
            if (row.Id == runningId) return;
            row.Status = Storage == null ? T("storage.measuring") : Storage.Clearable == 0 ? T("storage.nothing") : ByteSize.Text(Storage.Clearable);
        }

        /// <summary>Measures the files on a worker thread; what was measured before is shown until then.</summary>
        async void MeasureStorage()
        {
            measuring?.Cancel();
            var cancel = measuring = new CancellationTokenSource();
            var storage = GameStorage.Current();
            try
            {
                var usage = await Task.Run(() => storage.Measure(cancel.Token));
                if (this == null || cancel.IsCancellationRequested) return;
                Storage = usage;
                Refresh();
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { Log.Exception("Settings", error); }
        }

        void Update()
        {
            if (Navigator == null) return;
            if (writePending && held == null && !PointerPressed) Save(continuous: false);
            if (runningId != null)
            {
                string activity = OnlineManager.EnsureInstance().Activity;
                if (activity.Length > 0 && status != activity) { status = activity; Refresh(); }
            }
            var switcher = SceneSwitcher.Instance;
            if (switcher != null && (switcher.IsSwitching || switcher.IsCovered)) return;
            // The key that opened the overlay must not also act in it.
            if (Time.frameCount <= openFrame) return;
            if (Navigator.Zone == SettingsZone.Capture)
            {
                if (Keyboard.current == null) return;
                foreach (var key in Keyboard.current.allKeys)
                    if (key.wasPressedThisFrame) { Handle(Navigator.CaptureKey(key.keyCode)); break; }
                return;
            }

            if (EnterCode()) return;
            if (Down(InputKey.LeftDon) || Down(InputKey.RightDon) || Down(InputKey.Confirm)) Confirm();
            else if (Down(InputKey.Back)) Back();
            else if (Press(InputKey.LeftKa) || Press(InputKey.MenuUp)) Move(-1, repeating);
            else if (Press(InputKey.RightKa) || Press(InputKey.MenuDown)) Move(1, repeating);
            else if (Press(InputKey.MenuLeft)) Side(-1, repeating);
            else if (Press(InputKey.MenuRight)) Side(1, repeating);
            if (held is InputKey key0 && !InputManager.GetKey(key0)) held = null;
        }

        readonly SecretCode remoteCode = SecretCode.RemoteTwoPlayer, worldCode = SecretCode.WorldMode;
        void ResetCodes() { remoteCode.Reset(); worldCode.Reset(); }

        /// <summary>
        /// Feeds the sidebar's arrows and the A and B keys to the SecretCodes, which show or hide remote
        /// two-player play and world mode. The arrows move through the sidebar all the same.
        /// </summary>
        /// <returns>Whether the press was a code's alone.</returns>
        bool EnterCode()
        {
            if (Navigator.Zone != SettingsZone.Rail) { ResetCodes(); return false; }
            SecretCode.Press? press = Down(InputKey.MenuUp) ? SecretCode.Press.Up : Down(InputKey.MenuDown) ? SecretCode.Press.Down
                : Down(InputKey.MenuLeft) ? SecretCode.Press.Left : Down(InputKey.MenuRight) ? SecretCode.Press.Right
                : Keyboard.current?.aKey.wasPressedThisFrame == true ? SecretCode.Press.A
                : Keyboard.current?.bKey.wasPressedThisFrame == true ? SecretCode.Press.B : (SecretCode.Press?)null;
            if (press == null) return false;
            bool letter = (remoteCode.TakesLetters || worldCode.TakesLetters) && press is SecretCode.Press.A or SecretCode.Press.B;
            bool remote = remoteCode.Enter(press.Value), world = worldCode.Enter(press.Value);
            if (!remote && !world) return letter;
            Navigator.Edit(settings =>
            {
                if (remote) settings.general.remoteTwoPlayer = !settings.general.remoteTwoPlayer;
                else settings.general.worldMode = !settings.general.worldMode;
            });
            Save(continuous: false);
            Play(don);
            var general = Navigator.Settings.general;
            status = T(remote ? general.remoteTwoPlayer ? "status.remoteShown" : "status.remoteHidden" : general.worldMode ? "status.worldShown" : "status.worldHidden");
            Refresh();
            return true;
        }

        /// <summary>
        /// The keys' actions, also for tests, this and the three below: don, ka (left -1, right +1),
        /// left/right arrows and Back.
        /// </summary>
        public void Confirm() => Run(() => Navigator.Confirm());
        public void Move(int delta, bool repeat = false) => Run(() => Navigator.Move(delta, repeat));
        public void Side(int delta, bool repeat = false) => Run(() => Navigator.Side(delta), continuous: repeat);
        public void Back() => Run(() => Navigator.Back());

        static bool Down(InputKey key) => InputManager.GetKeyDown(key);
        static bool PointerPressed => Mouse.current?.leftButton.isPressed == true || Touchscreen.current?.primaryTouch.press.isPressed == true;

        /// <summary>Whether the last Press was a held key's repeat.</summary>
        bool repeating;
        /// <summary>A first press, or a repeat while the same key is held (then repeating is set).</summary>
        bool Press(InputKey key)
        {
            float now = Time.unscaledTime;
            repeating = false;
            if (InputManager.GetKeyDown(key)) { held = key; heldAt = now; nextRepeat = now + RepeatDelay; return true; }
            if (held != key || !InputManager.GetKey(key) || now < nextRepeat) return false;
            nextRepeat = now + RepeatInterval(now - heldAt);
            repeating = true;
            return true;
        }

        /// <summary>Does one navigator action and what its result asks for (Handle).</summary>
        /// <param name="continuous">
        /// The action is part of a gesture that is still going on (a drag, a held key).
        /// </param>
        void Run(Func<SettingsNavigator.Result> action, bool continuous = false)
        {
            if (Navigator == null) return;
            var zone = Navigator.Zone;
            var result = action();
            if (result != SettingsNavigator.Result.None && result != SettingsNavigator.Result.Action) status = "";
            Handle(result, zone, continuous);
        }

        /// <summary>
        /// What a navigator result asks for: its sound, saving a change, running an action or
        /// closing, then the redraw. `from` is the zone the focus was in before the action.
        /// </summary>
        void Handle(SettingsNavigator.Result result, SettingsZone? from = null, bool continuous = false)
        {
            if (result == SettingsNavigator.Result.None || Navigator == null) return;
            if (result != SettingsNavigator.Result.Action) clearAsked = false;
            switch (result)
            {
                case SettingsNavigator.Result.Bumped:
                    // Toward the end the list stopped at: down for the last entry, up for the first.
                    View.Bump(Navigator.Zone == SettingsZone.Rail ? (Navigator.PageIndex == 0 ? -1 : 1)
                        : Navigator.Zone == SettingsZone.Sheet ? (Navigator.SheetIndex == 0 ? -1 : 1)
                        : Navigator.Zone == SettingsZone.Rows && Navigator.Row != null && !Navigator.Row.IsAdjustable ? (Navigator.RowIndex == 0 ? -1 : 1) : 0);
                    break;
                case SettingsNavigator.Result.Moved:
                    Play(ka);
                    break;
                case SettingsNavigator.Result.Changed:
                    Save(continuous);
                    var row = Navigator.Row;
                    if (row?.Preview is AudioGroup group && PreviewClip(group) is AudioClip preview) sfx.PlayAudioOneShot(preview, group);
                    else Play(row?.Kind == SettingKind.Slider || from == SettingsZone.Rows && row?.IsAdjustable == true ? ka : don);
                    break;
                case SettingsNavigator.Result.Action:
                    Play(don);
                    RunAction(Navigator.Row, Navigator.PendingAction);
                    break;
                case SettingsNavigator.Result.Close:
                    Play(don);
                    Close();
                    return;
                default:
                    Play(don);
                    break;
            }
            Refresh();
        }

        /// <summary>Applies the navigator's settings; writes them too unless a gesture is still changing them.</summary>
        void Save(bool continuous)
        {
            var manager = SettingManager.EnsureInstance();
            if (continuous) manager.Stage(Navigator.Settings);
            else manager.Set(Navigator.Settings);
            writePending = continuous;
        }

        /// <summary>
        /// Closes the overlay.
        /// Leaves the scene underneath as it was, unless the audio device changed: then the scene
        /// reloads behind the fade while the new output starts.
        /// </summary>
        public void Close()
        {
            if (Navigator != null) Dismiss();
        }

        /// <summary>
        /// Closes: writes the settings, cancels the running action, hides the view, then applies
        /// pending audio device changes or reloads the scene for a new language or Entry's boards.
        /// </summary>
        void Dismiss()
        {
            SettingManager.EnsureInstance().Set(Navigator.Settings);
            bool boardsChanged = BoardsOf(Navigator.Settings) != openedBoards && SceneSwitcher.CurrentScene == SceneSwitcher.EntryScene;
            writePending = false;
            // The cancelled action is over as far as the overlay is concerned: a reopened overlay may
            // run the next one at once, and the old task leaves everything alone when it returns.
            actionCancel?.Cancel();
            actionCancel = null;
            runningId = null;
            measuring?.Cancel();
            measuring = null;
            Storage = null;
            Navigator = null;
            held = null;
            closedFrame = Time.frameCount;
            View.Close();
            var engine = AudioEngine.Instance;
            if (engine != null && engine.HasPendingDeviceChanges) ApplyAudio(engine);
            else if (L10n.Language != openedLanguage || boardsChanged) ReloadScene();
            Closed?.Invoke();
        }

        /// <summary>
        /// Screens built in code read their text once, so a new language reloads the scene underneath, as
        /// a new audio device does; Entry makes its boards once, too. A switch that is already under way (it closed the overlay) loads the
        /// next scene in the new language anyway.
        /// </summary>
        void ReloadScene()
        {
            var switcher = SceneSwitcher.EnsureInstance();
            if (switcher != null) switcher.Reload();
        }

        /// <summary>
        /// Applies the pending audio device changes while the current scene reloads behind the
        /// fade. When that fails, the overlay opens again on the Sound page with the reason.
        /// </summary>
        async void ApplyAudio(AudioEngine engine)
        {
            var switcher = SceneSwitcher.EnsureInstance();
            try
            {
                // A switch already under way (the one that dismissed the overlay) finishes first;
                // the scene it loaded is then reloaded with the new device.
                while (switcher != null && switcher.IsSwitching)
                {
                    await Awaitable.NextFrameAsync();
                    if (this == null) return;
                }
                await switcher.SwitchSceneAfterFadeAsync(SceneSwitcher.CurrentScene, () => engine.ApplyPendingSettingsAsync());
            }
            catch (Exception error)
            {
                // ApplyPendingSettingsAsync restored the previous device but stopped every sound:
                // reload the scene for its music, then reopen on Sound with the reason.
                Log.Warn("Audio", error.Message);
                try { await switcher.SwitchSceneAsync(SceneSwitcher.CurrentScene); }
                catch (Exception reload) { Log.Warn("Scene", reload.Message); }
                if (this == null || Navigator != null) return;
                Show();
                var pages = Navigator.Pages.ToList();
                int soundPage = pages.FindIndex(p => p.Banner == SettingBanner.AudioOutput);
                Navigator.Move(soundPage >= 0 ? soundPage : pages.FindIndex(p => p.Id == SettingsCatalog.Sidebar));
                Navigator.Confirm();
                status = error.Message;
                Refresh();
            }
        }

        /// <summary>
        /// Runs an action row (refreshing the song list or the login, signing a seat out, clearing the
        /// cache), one at a time: its row shows the progress and the footer how it went. Clearing asks
        /// for a second press: a don too many on the way into the page must not clear it.
        /// </summary>
        async void RunAction(SettingRow row, string action)
        {
            var online = OnlineManager.EnsureInstance();
            if (runningId != null || online.IsBusy) { status = T("status.busy"); Refresh(); return; }
            if (action == SettingsCatalog.ClearCache && !clearAsked)
            {
                clearAsked = Storage != null && Storage.Clearable > 0;
                status = T(clearAsked ? "storage.confirm" : Storage == null ? "storage.measuring" : "storage.nothing");
                Refresh();
                return;
            }
            clearAsked = false;
            bool account = action.StartsWith(SettingsCatalog.SignOut);
            int seat = account ? action[action.Length - 1] - '0' : 0;
            runningId = row.Id;
            row.Status = T("status.working");
            Refresh();
            actionCancel = new CancellationTokenSource();
            var cancel = actionCancel;
            try
            {
                if (action == SettingsCatalog.RefreshSongList)
                {
                    await online.LoadSongListAsync(cancel.Token);
                    status = online.SongListSummary;
                }
                else if (action == SettingsCatalog.ClearCache)
                {
                    var (freed, left) = await GameStorage.Current().ClearAsync(cancel.Token);
                    status = left > 0 ? T("storage.clearedSome", ByteSize.Text(freed), left) : T("storage.cleared", ByteSize.Text(freed));
                    if (this != null && !cancel.IsCancellationRequested) MeasureStorage();
                }
                else if (account)
                {
                    bool was = online.Accounts.Seats[seat].IsSignedIn;
                    await online.SignOutAsync(seat, cancel.Token);
                    status = T(was ? "status.signedOut" : "status.seatNotSignedIn", seat + 1);
                }
                else
                {
                    await online.LoginAsync(cancel.Token);
                    status = online.LoginSummary;
                }
            }
            catch (Exception error) when (!cancel.IsCancellationRequested) { status = error.Message; Log.Exception("Settings", error); }
            catch (Exception) { }
            bool cancelled = cancel.IsCancellationRequested;
            cancel.Dispose();
            if (actionCancel == cancel) actionCancel = null;
            // Cancelled means the overlay was dismissed meanwhile, which already cleared the action.
            if (this == null || cancelled) return;
            runningId = null;
            (RowById(row.Id) ?? row).Status = account ? "" : T("status.done");
            if (Navigator == null) return;
            ShowAccounts();
            Refresh();
        }

        static string T(string key) => SettingsCatalog.T(key);
        static string T(string key, params object[] args) => SettingsCatalog.T(key, args);

        SettingRow RowById(string id) => Navigator?.AllPages.SelectMany(p => p.Rows).FirstOrDefault(r => r.Id == id);

        /// <summary>What a volume row plays through its group when it changes; null when there is no clip for it.</summary>
        AudioClip PreviewClip(AudioGroup group) => group switch
        {
            AudioGroup.Drum => don,
            AudioGroup.Voice => previewVoice,
            _ => null,
        };

        void Play(AudioClip clip)
        {
            if (sfx != null && clip != null) sfx.PlayAudioOneShot(clip);
        }

        /// <summary>
        /// The menu's drum sounds for another layer drawn in code over the scenes (LoginPanel),
        /// which has no clips of its own: the don of a choice taken, or the ka of a move.
        /// </summary>
        public void PlayMenuSound(bool taken) => Play(taken ? don : ka);
    }
}

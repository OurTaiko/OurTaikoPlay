using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The song select's state and rules (the view model), after MajdataPlay's split of SongStorage
    /// (collections and cursor, kept across scenes) and ListManager (input and flow) from the
    /// CoverListManager/displayers that draw. It owns the wheel items, the focus, the phase, the open
    /// folder, the course cursor and the 演奏オプション menu, and every command the drum, keys and
    /// touch reach. SongSelectScene draws it: it follows the events below with its own animations,
    /// sounds and preview, and reports back only what the screen decides (CourseReady, OptionsHidden).
    /// A global singleton like OnlineManager; Load rebuilds the wheel each time song select opens.
    /// </summary>
    public sealed partial class SongSelectManager : MonoBehaviour
    {
        public enum State { Browsing, CourseSelect, Decided }
        public enum ItemKind { Song, Folder, Back, Search, Random }
        public enum Sound { Don, Ka, UraSwitch, Skip }
        public enum Voice { StartSong, Options, StartSong2P, Options2P, SecondJoined }
        public enum FocusReason { Navigate, FolderOpened, FolderClosed }

        /// <summary>
        /// One board on the wheel. Folder is the folders[] index of a folder board, of the folder a
        /// もどる board closes (-1: the root もどる), of the folder a song was opened from, or of the
        /// folder a ランダム board draws from.
        /// </summary>
        public sealed class WheelItem
        {
            public ItemKind Kind;
            public SongDefinition Song;
            public SongInfo Info;
            public int Folder = -1;
            /// <summary>A song wears its folder's genre (the box.def or category it came from), else its own.</summary>
            public int Genre;
            /// <summary>In a room's draw: whose pick this board is.</summary>
            public RoomPick Pick;
        }

        /// <summary>Boards a folder open/close took off the wheel and put on it; Added start on Anchor's slot.</summary>
        public sealed class FolderChange
        {
            public WheelItem Anchor;
            public readonly List<WheelItem> Removed = new List<WheelItem>(), Added = new List<WheelItem>();
        }

        /// <summary>
        /// CSongDict.tReinsertBackButtons: an open folder starts with もどる, and another comes before
        /// every seventh board after it. A folder's ランダム board follows each of them.
        /// </summary>
        const int BackEvery = 7;
        public static string BackLabel => L10n.Get("Common", "back");
        public static string RandomLabel => L10n.Get("Menu", "select.random");
        /// <summary>
        /// A ランダム board draws one of its folder's songs: a number below the count it is given.
        /// Tests put their own in its place.
        /// </summary>
        public Func<int, int> Draw = count => UnityEngine.Random.Range(0, count);
        /// <summary>The wheel is on its way to the song a ランダム board drew; its courses open when it is there.</summary>
        public bool IsDrawing { get; private set; }

        public static SongSelectManager Instance { get; private set; }

        /// <summary>The local songs (LocalSongLibrary) at the top of the Local folder.</summary>
        public SongDefinition[] Songs { get; private set; } = Array.Empty<SongDefinition>();
        /// <summary>
        /// The Local source folder's key; ServerKey below gives a server's.
        /// The root lists one folder per source: Local (the local songs and box.def folders), then each
        /// server (its categories and playlists), then the offline cache of each server that is not
        /// connected (its categories, marked as cache). A source with nothing to show has no folder.
        /// </summary>
        public const string LocalKey = "source:local";
        public static string ServerKey(string server) => "source:server/" + server;
        public static string LocalTitle => L10n.Get("Menu", "select.local");
        /// <summary>Every folder, each followed by the folders inside it (WheelItem.Folder indexes it).</summary>
        public IReadOnlyList<SongFolder> Folders => folders;
        public IReadOnlyList<WheelItem> Items => items;
        public int Focused { get; private set; }
        public WheelItem FocusedItem => items.Count > 0 ? items[Focused] : null;
        /// <summary>null while a folder or もどる board is focused.</summary>
        public SongDefinition FocusedSong => FocusedItem?.Song;
        public ItemKind FocusedKind => items[Focused].Kind;
        public int BoardCount => items.Count;
        public ItemKind KindAt(int index) => items[index].Kind;
        public SongDefinition SongAt(int index) => items[index].Song;
        /// <summary>The innermost open folder's key, or null.</summary>
        public string OpenFolder => open.Count > 0 ? folders[open[open.Count - 1]].Key : null;
        /// <summary>
        /// The folder the player is in: the innermost open one, or at the root one that holds every
        /// top-level folder (the sources, or a search's results). null while there are no folders.
        /// </summary>
        public SongFolder CurrentFolder => open.Count > 0 ? folders[open[open.Count - 1]] : RootFolder;
        /// <summary>
        /// The folder that holds every top-level folder (the sources, or a search's results): every
        /// song there is, whatever folder is open. null while there are no folders.
        /// </summary>
        public SongFolder RootFolder
        {
            get
            {
                if (rootOf != folders)
                {
                    rootOf = folders;
                    var top = folders.Where((_, index) => parents[index] < 0).ToArray();
                    root = top.Length > 0 ? new SongFolder { Folders = top } : null;
                }
                return root;
            }
        }
        /// <summary>RootFolder, and the folder list it was made from.</summary>
        SongFolder root;
        SongFolder[] rootOf;
        /// <summary>
        /// The innermost folder song select had open, reopened with the folders around it when it
        /// comes back from a song; Entry closes every folder again (Reset).
        /// </summary>
        public string OpenFolderKey { get; private set; }
        public State Phase { get; private set; } = State.Browsing;
        /// <summary>
        /// Each seat's course cursor (2P's only once it has joined), 演奏オプション menu and decision
        /// (menus and ready below). The menu stays set while its panel slides out (IsOptionsClosing).
        /// </summary>
        readonly DifficultyCursor[] cursors = new DifficultyCursor[2];
        readonly OptionMenu[] menus = new OptionMenu[2];
        readonly bool[] ready = new bool[2];
        public DifficultyCursor Cursor => cursors[0];
        public DifficultyCursor CursorOf(int seat) => cursors[seat];
        public OptionMenu OptionMenu => menus[0];
        public OptionMenu OptionMenuOf(int seat) => menus[seat];
        public bool IsOptionPanelOpen => menus[0] != null;
        public bool IsOptionPanelOpenFor(int seat) => menus[seat] != null;
        public bool IsOptionsClosing => menus[0] != null && menus[0].IsConfirmed;
        public bool IsReady(int seat) => ready[seat];
        /// <summary>演奏バトル is played for progress: no オート there.</summary>
        public bool AutoPlay => PlayOptions.Shared.auto && !Switcher.BattlePick;
        /// <summary>
        /// How many seats choose a course: two once 2P has joined (on Entry or here) for a play;
        /// practice is single-player.
        /// </summary>
        int Seats => Switcher.Seated.Count;
        /// <summary>The view: whether the course panel has faded in (it ignores input until then).</summary>
        public Func<bool> CourseReady { get; set; }
        /// <summary>The view: whether the wheel is still sliding from the last move (a ka now skips).</summary>
        public Func<bool> WheelScrolling { get; set; }

        public event Action<Sound> SoundRequested;
        public event Action<Voice> VoiceRequested;
        public event Action<FolderChange> FolderChanged;
        public event Action<WheelItem, FocusReason> FocusChanged;   // the previously focused item
        public event Action<State> PhaseChanged;                      // the previous phase
        public event Action UraToggled;
        public event Action BattleSkillsRequested;
        internal Func<bool> BattleSupportRequested;
        public event Action SecondJoined;
        public event Action<int, OptionMenu> OptionsOpened;           // the seat
        public event Action<int, int> OptionChanged;                  // the seat, the arrow direction
        public event Action<int> OptionsClosing;                      // the seat

        readonly List<WheelItem> items = new List<WheelItem>();
        SongFolder[] folders = Array.Empty<SongFolder>();
        /// <summary>The folder holding each of folders[], -1 at the root.</summary>
        int[] parents = Array.Empty<int>();
        /// <summary>The open folders from the outermost in, each inside the one before: one path is open at a time.</summary>
        readonly List<int> open = new List<int>();
        /// <summary>CSongListNode.Openindex: where in each folder (by key) the focus was when it last closed.</summary>
        readonly Dictionary<string, int> openIndex = new Dictionary<string, int>();
        int hitSoundCount;

        SceneSwitcher Switcher => SceneSwitcher.EnsureInstance();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap() => EnsureInstance();

        public static SongSelectManager EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<SongSelectManager>();
            if (existing != null) { existing.Initialize(); return Instance; }
            new GameObject(nameof(SongSelectManager)).AddComponent<SongSelectManager>();
            return Instance;
        }

        void Awake() => Initialize();

        void Initialize()
        {
            if (Instance == this) return;
            if (Instance != null) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Entry: the next song select starts with every folder closed.</summary>
        public void Reset() { OpenFolderKey = null; openIndex.Clear(); remotePicked = null; ClearSearchState(); }

        // ---------------------------------------------------------------- loading

        /// <summary>
        /// Rebuilds the wheel for a new song select: local songs, the closed top-level folders, the
        /// root もどる; coming back from a song in a folder reopens that folder, and the folders
        /// around it, on the song (reopen_folder_path).
        /// </summary>
        public void Load(int hitSounds)
        {
            hitSoundCount = hitSounds;
            IsDrawing = false;
            ResetRoom();
            Phase = State.Browsing;
            Array.Clear(cursors, 0, cursors.Length);
            Array.Clear(menus, 0, menus.Length);
            Array.Clear(ready, 0, ready.Length);
            CourseReady = null;
            var library = LocalSongLibrary.EnsureInstance();
            var online = Online.OnlineManager.EnsureInstance();
            Songs = library.Songs.ToArray();
            var all = new List<SongFolder>();
            var holders = new List<int>();
            void AddFolder(SongFolder folder, int parent)
            {
                int index = all.Count;
                all.Add(folder); holders.Add(parent);
                foreach (var sub in folder.Folders) AddFolder(sub, index);
            }
            // A room's song is one every player can download: the Local folder is not offered.
            foreach (var source in Sources(library, online, !Switcher.RoomPick)) AddFolder(source, -1);
            folders = all.ToArray();
            parents = holders.ToArray();
            items.Clear();
            open.Clear();
            var selected = Switcher.RemotePick && remotePicked != null ? remotePicked : Switcher.Request?.Song;
            int remembered = -1;
            int reopen = Array.FindIndex(folders, f => f.Key == OpenFolderKey);
            if (reopen >= 0) for (int f = reopen; f >= 0; f = parents[f]) open.Insert(0, f);
            Rebuild();
            if (reopen >= 0)
            {
                int inside = items.FindIndex(item => item.Song != null && item.Song == selected && Inside(item.Folder, open[0]));
                remembered = inside >= 0 ? inside : AnchorOf(reopen);
            }
            Focused = remembered >= 0 ? remembered : 0;
            if (SearchActive) BuildSearchWheel(selected);
        }

        /// <summary>
        /// The root's source folders in order: Local (when asked for and it has anything), each
        /// connected server, then the offline cache of each server out of reach.
        /// </summary>
        static IEnumerable<SongFolder> Sources(LocalSongLibrary library, Online.OnlineManager online, bool local)
        {
            // Read first: a pending cache scan rebuilds the online folders too.
            var offline = online.OfflineFolders.ToArray();
            if (local && (library.Songs.Count > 0 || library.Folders.Count > 0))
                yield return new SongFolder { Key = LocalKey, Title = LocalTitle, Songs = library.Songs.ToArray(), Folders = library.Folders.ToArray() };
            foreach (var server in online.Folders.Where(f => f.Server != null).GroupBy(f => f.Server))
                yield return new SongFolder
                {
                    Key = ServerKey(server.Key), Title = server.First().ServerName, Server = server.Key, Folders = server.ToArray(),
                    Genre = online.ServerGenre(server.Key),
                };
            // An unreachable server's cache wears the server's name and says it is the cache (issue #4).
            foreach (var server in offline.GroupBy(f => f.Server))
                yield return new SongFolder
                {
                    Key = ServerKey(server.Key), Title = online.ServerDisplayName(server.Key), Server = server.Key,
                    ServerName = Online.OnlineManager.OfflineLabel, Folders = server.ToArray(), Genre = online.ServerGenre(server.Key),
                };
        }

        /// <summary>
        /// A song wears its folder's genre (the box.def or category it came from) when the folder has
        /// one, else its own (OpenTaiko's songGenre).
        /// </summary>
        WheelItem SongItem(SongDefinition song, int folder) => new WheelItem
        {
            Kind = ItemKind.Song, Song = song, Info = song.ReadDisplayInfo(), Folder = folder,
            Genre = folder >= 0 && folders[folder].Genre != 0 ? folders[folder].Genre : song.genre,
        };

        WheelItem FolderItem(int folder) => new WheelItem { Kind = ItemKind.Folder, Folder = folder, Genre = folders[folder].Genre };

        // ---------------------------------------------------------------- input

        /// <summary>
        /// CStageSongSelect's ctキー反復用: browsing, a held arrow keeps moving the wheel (at once, after
        /// 200 ms, then every 30 ms), but is not read at all while the wheel is still sliding, so a
        /// held key steps once per slide. Choosing a course, the arrows act on the press only.
        /// </summary>
        readonly KeyRepeat repeatLeft = new KeyRepeat(), repeatRight = new KeyRepeat();

        /// <summary>Reads this frame's keys (the view calls it first in its Update).</summary>
        public void HandleInput() => HandleInput(GameTimeline.FrameTime * 1000);

        public void HandleInput(double nowMs)
        {
            if (RoomDraw) TickDraw(nowMs);
            if (IsDrawing) { if (WheelScrolling?.Invoke() != true) EndDraw(); return; }
            if (Switcher.IsInputBlocked || SearchDialogOpen) return;
            // song_select.cpp: the back key leaves for Entry from any state (an open option panel closes first).
            if (InputManager.GetKeyDown(InputKey.Back)) { Back(); return; }
            bool leftKa = InputManager.PlayerKeyDown(InputKey.LeftKa), rightKa = InputManager.PlayerKeyDown(InputKey.RightKa);
            bool donHit = InputManager.PlayerKeyDown(InputKey.LeftDon) || InputManager.PlayerKeyDown(InputKey.RightDon) || InputManager.GetKeyDown(InputKey.Confirm);
            bool left, right;
            if (Phase == State.Browsing)
            {
                if (WheelScrolling?.Invoke() == true) left = right = false;
                else
                {
                    left = repeatLeft.Tick(InputManager.GetKey(InputKey.MenuLeft), nowMs);
                    right = repeatRight.Tick(InputManager.GetKey(InputKey.MenuRight), nowMs);
                }
            }
            else
            {
                repeatLeft.Reset(); repeatRight.Reset();
                left = InputManager.GetKeyDown(InputKey.MenuLeft);
                right = InputManager.GetKeyDown(InputKey.MenuRight);
            }
            if (leftKa) Ka(-1);
            else if (rightKa) Ka(+1);
            else if (left) Left();
            else if (right) Right();
            else if (InputManager.GetKeyDown(InputKey.MenuUp)) MoveOptionRow(-1);
            else if (InputManager.GetKeyDown(InputKey.MenuDown)) MoveOptionRow(+1);
            else if (donHit) Confirm();
            // 2P's drum: a don joins; once in, it browses like 1P and works its own course cursor.
            var p2 = InputManager.P2;
            if (Switcher.Seated.Count < 2) { if (p2.DonDown) JoinSecond(); }
            else if (p2.GetKeyDown(InputKey.LeftKa)) Ka(-1, 1);
            else if (p2.GetKeyDown(InputKey.RightKa)) Ka(+1, 1);
            else if (p2.DonDown) Confirm(1);
        }

        /// <summary>
        /// Whether 2P may join now.
        /// SongSelect2PScreen: 2P joins with its don while 1P is choosing (not in practice). A lone
        /// 2P already holds the 2P side; 1P joins it on Entry.
        /// </summary>
        public bool CanJoinSecond => !Switcher.IsSeated(Side.P2) && !Switcher.PracticeMode && !Switcher.RoomPick && !Switcher.BattlePick && !Switcher.IsInputBlocked && !SearchDialogOpen && Phase != State.Decided;

        public void JoinSecond()
        {
            if (!CanJoinSecond) return;
            // 2P is in once the login panel has seated them.
            LoginPanel.Ask(1, joined => { if (joined) EnterSecond(); });
        }

        void EnterSecond()
        {
            if (this == null || Switcher.IsSeated(Side.P2) || Switcher.PracticeMode || Switcher.RoomPick || Phase == State.Decided) return;
            Switcher.Seat(Side.P2);
            if (Phase == State.CourseSelect) cursors[1] = NewCursor(1);
            VoiceRequested?.Invoke(Voice.SecondJoined);
            SecondJoined?.Invoke();
        }

        /// <summary>
        /// Whether a command is taken now: not while input is blocked, the search dialog is open,
        /// the song is decided, a ランダム draw is on its way or the room has the player's choice.
        /// </summary>
        public bool AcceptsInput()
        {
            if (Switcher.IsInputBlocked || SearchDialogOpen || Phase == State.Decided || IsDrawing || RoomWaiting) return false;
            // The course panel ignores input while it is still fading in.
            return Phase != State.CourseSelect || CourseReady == null || CourseReady();
        }

        /// <summary>
        /// The back key: closes what is open (an option panel, the folder, the search results),
        /// else leaves song select (SongSelectExit); in a room it asks to leave the room instead.
        /// </summary>
        public void Back()
        {
            if (SearchDialogOpen) return;
            // In a room the back key closes what is open on the way, then asks to leave the room.
            if (Switcher.RoomPick && (RoomWaiting || RoomCourse && !IsOptionPanelOpen || Phase == State.Browsing && open.Count == 0 && !SearchActive))
            {
                AskLeaveRoom();
                return;
            }
            if (Phase == State.Browsing && SearchActive && open.Count == 0) { ClearSearch(); return; }
            if (IsOptionPanelOpen) CloseOptions();
            else if (Phase == State.CourseSelect && Switcher.Seated.Count == 2 && IsOptionPanelOpenFor(1)) CloseOptions(1);
            else if (Phase == State.Browsing && open.Count > 0) { if (AcceptsInput()) { Play(Sound.Don); CloseFolder(); } }
            else if (Switcher.RoomPick) AskLeaveRoom();
            else Switcher.SwitchScene(Switcher.SongSelectExit);
        }

        /// <summary>
        /// Browsing, either seat moves the wheel; choosing a course, each seat moves its own cursor or
        /// menu until it has decided. Right likewise.
        /// </summary>
        public void Left(int seat = 0)
        {
            if (!AcceptsInput() || Phase == State.CourseSelect && ready[seat]) return;
            Play(Sound.Ka);
            if (menus[seat] != null) ChangeOption(seat, -1);
            else if (Phase == State.Browsing) Navigate(-1);
            else cursors[seat].Left();
        }

        public void Right(int seat = 0)
        {
            if (!AcceptsInput() || Phase == State.CourseSelect && ready[seat]) return;
            Play(Sound.Ka);
            if (menus[seat] != null) ChangeOption(seat, +1);
            else if (Phase == State.Browsing) Navigate(+1);
            else if (cursors[seat].Right()) ToggledUra(seat);
        }

        /// <summary>
        /// CStageSongSelect: a ka while the wheel is still scrolling skips seven boards that way
        /// (tカーソルスキップ, Skip.ogg); otherwise it moves like Left/Right. Only the ka pads skip,
        /// the menu arrows always move one board.
        /// </summary>
        public const int SkipBoards = 7;

        public void Ka(int direction, int seat = 0)
        {
            // In a room, a ka on a pick the room has not drawn from yet takes it back.
            if (UnpickForRoom()) return;
            if (Phase == State.Browsing && !IsOptionPanelOpen && AcceptsInput() && WheelScrolling?.Invoke() == true)
            {
                Play(Sound.Skip);
                Navigate(direction * SkipBoards);
            }
            else if (direction < 0) Left(seat);
            else Right(seat);
        }

        /// <summary>
        /// A don: browsing, it acts on the focused board (search, ランダム, folder, もどる, or a song's
        /// courses open); choosing a course, on the seat's open menu or on what its cursor is on.
        /// Each seat decides on its own; the phase turns Decided once every seat has.
        /// </summary>
        public void Confirm(int seat = 0)
        {
            if (!AcceptsInput() || Phase == State.CourseSelect && ready[seat]) return;
            Play(Sound.Don);
            if (menus[seat] != null) { menus[seat].Confirm(); return; }
            if (Phase == State.Browsing)
            {
                var focused = items[Focused];
                if (focused.Kind == ItemKind.Search) RequestSearch(focused);
                else if (focused.Kind == ItemKind.Random && Switcher.MultiPick) LeaveToChance();
                else if (focused.Kind == ItemKind.Random) DrawSong(focused);
                else if (focused.Kind == ItemKind.Folder) OpenFolderAt(Focused);
                else if (focused.Kind == ItemKind.Back && focused.Folder < 0 && SearchActive) ClearSearch();
                else if (focused.Kind == ItemKind.Back && focused.Folder < 0 && Switcher.RoomPick) AskLeaveRoom();
                else if (focused.Kind == ItemKind.Back && focused.Folder < 0) Switcher.SwitchScene(Switcher.SongSelectExit);
                else if (focused.Kind == ItemKind.Back) CloseFolder();
                // A room's song is one every player can download: a song of the site's sources.
                else if (Switcher.MultiPick && !Multi.MultiDirector.CanShare(FocusedSong)) Multi.MultiDirector.Ensure().Toast(Multi.MultiText.Get("pick.notShareable"));
                // For a room only the song is picked: its courses open once the room has drawn it.
                else if (Switcher.MultiPick) PickForRoom();
                else if (Switcher.RemotePick) PickForRemote();
                else EnterCourseSelect();
                return;
            }
            switch (cursors[seat].Selected)
            {
                // The drawn song's courses have no wheel to go back to: back is out of the room.
                case Difficulty.Back when RoomCourse: Multi.MultiDirector.Ensure().AskLeave(); break;
                case Difficulty.Back: ExitCourseSelect(); break;
                case Difficulty.Modifier: OpenOptions(seat); break;
                case Difficulty.Neiro: BattleSkillsRequested?.Invoke(); break;
                default:
                    if (Switcher.BattlePick && BattleSupportRequested?.Invoke() == true) return;
                    // Each seat decides on its own; the song starts once every seat has.
                    ready[seat] = true;
                    Switcher.LastDifficulty[seat] = (int)cursors[seat].Selected;
                    VoiceRequested?.Invoke(seat == 0 ? Voice.StartSong : Voice.StartSong2P);
                    if (Enumerable.Range(0, Seats).All(s => ready[s])) SetPhase(State.Decided);
                    break;
            }
        }

        /// <summary>The view calls this once the start voice has finished.</summary>
        public void StartSong()
        {
            if (Phase != State.Decided) return;
            var info = items[Focused].Info;
            // In a room this is the drawn song's course: it goes to the room, which starts the play.
            if (Switcher.MultiPick)
            {
                if (!RoomWaiting) DecideForRoom(info);
                return;
            }
            if (Switcher.BattlePick)
            {
                Switcher.Play(PlayRequest.EnsoBattle(FocusedSong, info.Course(cursors[0].Selected).Course, AutoPlay,
                    Switcher.BattleSupportLevel, ScenePresetsOf(items[Focused])));
                return;
            }
            // 2P plays 1P's course when it is not seated (PlayRequest).
            string secondCourse = Switcher.Seated.Count == 2 ? info.Course(cursors[1].Selected).Course : null;
            Switcher.Play(new PlayRequest(FocusedSong, new[]
            {
                new SeatPlay(info.Course(cursors[0].Selected).Course, AutoPlay),
                new SeatPlay(secondCourse, PlayOptions.Second.auto),
            }, ScenePresetsOf(items[Focused])));
        }

        void Play(Sound sound) => SoundRequested?.Invoke(sound);

        void ToggledUra(int seat = 0)
        {
            // The drum and the touch button use the same 90-frame card flip; the other seat follows.
            int other = 1 - seat;
            if (cursors[other] != null && !ready[other]) cursors[other].SyncUra(cursors[seat].IsUra);
            Play(Sound.UraSwitch);
            UraToggled?.Invoke();
        }

        void SetPhase(State phase)
        {
            var previous = Phase;
            Phase = phase;
            PhaseChanged?.Invoke(previous);
        }

        // ---------------------------------------------------------------- touch

        /// <summary>A tap on a board: another board moves the wheel there, the focused one confirms.</summary>
        public void SelectItem(WheelItem item)
        {
            if (Phase != State.Browsing || !AcceptsInput()) return;
            int index = items.IndexOf(item);
            if (index < 0) return;
            if (index == Focused) { Confirm(); return; }
            Play(Sound.Ka);
            int count = items.Count, delta = index - Focused;
            if (delta > count / 2) delta -= count;
            else if (delta < -count / 2) delta += count;
            Navigate(delta);
        }

        /// <summary>A swipe moved the wheel `delta` boards: one ka however far it went this frame.</summary>
        public void Scroll(int delta)
        {
            if (Phase != State.Browsing || !AcceptsInput() || delta == 0) return;
            Play(Sound.Ka);
            Navigate(delta);
        }

        /// <summary>A tap on a course card or the back/option button walks the cursor by the drum's rules.</summary>
        public void SelectCourse(Difficulty difficulty)
        {
            if (!AcceptsInput() || Phase != State.CourseSelect || IsOptionPanelOpen) return;
            var target = difficulty == Difficulty.Oni && Cursor.IsUra ? Difficulty.Ura : difficulty;
            if (target >= Difficulty.Easy && items[Focused].Info.Course(target) == null) return;
            if (Cursor.Selected == target) { Confirm(); return; }
            for (int guard = 0; guard < 8 && Cursor.Selected != target; guard++)
            {
                if (Order(Cursor.Selected) < Order(target)) Cursor.Right(); else Cursor.Left();
            }
            if (Cursor.Selected == target)
            {
                if (target < Difficulty.Easy) Confirm();
                else Play(Sound.Ka);
            }
            static int Order(Difficulty d) => d == Difficulty.Ura ? (int)Difficulty.Oni : (int)d;
        }

        /// <summary>
        /// The Oni／Ura switch button (touch): shown while the focused song has both charts and one
        /// player is choosing; with two, a shared button could not say whose column it turns, so each
        /// drum's ten right presses do it.
        /// </summary>
        public bool HasUraSwitch => Phase != State.Browsing && Seats < 2 && items.Count > 0
            && items[Focused].Info is { } info && info.Has(Difficulty.Oni) && info.Has(Difficulty.Ura);

        public bool CanSwitchUra() => AcceptsInput() && Phase == State.CourseSelect && !IsOptionPanelOpen && HasUraSwitch;

        public void SwitchUra()
        {
            if (CanSwitchUra() && Cursor.TryToggleUra()) ToggledUra();
        }

        // ---------------------------------------------------------------- wheel

        /// <summary>Moves the focus `delta` boards, wrapping round the wheel.</summary>
        public void Navigate(int delta)
        {
            if (items.Count == 0) return;
            var previous = items[Focused];
            int count = items.Count;
            Focused = ((Focused + delta) % count + count) % count;
            FocusChanged?.Invoke(previous, FocusReason.Navigate);
        }

        // ---------------------------------------------------------------- ランダム

        /// <summary>
        /// A folder that holds songs and no folders (an innermost one) has a ランダム board after
        /// each of its もどる boards once it is open, when there is more than one song to draw from.
        /// </summary>
        bool HasRandom(int folder) => folders[folder].Songs.Length > 1 && !parents.Contains(folder);

        /// <summary>
        /// The ランダム board draws one of its folder's songs: the wheel goes to that song's board
        /// and its courses open as if the player had chosen it. Nothing is taken while the wheel is
        /// on its way.
        /// </summary>
        void DrawSong(WheelItem board)
        {
            var songs = folders[board.Folder].Songs;
            var drawn = songs[Mathf.Clamp(Draw(songs.Length), 0, songs.Length - 1)];
            int target = items.FindIndex(item => item.Kind == ItemKind.Song && item.Folder == board.Folder && item.Song == drawn);
            if (target < 0) return;
            Play(Sound.Skip);
            Navigate(target - Focused);
            IsDrawing = true;
            // Without a view there is no wheel to wait for.
            if (WheelScrolling == null) EndDraw();
        }

        void EndDraw()
        {
            IsDrawing = false;
            if (Phase != State.Browsing || items[Focused].Kind != ItemKind.Song) return;
            if (Switcher.RemotePick) PickForRemote();
            else EnterCourseSelect();
        }

        // ---------------------------------------------------------------- folders

        // As in OpenTaiko's song list (CActSelect曲リスト, tOpenBOX/tCloseBOX), an open folder's boards
        // replace its board inline: its sub-folders, then its songs. A sub-folder opens the same way
        // inside it, so the open folders form one block in another. Only the innermost open folder
        // carries もどる boards (its first, then another before every seventh board after it); the
        // folders around it, and the root, have theirs again once it closes. Every open or close
        // rebuilds the whole wheel from the open path (Rebuild), the boards that stay keeping their
        // items, and FolderChanged reports the difference.

        int FolderItemIndex(int folder) => items.FindIndex(item => item.Kind == ItemKind.Folder && item.Folder == folder);

        /// <summary>The first もどる of the innermost open folder, where its board was; -1 for any other folder.</summary>
        int AnchorOf(int folder) => items.FindIndex(item => item.Kind == ItemKind.Back && item.Folder == folder);

        /// <summary>
        /// The backdrops asked for by the folders a board is in, the nearest first: its own folder,
        /// then each one that holds it. Folders that name none are not in it. A search lists songs
        /// out of their folders, so its boards have none.
        /// </summary>
        public string[] ScenePresetsOf(WheelItem item)
        {
            var asked = new List<string>();
            if (SearchActive) return asked.ToArray();
            for (int folder = Holder(item); folder >= 0; folder = parents[folder])
                if (!string.IsNullOrWhiteSpace(folders[folder].ScenePreset)) asked.Add(folders[folder].ScenePreset.Trim());
            return asked.ToArray();
        }

        /// <summary>The folder a board lists in, -1 at the root.</summary>
        int Holder(WheelItem item) => item.Kind == ItemKind.Folder ? parents[item.Folder] : item.Folder;

        /// <summary>Whether `folder` is `outer` or a folder somewhere inside it.</summary>
        bool Inside(int folder, int outer)
        {
            for (; folder >= 0; folder = parents[folder]) if (folder == outer) return true;
            return false;
        }

        /// <summary>Just past an open folder's boards, those of the folders open inside it included.</summary>
        int BlockEnd(int anchor, int folder)
        {
            int end = anchor + 1;
            while (end < items.Count && Inside(Holder(items[end]), folder)) end++;
            return end;
        }

        /// <summary>
        /// The wheel for the open path: each top-level folder, an open one as its block, then the root
        /// search and the root もどる (which returns to Entry) while nothing is open. An open source
        /// folder starts with its own search, which stands in for the root one, so the wheel shows a
        /// single search; search results keep the root search (their folders have none) to search
        /// again. A board that was on the wheel before keeps its item, so the view keeps its board.
        /// </summary>
        void Rebuild()
        {
            var reuse = new Dictionary<(ItemKind kind, int folder, int ordinal, SongDefinition song), WheelItem>();
            // もどる and ランダム repeat through a folder: each is told apart by its place among its kind.
            var repeats = new Dictionary<(ItemKind kind, int folder), int>();
            foreach (var item in items)
            {
                int ordinal = 0;
                if (item.Kind == ItemKind.Back || item.Kind == ItemKind.Random) { repeats.TryGetValue((item.Kind, item.Folder), out ordinal); repeats[(item.Kind, item.Folder)] = ordinal + 1; }
                reuse.TryAdd((item.Kind, item.Folder, ordinal, item.Song), item);
            }
            WheelItem Take(ItemKind kind, int folder, int ordinal, SongDefinition song, Func<WheelItem> create) =>
                reuse.Remove((kind, folder, ordinal, song), out var kept) ? kept : create();
            void AddFolder(List<WheelItem> list, int folder)
            {
                if (!open.Contains(folder)) { list.Add(Take(ItemKind.Folder, folder, 0, null, () => FolderItem(folder))); return; }
                var boards = new List<WheelItem>();
                // A source folder starts with a search of that source alone.
                if (parents[folder] < 0 && !SearchActive)
                    boards.Add(Take(ItemKind.Search, folder, 0, null, () => new WheelItem { Kind = ItemKind.Search, Folder = folder, Genre = folders[folder].Genre }));
                for (int f = 0; f < folders.Length; f++) if (parents[f] == folder) AddFolder(boards, f);
                foreach (var song in folders[folder].Songs) boards.Add(Take(ItemKind.Song, folder, 0, song, () => SongItem(song, folder)));
                if (open[open.Count - 1] != folder) { list.AddRange(boards); return; }
                bool random = HasRandom(folder);
                for (int i = 0; i <= boards.Count; i++)
                {
                    if (i % BackEvery == 0)
                    {
                        int ordinal = i / BackEvery;
                        list.Add(Take(ItemKind.Back, folder, ordinal, null, () => NewBack(folder)));
                        if (random) list.Add(Take(ItemKind.Random, folder, ordinal, null, () => new WheelItem { Kind = ItemKind.Random, Folder = folder, Genre = folders[folder].Genre }));
                    }
                    if (i < boards.Count) list.Add(boards[i]);
                }
            }
            var fresh = new List<WheelItem>();
            for (int f = 0; f < folders.Length; f++) if (parents[f] < 0) AddFolder(fresh, f);
            if (open.Count == 0 || SearchActive) fresh.Add(Take(ItemKind.Search, -1, 0, null, NewSearchItem));
            if (open.Count == 0) fresh.Add(Take(ItemKind.Back, -1, 0, null, () => new WheelItem { Kind = ItemKind.Back }));
            items.Clear();
            items.AddRange(fresh);
        }

        /// <summary>Tells the view which boards the rebuilds since `before` took off the wheel and put on it.</summary>
        void Report(List<WheelItem> before, WheelItem anchor)
        {
            var change = new FolderChange { Anchor = anchor };
            var now = new HashSet<WheelItem>(items);
            change.Removed.AddRange(before.Where(item => !now.Contains(item)));
            var was = new HashSet<WheelItem>(before);
            change.Added.AddRange(items.Where(item => !was.Contains(item)));
            FolderChanged?.Invoke(change);
        }

        /// <summary>
        /// Opening a folder first closes the open ones it is not inside (collapse_inline_now), then
        /// opens inline on the board it was left on, else its first もどる.
        /// </summary>
        public void OpenFolderAt(int index)
        {
            var previous = items[Focused];
            var before = items.ToList();
            var board = items[index];
            int folder = board.Folder;
            while (open.Count > 0 && !Inside(parents[folder], open[open.Count - 1])) CollapseInnermost();
            open.Add(folder);
            Rebuild();
            int anchor = AnchorOf(folder);
            Focused = anchor + (openIndex.TryGetValue(folders[folder].Key, out int at) && at < BlockEnd(anchor, folder) - anchor ? at : 0);
            OpenFolderKey = folders[folder].Key;
            Report(before, board);
            FocusChanged?.Invoke(previous, FocusReason.FolderOpened);
        }

        /// <summary>
        /// もどる (or Back) closes the folder the focused board lists in, with any folder open inside
        /// it, and focuses its board again; from a board at the root it closes every open folder.
        /// </summary>
        public void CloseFolder()
        {
            if (open.Count == 0) return;
            var previous = items[Focused];
            var before = items.ToList();
            var anchor = items[AnchorOf(open[open.Count - 1])];
            int holder = Holder(previous), folder = holder >= 0 ? holder : open[0];
            while (open.Count > 0)
            {
                int innermost = open[open.Count - 1];
                CollapseInnermost();
                if (innermost == folder) break;
            }
            Focused = FolderItemIndex(folder);
            OpenFolderKey = open.Count > 0 ? folders[open[open.Count - 1]].Key : null;
            Report(before, anchor);
            FocusChanged?.Invoke(previous, FocusReason.FolderClosed);
        }

        WheelItem NewBack(int folder) => new WheelItem { Kind = ItemKind.Back, Folder = folder, Genre = folders[folder].Genre };

        /// <summary>
        /// Closes the innermost open folder; the focus stays on the same board, or moves to the
        /// folder's board from inside it (remembered for its next opening, CSongListNode.Openindex).
        /// </summary>
        void CollapseInnermost()
        {
            int folder = open[open.Count - 1];
            int anchor = AnchorOf(folder), end = BlockEnd(anchor, folder);
            bool inside = Focused >= anchor && Focused < end;
            if (inside) openIndex[folders[folder].Key] = Focused - anchor;
            var focused = inside ? null : items[Focused];
            open.RemoveAt(open.Count - 1);
            Rebuild();
            int at = focused != null ? items.IndexOf(focused) : -1;
            Focused = at >= 0 ? at : FolderItemIndex(folder);
        }

        // ---------------------------------------------------------------- course select

        void EnterCourseSelect()
        {
            // Every song starts from the players' defaults: what the option panel changed for a song
            // that was left unplayed does not come along to this one.
            PlayerDefaults.ResetOptions();
            Array.Clear(ready, 0, ready.Length);
            cursors[0] = NewCursor(0);
            cursors[1] = Switcher.Seated.Count == 2 ? NewCursor(1) : null;
            SetPhase(State.CourseSelect);
        }

        /// <summary>
        /// A seat's cursor over the focused song's courses. Starts at the seat's last course; 2P
        /// starts on the column (Oni or Ura) 1P shows.
        /// </summary>
        DifficultyCursor NewCursor(int seat)
        {
            var courses = items[Focused].Info.Courses().Select(c => c.Difficulty).ToList();
            int preferred = Switcher.LastDifficulty[seat];
            if (SearchActive)
            {
                var matching = items[Focused].Info.Courses().Where(SearchQuery.Matches).Select(c => c.Difficulty).ToList();
                if (matching.Count > 0 && !matching.Contains((Difficulty)preferred)) preferred = (int)matching[0];
            }
            bool ura = seat == 1 && cursors[0] != null ? cursors[0].IsUra
                : SearchActive ? preferred == (int)Difficulty.Ura : cursors[seat] != null && cursors[seat].IsUra;
            return new DifficultyCursor(courses, ura, preferred, Switcher.BattlePick);
        }

        void ExitCourseSelect()
        {
            // 2P's panel may still be open when 1P walks back out (and the other way round).
            for (int seat = 0; seat < menus.Length; seat++)
                if (menus[seat] != null && !menus[seat].IsConfirmed) { menus[seat].ConfirmAll(); OptionsClosing?.Invoke(seat); }
            SetPhase(State.Browsing);
        }

        // ---------------------------------------------------------------- play options

        /// <summary>A cursor's side: the second cursor is 2P's; the first is the leading side's (1P, or a lone 2P's).</summary>
        int SideOf(int seat) => seat == 1 ? 1 : Switcher.Lead.Index();

        /// <summary>
        /// SongSelectPlayer::handle_input_selecting: don on the option button opens ModifierSelector.
        /// 2P's menu edits 2P's own options in the same panel on the right.
        /// </summary>
        void OpenOptions(int seat)
        {
            menus[seat] = new OptionMenu(PlayOptions.ForSeat(SideOf(seat)), hitSoundCount, !Switcher.BattlePick);
            OptionsOpened?.Invoke(seat, menus[seat]);
            VoiceRequested?.Invoke(seat == 0 ? Voice.Options : Voice.Options2P);
        }

        public void CloseOptions() => CloseOptions(0);

        public void CloseOptions(int seat)
        {
            var menu = menus[seat];
            if (!AcceptsInput() || menu == null || menu.IsConfirmed) return;
            Play(Sound.Don);
            menu.ConfirmAll();
            OptionsClosing?.Invoke(seat);
        }

        /// <summary>
        /// Player::update: the panel has slid out. The options it changed are the seat's for the song
        /// that is played next; nothing saves them (PlayerDefaults).
        /// </summary>
        public void OptionsHidden(int seat = 0) => menus[seat] = null;

        /// <summary>
        /// CActPlayOption: the up/down arrows walk the option rows (wrapping) of the lowest seat whose
        /// panel is open; the drum itself only ever walks forward.
        /// </summary>
        public void MoveOptionRow(int direction)
        {
            int seat = menus[0] != null ? 0 : menus[1] != null ? 1 : -1;
            if (seat < 0 || !AcceptsInput() || ready[seat]) return;
            if (!menus[seat].Move(direction)) return;
            Play(Sound.Ka);
        }

        void ChangeOption(int seat, int direction)
        {
            var menu = menus[seat];
            if (!(direction < 0 ? menu.Left() : menu.Right())) return;
            OptionChanged?.Invoke(seat, direction);
        }

        /// <summary>A tap on an option row (direction 0) or on one of its arrows (-1/+1).</summary>
        public void TapOptionRow(int row, int direction)
        {
            if (!AcceptsInput() || !IsOptionPanelOpen || IsOptionsClosing) return;
            if (direction == 0)
            {
                if (OptionMenu.Index == row) Confirm();
                else { Play(Sound.Ka); OptionMenu.Select(row); }
                return;
            }
            OptionMenu.Select(row);
            if (direction < 0) Left(); else Right();
        }
    }
}

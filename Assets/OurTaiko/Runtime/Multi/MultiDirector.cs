using System;
using System.Linq;
using OurTaiko.Multi.Proto;
using OurTaiko.Online;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Multi
{
    /// <summary>
    /// What a マルチ演奏 room asks of the game wherever the player is. It is made when the room screen
    /// first opens and stays for the rest of the run:
    ///  - a round's choices are made in song select (SongSelectManager.Multi): when the room asks
    ///    for songs it takes the player there from the room screen, shows who has chosen
    ///    (MultiRosterView), has the wheel show the room's draw and then the drawn song's courses,
    ///    and brings the player back to the room screen when the round is off;
    ///  - when the room starts loading a round, it loads the room's song for this player from
    ///    whichever screen is up (song select, the room, the last round's result);
    ///  - over song select and the result screen it shows the room's number, what the room is doing
    ///    and the time left (red, with a tick, in the last seconds of a choice the player still has
    ///    to make), and anywhere it shows the room's notices for a few seconds;
    ///  - leaving the room from those screens is asked twice here (AskLeave).
    /// </summary>
    public sealed class MultiDirector : MonoBehaviour
    {
        public const int SortingOrder = 30500;
        public const float ToastSeconds = 3.5f;
        const double LeaveConfirmSeconds = 3;
        /// <summary>The banner is red and ticks through this many last seconds of the player's own choice.</summary>
        public const int UrgentSeconds = 5;
        static readonly Color UrgentColor = new Color(1f, 0.45f, 0.4f);

        public static MultiDirector Instance { get; private set; }

        SceneSwitcher switcher;
        RectTransform stage;
        Image banner, toastPlate, pickedDim, pickedPlate, unpickPill, unpickIcon;
        TextMeshProUGUI bannerText, toastText, pickedText, unpickText;
        string unpickShown;
        /// <summary>How dark song select turns once the player's pick is in.</summary>
        public const float PickedDimAlpha = 0.35f;
        /// <summary>Song select is dimmed and says the player's pick is in.</summary>
        public bool PickedShown => pickedDim != null && pickedDim.gameObject.activeSelf;
        /// <summary>Under that word, the hint that a ka takes the pick back; a press on it does the same.</summary>
        public bool UnpickHintShown => unpickPill != null && unpickPill.gameObject.activeSelf;
        float toastUntil;
        AudioSource sfx;
        MultiArt art;
        double leaveAskedAt = double.NegativeInfinity;
        int tickedSecond = -1;
        /// <summary>The rounds whose draw and whose drawn song song select was last given.</summary>
        int drawRound = -1, courseRound = -1;

        public MultiRosterView Roster { get; private set; }
        public MultiStampView Stamps { get; private set; }
        const double StampSeconds = 3;
        /// <summary>The stamp each member sent lately, and until when it shows beside their row.</summary>
        readonly System.Collections.Generic.Dictionary<string, (int Stamp, double Until)> stamps = new System.Collections.Generic.Dictionary<string, (int, double)>();
        readonly System.Collections.Generic.Dictionary<string, int> shownStamps = new System.Collections.Generic.Dictionary<string, int>();
        /// <summary>The banner is in the last seconds of a choice the player has not made.</summary>
        public bool BannerUrgent { get; private set; }
        /// <summary>Song select has been opened for a pick since the room screen was entered from Entry.</summary>
        bool selectPrepared;

        /// <summary>The banner's text and the toast now shown ("" when hidden), for tests.</summary>
        public string BannerText => banner != null && banner.gameObject.activeSelf ? bannerText.text : "";
        public string ToastText => toastPlate != null && toastPlate.gameObject.activeSelf ? toastText.text : "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        /// <summary>The one director, made on the first call and kept across scenes.</summary>
        public static MultiDirector Ensure()
        {
            if (Instance != null) return Instance;
            var go = new GameObject(nameof(MultiDirector));
            DontDestroyOnLoad(go);
            return Instance = go.AddComponent<MultiDirector>();
        }

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            Build();
            MultiSession.NoticeReceived += OnNotice;
            MultiSession.Closed += OnClosed;
            MultiSession.StampReceived += OnStamp;
        }

        /// <summary>
        /// A stamp from a member: beside their row where the members are on screen, else in words.
        /// The room screen shows the stamps it is sent itself.
        /// </summary>
        void OnStamp(StampSent sent)
        {
            if (SceneSwitcher.CurrentScene != SceneSwitcher.SongSelectScene || !switcher.MultiPick) return;
            stamps[sent.UserId] = (sent.StampId, Time.realtimeSinceStartupAsDouble + StampSeconds);
            if (Roster.IsShown) return;
            var member = MultiSession.Find(sent.UserId);
            if (member != null) Toast(MultiText.Format("stamp.from", MultiText.Name(member.Nickname), MultiText.Stamp(sent.StampId)));
        }

        /// <summary>The keys of the stamp list while it is up, and the key that opens it over song select.</summary>
        void HandleStamps(bool canOpen)
        {
            if (Stamps.IsOpen)
            {
                if (switcher.IsSwitching || !canOpen) { Stamps.Close(); return; }
                if (InputManager.GetKeyDown(InputKey.Back)) Stamps.Close();
                else if (InputManager.PlayerKeyDown(InputKey.LeftDon) || InputManager.PlayerKeyDown(InputKey.RightDon) || InputManager.GetKeyDown(InputKey.Confirm)) Stamps.Press();
                else if (InputManager.GetKeyDown(InputKey.MenuUp)) Stamps.MoveRow(-1);
                else if (InputManager.GetKeyDown(InputKey.MenuDown)) Stamps.MoveRow(1);
                else if (InputManager.PlayerKeyDown(InputKey.LeftKa) || InputManager.GetKeyDown(InputKey.MenuLeft)) Stamps.Move(-1);
                else if (InputManager.PlayerKeyDown(InputKey.RightKa) || InputManager.GetKeyDown(InputKey.MenuRight)) Stamps.Move(1);
                return;
            }
            // The up key is the play options' while their panel is open.
            var select = SongSelectManager.Instance;
            if (canOpen && !switcher.IsInputBlocked && select != null && !select.IsOptionPanelOpen && InputManager.GetKeyDown(InputKey.MenuUp)) Stamps.Open();
        }

        void OnDestroy()
        {
            MultiSession.NoticeReceived -= OnNotice;
            MultiSession.Closed -= OnClosed;
            MultiSession.StampReceived -= OnStamp;
            Stamps?.Dispose();
            if (Instance == this) Instance = null;
        }

        void OnNotice(string code) => Toast(MultiText.Describe(code));

        /// <summary>
        /// Says why the room closed. The room screen says why itself (MultiSession.ClosedCode);
        /// elsewhere it is said here.
        /// </summary>
        void OnClosed(string code)
        {
            if (code != "LEFT" && SceneSwitcher.CurrentScene != SceneSwitcher.MultiRoomScene) Toast(MultiText.Describe(code));
        }

        /// <summary>Shows a line over whatever screen is up for ToastSeconds.</summary>
        public void Toast(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            toastText.text = text;
            toastUntil = Time.unscaledTime + ToastSeconds;
        }

        /// <summary>A new visit from Entry: song select starts from its top again.</summary>
        public void BeginVisit() => selectPrepared = false;

        /// <summary>
        /// Leaving the room from song select: asked twice, as on the room screen. The room being
        /// gone then takes the player back to the room screen's menu (Update).
        /// </summary>
        public void AskLeave()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - leaveAskedAt <= LeaveConfirmSeconds)
            {
                leaveAskedAt = double.NegativeInfinity;
                _ = MultiSession.LeaveAsync();
                return;
            }
            leaveAskedAt = now;
            Toast(MultiText.Get("room.leaveConfirm"));
        }

        /// <summary>The course the player last chose, as the room names courses: what おまかせ asks for.</summary>
        public static string PreferredCourse()
        {
            switch (SceneSwitcher.EnsureInstance().LastDifficulty[0])
            {
                case (int)Difficulty.Easy: return "Easy";
                case (int)Difficulty.Normal: return "Normal";
                case (int)Difficulty.Hard: return "Hard";
                case (int)Difficulty.Ura: return "Edit";
                default: return "Oni";
            }
        }

        /// <summary>A room's course name as song select's difficulty, -1 for one it does not know.</summary>
        public static int DifficultyOf(string course)
        {
            switch (course)
            {
                case "Easy": return (int)Difficulty.Easy;
                case "Normal": return (int)Difficulty.Normal;
                case "Hard": return (int)Difficulty.Hard;
                case "Oni": return (int)Difficulty.Oni;
                case "Edit": return (int)Difficulty.Ura;
                default: return -1;
            }
        }

        /// <summary>The room is choosing: songs, the draw, courses.</summary>
        static bool IsChoosing(Room room) => room != null && (room.Phase == Phase.SongSelect || room.Phase == Phase.SongDraw || room.Phase == Phase.Course);

        /// <summary>The room waits for this player's choice.</summary>
        static bool OwesChoice(Room room, Member me)
            => room != null && me != null && (room.Phase == Phase.SongSelect ? !me.Picked : room.Phase == Phase.Course && !me.Ready);

        /// <summary>Whether a song can be the room's: one of the site's sources has it.</summary>
        public static bool CanShare(SongDefinition song)
        {
            var chart = OnlineManager.Instance != null ? OnlineManager.Instance.ChartOf(song) : null;
            return chart != null && MultiSession.SourceOf(chart.Server).Length > 0;
        }

        /// <summary>Opens song select for the player's pick.</summary>
        public bool OpenSongSelect()
        {
            if (switcher.IsInputBlocked || !MultiSession.InRoom) return false;
            switcher.SeatLeadAlone();
            switcher.PracticeMode = false;
            switcher.MultiPick = true;
            if (!selectPrepared)
            {
                selectPrepared = true;
                SongSelectManager.EnsureInstance().Reset();
                LocalSongLibrary.EnsureInstance().Refresh();
            }
            switcher.SwitchScene(SceneSwitcher.SongSelectScene);
            return true;
        }

        /// <summary>The song picked in a room's song select goes to the room, with the course the player would like.</summary>
        public static bool Pick(SongDefinition song, string course)
        {
            var chart = OnlineManager.Instance != null ? OnlineManager.Instance.ChartOf(song) : null;
            string source = chart != null ? MultiSession.SourceOf(chart.Server) : "";
            if (source.Length == 0 || !MultiSession.InRoom) return false;
            MultiSession.PickSong(source, chart.Id, course);
            return true;
        }

        void Update()
        {
            string scene = SceneSwitcher.CurrentScene;
            var room = MultiSession.Room;
            var me = MultiSession.Me;
            if (!switcher.IsSwitching)
            {
                bool mine = me != null && IsChoosing(room);
                if (scene != SceneSwitcher.SongSelectScene)
                {
                    switcher.MultiPick = false;
                    // The round's choices are made in song select.
                    if (scene == SceneSwitcher.MultiRoomScene && mine && me.Connected) OpenSongSelect();
                }
                else if (switcher.MultiPick)
                {
                    // Out of song select when the round is off or the room is gone; while the room
                    // loads the round this player is in, the play is launched from here.
                    bool loading = room != null && room.Phase == Phase.Loading && me != null && me.Playing;
                    if (!mine && !loading) switcher.SwitchScene(SceneSwitcher.MultiRoomScene);
                    else if (mine && !switcher.IsInputBlocked) FollowRoom(room, me);
                }
            }
            if (room != null && room.Phase == Phase.Loading && MultiSession.LaunchedRound != room.Round) TryLaunch(room, me, scene);
            Show(room, scene);
        }

        /// <summary>
        /// Song select follows the room: a choice the room already has is not asked for again, the
        /// wheel shows the draw once the room has drawn, and after it the drawn song's courses open.
        /// </summary>
        void FollowRoom(Room room, Member me)
        {
            var select = SongSelectManager.Instance;
            if (select == null) return;
            if (room.Phase == Phase.SongSelect)
            {
                // A pick just taken back is still in what the room last said: not one to wait on.
                if (!me.Picked) select.RoomUnpicked();
                else if (!select.RoomWaiting && !select.RoomUnpicking) select.HoldForRoom();
            }
            if (room.Song == null) return;
            if (room.Phase == Phase.SongDraw && drawRound != room.Round)
            {
                drawRound = room.Round;
                try { ShowDraw(select, room); }
                catch (Exception error) { Log.Warn("Multi", "Could not show the room's draw: " + error.Message, this); }
                return;
            }
            if (room.Phase != Phase.Course) return;
            if (courseRound != room.Round)
            {
                // The draw is seen out first, when it had begun.
                if (select.RoomDraw && !select.RoomDrawSettled) return;
                courseRound = room.Round;
                try { select.ShowRoomSong(SongOf(room.Song), me.Course); }
                catch (Exception error)
                {
                    // The play is not loaded from here either: the room hears of it when it loads.
                    Log.Warn("Multi", "Could not show the room's song: " + error.Message, this);
                    Toast(MultiText.Describe(error is MultiException known ? known.Code : "CHART_NOT_FOUND"));
                }
            }
            else if (me.Ready && !select.RoomWaiting) select.HoldForRoom();
        }

        /// <summary>
        /// The members' picks as the wheel's boards, in the members' order (five at most), and which
        /// of them the room drew. The drawn song is known by the room's own word; another member's
        /// pick only when it is in the song lists this game has loaded.
        /// </summary>
        void ShowDraw(SongSelectManager select, Room room)
        {
            var online = OnlineManager.EnsureInstance();
            var drawn = SongOf(room.Song);
            var picks = new System.Collections.Generic.List<SongSelectManager.RoomPick>();
            int winner = -1;
            foreach (var member in room.Members.OrderBy(m => m.Slot).Take(5))
            {
                var pick = new SongSelectManager.RoomPick { UserId = member.UserId, Nickname = member.Nickname, AvatarUrl = member.AvatarUrl, Slot = member.Slot };
                if (member.UserId == room.SongPickedBy) { pick.Song = drawn; winner = picks.Count; }
                else if (member.PickedChartId.Length == 0) pick.Label = MultiText.Get("pick.chance");
                else
                {
                    var endpoint = MultiSession.EndpointOf(member.PickedSource);
                    var chart = endpoint != null ? online.Client?.Chart(endpoint.Id, member.PickedChartId) : null;
                    pick.Song = chart != null && chart.IsPlayable ? online.SearchSong(chart) : null;
                    if (pick.Song == null) pick.Label = MultiText.Get("draw.unknown");
                }
                picks.Add(pick);
            }
            if (picks.Count == 0) return;
            // Nobody's pick (all left it to chance): the roll rests on one of them all the same,
            // and that board turns into the song.
            bool chance = winner < 0;
            if (chance) winner = Math.Abs(room.Round) % picks.Count;
            select.ShowRoomDraw(picks, winner, chance ? drawn : null);
        }

        /// <summary>The room is loading a round this player is in: the room's song, on this player's course.</summary>
        void TryLaunch(Room room, Member me, string scene)
        {
            if (me == null || !me.Playing || me.Loaded || room.Song == null) return;
            // A play still on screen ends first; a switch under way or an open overlay is waited for.
            if (SceneSwitcher.IsPlayScene(scene) || scene == SceneSwitcher.SongLoadingScene || switcher.IsInputBlocked) return;
            MultiSession.LaunchedRound = room.Round;
            try
            {
                var song = SongOf(room.Song);
                var chart = OnlineManager.EnsureInstance().ChartOf(song);
                if (!chart.Blocks.Any(block => block.Course == me.Course)) throw new MultiException("COURSE_MISSING");
                if (!switcher.Play(PlayRequest.MultiRound(song, me.Course, room.Round))) throw new MultiException("LOAD_FAILED");
            }
            catch (Exception error)
            {
                Log.Warn("Multi", "Could not load the room's song: " + error.Message, this);
                string code = error is MultiException known ? known.Code : "LOAD_FAILED";
                MultiSession.Loaded(false, code);
                Toast(MultiText.Describe(code));
            }
        }

        /// <summary>
        /// The room's song as one of the game's online songs. The room sends the chart as its source
        /// describes it, so a song outside the lists the game loaded is known too.
        /// </summary>
        public static SongDefinition SongOf(Song roomSong)
        {
            var endpoint = MultiSession.EndpointOf(roomSong.Source) ?? throw new MultiException("SOURCE_UNKNOWN");
            var online = OnlineManager.EnsureInstance();
            OnlineChart chart;
            if (roomSong.ChartJson.Length > 0) chart = OnlineChart.From(Json.Parse(roomSong.ChartJson.ToStringUtf8()), endpoint.Id);
            else chart = online.Client?.Chart(endpoint.Id, roomSong.ChartId);
            if (chart == null || chart.Id != roomSong.ChartId || !chart.IsPlayable) throw new MultiException("CHART_NOT_FOUND");
            return online.SearchSong(chart) ?? throw new MultiException("CHART_NOT_FOUND");
        }

        // ---------------------------------------------------------------- banner and toast

        void Build()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            // Song select a little darker once the pick is in: the whole screen, behind the stage and
            // so under everything the room shows there.
            pickedDim = SkinUi.Image("PickedDim", transform, null);
            var dim = pickedDim.rectTransform;
            dim.anchorMin = Vector2.zero;
            dim.anchorMax = Vector2.one;
            dim.offsetMin = dim.offsetMax = Vector2.zero;
            pickedDim.color = new Color(0, 0, 0, PickedDimAlpha);
            pickedDim.gameObject.SetActive(false);
            stage = new GameObject("Stage", typeof(RectTransform)).GetComponent<RectTransform>();
            stage.SetParent(transform, false);
            stage.anchorMin = stage.anchorMax = stage.pivot = new Vector2(0.5f, 0.5f);
            stage.sizeDelta = new Vector2(1920, 1080);

            art = MultiArt.Load();
            // Taps on the stamp plate and the stamp list.
            gameObject.AddComponent<GraphicRaycaster>();
            // Under the banner and the toast.
            Roster = new MultiRosterView(stage, art);
            Stamps = new MultiStampView(stage, art);
            Roster.StampsPressed = () => { if (!switcher.IsInputBlocked) Stamps.Open(); };
            Stamps.Chosen = MultiSession.SendStamp;
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            sfx.SetAudioGroup(AudioGroup.Effects);
            sfx.PrepareAudioEffects(art.ka);
            banner = SkinUi.Image("Banner", stage, art.panel, 980, 84);
            banner.rectTransform.Center(960, 52);
            bannerText = SkinUi.Text("Text", banner.transform, 36);
            Centre(bannerText.rectTransform);
            toastPlate = SkinUi.Image("Toast", stage, art.panel, 1100, 92);
            toastText = SkinUi.Text("Text", toastPlate.transform, 38);
            Centre(toastText.rectTransform);
            pickedPlate = SkinUi.Image("Picked", stage, art.panel, 520, 92);
            // On the lower edge of the focused board, clear of its courses and of the next board's title.
            pickedPlate.rectTransform.Center(960, 712);
            pickedText = SkinUi.Text("Text", pickedPlate.transform, 44);
            Centre(pickedText.rectTransform);
            // Under it, as the stories' hints are: a black pill, the drum's rim and what a hit on it does.
            unpickPill = SettingsShapes.Box("Unpick", stage, Color.black, UnpickHeight / 2);
            unpickPill.rectTransform.anchorMin = unpickPill.rectTransform.anchorMax = new Vector2(0, 1);
            unpickPill.rectTransform.Center(960, 800);
            unpickPill.raycastTarget = true;
            unpickPill.gameObject.AddComponent<Button>().onClick.AddListener(() => SongSelectManager.Instance?.UnpickForRoom());
            unpickIcon = SkinUi.Image("Icon", unpickPill.transform, null, UnpickIcon, UnpickIcon);
            Centre(unpickIcon.rectTransform);
            unpickText = SkinUi.Text("Text", unpickPill.transform, 30);
            Centre(unpickText.rectTransform);
            banner.gameObject.SetActive(false);
            toastPlate.gameObject.SetActive(false);
            pickedPlate.gameObject.SetActive(false);
            unpickPill.gameObject.SetActive(false);
        }

        const float UnpickHeight = 54, UnpickIcon = 60;

        /// <summary>
        /// The hint's picture and words: the stories' drum (StoryPack.HintPicture) with what its rim
        /// does; in words alone when no series is installed to give the picture; and no drum at all
        /// where the stories show none (a touch screen), the pill being pressed instead.
        /// </summary>
        void LayOutUnpick()
        {
            var drum = Story.StoryReveal.DrumHints ? Story.StoryPack.HintPicture(Story.StoryPack.RimHint) : null;
            string words = MultiText.Get(drum != null || !Story.StoryReveal.DrumHints ? "pick.unpick" : "pick.unpickKa");
            string shown = (drum != null ? "+" : "-") + words;
            if (shown == unpickShown) return;
            unpickShown = shown;
            const float pad = 18, gap = 10;
            unpickIcon.sprite = drum;
            unpickIcon.enabled = drum != null;
            unpickText.text = words;
            UiFonts.Attach(unpickText);
            float wide = unpickText.preferredWidth, lead = drum != null ? UnpickIcon + gap : 0;
            float width = pad + lead + wide + pad + 6;
            unpickPill.rectTransform.sizeDelta = new Vector2(width, UnpickHeight);
            unpickIcon.rectTransform.anchoredPosition = new Vector2(-width / 2 + pad + UnpickIcon / 2, 0);
            unpickText.rectTransform.anchoredPosition = new Vector2(-width / 2 + pad + lead + wide / 2, 0);
        }

        static void Centre(RectTransform rect)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
        }

        /// <summary>
        /// Each frame's drawing: the banner over song select and the result screen, the roster and
        /// the stamps while the room picks, and the toast.
        /// </summary>
        void Show(Room room, string scene)
        {
            bool overOtherScreens = room != null && (scene == SceneSwitcher.SongSelectScene && switcher.MultiPick || scene == SceneSwitcher.ResultScene);
            if (banner.gameObject.activeSelf != overOtherScreens) banner.gameObject.SetActive(overOtherScreens);
            bool picking = room != null && scene == SceneSwitcher.SongSelectScene && switcher.MultiPick && !switcher.IsSwitching;
            var me = MultiSession.Me;
            var select = SongSelectManager.Instance;
            bool drawing = picking && select != null && select.RoomDraw;
            // The wheel is the draw: nothing stands beside it.
            double clock = Time.realtimeSinceStartupAsDouble;
            shownStamps.Clear();
            foreach (var sent in stamps.Where(s => s.Value.Until <= clock).Select(s => s.Key).ToList()) stamps.Remove(sent);
            foreach (var sent in stamps) shownStamps[sent.Key] = sent.Value.Stamp;
            bool roster = picking && !drawing && (room.Phase == Phase.SongSelect || room.Phase == Phase.Course);
            if (roster) Roster.Show(room, MultiSession.MyUserId, switcher.Lead == Side.P1, shownStamps);
            else Roster.Hide();
            HandleStamps(roster);
            // The player's pick is in and the room has not drawn yet: the wheel stays where it was,
            // a little darker, under the word that says so.
            bool picked = picking && !drawing && room.Phase == Phase.SongSelect && select != null && select.RoomWaiting;
            if (pickedDim.gameObject.activeSelf != picked)
            {
                pickedDim.gameObject.SetActive(picked);
                pickedPlate.gameObject.SetActive(picked);
            }
            if (picked) { pickedText.text = MultiText.Get("pick.picked"); pickedText.Squeeze(480); }
            // Until the room draws the pick can be taken back; not while something else has the keys.
            bool unpick = picked && select.CanUnpickForRoom;
            if (unpickPill.gameObject.activeSelf != unpick) unpickPill.gameObject.SetActive(unpick);
            if (unpick) LayOutUnpick();
            BannerUrgent = false;
            if (overOtherScreens)
            {
                long left = MultiSession.RemainingMs;
                long seconds = (left + 999) / 1000;
                bool owes = picking && OwesChoice(room, me);
                // Once the roll has come to rest: whose pick it was.
                string phase = drawing && select.RoomDrawSettled ? DrawnBy(room)
                    : picking && !owes && !drawing && room.Phase != Phase.SongDraw ? MultiText.Get("pick.waiting") : PhaseText(room);
                string text = MultiText.Format("banner.room", room.Code) + "　" + phase;
                if (left >= 0) text += "　" + MultiText.Format("banner.left", seconds);
                bannerText.text = text;
                bannerText.Squeeze(920);
                // The last seconds of a choice the player has not made: red, and a tick a second.
                BannerUrgent = owes && left >= 0 && seconds > 0 && seconds <= UrgentSeconds;
                bannerText.color = BannerUrgent ? UrgentColor : Color.white;
                if (BannerUrgent && tickedSecond != seconds) { tickedSecond = (int)seconds; sfx.PlayAudioOneShot(art.ka); }
            }
            if (!BannerUrgent) tickedSecond = -1;
            // While the room is being joined again after the connection dropped, every screen says so.
            if (MultiSession.IsReconnecting) { toastText.text = MultiText.Get("notice.reconnecting"); toastUntil = Time.unscaledTime + 0.5f; }
            bool toast = Time.unscaledTime < toastUntil;
            if (toastPlate.gameObject.activeSelf != toast) toastPlate.gameObject.SetActive(toast);
            if (toast)
            {
                // Clear of the lane and the scoreboard in a play, below the banner elsewhere.
                toastPlate.rectTransform.Center(960, SceneSwitcher.IsPlayScene(scene) ? 640 : 160);
                toastText.Squeeze(1040);
            }
        }

        static string DrawnBy(Room room)
        {
            var picker = MultiSession.Find(room.SongPickedBy);
            return picker != null ? MultiText.Format("draw.pickedBy", MultiText.Name(picker.Nickname)) : MultiText.Get("draw.chance");
        }

        /// <summary>What the room is doing, as the banner and the room screen head it.</summary>
        public static string PhaseText(Room room)
        {
            switch (room.Phase)
            {
                case Phase.Lobby: return MultiText.Get("phase.lobby");
                case Phase.SongSelect: return MultiText.Get("phase.songSelect");
                case Phase.SongDraw: return MultiText.Get("phase.songDraw");
                case Phase.Course: return MultiText.Get("phase.course");
                case Phase.Loading: return MultiText.Get("phase.loading");
                case Phase.Playing: return MultiText.Get("phase.playing");
                case Phase.Result: return MultiText.Get("phase.result");
                default: return "";
            }
        }
    }
}

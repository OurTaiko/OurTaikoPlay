using System;
using OurTaiko.Multi;
using OurTaiko.Online;
using OurTaiko.Remote.Proto;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko.Remote
{
    /// <summary>
    /// What a remote two-player room asks of the game wherever the player is. It is made when the room screen
    /// first opens and stays for the rest of the run, following the open session (RemoteSession.Current):
    ///  - it takes the player from screen to screen as the room moves on (RemoteFlow.SceneFor), and into the play
    ///    once both are ready;
    ///  - the loading curtain shows how far each player is (RemoteLoadView);
    ///  - over song select it says whose turn it is and the time left, over every screen but the play that a
    ///    connection is being made again, and anywhere the room's notices for a few seconds;
    ///  - the partner's coming and the start of a round are heard once each;
    ///  - leaving the room is asked twice here (AskLeave).
    /// </summary>
    public sealed class RemoteDirector : MonoBehaviour
    {
        public const int SortingOrder = 30500;
        public const float ToastSeconds = 3.5f;
        const double LeaveConfirmSeconds = 3;
        /// <summary>The last seconds before a room closes for want of anything happening are counted down.</summary>
        public const int IdleWarningSeconds = 60;

        public static RemoteDirector Instance { get; private set; }

        SceneSwitcher switcher;
        MultiArt art;
        RectTransform stage;
        Line banner, notice, toast;
        AudioSource sfx;
        float toastUntil;
        double leaveAskedAt = double.NegativeInfinity;
        /// <summary>Song select has been opened for a pick since the room screen was entered from Entry.</summary>
        bool selectPrepared;
        bool wasReconnecting;
        Phase toldIn;
        /// <summary>The round that is to be played as soon as the room screen can go.</summary>
        RemoteMatch pending;
        /// <summary>The round last begun, until it is known to have come to nothing.</summary>
        RemoteMatch launched;
        string resolvedId;
        SongDefinition resolved;

        public RemoteSession Session { get; private set; }
        public RemoteLoadView Loading { get; private set; }
        /// <summary>The two players' first meeting has been shown (RemoteRoomScene); the song may be picked.</summary>
        public bool Met { get; set; }
        /// <summary>The room screen, once it is up, is to look for another partner: 重新找人 was pressed on the result.</summary>
        public bool FindAgain { get; set; }
        /// <summary>Why the last round came to nothing, until another begins or another song is up; "" when none did.</summary>
        public string Failure { get; private set; } = "";
        /// <summary>The server takes no new songs: it is about to be replaced.</summary>
        public bool Draining { get; private set; }

        /// <summary>The texts now shown ("" when hidden), for tests.</summary>
        public string BannerText => banner?.Shown ?? "";
        public string NoticeText => notice?.Shown ?? "";
        public string ToastText => toast?.Shown ?? "";
        /// <summary>The sound played last, for tests.</summary>
        public AudioClip LastSound { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        /// <summary>The one director, made on the first call and kept across scenes.</summary>
        public static RemoteDirector Ensure()
        {
            if (Instance != null) return Instance;
            var go = new GameObject(nameof(RemoteDirector));
            DontDestroyOnLoad(go);
            return Instance = go.AddComponent<RemoteDirector>();
        }

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            art = MultiArt.Load();
            Build();
            Follow();
        }

        void OnDestroy()
        {
            Listen(Session, false);
            partner?.Dispose();
            if (Instance == this) Instance = null;
        }

        /// <summary>Follows the session now open; called as one is opened, so that nothing it says is missed.</summary>
        public void Follow()
        {
            if (Session == RemoteSession.Current) return;
            Listen(Session, false);
            Session = RemoteSession.Current;
            Met = Draining = wasReconnecting = false;
            Failure = "";
            pending = launched = null;
            resolvedId = null; resolved = null;
            Listen(Session, true);
        }

        void Listen(RemoteSession session, bool on)
        {
            if (session == null) return;
            session.PartnerEntered -= OnPartnerEntered;
            session.LoadBegan -= OnLoadBegan;
            session.Noticed -= OnNoticed;
            session.Closed -= OnClosed;
            if (!on) return;
            session.PartnerEntered += OnPartnerEntered;
            session.LoadBegan += OnLoadBegan;
            session.Noticed += OnNoticed;
            session.Closed += OnClosed;
        }

        /// <summary>A new visit from Entry: song select starts from its top again.</summary>
        public void BeginVisit() => selectPrepared = false;

        // ---------------------------------------------------------------- what the room says

        void OnPartnerEntered() => Play(art.joined);

        void OnLoadBegan(RemoteMatch match)
        {
            Failure = "";
            match.Seats[match.LocalSeat].Player = OwnPlayer();
            Dress(match);
            pending = match;
            Play(art.started);
        }

        void OnNoticed(RemoteNotice said)
        {
            string text = RemoteText.Describe(said, Session.LocalSeat);
            if (said.Code == "DRAINING") { Draining = true; Toast(text); return; }
            // A round that came to nothing leads back to the setup: the song's card there says why, for as long as it stands.
            if (said.Code == "SONG_UNAVAILABLE" || said.Code == "NOT_CHOOSER") Toast(text);
            else Failure = text;
        }

        /// <summary>The room and the result say themselves why it closed; song select is left for the room; the play goes on under this.</summary>
        void OnClosed(string code)
        {
            pending = null;
            if (code != "PARTNER_LEFT" && SceneSwitcher.IsPlayScene(SceneSwitcher.CurrentScene)) Toast(RemoteText.Describe(code));
        }

        /// <summary>This machine's player, whole: the plate of the seat that leads here.</summary>
        public static PlayerInfo OwnPlayer()
        {
            var controller = PlayerInfoController.EnsureInstance();
            return SceneSwitcher.EnsureInstance().Lead == Side.P1 ? controller.Info : controller.SecondInfo;
        }

        // ---------------------------------------------------------------- how the partner looks

        RemotePartner partner;
        RemoteSession partnerOf;
        RemoteMatch dressed;
        int dressedVersion;

        /// <summary>The partner now in the room, as their account looks; null without one. Another partner, or another room, is another object.</summary>
        public RemotePartner Partner
        {
            get
            {
                var member = Session?.Partner;
                if (partner != null && (partnerOf != Session || !partner.Is(member, 1 - Session.LocalSeat))) { partner.Dispose(); partner = null; }
                if (partner == null && member != null)
                {
                    partner = new RemotePartner(member, 1 - Session.LocalSeat);
                    partnerOf = Session;
                }
                return partner;
            }
        }

        /// <summary>
        /// Asks for the partner's look from the meeting on, but never during a play. A round shows, from its curtain
        /// to its result, what was known when its loading ended.
        /// </summary>
        void FollowPartner(string scene)
        {
            var now = Partner;
            if (now == null) return;
            if (SceneSwitcher.IsPlayScene(scene)) { now.Pause(); return; }
            now.Fetch(Session.Phase);
            if (Session.Phase == Phase.Loading) Dress(Session.Match);
        }

        void Dress(RemoteMatch match)
        {
            var now = Partner;
            if (match == null || now == null || dressed == match && dressedVersion == now.Version) return;
            dressed = match;
            dressedVersion = now.Version;
            var seat = match.Seats[match.PartnerSeat];
            seat.Player = now.Player;
            seat.Don = now.Don;
            Loading.PartnerChanged(match);
        }

        /// <summary>
        /// The room's song as one of this game's, made once; null when the room has none or this game cannot have it
        /// (its source is unknown here, or the chart cannot be read).
        /// </summary>
        public SongDefinition Song()
        {
            var song = Session?.Room?.Song;
            string id = song == null || song.ChartId.Length == 0 ? null : song.Source + "/" + song.ChartId;
            if (id == resolvedId) return resolved;
            resolvedId = id;
            resolved = null;
            Failure = "";
            if (id == null) return null;
            try { resolved = Session.Song(); }
            catch (RemoteException error) { Log.Warn("Remote", "The room's song cannot be played here: " + error.Message, this); }
            return resolved;
        }

        // ---------------------------------------------------------------- where the player is taken

        void Update()
        {
            Follow();
            string scene = SceneSwitcher.CurrentScene;
            if (!switcher.IsSwitching && scene != SceneSwitcher.SongSelectScene) switcher.RemotePick = false;
            if (Session != null)
            {
                Song();
                // Back in a room that is past its first song's choosing (the game was closed meanwhile): they have met.
                if (Session.Phase > Phase.Select) Met = true;
                // What was said of one step of the room is over with it.
                if (toldIn != Session.Phase) { toldIn = Session.Phase; toastUntil = 0; }
                // The notice of it went to nobody when the player was cut off: the room they came back to is all there is.
                if (launched != null && launched.Link.Voided)
                {
                    launched = null;
                    if (Failure.Length == 0) Failure = RemoteText.Describe(new RemoteNotice("START_VOIDED", null), Session.LocalSeat);
                }
                if (switcher.RemotePick && scene == SceneSwitcher.SongSelectScene) SongSelectManager.Instance?.FollowRemote();
                FollowPartner(scene);
                if (!switcher.IsInputBlocked) Go(scene);
            }
            Loading.Show(Session, switcher);
            Show(scene);
        }

        void Go(string scene)
        {
            if (pending != null && pending.Link.Abandoned) pending = null;
            if (pending != null && scene == SceneSwitcher.RemoteRoomScene) { Launch(); return; }
            if (scene == SceneSwitcher.ResultScene && switcher.RemoteOutcome == null) return;
            bool open = Session.Status != RemoteStatus.Closed && !Session.IsLeaving;
            string next = RemoteFlow.SceneFor(scene, open, Session.Phase, Session.IsChooser, switcher.RemotePick, Met);
            if (next == SceneSwitcher.SongSelectScene) OpenSongSelect();
            else if (next != null) switcher.SwitchScene(next);
        }

        void Launch()
        {
            var match = launched = pending;
            pending = null;
            var song = Song();
            if (song != null && switcher.Play(PlayRequest.RemoteRound(song, match))) return;
            match.Link.LoadFailed("LOAD_FAILED");
        }

        void OpenSongSelect()
        {
            switcher.SeatLeadAlone();
            switcher.PracticeMode = false;
            switcher.RemotePick = true;
            switcher.RemoteSide = Session.LocalSeat == 1 ? Side.P2 : Side.P1;
            if (!selectPrepared)
            {
                selectPrepared = true;
                SongSelectManager.EnsureInstance().Reset();
                LocalSongLibrary.EnsureInstance().Refresh();
            }
            switcher.SwitchScene(SceneSwitcher.SongSelectScene);
        }

        /// <summary>
        /// Leaving a room with somebody in it, asked twice within a few seconds. The room being gone takes the
        /// player out of song select (RemoteFlow).
        /// </summary>
        /// <returns>True when it was the second asking and the room is being left.</returns>
        public bool AskLeave()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - leaveAskedAt > LeaveConfirmSeconds)
            {
                leaveAskedAt = now;
                Toast(RemoteText.Get("leaveConfirm"));
                return false;
            }
            leaveAskedAt = double.NegativeInfinity;
            toastUntil = 0;
            Session?.Leave();
            return true;
        }

        void Play(AudioClip clip)
        {
            if (clip == null) return;
            LastSound = clip;
            sfx.PlayAudioOneShot(clip);
        }

        // ---------------------------------------------------------------- over every screen

        void Build()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            stage = new GameObject("Stage", typeof(RectTransform)).GetComponent<RectTransform>();
            stage.SetParent(transform, false);
            stage.anchorMin = stage.anchorMax = stage.pivot = new Vector2(0.5f, 0.5f);
            stage.sizeDelta = new Vector2(1920, 1080);
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            sfx.SetAudioGroup(AudioGroup.Effects);
            sfx.PrepareAudioEffects(art.joined, art.started);
            banner = new Line("Banner", stage, art.panel, 980, 84, 36);
            notice = new Line("Notice", stage, art.panel, 980, 76, 32, PlateUi.Gold);
            toast = new Line("Toast", stage, art.panel, 1320, 104, 36);
            Loading = new RemoteLoadView(switcher.Curtain, art);
        }

        /// <summary>
        /// Song select fills the stage from top to bottom, whichever side its player stands on. What is free on
        /// both layouts is the corner right of the wheel's upper boards and above the jacket or the score table:
        /// the lines are stacked there, narrow and as high as their text.
        /// </summary>
        const float CornerLeft = 1466, CornerTop = 14, CornerWidth = 440, CornerSize = 25, CornerGap = 6, CornerMargin = 16;

        /// <summary>One line of text on a plate: at its own size and squeezed into it, or folded into song select's corner.</summary>
        sealed class Line
        {
            readonly Image plate;
            readonly TextMeshProUGUI text;
            readonly Vector2 size, textSize;
            readonly float fontSize;
            bool corner;

            public Line(string name, RectTransform stage, Sprite panel, float width, float height, float fontSize, Color? color = null)
            {
                size = new Vector2(width, height);
                this.fontSize = fontSize;
                plate = SkinUi.Image(name, stage, panel, width, height);
                text = SkinUi.Text("Text", plate.transform, fontSize);
                if (color is Color tint) text.color = tint;
                textSize = text.rectTransform.sizeDelta;
                text.rectTransform.anchorMin = text.rectTransform.anchorMax = text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                text.rectTransform.anchoredPosition = Vector2.zero;
                plate.gameObject.SetActive(false);
            }

            public string Shown => plate != null && plate.gameObject.activeSelf ? text.text : "";
            public RectTransform Rect => plate.rectTransform;

            /// <summary>Shows `line`, or nothing for an empty one.</summary>
            public void Write(string line, bool inCorner)
            {
                bool shown = !string.IsNullOrEmpty(line);
                if (plate.gameObject.activeSelf != shown) plate.gameObject.SetActive(shown);
                if (!shown || text.text == line && corner == inCorner) return;
                corner = inCorner;
                text.text = line;
                text.fontSize = corner ? CornerSize : fontSize;
                text.textWrappingMode = corner ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
                text.rectTransform.sizeDelta = textSize;
                plate.rectTransform.sizeDelta = size;
                text.Squeeze(corner ? float.PositiveInfinity : size.x - 70);
                if (!corner) return;
                float width = CornerWidth - 2 * CornerMargin, height = text.GetPreferredValues(line, width, float.PositiveInfinity).y;
                text.rectTransform.sizeDelta = new Vector2(width, height);
                plate.rectTransform.sizeDelta = new Vector2(CornerWidth, height + 2 * CornerMargin);
            }
        }

        /// <summary>Shows a line over whatever screen is up for ToastSeconds.</summary>
        public void Toast(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            said = text;
            toastUntil = Time.unscaledTime + ToastSeconds;
            Show(SceneSwitcher.CurrentScene);
        }
        string said = "";

        /// <summary>Whole seconds until the room closes for want of anything happening; -1 while that is far off.</summary>
        public int IdleSeconds
        {
            get
            {
                long left = Session == null || Session.Status == RemoteStatus.Closed || Session.Phase == Phase.Loading ? -1 : Session.RemainingMs;
                return left < 0 || left > IdleWarningSeconds * 1000 ? -1 : (int)((left + 999) / 1000);
            }
        }

        void Show(string scene)
        {
            bool open = Session != null && Session.Status != RemoteStatus.Closed;
            bool picking = open && switcher.RemotePick && scene == SceneSwitcher.SongSelectScene && !switcher.IsSwitching;
            banner.Write(!picking ? "" : Session.IsPicking ? RemoteText.Get("pick.sending")
                : IdleSeconds >= 0 ? RemoteText.Format("idle", IdleSeconds) : RemoteText.Get("pick.yours"), true);

            bool reconnecting = open && Session.Status == RemoteStatus.Reconnecting;
            bool back = wasReconnecting && open && !reconnecting;
            wasReconnecting = reconnecting;
            if (back) Toast(RemoteText.Get("notice.back"));
            // Only a remote play's own screens: after its end the player may be anywhere. The lanes say it themselves.
            bool ours = picking || scene == SceneSwitcher.RemoteRoomScene || scene == SceneSwitcher.ResultScene && switcher.RemoteOutcome != null;
            bool away = open && Session.Status == RemoteStatus.Connected && Session.Partner is { Connected: false };
            bool toasting = Time.unscaledTime < toastUntil;
            toast.Write(toasting ? said : "", picking);
            // The corner has room for one of the two; what stands is said again when what was just said has gone.
            notice.Write(!ours || Session?.IsLeaving == true || picking && toasting ? "" : reconnecting ? RemoteText.Get("notice.reconnecting")
                : away ? RemoteText.Get("notice.partnerAway") : "", picking);
            if (picking)
            {
                float top = CornerTop;
                foreach (var line in new[] { banner, toast, notice })
                {
                    if (line.Shown.Length == 0) continue;
                    line.Rect.TopLeft(CornerLeft, top);
                    top += line.Rect.sizeDelta.y + CornerGap;
                }
                return;
            }
            // Clear of the screen's own title: beside it in the room, under it on the result.
            bool result = scene == SceneSwitcher.ResultScene;
            notice.Rect.Center(result ? 960 : 1090, result ? 160 : 52);
            toast.Rect.Center(960, 1016);
        }
    }
}

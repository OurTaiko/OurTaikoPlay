using System;
using System.Collections.Generic;
using OurTaiko.Multi;
using OurTaiko.Online;
using OurTaiko.Remote;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Remote.Room, 远程双人's screen, reached from Entry's board, and what a turn at a cabinet of the hall has between
    /// its songs (SceneSwitcher.PlayAtCabinet), where a player may be alone and the end leads to the hall. Out of a room it is a menu: be paired with whoever
    /// waits, open a room, or enter a room's 5-digit number. In a room it is where the two are between songs:
    /// waiting for the other player, their meeting, the partner's picking of the song, and the song's setup, where
    /// each takes a course and options and says they are ready. The picking itself is song select's and the song
    /// is loaded from here (RemoteDirector). Once the room has ended it says why and what can be done next.
    ///
    /// 1P stands on the left and 2P on the right on both machines; 「你」 marks the one playing here. What is
    /// between them is drawn in code (RemoteRoomScene.Build.cs) and drawn again when the room or what was chosen
    /// changes. Ka (← →) moves between the controls, ↑ ↓ go to the row above or below, don (Enter) presses the
    /// focused one, a tap or click presses a control directly, Back leaves: the number entry, the room, then the
    /// screen. Leaving is asked twice once there is a partner to leave.
    /// </summary>
    public sealed partial class RemoteRoomScene : MonoBehaviour
    {
        public RectTransform stage;
        public AudioSource bgm, sfx;

        public RemoteView Shown { get; private set; }
        public IReadOnlyList<PlateUi.Control> Controls => ui.Controls;
        public PlateUi.Control Focused => ui.Focused;
        /// <summary>The line under the menu and the number entry: why the last room could not be joined.</summary>
        public string Message { get; private set; } = "";
        /// <summary>The room number typed so far.</summary>
        public string Code => pad.Code;
        /// <summary>The screen is on its way back to Entry and takes no more input.</summary>
        public bool HasLeft { get; private set; }
        /// <summary>The course (a Difficulty's number) this player has chosen of the room's song; -1 when there is none to choose.</summary>
        public int Course { get; private set; } = -1;
        /// <summary>The options they play it with.</summary>
        public PlayOptions Options { get; private set; } = new PlayOptions();
        /// <summary>The sound played last, for tests.</summary>
        public AudioClip LastSound { get; private set; }

        /// <summary>The system clipboard, read and written; tests put their own in its place.</summary>
        public Func<string> ReadClipboard { get => pad.ReadClipboard; set => pad.ReadClipboard = value; }
        public Action<string> WriteClipboard = text => GUIUtility.systemCopyBuffer = text;

        /// <summary>How long the two players' first meeting stands before the song's picking begins; a don cuts it short.</summary>
        public const double MeetingSeconds = 3;

        SceneSwitcher switcher;
        MultiArt art;
        RemoteDirector director;
        PlateUi ui;
        RoomCodePad pad;
        bool dirty = true, enteringCode, signingIn;
        double metAt = -1;
        /// <summary>The way into a room last chosen, for another try once the player has signed in again.</summary>
        Action joining;
        bool askedToSignIn;
        /// <summary>The song, and the room's round, Course and Options were chosen for.</summary>
        SongDefinition chosenFor;
        int chosenRound;
        RemoteSession followed;

        RemoteSession Session => director.Session;
        RemoteView ViewNow => RemoteFlow.ViewOf(Session, enteringCode, switcher.CabinetTurn != null);
        IReadOnlyList<int> CoursesOf(OnlineChart chart) => RemoteFlow.CoursesFor(chart, Session.LocalSeat, Session.Partner != null);

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            art = MultiArt.Load();
            director = RemoteDirector.Ensure();
            // The mode has one player at each machine: whoever led the way here.
            switcher.SeatLeadAlone();
            switcher.PracticeMode = false;
            if (switcher.FromScene == SceneSwitcher.EntryScene || string.IsNullOrEmpty(switcher.FromScene)) director.BeginVisit();
            ui = new PlateUi(stage, art, Tap);
            pad = new RoomCodePad(() => dirty = true, () => director.Toast(RemoteText.Get("code.pasteNothing")));
            switcher.SceneChanging += OnSceneChanging;
            BuildBackdrop();
            TakeEnd();
            if (director.FindAgain) { director.FindAgain = false; Find(); }
            Rebuild();
        }

        void Start()
        {
            if (bgm != null && art.bgm != null)
            {
                bgm.SetAudioGroup(AudioGroup.Bgm);
                bgm.clip = art.bgm; bgm.loop = true;
                bgm.PlayAudio();
            }
            if (sfx != null) { sfx.SetAudioGroup(AudioGroup.Effects); sfx.PrepareAudioEffects(art.don, art.ka); }
        }

        void OnDestroy()
        {
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
            if (followed != null) followed.Changed -= MarkDirty;
        }

        void OnSceneChanging(string scene) { if (bgm != null) bgm.StopAudio(); }
        void MarkDirty() => dirty = true;

        void Follow()
        {
            director.Follow();
            if (followed == Session) return;
            if (followed != null) followed.Changed -= MarkDirty;
            followed = Session;
            if (followed != null) followed.Changed += MarkDirty;
            metAt = -1;
            dirty = true;
        }

        void Update()
        {
            TakeEnd();
            if (ViewNow != Shown || StatusLine() != shownStatus || (director.Partner?.Version ?? -1) != shownPartner) dirty = true;
            if (dirty) Rebuild();
            Meet();
            Animate();
            // The keys are no use on a touch screen without a keyboard, where every control is tapped.
            if (hint != null) hint.enabled = !Application.isMobilePlatform || InputManager.HardwareKeyboardConnected;
            if (switcher.IsInputBlocked || HasLeft) return;
            if (Shown == RemoteView.Code && CanJoin) pad.ReadKeyboard();
            PlateUi.ReadKeys(Back, Confirm, MoveRow, Move);
        }

        /// <summary>
        /// A session that ended before the two had met, or by the player's own leaving, is done with here: the
        /// menu, or the number entry, is back with the reason. One that ended after stays until the player goes on.
        /// </summary>
        void TakeEnd()
        {
            Follow();
            // From a cabinet RemoteDirector leads back to the hall.
            if (Session == null || switcher.CabinetTurn != null || Session.Status != RemoteStatus.Closed || Session.HasMet && Session.ClosedCode != "LEFT") return;
            string code = Session.ClosedCode;
            Forget();
            // The sign-in was no longer good: it is asked for, once, and the same way in is tried again.
            if (!askedToSignIn && joining != null && (code == "AUTH_REQUIRED" || code == "SIGN_IN_REQUIRED")) SignIn(code);
            else Message = RemoteText.Describe(code);
        }

        void Forget()
        {
            RemoteSession.Forget();
            Follow();
        }

        /// <summary>The first meeting stands for a moment, then the song may be picked.</summary>
        void Meet()
        {
            if (director.Met || Shown != RemoteView.Choosing || switcher.IsInputBlocked) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (metAt < 0) metAt = now;
            if (now - metAt >= MeetingSeconds) EndMeeting();
        }

        void EndMeeting()
        {
            director.Met = true;
            dirty = true;
        }

        // ---------------------------------------------------------------- input

        public void Move(int delta) { if (!HasLeft && ui.Move(delta)) Play(art.ka); }
        /// <summary>Up (-1) or down (1): to the row of controls above or below, as the screen looks.</summary>
        public void MoveRow(int direction) { if (!HasLeft && ui.MoveRow(direction)) Play(art.ka); }

        public void Confirm()
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            if (Shown == RemoteView.Choosing && !director.Met) { Play(art.don); EndMeeting(); }
            else if (Focused != null) PressFocused();
        }

        void PressFocused()
        {
            Play(art.don);
            Focused.Press?.Invoke();
        }

        /// <summary>A tap or click: the control is focused and pressed.</summary>
        public void Tap(string key)
        {
            if (!HasLeft && !switcher.IsInputBlocked && ui.Focus(key)) PressFocused();
        }

        public void Press(string key) => Tap(key);

        /// <summary>One step back: out of the number entry; out of the room, asked twice once there is a partner; else to Entry.</summary>
        public void Back()
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            Play(art.ka);
            switch (Shown)
            {
                case RemoteView.Menu: Exit(); return;
                case RemoteView.Code when CanJoin: ToMenu(); return;
                case RemoteView.Code:
                case RemoteView.Connecting:
                case RemoteView.Waiting: Session?.Leave(); return;
                case RemoteView.Leaving: return;
                case RemoteView.Ended: ToMenu(); return;
                default: director.AskLeave(); return;
            }
        }

        void Play(AudioClip clip)
        {
            if (clip == null) return;
            LastSound = clip;
            if (sfx != null) sfx.PlayAudioOneShot(clip);
        }

        // ---------------------------------------------------------------- the way into a room, and out

        /// <summary>No room is open or being joined, and the player is not being asked who they are.</summary>
        bool CanJoin => !signingIn && (Session == null || Session.Status == RemoteStatus.Closed);

        public void Find() => Join(() => RemoteSession.QuickMatch());
        public void CreateRoom() => Join(() => RemoteSession.CreatePrivate());
        public void EnterCode() { enteringCode = true; Message = ""; pad.Clear(); }

        public void JoinTyped()
        {
            if (!pad.IsComplete) { Message = RemoteText.Describe("BAD_ROOM_CODE"); dirty = true; return; }
            string code = Code;
            Join(() => RemoteSession.JoinRoom(code));
        }

        /// <summary>The room's number to the clipboard, to send to a friend.</summary>
        public void CopyCode()
        {
            string code = Session?.Room?.Code ?? "";
            if (code.Length == 0) return;
            WriteClipboard(code);
            director.Toast(RemoteText.Format("wait.copied", code));
        }

        /// <summary>
        /// Goes into a room, with the player signed in first: a guest is asked who they are where every player
        /// is (LoginPanel), and what they had chosen then goes on; turning back there leaves them where they were.
        /// </summary>
        void Join(Action join)
        {
            if (!CanJoin) return;
            joining = join;
            askedToSignIn = false;
            Message = "";
            dirty = true;
            if (RemoteSession.IsSignedIn) Open();
            else SignIn("SIGN_IN_REQUIRED");
        }

        void Open()
        {
            Forget();
            joining();
            Follow();
        }

        /// <summary>Asks who the player is, then goes on; reason is the code Message describes when they turn back.</summary>
        void SignIn(string reason)
        {
            askedToSignIn = signingIn = true;
            dirty = true;
            LoginPanel.Ask(switcher.Lead.Index(), joined =>
            {
                if (this == null || HasLeft) return;
                signingIn = false;
                dirty = true;
                if (joined && RemoteSession.IsSignedIn) Open();
                else Message = RemoteText.Describe(reason);
            });
        }

        /// <summary>From the number entry, or a room that has ended, to the three boards.</summary>
        public void ToMenu()
        {
            enteringCode = false;
            Message = "";
            Forget();
            pad.Clear();
        }

        /// <summary>To Entry.</summary>
        public void Exit()
        {
            if (!CanJoin) return;
            HasLeft = true;
            Forget();
            switcher.SwitchScene(SceneSwitcher.MenuScene);
        }

        // ---------------------------------------------------------------- the setup

        static OnlineChart ChartOf(SongDefinition song) => song != null && OnlineManager.Instance != null ? OnlineManager.Instance.ChartOf(song) : null;

        /// <summary>
        /// The course and options for the song now up: as the room has them for this player (a round that came to
        /// nothing keeps what was chosen), else their own starting ones, which the room is then told.
        /// </summary>
        void TakeSetup()
        {
            var song = director.Song();
            var chart = ChartOf(song);
            if (chart == null) { chosenFor = null; Course = -1; return; }
            if (chosenFor == song && chosenRound == Session.Room.Round) return;
            chosenFor = song;
            chosenRound = Session.Room.Round;
            int lead = switcher.Lead.Index();
            var setup = Session.Me?.Setup;
            Options = PlayerDefaults.PlayOptionsOf(lead);
            Course = RemoteFlow.CourseOf(chart, Session.LocalSeat, Session.Partner != null, setup);
            if (Course >= 0)
            {
                Options.speed = setup.Speed; Options.inverse = setup.Inverse; Options.display = setup.Display;
                Options.random = (RandomMode)setup.Random;
                return;
            }
            Course = RemoteFlow.StartCourse(CoursesOf(chart), switcher.LastDifficulty[0]);
            if (Course >= 0) Send(false);
        }

        /// <summary>Tells the room the course, the options and whether this player is ready.</summary>
        void Send(bool ready)
        {
            Session.SetSetup(Session.SetupFor(ChartOf(chosenFor), Course, Options), ready);
            dirty = true;
        }

        /// <summary>A choice can be changed: not while the player has said they are ready.</summary>
        bool CanChoose => Shown == RemoteView.Setup && Course >= 0 && !(Session.Me?.Ready ?? false);

        void Choose(Action change)
        {
            if (!CanChoose) return;
            change();
            Send(false);
        }

        public void ChooseCourse(int course) => Choose(() => Course = switcher.LastDifficulty[0] = course);

        /// <summary>Ready with what is chosen, or not after all.</summary>
        public void SetReady(bool ready)
        {
            if (Shown == RemoteView.Setup && Course >= 0) Send(ready);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Multi;
using OurTaiko.Multi.Proto;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OurTaiko
{
    // Multi.Room, マルチ演奏's screen (issue #38), reached from Entry's board. Out of a room it is a
    // menu: join a public room, make a private one, or enter a room's 5-digit number. In a room it
    // shows the members and what the room is doing, and offers what the player can do in that phase:
    // start (the host), pick a song (song select, or leave it to chance), pick a course of the song
    // drawn. The round itself is loaded by MultiDirector and played in Play.Single; afterwards this
    // screen shows the room's ranking of the round.
    //
    // The screen is drawn in code (MultiRoomScene.Build.cs): it is rebuilt whenever the room
    // changes, which is a few times a second at most. Ka (← →) moves between the controls, ↑ ↓ go
    // to the row above or below, don (Enter) presses the focused one, a tap or click presses a
    // control directly, Back leaves: the stamp list, the number entry, the room, then the screen.
    // What cannot be taken back is asked twice (Sure): leaving the room, by Back or by its plate,
    // removing a member, opening a private room to anyone.
    //
    // The room is heard too: someone coming into the lobby, the host starting a round, and the
    // last seconds of a choice the player still has to make (the clock turns red as well).
    public sealed partial class MultiRoomScene : MonoBehaviour
    {
        public RectTransform stage;
        public AudioSource bgm, sfx;

        public enum View { Menu, Code, Room, Result }

        public View Shown { get; private set; }
        public IReadOnlyList<PlateUi.Control> Controls => ui.Controls;
        public PlateUi.Control Focused => ui.Focused;
        // Connecting to a room.
        public bool IsBusy { get; private set; }
        // The line under the menu: progress, or why the last room ended or could not be joined.
        public string Message { get; private set; } = "";
        // The room number typed so far.
        public string Code { get; private set; } = "";
        public bool StampsOpen { get; private set; }
        public bool HasLeft { get; private set; }

        const double ConfirmSeconds = 3, StampSeconds = 3, ReturnedSeconds = 1;
        // The clock is red and ticks through this many last seconds of the player's own choice.
        public const int UrgentSeconds = 5;
        static readonly Color UrgentColor = new Color(1f, 0.45f, 0.4f);

        // The system clipboard; tests put their own in its place.
        public Func<string> ReadClipboard = () => GUIUtility.systemCopyBuffer;
        public Action<string> WriteClipboard = text => GUIUtility.systemCopyBuffer = text;
        // The sound played last, for tests.
        public AudioClip LastSound { get; private set; }
        // The clock is in the last seconds of a choice the player has not made.
        public bool ClockUrgent { get; private set; }

        SceneSwitcher switcher;
        MultiArt art;
        MultiDirector director;
        PlateUi ui;
        bool dirty = true, enteringCode, reviewing;
        double returnedSentAt = double.NegativeInfinity;
        // What was asked last (Sure) and when.
        string askedKey = "";
        double askedAt = double.NegativeInfinity;
        // Who was in the room and what it was doing at its last change (null: no room seen yet).
        HashSet<string> heardMembers;
        Phase heardPhase;
        int tickedSecond = -1;
        TMPro.TextMeshProUGUI hint;
        CancellationTokenSource cancel;
        // The stamp each member last sent, and until when it shows.
        readonly Dictionary<string, (int Stamp, double Until)> stamps = new Dictionary<string, (int, double)>();

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            art = MultiArt.Load();
            director = MultiDirector.Ensure();
            cancel = new CancellationTokenSource();
            // The mode has one player: whoever led the way here.
            switcher.SeatLeadAlone();
            switcher.PracticeMode = false;
            switcher.MultiPick = false;
            if (switcher.FromScene == SceneSwitcher.EntryScene || string.IsNullOrEmpty(switcher.FromScene)) director.BeginVisit();
            MultiSession.RoomChanged += OnRoomChanged;
            MultiSession.Closed += OnClosed;
            MultiSession.StampReceived += OnStamp;
            MultiAvatars.Loaded += OnAvatarLoaded;
            switcher.SceneChanging += OnSceneChanging;
            if (MultiSession.ClosedCode != null) { Message = MultiText.Describe(MultiSession.ClosedCode); MultiSession.ClosedCode = null; }
            ui = new PlateUi(stage, art, Tap);
            // Back from song select or a round: the room as it is makes no sound.
            Hear(MultiSession.Room, silent: true);
            BuildBackdrop();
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
            if (sfx != null) { sfx.SetAudioGroup(AudioGroup.Effects); sfx.PrepareAudioEffects(art.don, art.ka, art.joined, art.started); }
        }

        void OnDestroy()
        {
            MultiSession.RoomChanged -= OnRoomChanged;
            MultiSession.Closed -= OnClosed;
            MultiSession.StampReceived -= OnStamp;
            MultiAvatars.Loaded -= OnAvatarLoaded;
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
            cancel.Cancel(); cancel.Dispose();
        }

        void OnSceneChanging(string scene) { if (bgm != null) bgm.StopAudio(); }
        void OnRoomChanged(Room room)
        {
            dirty = true;
            Hear(room, silent: false);
        }

        // The sounds of a change in the room: a member who was not there before, while the room
        // waits in its lobby; the lobby giving way to picking songs. The first sight of a room
        // (joining it, coming back to this screen) is silent.
        void Hear(Room room, bool silent)
        {
            if (room == null) { heardMembers = null; return; }
            var members = new HashSet<string>(room.Members.Select(m => m.UserId));
            if (heardMembers != null && !silent)
            {
                if (heardPhase == Phase.Lobby && room.Phase == Phase.SongSelect) Play(art.started);
                else if (room.Phase == Phase.Lobby && members.Any(id => !heardMembers.Contains(id))) Play(art.joined);
            }
            heardMembers = members;
            heardPhase = room.Phase;
        }
        // A picture a placeholder stood in for has come.
        void OnAvatarLoaded() => dirty = true;

        void OnClosed(string code)
        {
            Message = code == "LEFT" ? "" : MultiText.Describe(code);
            MultiSession.ClosedCode = null;
            StampsOpen = false; enteringCode = false;
            stamps.Clear();
            heardMembers = null;
            askedKey = "";
            dirty = true;
        }

        void OnStamp(StampSent stamp)
        {
            stamps[stamp.UserId] = (stamp.StampId, Time.realtimeSinceStartupAsDouble + StampSeconds);
            dirty = true;
        }

        // The round's ranking, when there is one the player has not seen (or asked to see again). A
        // room already picking its next song does not put it in the way.
        bool ResultWaiting
        {
            get
            {
                var result = MultiSession.LastResult;
                if (result == null) return false;
                if (reviewing) return true;
                if (result.Round <= MultiSession.ShownResultRound) return false;
                var room = MultiSession.Room;
                return room == null || room.Phase == Phase.Result || room.Phase == Phase.Lobby;
            }
        }

        View Wanted => ResultWaiting ? View.Result : MultiSession.InRoom ? View.Room : enteringCode ? View.Code : View.Menu;

        void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            foreach (var expired in stamps.Where(s => s.Value.Until <= now).Select(s => s.Key).ToList()) { stamps.Remove(expired); dirty = true; }
            TellReturned(now);
            if (Wanted != Shown) dirty = true;
            if (dirty) Rebuild();
            ShowClock();
            // The keys are no use on a touch screen without a keyboard, where every control is tapped.
            if (hint != null) hint.enabled = !Application.isMobilePlatform || InputManager.HardwareKeyboardConnected;
            if (switcher.IsInputBlocked || HasLeft) return;
            if (Shown == View.Code) ReadDigits();
            if (InputManager.GetKeyDown(InputKey.Back)) Back();
            else if (InputManager.PlayerKeyDown(InputKey.LeftDon) || InputManager.PlayerKeyDown(InputKey.RightDon) || InputManager.GetKeyDown(InputKey.Confirm)) Confirm();
            else if (InputManager.GetKeyDown(InputKey.MenuUp)) MoveRow(-1);
            else if (InputManager.GetKeyDown(InputKey.MenuDown)) MoveRow(1);
            else if (InputManager.PlayerKeyDown(InputKey.LeftKa) || InputManager.GetKeyDown(InputKey.MenuLeft)) Move(-1);
            else if (InputManager.PlayerKeyDown(InputKey.RightKa) || InputManager.GetKeyDown(InputKey.MenuRight)) Move(1);
        }

        // After a play the room takes the player for away until the game says they are back; a
        // player who is away when the host starts the next round is left out of the room. This
        // screen being up is being back. It is said for as
        // long as the room has the player away (about once a second): a message sent while the
        // connection was down is lost, and the room's answer is the only proof it arrived.
        void TellReturned(double now)
        {
            var me = MultiSession.Me;
            if (me == null || !me.Away || !MultiSession.IsConnected || now - returnedSentAt < ReturnedSeconds) return;
            returnedSentAt = now;
            MultiSession.Returned();
        }

        // ---------------------------------------------------------------- input

        public void Move(int delta)
        {
            if (HasLeft || !ui.Move(delta)) return;
            Play(art.ka);
        }

        // Up (-1) or down (1): to the row of controls above or below, as the screen looks.
        public void MoveRow(int direction)
        {
            if (HasLeft || !ui.MoveRow(direction)) return;
            Play(art.ka);
        }

        public void Confirm()
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            var control = Focused;
            if (control == null) return;
            Play(art.don);
            control.Press?.Invoke();
        }

        // A tap or click: the control is focused and pressed.
        public void Tap(string key)
        {
            if (HasLeft || switcher.IsInputBlocked || !ui.Focus(key)) return;
            Confirm();
        }

        public void Press(string key) => Tap(key);

        public void Back()
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            Play(art.ka);
            if (StampsOpen) { StampsOpen = false; dirty = true; return; }
            switch (Shown)
            {
                case View.Result: DismissResult(); return;
                case View.Code: enteringCode = false; Code = ""; dirty = true; return;
                case View.Room: AskLeave(); return;
                default:
                    if (IsBusy) return;
                    HasLeft = true;
                    MultiSession.Forget();
                    switcher.SwitchScene(SceneSwitcher.MenuScene);
                    return;
            }
        }

        void Play(AudioClip clip)
        {
            if (clip == null) return;
            LastSound = clip;
            if (sfx != null) sfx.PlayAudioOneShot(clip);
        }

        // What cannot be taken back is done at the second asking within a few seconds; the first
        // says what a second will do. Asking for something else starts over.
        bool Sure(string key, string question)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (askedKey == key && now - askedAt <= ConfirmSeconds) { askedKey = ""; return true; }
            askedKey = key; askedAt = now;
            director.Toast(question);
            return false;
        }

        // Digits and Backspace typed on a keyboard, beside the on-screen keys.
        void ReadDigits()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            bool command = keyboard.ctrlKey.isPressed || keyboard.leftCommandKey.isPressed || keyboard.rightCommandKey.isPressed;
            if (command) { if (keyboard.vKey.wasPressedThisFrame) Paste(); return; }
            for (int digit = 0; digit <= 9; digit++)
                if (keyboard[digit == 0 ? Key.Digit0 : Key.Digit1 + (digit - 1)].wasPressedThisFrame || keyboard[Key.Numpad0 + digit].wasPressedThisFrame) TypeDigit(digit);
            if (keyboard.backspaceKey.wasPressedThisFrame) DeleteDigit();
        }

        public void TypeDigit(int digit)
        {
            if (Code.Length >= 5 || IsBusy) return;
            Code += (char)('0' + digit);
            dirty = true;
        }

        public void DeleteDigit()
        {
            if (Code.Length == 0 || IsBusy) return;
            Code = Code.Substring(0, Code.Length - 1);
            dirty = true;
        }

        // The room number a friend sent: the clipboard's digits, the first five of them.
        public void Paste()
        {
            if (IsBusy) return;
            string digits = new string((ReadClipboard() ?? "").Where(c => c >= '0' && c <= '9').Take(5).ToArray());
            if (digits.Length == 0) { director.Toast(MultiText.Get("code.pasteNothing")); return; }
            Code = digits;
            dirty = true;
        }

        // The room's number to the clipboard, to send to a friend.
        public void CopyCode()
        {
            var room = MultiSession.Room;
            if (room == null) return;
            WriteClipboard(room.Code);
            director.Toast(MultiText.Format("room.copied", room.Code));
        }

        // ---------------------------------------------------------------- what the controls do

        public void QuickMatch() => Connect(() => MultiSession.QuickMatchAsync(cancel.Token));
        public void CreateRoom() => Connect(() => MultiSession.CreatePrivateAsync(cancel.Token));
        public void EnterCode() { enteringCode = true; Code = ""; Message = ""; dirty = true; }

        public void JoinTyped()
        {
            if (Code.Length != 5) { director.Toast(MultiText.Describe("BAD_ROOM_CODE")); return; }
            string code = Code;
            Connect(() => MultiSession.JoinAsync(code, cancel.Token));
        }

        // A room needs an account. A player who came as a guest, or whose sign-in the room server
        // no longer takes, is asked who they are where every player is (LoginPanel), and the room
        // they wanted is then joined; turning back there leaves them at the menu with the reason.
        void Connect(Func<Task> join)
        {
            if (IsBusy || MultiSession.IsConnected) return;
            if (MultiSession.IsSignedIn) { JoinRoom(join, true); return; }
            SignIn(join, "SIGN_IN_REQUIRED");
        }

        void SignIn(Func<Task> join, string reason)
        {
            LoginPanel.Ask(switcher.Lead.Index(), joined =>
            {
                if (this == null || HasLeft) return;
                if (joined && MultiSession.IsSignedIn) { JoinRoom(join, false); return; }
                Message = MultiText.Describe(reason);
                dirty = true;
            });
        }

        // askAgain: a sign-in the room refuses is asked for once more.
        async void JoinRoom(Func<Task> join, bool askAgain)
        {
            if (IsBusy || MultiSession.IsConnected) return;
            IsBusy = true;
            Message = MultiText.Get("menu.connecting");
            dirty = true;
            string failure = null;
            try { await join(); }
            catch (OperationCanceledException) { return; }
            catch (MultiException error) { failure = error.Code; }
            catch (Exception error)
            {
                Log.Warn("Multi", "Could not join a room: " + error.Message);
                failure = "CONNECTION_LOST";
            }
            if (this == null) return;
            IsBusy = false;
            if (askAgain && (failure == "AUTH_REQUIRED" || failure == "SIGN_IN_REQUIRED"))
            {
                Message = "";
                dirty = true;
                SignIn(join, failure);
                return;
            }
            Message = failure == null ? "" : MultiText.Describe(failure);
            if (failure == null) { enteringCode = false; Code = ""; }
            dirty = true;
        }

        // Leaving a room, by Back or by its plate, is asked twice: the round goes on without the player.
        public void AskLeave()
        {
            if (Sure("leave", MultiText.Get("room.leaveConfirm"))) LeaveRoom();
        }

        public void LeaveRoom()
        {
            askedKey = "";
            _ = MultiSession.LeaveAsync();
        }

        // The host removes a member: they cannot come back to a private room without its number.
        public void AskKick(string userId)
        {
            var member = MultiSession.Find(userId);
            if (member == null) return;
            if (Sure("kick:" + userId, MultiText.Format("room.kickConfirm", MultiText.Name(member.Nickname)))) MultiSession.Kick(userId);
        }

        // A private room opened to anyone stays open.
        public void AskOpen()
        {
            if (Sure("open", MultiText.Get("room.openConfirm"))) MultiSession.OpenRoom();
        }

        public void ChooseSong()
        {
            if (!director.OpenSongSelect()) return;
            HasLeft = true;
        }

        // おまかせ: any song, on the course the player last chose.
        public void LeaveToChance() => MultiSession.PickSong("", "", PreferredCourse());

        string PreferredCourse()
        {
            switch (switcher.LastDifficulty[0])
            {
                case (int)Difficulty.Easy: return "Easy";
                case (int)Difficulty.Normal: return "Normal";
                case (int)Difficulty.Hard: return "Hard";
                case (int)Difficulty.Ura: return "Edit";
                default: return "Oni";
            }
        }

        // A course of the drawn song: it is taken and the player is ready.
        public void TakeCourse(string course)
        {
            MultiSession.PickCourse(course);
            MultiSession.SetReady(true);
        }

        public void SendStamp(int id)
        {
            StampsOpen = false;
            MultiSession.SendStamp(id);
            dirty = true;
        }

        public void ShowLastResult() { reviewing = true; dirty = true; }

        public void DismissResult()
        {
            if (MultiSession.LastResult != null) MultiSession.ShownResultRound = Math.Max(MultiSession.ShownResultRound, MultiSession.LastResult.Round);
            reviewing = false;
            dirty = true;
        }
    }
}

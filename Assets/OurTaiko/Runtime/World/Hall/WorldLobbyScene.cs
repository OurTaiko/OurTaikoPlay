using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Multi;
using OurTaiko.Remote;
using OurTaiko.World.Proto;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace OurTaiko.World
{
    /// <summary>What is open over the hall.</summary>
    public enum HallPanel { None, Connect, Intro, Offer, Invite, Cabinet, List, Watch, Person, Block, Report, Emotes, Menu, Blocks }

    /// <summary>
    /// World.Lobby, the arcade everybody of world mode walks about in. It shows the open WorldSession and enters a
    /// hall when none is open; it is left for the plays at a cabinet (SceneSwitcher.PlayAtCabinet) with the session
    /// going on, and comes back to where the server then has the player.
    ///
    /// With nothing open the keys walk (HallInput, HallPad) and E looks at the cabinet in reach. A don opens the list
    /// of the cabinets, for those who have only a drum: from then on, as in every panel, ka moves the focus and don
    /// presses it. What the server asks (the player's turn, to queue with somebody) comes over anything else, and its
    /// countdown is the server's.
    /// </summary>
    public sealed partial class WorldLobbyScene : MonoBehaviour
    {
        /// <summary>The canvas's layer for everything drawn in code; as large as the screen's safe area.</summary>
        public RectTransform stage;
        public HallPad pad;
        public WorldCamera eye;
        public HallWalker walker;
        public HallPeople people;
        public HallShow show;
        public HallBoards boards;
        public HallSound sound;
        public HallPoints points;
        /// <summary>The mode's mark, as on its board on Entry.</summary>
        public Sprite mark;
        /// <summary>By their ids.</summary>
        public HallCabinet[] cabinets;

        /// <summary>Degrees a pixel of the canvas turns the eye by, and the right stick a second.</summary>
        const float DragTurn = 0.16f, StickTurn = 150;
        /// <summary>How near somebody is to be spoken of with E.</summary>
        const float PersonReach = 1.8f;
        /// <summary>Degrees beside a cabinet the eye looks while its panel is open.</summary>
        const float Aside = 13;

        public HallPanel Shown { get; private set; } = HallPanel.Connect;
        public IReadOnlyList<PlateUi.Control> Controls => ui.Controls;
        public PlateUi.Control Focused => ui.Focused;
        public string AllText => hud.AllText + "\n" + ui.AllText;
        /// <summary>The cabinet in reach, 0 for none.</summary>
        public int Near { get; private set; }
        /// <summary>The cabinet the open panel is about, or the one watched.</summary>
        public int Cabinet { get; private set; }
        public WorldSession Session { get; private set; }
        /// <summary>The screen is on its way out and takes no more input.</summary>
        public bool HasLeft { get; private set; }

        SceneSwitcher switcher;
        MultiArt art;
        HallInput input;
        /// <summary>What is always there, and the open panel, which has the focus.</summary>
        PlateUi hud, ui;
        HallPanel opened;
        /// <summary>Whom the panel of a person, and of a report, is about.</summary>
        string person = "";
        bool dirty = true, signingIn, askedToSignIn, placed;
        int view;
        /// <summary>The watched cabinet's screen laid over the hall (the last of the views), and when a key was last pressed there.</summary>
        RawImage full;
        float touchedAt;
        /// <summary>The bar of views, which goes away over the screen until something is pressed again.</summary>
        CanvasGroup watchBar;
        const float BarSeconds = 3;
        /// <summary>Another try once the player has signed in, or presses for it.</summary>
        string closedCode = "";
        int samples;
        float scale;

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            art = MultiArt.Load();
            // One player at each machine: whoever led the way here.
            switcher.SeatLeadAlone();
            switcher.PracticeMode = false;
            input = new HallInput();
            BuildFull(Layer("Full"));
            hud = new PlateUi(Layer("Hud"), art, Tap) { MarksFocus = false };
            var panel = Layer("Panel");
            watchBar = panel.gameObject.AddComponent<CanvasGroup>();
            ui = new PlateUi(panel, art, Tap);
            pad.Tapped += TapHall;
            pad.Held += HoldHall;
            switcher.SceneChanging += OnSceneChanging;
            MultiAvatars.Loaded += MarkDirty;
            BuildPad();
            SetQuality();
            walker.Place(HallPlan.Entrance, 0);
            eye.Follow(walker.transform, 0);
            foreach (var cabinet in cabinets) cabinet.ShowSpareSticks(true);
        }

        async void Start()
        {
            sound.Open(art.don, art.ka);
            try { await PersonModel.ReadDefaultsAsync(destroyCancellationToken); }
            catch (OperationCanceledException) { return; }
            if (HasLeft) return;
            if (WorldSession.Current is { Status: not WorldStatus.Closed }) Take(WorldSession.Current);
            else Enter();
        }

        RectTransform Layer(string name)
        {
            var layer = SkinUi.Rect(name, stage, 0, 0);
            layer.anchorMin = Vector2.zero; layer.anchorMax = Vector2.one; layer.offsetMin = layer.offsetMax = Vector2.zero;
            return layer;
        }

        void OnDestroy()
        {
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
            MultiAvatars.Loaded -= MarkDirty;
            Follow(null);
            input?.Dispose();
            RestoreQuality();
            PersonModels.Unload();
        }

        // ---------------------------------------------------------------- the picture's quality

        /// <summary>
        /// The hall is drawn smoothly, or at 30 frames a second and a little coarser where the player saves power
        /// (DisplaySettings.worldSaver). Every other scene has its own again afterwards.
        /// </summary>
        void SetQuality()
        {
            var pipeline = UniversalRenderPipeline.asset;
            (samples, scale) = (pipeline.msaaSampleCount, pipeline.renderScale);
            ApplyQuality();
        }

        void ApplyQuality()
        {
            var pipeline = UniversalRenderPipeline.asset;
            var display = SettingManager.EnsureInstance().Settings.display;
            display.Apply();
            pipeline.msaaSampleCount = display.worldSaver ? 2 : 4;
            pipeline.renderScale = display.worldSaver ? 0.8f : 1;
            show.SavesPower = display.worldSaver;
            if (!display.worldSaver) return;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 30;
        }

        void RestoreQuality()
        {
            if (samples == 0) return;
            var pipeline = UniversalRenderPipeline.asset;
            (pipeline.msaaSampleCount, pipeline.renderScale) = (samples, scale);
            if (SettingManager.Instance != null) SettingManager.Instance.Settings.display.Apply();
        }

        public bool SavesPower => SettingManager.EnsureInstance().Settings.display.worldSaver;

        static void Change(Action<GameSettings> change)
        {
            var manager = SettingManager.EnsureInstance();
            var settings = manager.Settings.Clone();
            change(settings);
            manager.Set(settings);
        }

        // ---------------------------------------------------------------- the session

        void MarkDirty() => dirty = true;

        /// <summary>Goes into a hall, with the player signed in first.</summary>
        void Enter()
        {
            closedCode = "";
            dirty = true;
            if (!WorldSession.IsSignedIn) { SignIn("SIGN_IN_REQUIRED"); return; }
            WorldSession.Forget();
            Follow(WorldSession.Enter());
        }

        void SignIn(string reason)
        {
            askedToSignIn = signingIn = true;
            closedCode = "";
            LoginPanel.Ask(switcher.Lead.Index(), joined =>
            {
                if (this == null || HasLeft) return;
                signingIn = false;
                dirty = true;
                if (joined && WorldSession.IsSignedIn) Enter();
                else closedCode = reason;
            });
        }

        void Take(WorldSession session)
        {
            Follow(session);
            if (session.Lobby == null) return;
            // Back from a cabinet.
            if (switcher.FromScene != SceneSwitcher.EntryScene) sound.Play(HallSound.Cue.Stand);
            Meet();
        }

        void Follow(WorldSession session)
        {
            if (Session != null)
            {
                Session.Changed -= OnChanged; Session.Placed -= OnPlaced; Session.SeatGiven -= OnSeatGiven;
                Session.Noticed -= OnNoticed; Session.Closed -= OnClosed;
            }
            Session = session;
            if (session == null) return;
            session.Changed += OnChanged; session.Placed += OnPlaced; session.SeatGiven += OnSeatGiven;
            session.Noticed += OnNoticed; session.Closed += OnClosed;
            dirty = true;
        }

        void OnChanged()
        {
            dirty = true;
            if (Session.Status == WorldStatus.Connected && !placed) Meet();
        }

        /// <summary>The hall has been entered: the player and everybody in it are shown.</summary>
        void Meet()
        {
            placed = true;
            askedToSignIn = false;
            if (Session.Limits is { WalkSpeed: > 0 } limits) (walker.walkSpeed, walker.runSpeed) = (limits.WalkSpeed, limits.RunSpeed);
            people.Open(Session, eye.transform, walker.transform);
            boards.Open(Session, cabinets);
            show.Open(Session, people, cabinets, eye.transform, walker.transform);
            OnPlaced(Session.Me.PoseAt(Session.Now));
            eye.Follow(walker.transform, walker.Yaw);
            if (!SettingManager.EnsureInstance().Settings.general.worldTold) opened = HallPanel.Intro;
        }

        void OnPlaced(HallPose pose)
        {
            walker.Place(new Vector3(pose.X, 0, pose.Z), pose.Yaw);
            dirty = true;
        }

        void OnSeatGiven(SeatTicket ticket)
        {
            Close();
            sound.Play(HallSound.Cue.Seat);
            var hall = Session;
            var seat = RemoteSession.SeatAt(hall.SeatServices, ticket.Ticket);
            // The hall may still take the player for seated, and holds them at the drum.
            seat.Closed += _ => { if (seat.NeverSat) hall.Stand(); };
            switcher.PlayAtCabinet(seat, hall.Turn);
        }

        void OnNoticed(WorldNotice notice) => Say(WorldText.Describe(notice));

        void OnClosed(string code)
        {
            dirty = true;
            if (HasLeft) return;
            Close();
            if (code == "LEFT") { Exit(); return; }
            // The sign-in was no longer good: it is asked for, once, and the entering is tried again.
            if (!askedToSignIn && (code == "AUTH_REQUIRED" || code == "SIGN_IN_REQUIRED")) SignIn(code);
            else closedCode = code;
        }

        static void Say(string text) => RemoteDirector.Ensure().Toast(text);

        /// <summary>The seat has been given and the way to the drums is being made ready.</summary>
        bool IsTakingSeat => RemoteSession.Current is { Status: not RemoteStatus.Closed } && Session?.Turn != null;

        void OnSceneChanging(string scene)
        {
            HasLeft = true;
            sound.Hush();
            // To a cabinet the session goes on; anywhere else it is over.
            if (switcher.CabinetTurn == null) WorldSession.Current?.Leave();
        }

        /// <summary>Leaves the hall for Entry.</summary>
        public void Exit()
        {
            if (HasLeft || switcher.IsSwitching) return;
            Session?.Leave();
            WorldSession.Forget();
            switcher.SwitchScene(SceneSwitcher.MenuScene);
        }

        // ---------------------------------------------------------------- every frame

        void Update()
        {
            if (Session != null && placed && Session.Status != WorldStatus.Closed) Attend();
            var now = Now;
            if (now != Shown || hud.Content == null) dirty = true;
            if (stage.rect.size != drawnFor) dirty = true;
            if (dirty) Rebuild(now);
            Animate();
            eye.Turn(input.Look.x * StickTurn * Time.unscaledDeltaTime, input.Look.y * StickTurn * 0.7f * Time.unscaledDeltaTime);
            var dragged = pad.TakeTurn() * DragTurn;
            eye.Turn(dragged.x, dragged.y);
            float scrolled = pad.TakeScroll();
            if (scrolled != 0) eye.Zoom(Mathf.Pow(0.88f, scrolled));
            bool walks = !HasLeft && !switcher.IsInputBlocked && Shown == HallPanel.None && placed && Session?.Me?.CabinetId == 0;
            Walk(walks);
            if (HasLeft || switcher.IsInputBlocked) return;
            if (Shown == HallPanel.None) ReadHall(); else ReadPanel();
            if (UnityEngine.InputSystem.Mouse.current is { } mouse && mouse.delta.ReadValue() != Vector2.zero) touchedAt = Time.unscaledTime;
        }

        /// <summary>What is to be shown: what the server asks before what the player has opened.</summary>
        HallPanel Now => !placed || Session.Status == WorldStatus.Closed ? HallPanel.Connect
            : opened == HallPanel.Intro ? HallPanel.Intro
            : IsTakingSeat ? HallPanel.None
            : Session.Offer != null ? HallPanel.Offer
            : Session.Invite != null ? HallPanel.Invite
            : opened;

        void Walk(bool walks)
        {
            var wish = Vector3.zero;
            bool run = false;
            if (walks)
            {
                var by = input.Walk + input.Arrows + pad.Walk;
                by = Vector2.ClampMagnitude(by, 1);
                wish = Quaternion.Euler(0, eye.Yaw, 0) * new Vector3(by.x, 0, by.y);
                run = input.Run || pad.Run;
            }
            walker.Step(wish, run, Time.deltaTime);
            if (people.Me == null) return;
            var me = Session.Me;
            people.Me.Sit((int)(me?.CabinetId ?? 0), (me?.Seat ?? 0) + 1);
            people.Me.Figure.Walk(people.Me.Seat == 0 ? walker.Speed : 0);
            people.Me.gameObject.SetActive(!eye.IsWatching && eye.Distance > 0.85f);
        }

        /// <summary>Tells the server where the player is, and sees what is in reach.</summary>
        void Attend()
        {
            var at = walker.Position;
            Session.Move(new Vector2(at.x, at.z), walker.Yaw, walker.Gait);
            int near = 0;
            float nearest = HallPlan.Reach;
            for (int i = 1; i <= HallPlan.Cabinets; i++)
            {
                float away = Vector3.Distance(at, HallPlan.Front(i));
                if (away <= nearest && Session.Cabinet((uint)i) != null) (near, nearest) = (i, away);
            }
            if (near != Near)
            {
                if (near == 0 || Near == 0) eye.Look(near != 0);
                Near = near; dirty = true;
            }
            // The cabinet's panel is about one that is in reach; the server would refuse anything else.
            if (opened == HallPanel.Cabinet && Cabinet != Near || opened == HallPanel.Watch && Session.Cabinet((uint)Cabinet) == null) Close();
            if ((opened is HallPanel.Person or HallPanel.Block or HallPanel.Report) && !Session.Players.ContainsKey(person)) Close();
            show.Focused = opened == HallPanel.Watch ? Cabinet : 0;
            people.Watched = opened == HallPanel.Watch ? cabinets[Cabinet - 1] : null;
            sound.SetRoom(opened == HallPanel.Watch ? 0.3f : 1);
        }

        // ---------------------------------------------------------------- input

        void ReadHall()
        {
            if (IsTakingSeat) return;
            if (InputManager.GetKeyDown(InputKey.Back) || input.Back) Open(HallPanel.Menu);
            else if (input.Use || InputManager.GetKeyDown(InputKey.Confirm)) Use();
            else if (input.Cabinets) Open(HallPanel.List);
            else if (input.Emotes) Open(HallPanel.Emotes);
            else if (InputManager.PlayerKeyDown(InputKey.LeftDon) || InputManager.PlayerKeyDown(InputKey.RightDon)) Open(HallPanel.List);
        }

        void ReadPanel()
        {
            if (input.Along != 0) Move(input.Along);
            else if (input.Rows != 0) MoveRow(input.Rows);
            else if (input.Use) Confirm();
            else if (input.Back) Back();
            else if (Shown == HallPanel.List && input.Cabinets || Shown == HallPanel.Emotes && input.Emotes) Back();
            else PlateUi.ReadKeys(Back, Confirm, MoveRow, Move);
        }

        /// <summary>E: the cabinet in reach, else whoever stands right before the player, else the list.</summary>
        public void Use()
        {
            if (Near != 0) { OpenCabinet(Near); return; }
            var somebody = people.Pick(new Ray(walker.Position + Vector3.up, walker.transform.forward), PersonReach);
            if (somebody != null) OpenPerson(somebody.UserId); else Open(HallPanel.List);
        }

        public void Move(int delta)
        {
            if (HasLeft || !ui.Move(delta)) return;
            sound.Play(art.ka);
            Moved();
        }

        public void MoveRow(int direction)
        {
            if (HasLeft || !ui.MoveRow(direction)) return;
            sound.Play(art.ka);
            Moved();
        }

        /// <summary>While a cabinet is watched, the views follow the focus.</summary>
        void Moved()
        {
            touchedAt = Time.unscaledTime;
            if (Shown == HallPanel.Watch && Focused.Key.StartsWith("view:", StringComparison.Ordinal)) Focused.Press();
        }

        public void Confirm()
        {
            if (HasLeft || Focused == null) return;
            sound.Play(art.don);
            Focused.Press?.Invoke();
        }

        /// <summary>A tap or click on a control, of the panel or of what is always there.</summary>
        public void Tap(string key)
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            if (ui.Focus(key)) { Confirm(); return; }
            // Behind an open panel it only closes it.
            var button = hud.Controls.FirstOrDefault(control => control.Key == key);
            if (button == null || Shown != HallPanel.None && !HasClose) return;
            sound.Play(art.don);
            button.Press?.Invoke();
        }

        public void Press(string key) => Tap(key);

        /// <summary>Panels that a tap beside them closes: all but what has to be answered.</summary>
        bool HasClose => Shown is HallPanel.Cabinet or HallPanel.List or HallPanel.Person or HallPanel.Block or HallPanel.Report or HallPanel.Emotes or HallPanel.Menu or HallPanel.Blocks;

        void TapHall(Vector2 at)
        {
            if (HasLeft || switcher.IsInputBlocked || !placed) return;
            touchedAt = Time.unscaledTime;
            if (Shown != HallPanel.None) { if (HasClose) Close(); return; }
            var ray = eye.Eye.ScreenPointToRay(at);
            if (!Physics.Raycast(ray, out var hit, 30) || hit.collider.GetComponentInParent<HallCabinet>() is not { } cabinet) return;
            // A person in front of it is what was meant to be tapped.
            if (people.Pick(ray, hit.distance) == null) Go(cabinet.id);
        }

        void HoldHall(Vector2 at)
        {
            if (HasLeft || switcher.IsInputBlocked || !placed || Shown != HallPanel.None) return;
            var ray = eye.Eye.ScreenPointToRay(at);
            float within = Physics.Raycast(ray, out var hit, 30) ? hit.distance : 30;
            var somebody = people.Pick(ray, within);
            if (somebody != null) OpenPerson(somebody.UserId);
        }

        /// <summary>One step back: closes what is open; with nothing open, the menu.</summary>
        public void Back()
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            sound.Play(art.ka);
            switch (Shown)
            {
                case HallPanel.None: Open(HallPanel.Menu); return;
                case HallPanel.Connect: if (!signingIn) Exit(); return;
                case HallPanel.Intro: AcceptIntro(); return;
                case HallPanel.Offer: Session.Answer(false); return;
                case HallPanel.Invite: Session.AnswerParty(false); return;
                case HallPanel.Block or HallPanel.Report: Open(HallPanel.Person); return;
                case HallPanel.Blocks: Open(HallPanel.Menu); return;
                default: Close(); return;
            }
        }

        // ---------------------------------------------------------------- what can be done

        void Open(HallPanel panel)
        {
            opened = panel;
            dirty = true;
            if (panel != HallPanel.Watch) eye.Watch(null);
        }

        public void Close() => Open(HallPanel.None);

        public void OpenList() => Open(HallPanel.List);

        void OpenCabinet(int cabinet)
        {
            walker.Halt();
            Cabinet = cabinet;
            // To the left of the panel, as seen from some way behind the player; between two cabinets there is only straight ahead.
            var to = HallPlan.Cabinet(cabinet) - walker.Position + Vector3.forward * 3;
            eye.Look(true, walker.Position.z > HallPlan.Front(cabinet).z ? 0 : Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg + Aside);
            Open(HallPanel.Cabinet);
        }

        void OpenPerson(string userId)
        {
            walker.Halt();
            person = userId;
            Open(HallPanel.Person);
        }

        /// <summary>Walks to a cabinet and opens its panel there.</summary>
        public void Go(int cabinet)
        {
            Close();
            if (Near == cabinet) { OpenCabinet(cabinet); return; }
            walker.Send(HallPlan.Off(cabinet) + Vector3.forward * 0.25f, 0, () => { if (Shown == HallPanel.None) OpenCabinet(cabinet); });
        }

        public void WatchCabinet(int cabinet)
        {
            walker.Halt();
            Cabinet = cabinet;
            Open(HallPanel.Watch);
            SetView(0);
        }

        void SetView(int index)
        {
            view = index;
            touchedAt = Time.unscaledTime;
            // Behind the screen laid over everything, the eye is where the screen is seen best.
            eye.Watch(points.Of(Cabinet).views[Mathf.Min(index, points.Of(Cabinet).views.Length - 1)]);
            dirty = true;
        }

        void AcceptIntro()
        {
            Change(settings => settings.general.worldTold = true);
            Close();
        }

        void ToggleSaver()
        {
            Change(settings => settings.display.worldSaver = !settings.display.worldSaver);
            ApplyQuality();
            dirty = true;
        }

        void ShowEmote(int id)
        {
            Session.Emote(id);
            Close();
        }

        async void Block(string userId, bool on)
        {
            string name = WorldText.NameOf(Session, userId);
            Close();
            try
            {
                await (on ? WorldModeration.BlockAsync(userId) : WorldModeration.UnblockAsync(userId));
                if (on) Say(WorldText.Format("person.blocked", name));
            }
            catch (Exception error) { Fail(error); }
        }

        async void Report(string userId, string reason)
        {
            Close();
            try
            {
                await WorldModeration.ReportAsync(userId, reason);
                Say(WorldText.Get("report.sent"));
            }
            catch (Exception error) { Fail(error); }
        }

        static void Fail(Exception error)
        {
            Log.Warn("World", "A request about a player failed: " + error.Message);
            Say(WorldText.Get("error.request"));
        }

        IReadOnlyList<BlockedPlayer> blocked;
        async void OpenBlocks()
        {
            blocked = null;
            Open(HallPanel.Blocks);
            try { blocked = await WorldModeration.BlockedAsync(destroyCancellationToken); }
            catch (Exception error) when (error is not OperationCanceledException) { Fail(error); if (opened == HallPanel.Blocks) Open(HallPanel.Menu); }
            dirty = true;
        }
    }
}

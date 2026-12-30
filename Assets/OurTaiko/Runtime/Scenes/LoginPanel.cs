using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Multi;
using OurTaiko.Online;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The login panel: a plate of frosted glass over whatever screen a player joins on (Entry's
    /// credit screen, 2P's late join on song select), asking who they are before they are in. On
    /// its left is a ring of pedestals the ka turns: playing as a guest, signing in to a new
    /// account, then the accounts of this device from the one used last on, each with its Don
    /// standing still in the look it had when it last signed in here (DonStill, DonDownloads
    /// .RememberedAsync). On its right are the two ways to sign in to a new account, in this device's
    /// browser or by a QR code for a phone (both the account center's device authorization). The
    /// joining player's drum works it: ka moves, don takes (LoginPanelFlow). A pointer taps, and
    /// a finger dragged across the ring turns it under the finger; and
    /// whatever the drum and the back key do has something to tap: a phone has neither. A new
    /// account asks whether to keep it on this device before it signs in. The panel closes with
    /// the player seated (OnlineManager.SeatAsync or LeaveSeat), whose Don then leaps from its
    /// pedestal to the seat's place on the screen underneath (DonEntrance), or with nobody joined
    /// (the back key, the cross in its corner).
    ///
    /// It is drawn in code on its own canvas and looks unlike the Nijiiro screens under it on
    /// purpose: the first piece of a later interface. Scenes ask through Ask and learn nothing of
    /// the panel but whether the player joined.
    /// </summary>
    public sealed class LoginPanel : MonoBehaviour
    {
        /// <summary>Over the rewards (31000), under the settings (32000) and SceneSwitcher's cover (32767).</summary>
        public const int SortingOrder = 31500;
        const float FadeSeconds = 0.16f;

        public static LoginPanel Instance { get; private set; }
        /// <summary>
        /// How a joining player is asked who they are: done(true) once they are seated, done(false)
        /// when they turned back. The panel by default; tests of other screens seat players as they
        /// are.
        /// </summary>
        public static Action<int, Action<bool>> Ask { get; set; } = Open;
        /// <summary>Shows the player the account center's page on this device.</summary>
        public static Action<string> OpenBrowser { get; set; } = LoginBrowser.Open;
        public static bool IsOpen => Instance != null && Instance.open;

        /// <summary>Dark glass with light inks (GlassPalette); the text is drawn plain (Label).</summary>
        static readonly Color Ink = GlassPalette.Ink, Muted = GlassPalette.Muted, Accent = GlassPalette.Accent, Faint = GlassPalette.Faint,
            Lit = GlassPalette.Lit, Warn = GlassPalette.Warn, Glass = GlassPalette.Glass,
            Rim = GlassPalette.Rim, Line = GlassPalette.Line, Shade = GlassPalette.Shade;

        public LoginPanelFlow Flow { get; private set; }
        public int Seat { get; private set; }
        /// <summary>
        /// The accounts listed, in the flow's order, the one a player joined as last first: the
        /// saved ones, and the one the seat's player signed in to for this sitting only, if any.
        /// </summary>
        public IReadOnlyList<OurTaikoAccount> Accounts => accounts;
        /// <summary>What went wrong last, "" when nothing.</summary>
        public string Message { get; private set; } = "";
        /// <summary>
        /// While a new account waits to be authorized: the page (Url), the code the player checks on
        /// it (Code), and the page as a QR code (Qr, the QR way only).
        /// </summary>
        public string Url { get; private set; } = "";
        public string Code { get; private set; } = "";
        public QrCode Qr { get; private set; }

        readonly List<OurTaikoAccount> accounts = new List<OurTaikoAccount>();
        readonly Func<bool> isUp = () => IsOpen;
        bool open;
        int openFrame;
        float openedAt;
        Action<bool> done;
        OnlineManager online;
        SceneSwitcher switcher;
        CancellationTokenSource authorizing;
        /// <summary>The sign-in that waits for the player's answer on the page hears of their return here.</summary>
        PageReturn returned;
        OurTaikoAccount authorized;
        Canvas canvas;
        CanvasGroup group;
        GlassBackdrop glass;
        RectTransform stage, content;
        TMP_Text activity;
        Texture2D qrTexture;

        /// <summary>One choice of the ring as it is drawn: a pedestal with a still Don or an emblem on it.</summary>
        sealed class Pedestal
        {
            public int Index;
            public RectTransform Root;
            public CanvasGroup Group;
            public RawImage Don;
            public string Key;
            public float Depth;
        }
        readonly List<Pedestal> pedestals = new List<Pedestal>();
        readonly List<Pedestal> byDepth = new List<Pedestal>();
        /// <summary>The stills made so far, by whose they are (a user id, GuestKey): kept while the panel is up.</summary>
        readonly Dictionary<string, RenderTexture> stills = new Dictionary<string, RenderTexture>();
        /// <summary>
        /// The looks the stills are made in, by user id, asked for as the panel opens: each is read
        /// off the disk on another thread. Null: none is on this device.
        /// </summary>
        readonly Dictionary<string, Task<Chara.DonLook?>> looks = new Dictionary<string, Task<Chara.DonLook?>>();
        const string GuestKey = "guest";
        Material stillMaterial;
        /// <summary>Which choice of the ring faces the player, on its way to the flow's (in choices, any turn).</summary>
        float ringShown;
        /// <summary>
        /// The ring for a finger: a drag across it turns it under the finger, a tap takes the
        /// pedestal under it. It lies over the pedestals and outlives them (the plate's content is
        /// made again whenever the cursor moves, which would end a drag that began on a pedestal).
        /// </summary>
        Image ringTouch;
        /// <summary>
        /// A finger is turning the ring: it stays where the finger has it instead of going to the
        /// cursor.
        /// </summary>
        bool ringHeld;
        /// <summary>How fast the finger turns it, in choices a second (to the right positive), smoothed.</summary>
        float ringSpeed;

        /// <summary>
        /// What a pointer does on the ring: a drag (design pixels along x, each frame's share), its
        /// end, a tap that was not the end of a drag (where on the screen), a wheel's step.
        /// </summary>
        sealed class RingTouch : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler, IScrollHandler
        {
            public Action Held, Released;
            public Action<float> Dragged;
            public Action<Vector2> Tapped;
            public Action<int> Scrolled;

            public void OnBeginDrag(PointerEventData eventData) => Held?.Invoke();

            public void OnDrag(PointerEventData eventData)
            {
                var canvas = GetComponentInParent<Canvas>();
                float scale = canvas != null ? canvas.rootCanvas.scaleFactor : 1;
                Dragged?.Invoke(eventData.delta.x / Mathf.Max(0.0001f, scale));
            }

            public void OnEndDrag(PointerEventData eventData) => Released?.Invoke();

            public void OnPointerClick(PointerEventData eventData)
            {
                if (!eventData.dragging) Tapped?.Invoke(eventData.position);
            }

            public void OnScroll(PointerEventData eventData)
            {
                if (Mathf.Abs(eventData.scrollDelta.y) > 0.01f) Scrolled?.Invoke(eventData.scrollDelta.y > 0 ? -1 : 1);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
            Ask = Open;
            OpenBrowser = LoginBrowser.Open;
        }

        public static LoginPanel EnsureInstance()
        {
            if (Instance != null) return Instance;
            var root = new GameObject(nameof(LoginPanel), typeof(RectTransform));
            DontDestroyOnLoad(root);
            return root.AddComponent<LoginPanel>();
        }

        public static void Open(int seat, Action<bool> done) => EnsureInstance().Show(seat, done);

        void Awake()
        {
            Instance = this;
            online = OnlineManager.EnsureInstance();
            switcher = SceneSwitcher.EnsureInstance();
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            gameObject.AddComponent<GraphicRaycaster>();
            gameObject.layer = LayerMask.NameToLayer("UI");
            group = gameObject.AddComponent<CanvasGroup>();

            // Takes every tap that misses the plate, and dims the screen a little.
            var shade = SkinUi.Image("Shade", transform, null, 0, 0);
            shade.rectTransform.anchorMin = Vector2.zero; shade.rectTransform.anchorMax = Vector2.one;
            shade.rectTransform.sizeDelta = Vector2.zero; shade.rectTransform.anchoredPosition = Vector2.zero;
            shade.color = Shade;
            shade.raycastTarget = true;

            stage = SkinUi.Rect("Stage", transform, 1920, 1080);
            stage.anchorMin = stage.anchorMax = new Vector2(0.5f, 0.5f);
            stage.anchoredPosition = Vector2.zero;
            var plate = SettingsShapes.Box("Glass", stage, Color.white, 44);
            plate.rectTransform.sizeDelta = new Vector2(PlateWidth, PlateHeight);
            plate.rectTransform.TopLeft(PlateLeft, PlateTop);
            glass = plate.gameObject.AddComponent<GlassBackdrop>();
            glass.Tint = Glass;
            var rim = SettingsShapes.Box("Rim", stage, Rim, 44, outlined: true);
            rim.rectTransform.sizeDelta = plate.rectTransform.sizeDelta;
            rim.rectTransform.TopLeft(PlateLeft, PlateTop);
            content = SkinUi.Rect("Content", stage, 1920, 1080);
            content.TopLeft(0, 0);
            ringTouch = SkinUi.Image("RingTouch", stage, null, LeftWidth, FeetY + 36 - ListTop);
            ringTouch.color = Color.clear;
            ringTouch.rectTransform.TopLeft(LeftX, ListTop);
            var touch = ringTouch.gameObject.AddComponent<RingTouch>();
            touch.Held = HoldRing;
            touch.Dragged = DragRing;
            touch.Released = ReleaseRing;
            touch.Tapped = TapRing;
            touch.Scrolled = Turn;

            canvas.enabled = false;
            ModalLayers.Register(isUp);
            MultiAvatars.Loaded += OnAvatarLoaded;
            switcher.SceneChanging += OnSceneChanging;
        }

        void OnDestroy()
        {
            ModalLayers.Unregister(isUp);
            MultiAvatars.Loaded -= OnAvatarLoaded;
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
            authorizing?.Cancel();
            LoginBrowser.Close();
            if (qrTexture != null) Destroy(qrTexture);
            ReleaseStills();
            if (stillMaterial != null) Destroy(stillMaterial);
            if (Instance == this) Instance = null;
        }

        void OnAvatarLoaded()
        {
            if (open) Rebuild();
        }

        /// <summary>The screen under the panel is going: nobody joined it.</summary>
        void OnSceneChanging(string scene)
        {
            if (open) Close(false);
        }

        /// <summary>Asks the player joining at a seat who they are.</summary>
        /// <param name="done">Told whether they joined; false at once when the panel is already up.</param>
        public void Show(int seat, Action<bool> done)
        {
            if (open) { done?.Invoke(false); return; }
            Seat = seat;
            this.done = done;
            Message = "";
            Begin();
            open = true;
            openFrame = Time.frameCount;
            openedAt = Time.unscaledTime;
            group.alpha = 0;
            // Drawn from the next frame: this one's end is the picture behind the glass, and the
            // key that opened the panel is still down in it.
            glass.Capture();
        }

        /// <summary>The choices as they are now: after opening, and after an account turned out expired.</summary>
        void Begin()
        {
            var store = online.Accounts;
            accounts.Clear();
            accounts.AddRange(store.ByLastUse());
            var seated = store.Seats[Seat];
            if (seated.IsSignedIn && !store.IsSaved(seated))
            {
                int after = accounts.FindIndex(a => a.LastUsed <= seated.LastUsed);
                accounts.Insert(after >= 0 ? after : accounts.Count, seated);
            }
            var other = store.Seats[1 - Seat];
            // Whoever sits there now; else the account used last, which the flow starts on by itself.
            int index = seated.IsSignedIn ? accounts.FindIndex(a => a.UserId == seated.UserId) : -1;
            int preferred = index >= 0 ? index : store.LastOf(Seat) == AccountStore.Guest ? LoginPanelFlow.PreferGuest : LoginPanelFlow.PreferNone;
            Flow = new LoginPanelFlow(accounts.Count, i => other.IsSignedIn && accounts[i].UserId == other.UserId, preferred);
            ringShown = Flow.Front;
            if (Chara.DonStage.Enabled)
                foreach (var account in accounts)
                    if (!looks.ContainsKey(account.UserId)) looks[account.UserId] = Chara.DonDownloads.RememberedAsync(online.Client.CacheRoot, account.UserId, Seat);
            Rebuild();
        }

        /// <summary>
        /// The player is back from the account center's page, having answered there or not: the
        /// account center is asked now, not at the next poll.
        /// </summary>
        public void PlayerReturned() => returned?.Signal();

        /// <summary>
        /// The page in the player's browser: coming back to the game is all that tells of it. The
        /// sign-in window never takes the player away, and says itself when it has closed.
        /// </summary>
        void OnApplicationFocus(bool focused)
        {
            if (focused && !LoginBrowser.IsUp) PlayerReturned();
        }

        void OnApplicationPause(bool paused)
        {
            if (!paused && !LoginBrowser.IsUp) PlayerReturned();
        }

        void Update()
        {
            if (returned != null && LoginBrowser.TakeReturn()) PlayerReturned();
            if (!open || Time.frameCount <= openFrame) return;
            canvas.enabled = true;
            group.alpha = Mathf.Clamp01((Time.unscaledTime - openedAt) / FadeSeconds);
            if (activity != null && Flow.State == LoginPanelFlow.Phase.Working) activity.text = Activity();
            MakeStill();
            TurnRing(Time.unscaledDeltaTime);
            if (switcher.IsSwitching || switcher.IsCovered || SettingsOverlay.IsOpen) return;
            var drum = Seat == 0 ? InputManager.P1 : InputManager.P2;
            if (drum.DonDown || InputManager.GetKeyDown(InputKey.Confirm)) Don();
            else if (InputManager.GetKeyDown(InputKey.Back)) Back();
            else if (drum.GetKeyDown(InputKey.LeftKa) || InputManager.GetKeyDown(InputKey.MenuLeft) || InputManager.GetKeyDown(InputKey.MenuUp)) Ka(-1);
            else if (drum.GetKeyDown(InputKey.RightKa) || InputManager.GetKeyDown(InputKey.MenuRight) || InputManager.GetKeyDown(InputKey.MenuDown)) Ka(1);
        }

        public void Ka(int delta) => Act(Flow.Move(delta), don: false);
        public void Don() => Act(Flow.Confirm(), don: true);
        public void Back() => Act(Flow.Back(), don: false);
        /// <summary>A tap on a choice of the ring.</summary>
        public void Pick(int index) => Act(Flow.Pick(index), don: true);
        /// <summary>A tap on one of the two answers about keeping the account.</summary>
        public void Answer(bool save) => Act(Flow.Answer(save), don: true);
        /// <summary>
        /// The ring one free choice to the left (-1) or to the right (1), from wherever the cursor
        /// is: a swipe across it, or one of the arrows beside it.
        /// </summary>
        public void Turn(int step)
        {
            if (step == 0 || Flow.State != LoginPanelFlow.Phase.Choose) return;
            int count = Flow.RingCount, to = Flow.Front;
            do to = (to + (step < 0 ? -1 : 1) + count) % count;
            while (!Flow.Items[to].Enabled);
            Act(Flow.Pick(to), don: false);
        }

        /// <summary>A finger has taken hold of the ring.</summary>
        void HoldRing()
        {
            if (!open || Flow.State != LoginPanelFlow.Phase.Choose) return;
            ringHeld = true;
            ringSpeed = 0;
        }

        /// <summary>
        /// The finger moved `pixels` design pixels along x: the ring turns with it, to the left
        /// bringing round what was on the right. The cursor follows the pedestal nearest the front
        /// as they pass, so the name under the ring is always the one facing the player.
        /// </summary>
        void DragRing(float pixels)
        {
            if (!ringHeld) return;
            if (!open || Flow.State != LoginPanelFlow.Phase.Choose) { ringHeld = false; return; }
            int count = Flow.RingCount;
            float turned = -pixels / SwipeStep;
            ringShown = Mathf.Repeat(ringShown + turned, count);
            float now = turned / Mathf.Max(Time.unscaledDeltaTime, 0.001f);
            ringSpeed = Mathf.Lerp(ringSpeed, now, 0.5f);
            int nearest = Mathf.RoundToInt(ringShown) % count;
            if (nearest != Flow.Front && Flow.Items[nearest].Enabled) Act(Flow.Pick(nearest), don: false);
            else PlaceRing();
        }

        /// <summary>
        /// The finger let go: the ring settles on the cursor's pedestal, or, flicked on while it
        /// was already leaving that one, on the next.
        /// </summary>
        void ReleaseRing()
        {
            if (!ringHeld) return;
            ringHeld = false;
            if (!open || Flow.State != LoginPanelFlow.Phase.Choose) return;
            int count = Flow.RingCount;
            float past = Mathf.Repeat(ringShown - Flow.Front + count * 0.5f, count) - count * 0.5f;
            if (Mathf.Abs(ringSpeed) >= FlickSpeed && past * ringSpeed > 0) Turn(ringSpeed > 0 ? 1 : -1);
        }

        /// <summary>A tap on the ring at a point of the screen: the nearest pedestal under it is picked.</summary>
        void TapRing(Vector2 screen)
        {
            for (int i = byDepth.Count - 1; i >= 0; i--)
            {
                var pedestal = byDepth[i];
                if (pedestal.Root == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(pedestal.Root, screen, null, out var local)) continue;
                if (Mathf.Abs(local.x) > 100 || local.y < -30 || local.y > 300) continue;
                Pick(pedestal.Index);
                return;
            }
        }

        /// <summary>
        /// Carries out what the flow answered to an input, with the menu sound (don or ka), and draws
        /// the plate again. Nothing while the panel is closed or the flow answered None.
        /// </summary>
        void Act(LoginPanelFlow.Act act, bool don)
        {
            if (!open || act == LoginPanelFlow.Act.None) return;
            SettingsOverlay.EnsureInstance().PlayMenuSound(don);
            switch (act)
            {
                case LoginPanelFlow.Act.UseAccount:
                    Message = "";
                    SignIn(accounts[Flow.Current.Account], online.Accounts.IsSaved(accounts[Flow.Current.Account]));
                    break;
                case LoginPanelFlow.Act.UseGuest:
                    online.LeaveSeat(Seat);
                    Close(true);
                    return;
                case LoginPanelFlow.Act.Authorize:
                    Message = "";
                    Authorize();
                    break;
                case LoginPanelFlow.Act.Reopen:
                    if (Url.Length > 0) OpenBrowser(Url);
                    return;
                case LoginPanelFlow.Act.SignIn:
                    var account = authorized;
                    authorized = null;
                    SignIn(account, Flow.Save);
                    break;
                case LoginPanelFlow.Act.Cancel:
                    StopWaiting();
                    break;
                case LoginPanelFlow.Act.Close:
                    Close(false);
                    return;
            }
            Rebuild();
        }

        /// <summary>
        /// Starts the account center's device authorization and waits for the player to approve it,
        /// in the browser it opens here or on the phone that reads the QR code.
        /// </summary>
        async void Authorize()
        {
            var cancel = authorizing = new CancellationTokenSource();
            returned = new PageReturn();
            bool qr = Flow.Method == LoginPanelFlow.Kind.Qr;
            Url = Code = ""; Qr = null;
            try
            {
                var account = await online.AuthorizeAsync(Seat, (url, code) =>
                {
                    if (this == null || authorizing != cancel) return;
                    Url = url; Code = code;
                    if (qr) Qr = QrCode.Encode(url);
                    else OpenBrowser(url);
                    Rebuild();
                }, cancel.Token, returned);
                // Given up meanwhile: nobody will use the sign-in, so the account center forgets it.
                if (this == null || authorizing != cancel || !open) { _ = online.ForgetAsync(account); return; }
                StopWaiting();
                authorized = account;
                Flow.Authorized();
            }
            catch (Exception error)
            {
                if (this == null || authorizing != cancel) return;
                StopWaiting();
                Message = error is OnlineException { Message: "DEVICE_EXPIRED" } ? T("login.timedOut")
                    : error is OnlineException { Message: "DEVICE_DENIED" } ? T("login.denied")
                    : error is OnlineException { Message: "DEVICE_UNAVAILABLE" } ? T("login.unavailable")
                    : OnlineManager.Describe(error);
                Flow.Failed();
            }
            finally { cancel.Dispose(); }
            Rebuild();
        }

        /// <summary>
        /// Nobody waits for an answer on the account center's page any more: it was given, refused
        /// or given up. The page's window, where it is still up (the answer came from elsewhere, or
        /// the time ran out), goes with it.
        /// </summary>
        void StopWaiting()
        {
            authorizing?.Cancel();
            authorizing = null;
            returned = null;
            LoginBrowser.Close();
        }

        /// <summary>
        /// Seats the player as the account. One the account center refuses is gone from the list;
        /// any other outcome, online or not, is the player in.
        /// </summary>
        async void SignIn(OurTaikoAccount account, bool save)
        {
            SeatSignIn outcome;
            try { outcome = await online.SeatAsync(Seat, account, save); }
            catch (Exception error)
            {
                if (this == null || !open) return;
                Log.Warn("Online", "Sign-in from the login panel failed: " + error.Message);
                Message = OnlineManager.Describe(error);
                Flow.Failed();
                Rebuild();
                return;
            }
            if (this == null || !open) return;
            if (outcome == SeatSignIn.Expired)
            {
                Message = L10n.Format("Menu", "login.expired", Name(account));
                Begin();
                return;
            }
            Close(true);
        }

        /// <summary>
        /// Closes the panel and tells whoever asked whether the player joined. A sign-in still waiting
        /// is given up, and an account authorized but not yet used is forgotten.
        /// </summary>
        void Close(bool joined)
        {
            if (!open) return;
            open = false;
            StopWaiting();
            // Authorized, and then the screen went away before the question was answered.
            if (authorized != null) { _ = online.ForgetAsync(authorized); authorized = null; }
            ringHeld = false;
            if (joined) LeavePedestal();
            ReleaseStills();
            canvas.enabled = false;
            glass.Release();
            Url = Code = ""; Qr = null;
            var callback = done;
            done = null;
            // Before the press is taken from the scene: the scene joins the player in the callback.
            callback?.Invoke(joined);
            ModalLayers.Released();
        }

        // ---- drawing: the plate's content, made again whenever what it shows changes ----

        const float PlateWidth = 1340, PlateHeight = 780, PlateLeft = (1920 - PlateWidth) / 2, PlateTop = (1080 - PlateHeight) / 2;
        const float LeftX = PlateLeft + 56, LeftWidth = 540, RightX = LeftX + LeftWidth + 64, RightWidth = PlateLeft + PlateWidth - 56 - RightX;
        const float ListTop = PlateTop + 178;
        /// <summary>Design pixels a finger drags across the ring to turn it one choice.</summary>
        public const float SwipeStep = 110;
        /// <summary>
        /// How fast (choices a second) a finger that lets go has to be for the ring to go one further.
        /// </summary>
        const float FlickSpeed = 2.5f;
        /// <summary>
        /// The ring: where its front pedestal's Don stands, how far the pedestals swing to the
        /// sides and how much higher the back one is, and the Dons' draw scale front and back
        /// (FrontScale below).
        /// </summary>
        const float RingX = LeftX + LeftWidth / 2, FeetY = PlateTop + 500, RingRadius = 200, RingRise = 124, BackScale = 0.44f;
        public const float FrontScale = 0.72f;
        const float ButtonHeight = 64, ButtonGap = 14, ButtonsBottom = PlateTop + PlateHeight - 30;

        static string T(string key) => L10n.Get("Menu", key);
        static string Name(OurTaikoAccount account) => account.Nickname.Length > 0 ? account.Nickname : account.Username;

        /// <summary>Makes the plate's content again for the flow's state: the ring on the left, the phase's part on the right.</summary>
        void Rebuild()
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
            activity = null;
            string who = (Seat + 1) + "P";
            Label("Title", L10n.Format("Menu", "login.title", who), 48, Ink, LeftX, PlateTop + 48, PlateWidth - 112, TextAlignmentOptions.Left);
            Label("SavedHeader", T("login.saved"), 26, Muted, LeftX, PlateTop + 132, LeftWidth, TextAlignmentOptions.Left);
            var divider = SkinUi.Image("Divider", content, null, 2, PlateHeight - 250);
            divider.color = Line;
            divider.rectTransform.TopLeft(LeftX + LeftWidth + 31, PlateTop + 140);

            bool choosing = Flow.State == LoginPanelFlow.Phase.Choose;
            ringTouch.raycastTarget = choosing;
            if (choosing) DrawClose();
            DrawRing(choosing);
            switch (Flow.State)
            {
                case LoginPanelFlow.Phase.Choose: DrawMethods(); break;
                case LoginPanelFlow.Phase.Waiting: DrawWaiting(); break;
                case LoginPanelFlow.Phase.AskSave: DrawQuestion(); break;
                default: DrawWorking(); break;
            }
            // While a sign-in waits, its buttons say what the keys do.
            bool keys = choosing || Flow.State == LoginPanelFlow.Phase.AskSave;
            Label("Keys", keys ? T("login.keys") : "", 26, Muted, LeftX, PlateTop + PlateHeight - 74, PlateWidth - 112, TextAlignmentOptions.Center);
            foreach (var graphic in content.GetComponentsInChildren<Transform>(true)) graphic.gameObject.layer = gameObject.layer;
        }

        /// <summary>
        /// One line of plain text (no outline) at a top-left place in design pixels, on the plate's
        /// content unless a parent is given.
        /// </summary>
        TextMeshProUGUI Label(string name, string text, float size, Color color, float x, float y, float width, TextAlignmentOptions alignment,
            Transform parent = null)
        {
            var label = SkinUi.Text(name, parent != null ? parent : content, size);
            label.color = color;
            UiFonts.UseCommon(label, outlined: false);
            label.UpdateMeshPadding();
            label.alignment = alignment;
            label.rectTransform.sizeDelta = new Vector2(width, size * 1.6f);
            label.rectTransform.TopLeft(x, y);
            label.text = text;
            return label;
        }

        /// <summary>A choice's box: lit with an accent rim under the cursor.</summary>
        /// <param name="onTap">A pointer takes it; not while the choice is disabled.</param>
        Image Choice(string name, float x, float y, float width, float height, bool selected, bool enabled, Action onTap)
        {
            var box = SettingsShapes.Box(name, content, selected ? Lit : Faint, 18);
            box.rectTransform.sizeDelta = new Vector2(width, height);
            box.rectTransform.TopLeft(x, y);
            if (selected)
            {
                var rim = SettingsShapes.Box("Cursor", box.transform, Accent, 18, outlined: true);
                rim.rectTransform.anchorMin = Vector2.zero; rim.rectTransform.anchorMax = Vector2.one;
                rim.rectTransform.sizeDelta = Vector2.zero; rim.rectTransform.anchoredPosition = Vector2.zero;
            }
            if (enabled && onTap != null)
            {
                box.raycastTarget = true;
                box.gameObject.AddComponent<PointerRelay>().Clicked = onTap;
            }
            return box;
        }

        /// <summary>What a key does, for a pointer to tap: the text names the key too.</summary>
        void Button(string name, string text, float y, Action onTap)
        {
            var box = Choice(name, RightX, y, RightWidth, ButtonHeight, false, true, onTap);
            const float size = 28;
            Label("Name", text, size, Ink, 0, (ButtonHeight - size * 1.6f) / 2, RightWidth, TextAlignmentOptions.Center, box.transform).Squeeze(RightWidth - 48);
        }

        /// <summary>The back key for a pointer, in the plate's corner: the panel closes with nobody joined.</summary>
        void DrawClose()
        {
            const float size = 60;
            var box = Choice("Close", PlateLeft + PlateWidth - 56 - size, PlateTop + 42, size, size, false, true, Back);
            foreach (float angle in new[] { 45f, -45f })
            {
                var stroke = SkinUi.Image("Stroke", box.transform, null, 28, 3);
                stroke.color = Muted;
                stroke.raycastTarget = false;
                stroke.rectTransform.anchorMin = stroke.rectTransform.anchorMax = stroke.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                stroke.rectTransform.anchoredPosition = Vector2.zero;
                stroke.rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
            }
        }

        /// <summary>The ring of pedestals and, under it, who the one facing the player is.</summary>
        void DrawRing(bool choosing)
        {
            pedestals.Clear();
            // The floor the pedestals stand on: a circle seen from the front and a little above.
            var floor = SettingsShapes.Dot("RingFloor", content, Line, 0, ring: true);
            floor.rectTransform.sizeDelta = new Vector2(RingRadius * 2 + 130, RingRise + 50);
            floor.rectTransform.TopLeft(RingX - RingRadius - 65, FeetY - RingRise - 25);
            var ring = SkinUi.Rect("Ring", content, 1920, 1080);
            ring.TopLeft(0, 0);
            bool dons = Chara.DonStage.Enabled;
            if (dons && stillMaterial == null) stillMaterial = Chara.DonStill.Material();
            for (int i = 0; i < Flow.RingCount; i++)
            {
                var item = Flow.Items[i];
                bool front = Flow.Front == i;
                var root = SkinUi.Rect("Item" + i, ring, 0, 0);
                root.anchorMin = root.anchorMax = new Vector2(0, 1);
                root.pivot = new Vector2(0.5f, 0.5f);
                var pedestal = new Pedestal { Index = i, Root = root, Group = root.gameObject.AddComponent<CanvasGroup>() };
                var stand = SettingsShapes.Dot("Stand", root, front ? Lit : Faint, 0);
                stand.rectTransform.sizeDelta = new Vector2(190, 54);
                stand.rectTransform.TopLeft(-95, -27);
                if (front)
                {
                    var rim = SettingsShapes.Dot("Cursor", root, Accent, 0, ring: true);
                    rim.rectTransform.sizeDelta = new Vector2(198, 60);
                    rim.rectTransform.TopLeft(-99, -30);
                }
                if (item.Kind == LoginPanelFlow.Kind.New) DrawPlus(root);
                else if (dons)
                {
                    pedestal.Key = item.Kind == LoginPanelFlow.Kind.Guest ? GuestKey : accounts[item.Account].UserId;
                    pedestal.Don = Chara.DonStill.Image("Don", root, stillMaterial);
                    pedestal.Don.rectTransform.anchoredPosition = Vector2.zero;
                    pedestal.Don.enabled = stills.TryGetValue(pedestal.Key, out var still);
                    pedestal.Don.texture = still;
                }
                else if (item.Kind == LoginPanelFlow.Kind.Account) Avatar(root, accounts[item.Account], -80, -200, 160);
                else SettingsShapes.Dot("Emblem", root, Lit, 160).rectTransform.TopLeft(-80, -200);
                pedestals.Add(pedestal);
            }
            PlaceRing();

            var shown = Flow.Items[Flow.Front];
            string name, note = "";
            if (shown.Kind == LoginPanelFlow.Kind.Guest) name = T("login.guest");
            else if (shown.Kind == LoginPanelFlow.Kind.New) name = T("login.other");
            else
            {
                var account = accounts[shown.Account];
                name = Name(account);
                note = !online.Accounts.IsSaved(account) ? T("login.session") : "@" + account.Username;
            }
            Label("Name", name, 36, Ink, LeftX, FeetY + 44, LeftWidth, TextAlignmentOptions.Center).Squeeze(LeftWidth - 170);
            Label("Note", note, 22, Muted, LeftX, FeetY + 102, LeftWidth, TextAlignmentOptions.Center).Squeeze(LeftWidth - 40);
            if (!choosing) return;
            // The two ka for a pointer: the ring turns a choice to the left or to the right.
            DrawTurn("Prev", LeftX + 8, -1);
            DrawTurn("Next", LeftX + LeftWidth - 64, 1);
        }

        /// <summary>The new account's pedestal: a plus where the others have a Don.</summary>
        void DrawPlus(Transform root)
        {
            var disc = SettingsShapes.Dot("Emblem", root, Faint, 150);
            disc.rectTransform.TopLeft(-75, -195);
            var rim = SettingsShapes.Dot("Rim", disc.transform, Accent, 150, ring: true);
            rim.rectTransform.TopLeft(0, 0);
            foreach (float angle in new[] { 0f, 90f })
            {
                var stroke = SkinUi.Image("Stroke", disc.transform, null, 64, 8);
                stroke.color = Ink;
                stroke.raycastTarget = false;
                stroke.rectTransform.anchorMin = stroke.rectTransform.anchorMax = stroke.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                stroke.rectTransform.anchoredPosition = Vector2.zero;
                stroke.rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
            }
        }

        /// <summary>An arrow beside the ring that turns it one free choice that way (step -1 or 1).</summary>
        void DrawTurn(string name, float x, int step)
        {
            const float size = 56;
            var box = Choice(name, x, FeetY + 46, size, size, false, true, () => Turn(step));
            foreach (float angle in new[] { 45f, -45f })
            {
                var stroke = SkinUi.Image("Stroke", box.transform, null, 20, 3);
                stroke.color = Muted;
                stroke.raycastTarget = false;
                stroke.rectTransform.anchorMin = stroke.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                // Two strokes from the arrow's point, which is on the side it turns to.
                stroke.rectTransform.pivot = new Vector2(step < 0 ? 0 : 1, 0.5f);
                stroke.rectTransform.anchoredPosition = new Vector2(step * 7, 0);
                stroke.rectTransform.localRotation = Quaternion.Euler(0, 0, angle * step);
            }
        }

        /// <summary>The ring a little further on its way to where the flow has it.</summary>
        void TurnRing(float seconds)
        {
            // Under a finger the ring is where the finger has it.
            if (ringHeld) return;
            int count = Flow.RingCount;
            float left = Mathf.Repeat(Flow.Front - ringShown + count * 0.5f, count) - count * 0.5f;
            if (left == 0) return;
            ringShown = Mathf.Abs(left) < 0.002f ? Flow.Front : Mathf.Repeat(ringShown + left * (1 - Mathf.Exp(-14 * seconds)), count);
            PlaceRing();
        }

        /// <summary>
        /// Each pedestal at its place on the ring as it is turned now: the one facing the player
        /// nearest and largest, the others smaller, higher and fainter the further round they are,
        /// the nearer drawn over the further. An account the other seat plays as is fainter still.
        /// </summary>
        void PlaceRing()
        {
            int count = Flow.RingCount;
            byDepth.Clear();
            foreach (var pedestal in pedestals)
            {
                float turn = (pedestal.Index - ringShown) * 2 * Mathf.PI / count;
                pedestal.Depth = Mathf.Cos(turn);
                float near = (pedestal.Depth + 1) * 0.5f;
                pedestal.Root.anchoredPosition = new Vector2(RingX + RingRadius * Mathf.Sin(turn), -(FeetY - RingRise * (1 - near)));
                float scale = Mathf.Lerp(BackScale, FrontScale, near);
                pedestal.Root.localScale = new Vector3(scale, scale, 1);
                pedestal.Group.alpha = Mathf.Lerp(0.4f, 1, near) * (Flow.Items[pedestal.Index].Enabled ? 1 : 0.45f);
                byDepth.Add(pedestal);
            }
            byDepth.Sort((a, b) => a.Depth.CompareTo(b.Depth));
            for (int i = 0; i < byDepth.Count; i++) byDepth[i].Root.SetSiblingIndex(i);
        }

        /// <summary>
        /// Makes one Don's picture a frame, the nearest to the player first among those whose look is
        /// here: a ring of them at once would hold the panel's first frame up.
        /// </summary>
        void MakeStill()
        {
            Pedestal next = null;
            foreach (var pedestal in pedestals)
                if (pedestal.Don != null && !stills.ContainsKey(pedestal.Key) && (next == null || pedestal.Depth > next.Depth)
                    && (!looks.TryGetValue(pedestal.Key, out var asked) || asked.IsCompleted)) next = pedestal;
            if (next == null) return;
            // The look the account had when it last signed in here; the plain Don for a guest and
            // for an account whose look is not on this device.
            var look = (looks.TryGetValue(next.Key, out var remembered) ? remembered.Result : null) ?? Chara.DonLook.Default(Seat);
            var still = Chara.DonStill.Render(look, mirror: Seat == 1);
            stills[next.Key] = still;
            foreach (var pedestal in pedestals)
                if (pedestal.Don != null && pedestal.Key == next.Key) { pedestal.Don.texture = still; pedestal.Don.enabled = true; }
        }

        void ReleaseStills()
        {
            foreach (var pedestal in pedestals)
                if (pedestal.Don != null) { pedestal.Don.texture = null; pedestal.Don.enabled = false; }
            foreach (var still in stills.Values) Chara.DonStill.Release(still);
            stills.Clear();
            looks.Clear();
        }

        /// <summary>
        /// The player is in as the choice facing them: its Don leaves the pedestal for the seat's
        /// place on the screen underneath, which brings it on from here (DonEntrance).
        /// </summary>
        void LeavePedestal()
        {
            if (!Flow.OnRing) return;
            var pedestal = pedestals.Find(p => p.Index == Flow.Cursor);
            if (pedestal == null || pedestal.Don == null || !pedestal.Don.enabled) return;
            // The panel's canvas is an overlay: its world is the screen.
            Chara.DonEntrance.Leave(Seat, pedestal.Root.position, pedestal.Root.lossyScale.y);
        }

        /// <summary>The account's picture as a disc, or its initial on the accent until (or without) one.</summary>
        void Avatar(Transform parent, OurTaikoAccount account, float x, float y, float size)
        {
            var picture = MultiAvatars.Get(account.AvatarUrl);
            var disc = SettingsShapes.Dot("Avatar", parent, picture != null ? Color.white : Accent, size);
            disc.rectTransform.TopLeft(x, y);
            if (picture != null) { disc.sprite = picture; return; }
            string name = Name(account);
            var initial = Label("Initial", name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "?", size * 0.52f, Color.white,
                0, 0, size, TextAlignmentOptions.Center, disc.transform);
            initial.rectTransform.anchorMin = initial.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            initial.rectTransform.anchoredPosition = Vector2.zero;
        }

        /// <summary>The right half while choosing: the two ways to sign in to a new account, and what went wrong last.</summary>
        void DrawMethods()
        {
            Label("OtherHeader", T("login.other"), 26, Muted, RightX, PlateTop + 132, RightWidth, TextAlignmentOptions.Left);
            float y = ListTop;
            for (int i = 0; i < Flow.Items.Count; i++)
            {
                var item = Flow.Items[i];
                if (item.Kind != LoginPanelFlow.Kind.Browser && item.Kind != LoginPanelFlow.Kind.Qr) continue;
                int index = i;
                bool browser = item.Kind == LoginPanelFlow.Kind.Browser;
                var box = Choice(browser ? "Browser" : "Qr", RightX, y, RightWidth, 124, Flow.Cursor == i, true, () => Pick(index));
                Label("Name", T(browser ? "login.browser" : "login.qr"), 36, Ink, 30, 16, RightWidth - 60, TextAlignmentOptions.Left, box.transform);
                Label("Hint", T(browser ? "login.browserHint" : "login.qrHint"), 24, Muted, 30, 72, RightWidth - 60, TextAlignmentOptions.Left, box.transform);
                y += 144;
            }
            if (Message.Length > 0) Paragraph("Message", Message, 26, Warn, y + 16);
        }

        /// <summary>Wrapped, centred text across the right half.</summary>
        TextMeshProUGUI Paragraph(string name, string text, float size, Color color, float y)
        {
            var label = Label(name, text, size, color, RightX, y, RightWidth, TextAlignmentOptions.Top);
            label.textWrappingMode = TextWrappingModes.Normal;
            label.rectTransform.sizeDelta = new Vector2(RightWidth, size * 4.2f);
            label.rectTransform.TopLeft(RightX, y);
            return label;
        }

        /// <summary>
        /// The right half while a new account waits to be authorized: the code, the QR code for the QR
        /// way, and the buttons for what the keys do.
        /// </summary>
        void DrawWaiting()
        {
            bool qr = Flow.Method == LoginPanelFlow.Kind.Qr;
            Label("OtherHeader", T(qr ? "login.qr" : "login.browser"), 26, Muted, RightX, PlateTop + 132, RightWidth, TextAlignmentOptions.Left);
            // The ka (and the back key) gives the wait up; the don opens the browser's page again.
            Button("Cancel", T("login.cancel"), ButtonsBottom - ButtonHeight, Back);
            if (!qr && Url.Length > 0) Button("Reopen", T("login.reopen"), ButtonsBottom - ButtonHeight * 2 - ButtonGap, Don);
            if (Code.Length == 0)
            {
                Paragraph("Starting", T("login.starting"), 30, Ink, ListTop + 150);
                return;
            }
            float y = ListTop;
            if (qr && Qr != null)
            {
                const float side = 280;
                var card = SettingsShapes.Box("QrCard", content, Color.white, 20);
                card.rectTransform.sizeDelta = new Vector2(side + 28, side + 28);
                card.rectTransform.TopLeft(RightX + (RightWidth - side - 28) / 2, y);
                var picture = SkinUi.Rect("Qr", card.transform, side, side).gameObject.AddComponent<RawImage>();
                picture.rectTransform.TopLeft(14, 14);
                picture.raycastTarget = false;
                picture.texture = QrTexture(Qr);
                y += side + 36;
            }
            else y += 70;
            // The code in pairs of four, as the page shows it.
            string code = Code.Length == 8 ? Code.Substring(0, 4) + " " + Code.Substring(4) : Code;
            Label("Code", code, 64, Ink, RightX, y, RightWidth, TextAlignmentOptions.Center).SpaceLetters(8);
            Paragraph("Hint", T(qr ? "login.waitQr" : "login.waitBrowser"), 24, Muted, y + (qr ? 96 : 112));
        }

        /// <summary>
        /// The QR code as a texture, which replaces the one made before. One pixel per module would
        /// blur when scaled up: whole pixels per module, the four
        /// modules of quiet zone included.
        /// </summary>
        Texture2D QrTexture(QrCode code)
        {
            if (qrTexture != null) Destroy(qrTexture);
            int modules = code.Size + 8, scale = Mathf.Max(1, 600 / modules), side = modules * scale;
            var pixels = new Color32[side * side];
            var white = new Color32(255, 255, 255, 255);
            var black = new Color32(0, 0, 0, 255);
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    // Textures run bottom up, the code top down.
                    int column = x / scale - 4, line = code.Size - 1 - (y / scale - 4);
                    bool dark = column >= 0 && column < code.Size && line >= 0 && line < code.Size && code.Modules[line, column];
                    pixels[y * side + x] = dark ? black : white;
                }
            qrTexture = new Texture2D(side, side, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            qrTexture.SetPixels32(pixels);
            qrTexture.Apply(false, true);
            return qrTexture;
        }

        /// <summary>The right half once authorized: who it is, and whether to keep the account on this device.</summary>
        void DrawQuestion()
        {
            Label("OtherHeader", T("login.other"), 26, Muted, RightX, PlateTop + 132, RightWidth, TextAlignmentOptions.Left);
            float y = ListTop + 10;
            if (authorized != null)
            {
                var holder = SkinUi.Rect("Who", content, 96, 96);
                holder.TopLeft(RightX + (RightWidth - 96) / 2, y);
                Avatar(holder, authorized, 0, 0, 96);
                Label("WhoName", Name(authorized), 40, Ink, RightX, y + 108, RightWidth, TextAlignmentOptions.Center).Squeeze(RightWidth - 40);
            }
            Label("Question", T("login.keepTitle"), 32, Ink, RightX, y + 190, RightWidth, TextAlignmentOptions.Center).Squeeze(RightWidth);
            float width = (RightWidth - 24) / 2;
            var keep = Choice("Keep", RightX, y + 262, width, 92, Flow.Save, true, () => Answer(true));
            Label("Name", T("login.keep"), 34, Ink, 0, 18, width, TextAlignmentOptions.Center, keep.transform);
            var once = Choice("Once", RightX + width + 24, y + 262, width, 92, !Flow.Save, true, () => Answer(false));
            Label("Name", T("login.dontKeep"), 34, Ink, 0, 18, width, TextAlignmentOptions.Center, once.transform);
            Paragraph("Hint", T("login.keepHint"), 24, Muted, y + 378);
        }

        /// <summary>The right half while the player is being seated.</summary>
        void DrawWorking()
        {
            Paragraph("Working", T("login.signingIn"), 36, Ink, ListTop + 150);
            activity = Paragraph("Activity", Activity(), 24, Muted, ListTop + 230);
        }

        /// <summary>What the sign-in is doing now; while the player's 3D Don downloads, how far it is.</summary>
        string Activity()
        {
            if (!Chara.DonDownloads.Downloading || online.DonActivitySeat.Length == 0) return online.Activity;
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            return L10n.Format("Online", "activity.donDownload", online.DonActivitySeat,
                (Chara.DonDownloads.Received / 1048576.0).ToString("0.00", culture), (Chara.DonDownloads.Expected / 1048576.0).ToString("0.00", culture));
        }
    }
}

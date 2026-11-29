using System;
using System.Collections.Generic;
using System.Threading;
using OurTaiko.Multi;
using OurTaiko.Online;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    // The login panel: a plate of frosted glass over whatever screen a player joins on (Entry's
    // credit screen, 2P's late join on song select), asking who they are before they are in. On
    // its left are the accounts saved on this device and playing as a guest; on its right the two
    // ways to sign in to another account, in this device's browser or by a QR code for a phone
    // (both the account center's device authorization). The joining player's drum works it: ka
    // moves, don takes (LoginPanelFlow). A pointer taps, and whatever the drum and the back key
    // do has something to tap: a phone has neither. A new account asks whether to keep it on
    // this device before it signs in. The panel closes with the player seated (OnlineManager
    // .SeatAsync or LeaveSeat) or with nobody joined (the back key, the cross in its corner).
    //
    // It is drawn in code on its own canvas and looks unlike the Nijiiro screens under it on
    // purpose: the first piece of a later interface. Scenes ask through Ask and learn nothing of
    // the panel but whether the player joined.
    public sealed class LoginPanel : MonoBehaviour
    {
        // Over the rewards (31000), under the settings (32000) and SceneSwitcher's cover (32767).
        public const int SortingOrder = 31500;
        const float FadeSeconds = 0.16f;

        public static LoginPanel Instance { get; private set; }
        // How a joining player is asked who they are: done(true) once they are seated, done(false)
        // when they turned back. The panel by default; tests of other screens seat players as they
        // are.
        public static Action<int, Action<bool>> Ask { get; set; } = Open;
        // Shows the player the account center's page on this device.
        public static Action<string> OpenBrowser { get; set; } = LoginBrowser.Open;
        public static bool IsOpen => Instance != null && Instance.open;

        // Dark glass with light inks. The text is drawn plain (Label): the black outline the
        // Nijiiro screens give light text is not this plate's look. The wash is nearly all of the
        // plate: the project blends in linear light, where a bright screen behind stays bright
        // through anything thinner.
        static readonly Color Ink = Hex(0xF4F7FB), Muted = Hex(0xB4C0D6), Accent = Hex(0x5B9DFF), Faint = new Color(1, 1, 1, 0.06f),
            Lit = new Color(1, 1, 1, 0.14f), Warn = Hex(0xFF9A8C), Glass = new Color(0.08f, 0.1f, 0.17f, 0.9f),
            Rim = new Color(1, 1, 1, 0.22f), Line = new Color(1, 1, 1, 0.16f), Shade = new Color(0.01f, 0.02f, 0.05f, 0.34f);

        public LoginPanelFlow Flow { get; private set; }
        public int Seat { get; private set; }
        // The accounts listed, in the flow's order: the saved ones, then the one the seat's player
        // signed in to for this sitting only, if any.
        public IReadOnlyList<OurTaikoAccount> Accounts => accounts;
        // What went wrong last, "" when nothing.
        public string Message { get; private set; } = "";
        // While a new account waits to be authorized: the page, the code the player checks on it,
        // and the page as a QR code (the QR way only).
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
        // The sign-in that waits for the player's answer on the page hears of their return here.
        PageReturn returned;
        OurTaikoAccount authorized;
        Canvas canvas;
        CanvasGroup group;
        GlassBackdrop glass;
        RectTransform stage, content;
        TMP_Text activity;
        Texture2D qrTexture;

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
            if (Instance == this) Instance = null;
        }

        void OnAvatarLoaded()
        {
            if (open) Rebuild();
        }

        // The screen under the panel is going: nobody joined it.
        void OnSceneChanging(string scene)
        {
            if (open) Close(false);
        }

        // Asks the player joining at a seat who they are. done: whether they joined.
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

        // The choices as they are now: after opening, and after an account turned out expired.
        void Begin()
        {
            var store = online.Accounts;
            accounts.Clear();
            accounts.AddRange(store.Saved);
            var seated = store.Seats[Seat];
            if (seated.IsSignedIn && !store.IsSaved(seated)) accounts.Add(seated);
            var other = store.Seats[1 - Seat];
            string last = store.LastOf(Seat);
            // Whoever sits there now, else whom the seat last played as.
            int index = accounts.FindIndex(a => a.UserId == (seated.IsSignedIn ? seated.UserId : last));
            int preferred = index >= 0 ? index : !seated.IsSignedIn && last == AccountStore.Guest ? LoginPanelFlow.PreferGuest : LoginPanelFlow.PreferNone;
            Flow = new LoginPanelFlow(accounts.Count, i => other.IsSignedIn && accounts[i].UserId == other.UserId, preferred);
            Rebuild();
        }

        // The player is back from the account center's page, having answered there or not: the
        // account center is asked now, not at the next poll.
        public void PlayerReturned() => returned?.Signal();

        // The page in the player's browser: coming back to the game is all that tells of it. The
        // sign-in window never takes the player away, and says itself when it has closed.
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
        // A tap on a choice of the ring, and on one of the two answers about keeping the account.
        public void Pick(int index) => Act(Flow.Pick(index), don: true);
        public void Answer(bool save) => Act(Flow.Answer(save), don: true);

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

        // Starts the account center's device authorization and waits for the player to approve it,
        // in the browser it opens here or on the phone that reads the QR code.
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

        // Nobody waits for an answer on the account center's page any more: it was given, refused
        // or given up. The page's window, where it is still up (the answer came from elsewhere, or
        // the time ran out), goes with it.
        void StopWaiting()
        {
            authorizing?.Cancel();
            authorizing = null;
            returned = null;
            LoginBrowser.Close();
        }

        // Seats the player as the account. One the account center refuses is gone from the list;
        // any other outcome, online or not, is the player in.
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

        void Close(bool joined)
        {
            if (!open) return;
            open = false;
            StopWaiting();
            // Authorized, and then the screen went away before the question was answered.
            if (authorized != null) { _ = online.ForgetAsync(authorized); authorized = null; }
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
        const float ListTop = PlateTop + 178, RowHeight = 58, RowPitch = 66;
        const float ButtonHeight = 64, ButtonGap = 14, ButtonsBottom = PlateTop + PlateHeight - 30;

        static string T(string key) => L10n.Get("Menu", key);
        static string Name(OurTaikoAccount account) => account.Nickname.Length > 0 ? account.Nickname : account.Username;
        static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1);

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
            if (choosing) DrawClose();
            int row = 0;
            for (int i = 0; i < Flow.Items.Count; i++)
            {
                var item = Flow.Items[i];
                if (item.Kind != LoginPanelFlow.Kind.Account && item.Kind != LoginPanelFlow.Kind.Guest) continue;
                DrawRow(i, item, ListTop + RowPitch * row++, choosing && Flow.Cursor == i, choosing);
            }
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

        TextMeshProUGUI Label(string name, string text, float size, Color color, float x, float y, float width, TextAlignmentOptions alignment,
            Transform parent = null)
        {
            var label = SkinUi.Text(name, parent != null ? parent : content, size);
            label.color = color;
            UiFonts.Use(label, outlined: false);
            label.UpdateMeshPadding();
            label.alignment = alignment;
            label.rectTransform.sizeDelta = new Vector2(width, size * 1.6f);
            label.rectTransform.TopLeft(x, y);
            label.text = text;
            return label;
        }

        // A choice's box: lit with an accent rim under the cursor. onTap: a pointer takes it.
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

        // What a key does, for a pointer to tap: the text names the key too.
        void Button(string name, string text, float y, Action onTap)
        {
            var box = Choice(name, RightX, y, RightWidth, ButtonHeight, false, true, onTap);
            const float size = 28;
            Label("Name", text, size, Ink, 0, (ButtonHeight - size * 1.6f) / 2, RightWidth, TextAlignmentOptions.Center, box.transform).Squeeze(RightWidth - 48);
        }

        // The back key for a pointer, in the plate's corner: the panel closes with nobody joined.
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

        void DrawRow(int index, LoginPanelFlow.Item item, float y, bool selected, bool choosing)
        {
            var box = Choice("Row" + index, LeftX, y, LeftWidth, RowHeight, selected, choosing && item.Enabled, () => Pick(index));
            Color ink = item.Enabled ? Ink : Muted;
            if (item.Kind == LoginPanelFlow.Kind.Guest)
            {
                Label("Name", T("login.guest"), 30, ink, 22, 5, LeftWidth - 44, TextAlignmentOptions.Left, box.transform);
                return;
            }
            var account = accounts[item.Account];
            Avatar(box.transform, account, 9, 7, 44);
            var name = Label("Name", Name(account), 30, ink, 68, 5, 280, TextAlignmentOptions.Left, box.transform);
            name.rectTransform.pivot = new Vector2(0, 0.5f);
            name.rectTransform.TopLeft(68, 5);
            name.Squeeze(280);
            string note = !item.Enabled ? L10n.Format("Menu", "login.inUse", (2 - Seat) + "P")
                : !online.Accounts.IsSaved(account) ? T("login.session") : "@" + account.Username;
            var side = Label("Note", note, 22, Muted, LeftWidth - 190, 11, 170, TextAlignmentOptions.Right, box.transform);
            side.rectTransform.pivot = new Vector2(1, 0.5f);
            side.rectTransform.TopLeft(LeftWidth - 190, 11);
            side.Squeeze(170);
        }

        // The account's picture as a disc, or its initial on the accent until (or without) one.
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

        // Wrapped, centred text across the right half.
        TextMeshProUGUI Paragraph(string name, string text, float size, Color color, float y)
        {
            var label = Label(name, text, size, color, RightX, y, RightWidth, TextAlignmentOptions.Top);
            label.textWrappingMode = TextWrappingModes.Normal;
            label.rectTransform.sizeDelta = new Vector2(RightWidth, size * 4.2f);
            label.rectTransform.TopLeft(RightX, y);
            return label;
        }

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
            Label("Code", code, 64, Ink, RightX, y, RightWidth, TextAlignmentOptions.Center).characterSpacing = 8;
            Paragraph("Hint", T(qr ? "login.waitQr" : "login.waitBrowser"), 24, Muted, y + (qr ? 96 : 112));
        }

        // One pixel per module would blur when scaled up: whole pixels per module, the four
        // modules of quiet zone included.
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
            Paragraph("Question", T("login.keepTitle"), 32, Ink, y + 190);
            float width = (RightWidth - 24) / 2;
            var keep = Choice("Keep", RightX, y + 262, width, 92, Flow.Save, true, () => Answer(true));
            Label("Name", T("login.keep"), 34, Ink, 0, 18, width, TextAlignmentOptions.Center, keep.transform);
            var once = Choice("Once", RightX + width + 24, y + 262, width, 92, !Flow.Save, true, () => Answer(false));
            Label("Name", T("login.dontKeep"), 34, Ink, 0, 18, width, TextAlignmentOptions.Center, once.transform);
            Paragraph("Hint", T("login.keepHint"), 24, Muted, y + 378);
        }

        void DrawWorking()
        {
            Paragraph("Working", T("login.signingIn"), 36, Ink, ListTop + 150);
            activity = Paragraph("Activity", Activity(), 24, Muted, ListTop + 230);
        }

        // What the sign-in is doing now; while the player's 3D Don downloads, how far it is.
        string Activity()
        {
            if (!Chara.DonDownloads.Downloading || online.DonActivitySeat.Length == 0) return online.Activity;
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            return L10n.Format("Online", "activity.donDownload", online.DonActivitySeat,
                (Chara.DonDownloads.Received / 1048576.0).ToString("0.00", culture), (Chara.DonDownloads.Expected / 1048576.0).ToString("0.00", culture));
        }
    }
}

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    // The login panel over Entry, against a built-in fixture server that is also the account
    // center: a player who strikes the drum is asked who they are and is in once the panel has
    // seated them, as a saved account, a guest, or an account signed in to in the browser or by
    // QR code and kept on the device only if they say so.
    public sealed class LoginPanelFlowTests
    {
        OnlineFixture fixture;
        OnlineManager online;
        readonly List<string> opened = new List<string>();

        [SetUp]
        public void Setup()
        {
            fixture = new OnlineFixture();
            fixture.Users["ka"] = "don";
            fixture.Name = "Built-in";
            online = OnlineManager.EnsureInstance();
            TestData.UseServers(fixture);
            opened.Clear();
            LoginPanel.Ask = LoginPanel.Open;
            LoginPanel.OpenBrowser = opened.Add;
        }

        [TearDown]
        public void Cleanup()
        {
            // A panel left open by a failed test must not answer the next one.
            if (LoginPanel.Instance != null) Object.Destroy(LoginPanel.Instance.gameObject);
            TestData.SkipLoginPanel();
            LoginPanel.OpenBrowser = LoginBrowser.Open;
            PlayerInfoController.Instance.UseUnsaved(new PlayerInfo());
            PlayerInfoController.Instance.SetSecond(null);
            TestData.UseServers();
            fixture.Dispose();
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, string what, float seconds = 10)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(condition(), Is.True, what);
        }

        // The song list loaded and Entry waiting for a player.
        IEnumerator OpenEntry(System.Action<EntryScene> use)
        {
            var load = online.LoadSongListAsync();
            yield return WaitUntil(() => load.IsCompleted, "the song list");
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return WaitUntil(() => entry.Flow.CanJoin(entry.Now), "Entry takes a player");
            use(entry);
        }

        // An account saved on the device, as a sign-in kept earlier left it.
        IEnumerator Save(string username, string password = "katsu")
        {
            var signIn = online.Center.LoginAsync(username, password, "Test");
            yield return WaitUntil(() => signIn.IsCompleted, "the account center");
            online.Accounts.Remember(signIn.Result);
        }

        static IEnumerator Strike(EntryScene entry, bool second = false)
        {
            if (second) entry.Don2P(); else entry.Don();
            Assert.That(LoginPanel.IsOpen, Is.True, "A strike asks who is playing.");
            // The panel is drawn, and takes keys, from the frame after the strike; it fades in.
            yield return null;
            var group = LoginPanel.Instance.GetComponent<CanvasGroup>();
            yield return WaitUntil(() => group.alpha >= 1, "the panel has faded in");
        }

        // The plate is frosted glass: the screen as it was when the panel opened, blurred, shows
        // through it. The picture is taken at a frame's end, which batch mode does not have (the
        // plate is then its tint alone), so this runs in an Editor with a window only. It leaves
        // the screen as a player sees it in TestResults/LoginPanelGlass.png.
        [UnityTest]
        public IEnumerator ThePlateShowsTheBlurredScreenBehindIt()
        {
            if (Application.isBatchMode) Assert.Ignore("A frame has no end in batch mode: run this in an Editor with a window.");
            yield return Save("don");
            yield return Save("ka", "don");
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            yield return Strike(entry);
            var glass = LoginPanel.Instance.GetComponentInChildren<GlassBackdrop>();
            yield return WaitUntil(() => glass.HasPicture, "the picture of the screen");
            yield return new WaitForEndOfFrame();
            var screen = ScreenCapture.CaptureScreenshotAsTexture();
            System.IO.Directory.CreateDirectory("TestResults");
            System.IO.File.WriteAllBytes("TestResults/LoginPanelGlass.png", screen.EncodeToPNG());
            Object.Destroy(screen);
            LoginPanel.Instance.Back();
            yield return null;
            Assert.That(glass.HasPicture, Is.False, "The picture is freed when the panel closes.");
        }

        [UnityTest]
        public IEnumerator AStrikeAsksWhoIsPlayingAndASavedAccountIsIn()
        {
            yield return Save("don");
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            yield return Strike(entry);
            var panel = LoginPanel.Instance;
            Assert.That(entry.Joined1P, Is.False, "Nobody is in before the panel has seated them.");
            Assert.That(entry.Flow.State, Is.EqualTo(EntryFlow.Phase.SelectSide));
            Assert.That(SceneSwitcher.Instance.IsInputBlocked, Is.True, "The screen under the panel takes no keys.");
            Assert.That(panel.Seat, Is.EqualTo(0));
            Assert.That(panel.Accounts.Single().Username, Is.EqualTo("don"));
            Assert.That(panel.Flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Account), "The cursor is on the saved account.");
            Assert.That(panel.GetComponent<Canvas>().enabled, Is.True);
            TestCapture.Capture("LoginPanel.png", over: new[] { LoginPanel.Instance.GetComponent<Canvas>() });

            panel.Don();
            Assert.That(panel.Flow.State, Is.EqualTo(LoginPanelFlow.Phase.Working));
            yield return WaitUntil(() => !LoginPanel.IsOpen, "the panel closes");
            Assert.That(entry.Joined1P, Is.True);
            Assert.That(online.Accounts.Seats[0].Username, Is.EqualTo("don"));
            Assert.That(online.Client.Endpoints.Single().Seats[0].IsAuthenticated, Is.True);
            Assert.That(PlayerInfoController.Instance.Info.name, Is.EqualTo("DON"));
            Assert.That(online.Accounts.LastOf(0), Is.EqualTo(OnlineFixture.UserId("don")));
            Assert.That(fixture.Requests, Has.None.EqualTo("POST /api/v2/game/login"), "No password goes to the game server.");
            Assert.That(opened, Is.Empty);
        }

        // The ring's pedestal of that choice; its Don is the child of that name.
        static Transform Pedestal(int index) => LoginPanel.Instance.transform.Find("Stage/Content/Ring/Item" + index);

        [UnityTest]
        public IEnumerator TheAccountsStandOnARingFromTheOneUsedLastAndTheChosenDonLeapsToItsSeat()
        {
            yield return Save("don");
            yield return Save("ka", "don");
            var time = new System.DateTimeOffset(2026, 11, 29, 12, 0, 0, System.TimeSpan.Zero);
            online.Accounts.Now = () => time;
            try
            {
                // "don" was played as after "ka", though it was saved before it.
                online.Accounts.Seat(0, online.Accounts.Find(OnlineFixture.UserId("ka")));
                time = time.AddHours(1);
                online.Accounts.Seat(0, online.Accounts.Find(OnlineFixture.UserId("don")));
                online.LeaveSeat(0);
                EntryScene entry = null;
                yield return OpenEntry(e => entry = e);
                yield return Strike(entry);
                var panel = LoginPanel.Instance;
                Assert.That(panel.Accounts.Select(a => a.Username), Is.EqualTo(new[] { "don", "ka" }));
                Assert.That(panel.Accounts[panel.Flow.Current.Account].Username, Is.EqualTo("don"), "The cursor starts on the account used last.");
                Assert.That(panel.Flow.RingCount, Is.EqualTo(4));

                // Every account and the guest have a Don standing still; the new account has none.
                var dons = new[] { LoginPanelFlow.GuestIndex, LoginPanelFlow.FirstAccount, LoginPanelFlow.FirstAccount + 1 };
                yield return WaitUntil(() => dons.All(i => Pedestal(i).Find("Don").GetComponent<UnityEngine.UI.RawImage>().texture != null), "the Dons' pictures");
                Assert.That(Pedestal(LoginPanelFlow.NewIndex).Find("Don"), Is.Null);
                Assert.That(Object.FindObjectsByType<Chara.DonView>(FindObjectsSortMode.None), Is.Empty, "Nothing on the pedestals moves.");
                int first = panel.Flow.Cursor;
                var front = (RectTransform)Pedestal(first);
                foreach (int other in new[] { LoginPanelFlow.GuestIndex, LoginPanelFlow.NewIndex, LoginPanelFlow.FirstAccount + 1 })
                    Assert.That(Pedestal(other).localScale.x, Is.LessThan(front.localScale.x), "The choice facing the player is the nearest.");
                Assert.That(Pedestal(LoginPanelFlow.NewIndex).position.x, Is.LessThan(front.position.x), "The new account is to its left");
                Assert.That(Pedestal(LoginPanelFlow.FirstAccount + 1).position.x, Is.GreaterThan(front.position.x), "and the older account to its right.");
                yield return null;
                TestCapture.Capture("LoginPanelRing.png", over: new[] { LoginPanel.Instance.GetComponent<Canvas>() });

                // A finger turns the ring under it: dragged to the left, the pedestals go with it,
                // and the cursor takes the one on the right once that is the nearer to the front.
                var touch = LoginPanel.Instance.transform.Find("Stage/RingTouch");
                float pixel = LoginPanel.Instance.GetComponent<Canvas>().scaleFactor;
                var drag = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, dragging = true };
                ExecuteEvents.Execute(touch.gameObject, drag, ExecuteEvents.beginDragHandler);
                float frontX = Pedestal(first).position.x;
                drag.delta = new Vector2(-LoginPanel.SwipeStep * 0.35f * pixel, 0);
                ExecuteEvents.Execute(touch.gameObject, drag, ExecuteEvents.dragHandler);
                Assert.That(Pedestal(first).position.x, Is.LessThan(frontX - 10 * pixel), "The ring is where the finger has it");
                Assert.That(panel.Flow.Cursor, Is.EqualTo(first), "and the cursor stays while its pedestal is the nearest.");
                frontX = Pedestal(first).position.x;
                yield return null;
                yield return null;
                Assert.That(Pedestal(first).position.x, Is.EqualTo(frontX).Within(0.01f), "A held ring does not slide back.");
                ExecuteEvents.Execute(touch.gameObject, drag, ExecuteEvents.dragHandler);
                Assert.That(panel.Flow.Cursor, Is.Not.EqualTo(first), "Past half way the next pedestal has the cursor.");
                ExecuteEvents.Execute(touch.gameObject, drag, ExecuteEvents.endDragHandler);
                int second = panel.Flow.Cursor;
                Assert.That(panel.Accounts[panel.Flow.Current.Account].Username, Is.EqualTo("ka"));
                Assert.That(Pedestal(second).localScale.x, Is.LessThan(LoginPanel.FrontScale - 0.005f), "Let go, the ring is not yet round");
                yield return WaitUntil(() => Pedestal(second).localScale.x > LoginPanel.FrontScale - 0.005f, "the ring has turned");
                Assert.That(Pedestal(first).localScale.x, Is.LessThan(Pedestal(second).localScale.x));
                // A tap on a pedestal to the side turns it to the front; nothing is taken yet.
                Canvas.ForceUpdateCanvases();
                var side = (RectTransform)Pedestal(first);
                var data = new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    position = RectTransformUtility.WorldToScreenPoint(null, side.TransformPoint(new Vector3(0, 100))),
                };
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(data, hits);
                Assert.That(hits[0].gameObject.transform, Is.SameAs(touch), "The ring takes a touch anywhere on it.");
                data.pointerPressRaycast = hits[0];
                ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.pointerClickHandler);
                Assert.That(panel.Flow.Cursor, Is.EqualTo(first));
                Assert.That(panel.Flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));
                yield return WaitUntil(() => Pedestal(first).localScale.x > LoginPanel.FrontScale - 0.005f, "the ring has turned back");
                // The end of a drag is not a tap.
                data.dragging = true;
                ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.pointerClickHandler);
                Assert.That(panel.Flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));

                var from = (Vector2)Pedestal(first).position;
                panel.Don();
                yield return WaitUntil(() => !LoginPanel.IsOpen, "the panel closes");
                Assert.That(entry.Joined1P, Is.True);
                yield return null;
                var don = Object.FindObjectsByType<Chara.DonView>(FindObjectsSortMode.None).Single(d => d.name == "Don1P");
                var rect = (RectTransform)don.transform;
                var layout = (RectTransform)rect.parent;
                var seat = (Vector2)layout.TransformPoint(new Vector3(layout.rect.xMin + 215, layout.rect.yMax - 910));
                Assert.That(Vector2.Distance(rect.position, from), Is.LessThan(Vector2.Distance(rect.position, seat)),
                    "The seat's Don starts where the pedestal's stood");
                Assert.That(don.drawScale, Is.LessThan(1));
                Assert.That(don.Chara.Anim, Is.Not.EqualTo(Chara.DonAnim.Normal), "and it is alive");
                yield return new WaitForSecondsRealtime(0.2f);
                TestCapture.Capture("LoginPanelLeap.png");
                yield return new WaitForSecondsRealtime((float)(Chara.DonEntrance.Ms / 1000));
                yield return null;
                Assert.That(Vector2.Distance(rect.position, seat), Is.LessThan(1f), "and lands at the seat's place");
                Assert.That(don.drawScale, Is.EqualTo(1));
            }
            finally { online.Accounts.Now = () => System.DateTimeOffset.UtcNow; }
        }

        [UnityTest]
        public IEnumerator AGuestJoinsWithoutAnAccountAndTurningBackJoinsNobody()
        {
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            yield return Strike(entry);
            var panel = LoginPanel.Instance;
            Assert.That(panel.Accounts, Is.Empty);
            Assert.That(panel.Flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.New), "With nothing saved the panel offers signing in.");
            panel.Back();
            Assert.That(LoginPanel.IsOpen, Is.False);
            Assert.That(entry.Joined1P, Is.False, "Turning back joins nobody.");
            Assert.That(entry.Flow.State, Is.EqualTo(EntryFlow.Phase.SelectSide));
            yield return null;

            yield return Strike(entry);
            panel.Ka(-1);
            Assert.That(panel.Flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Guest));
            panel.Don();
            Assert.That(LoginPanel.IsOpen, Is.False);
            Assert.That(entry.Joined1P, Is.True);
            Assert.That(online.Accounts.Seats[0].IsSignedIn, Is.False);
            Assert.That(online.Accounts.LastOf(0), Is.EqualTo(AccountStore.Guest), "The seat's next player is offered the same.");
            Assert.That(fixture.Requests, Has.None.Contains("/api/v1/game/"), "A guest asks the account center nothing.");
            yield return null;
            Assert.That(SceneSwitcher.Instance.IsInputBlocked, Is.False, "The screen has its keys back.");
        }

        [UnityTest]
        public IEnumerator ANewAccountSignsInByQrCodeAndIsKeptOnlyWhenAsked()
        {
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            yield return Strike(entry);
            var panel = LoginPanel.Instance;
            // The don on the new account goes over to the ways to sign in; the ka picks among them.
            panel.Don();
            Assert.That(panel.Flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Browser));
            Assert.That(panel.Flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));
            panel.Ka(1);
            Assert.That(panel.Flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Qr));
            panel.Don();
            yield return WaitUntil(() => panel.Code.Length > 0, "the account center's code");
            Assert.That(panel.Code, Is.EqualTo("TESTABCD"));
            Assert.That(panel.Url, Is.EqualTo(fixture.BaseUrl + "/game/authorize/?code=TESTABCD"));
            Assert.That(panel.Qr, Is.Not.Null, "The page is shown as a QR code");
            Assert.That(opened, Is.Empty, "and not opened on this device.");
            yield return null;
            TestCapture.Capture("LoginPanelQr.png", over: new[] { LoginPanel.Instance.GetComponent<Canvas>() });

            // The player approves on their phone.
            fixture.ApprovedDeviceUser = "ka";
            yield return WaitUntil(() => panel.Flow.State == LoginPanelFlow.Phase.AskSave, "the question about keeping the account");
            Assert.That(online.Accounts.Seats[0].IsSignedIn, Is.False, "Not seated before the question is answered.");
            yield return null;
            TestCapture.Capture("LoginPanelKeep.png", over: new[] { LoginPanel.Instance.GetComponent<Canvas>() });
            panel.Ka(1);
            Assert.That(panel.Flow.Save, Is.False);
            panel.Don();
            yield return WaitUntil(() => !LoginPanel.IsOpen, "the panel closes");
            Assert.That(entry.Joined1P, Is.True);
            Assert.That(online.Accounts.Seats[0].Username, Is.EqualTo("ka"));
            Assert.That(online.Client.Endpoints.Single().Seats[0].IsAuthenticated, Is.True);
            Assert.That(online.Accounts.Saved, Is.Empty, "Not kept: the account is this sitting's only.");
            Assert.That(fixture.Requests, Has.None.EqualTo("POST /api/v1/game/account/login"), "No password is asked for.");
        }

        [UnityTest]
        public IEnumerator ABrowserSignInOpensThePageHereAndIsSavedByDefault()
        {
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            yield return Strike(entry);
            var panel = LoginPanel.Instance;
            panel.Don();
            panel.Don();
            Assert.That(panel.Flow.Method, Is.EqualTo(LoginPanelFlow.Kind.Browser));
            yield return WaitUntil(() => opened.Count == 1, "the browser");
            Assert.That(opened[0], Is.EqualTo(fixture.BaseUrl + "/game/authorize/?code=TESTABCD"));
            Assert.That(panel.Qr, Is.Null);
            panel.Don();
            Assert.That(opened.Count, Is.EqualTo(2), "The don opens the page again.");

            fixture.ApprovedDeviceUser = "don";
            yield return WaitUntil(() => panel.Flow.State == LoginPanelFlow.Phase.AskSave, "the question about keeping the account");
            Assert.That(panel.Flow.Save, Is.True);
            panel.Don();
            yield return WaitUntil(() => !LoginPanel.IsOpen, "the panel closes");
            Assert.That(entry.Joined1P, Is.True);
            Assert.That(online.Accounts.Saved.Single().Username, Is.EqualTo("don"));
            Assert.That(online.Accounts.LastOf(0), Is.EqualTo(OnlineFixture.UserId("don")));
        }

        [UnityTest]
        public IEnumerator ComingBackFromThePageAsksTheAccountCenterAtOnce()
        {
            // The account center is asked every five seconds: the player back from its page is
            // not kept waiting for the next time.
            fixture.DeviceInterval = 5;
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            yield return Strike(entry);
            var panel = LoginPanel.Instance;
            panel.Don();
            panel.Don();
            yield return WaitUntil(() => opened.Count == 1, "the browser");
            fixture.ApprovedDeviceUser = "don";
            panel.PlayerReturned();
            yield return WaitUntil(() => panel.Flow.State == LoginPanelFlow.Phase.AskSave, "the account, at once", 2.5f);
        }

        [UnityTest]
        public IEnumerator AKaGivesUpASignInThatWaits()
        {
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            yield return Strike(entry);
            var panel = LoginPanel.Instance;
            panel.Don();
            panel.Don();
            yield return WaitUntil(() => panel.Code.Length > 0, "the account center's code");
            panel.Ka(1);
            Assert.That(panel.Flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));
            Assert.That(LoginPanel.IsOpen, Is.True);
            // Approved too late: nobody is signed in by it.
            fixture.ApprovedDeviceUser = "don";
            for (int i = 0; i < 90; i++) yield return null;
            Assert.That(panel.Flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));
            Assert.That(online.Accounts.Seats[0].IsSignedIn, Is.False);
            Assert.That(entry.Joined1P, Is.False);
        }

        // The control of that name on the plate; null when the plate shows none.
        static Transform Control(string name) => LoginPanel.Instance.transform.Find("Stage/Content/" + name);

        // A pointer's tap in the middle of a control, through whatever lies over it.
        static void Tap(string name)
        {
            var target = Control(name);
            Assert.That(target, Is.Not.Null, "The plate has no " + name + " to tap.");
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)target;
            var data = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)),
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            Assert.That(hits.Count, Is.GreaterThan(0));
            Assert.That(hits[0].gameObject.transform.IsChildOf(target), Is.True, name + " is under " + hits[0].gameObject.name);
            data.pointerPressRaycast = hits[0];
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.pointerClickHandler);
        }

        // A phone has no drum and no back key: whatever they do on the panel, a tap does too.
        [UnityTest]
        public IEnumerator ATapDoesWhatTheDrumAndTheBackKeyDo()
        {
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            yield return Strike(entry);
            var panel = LoginPanel.Instance;
            Tap("Browser");
            Assert.That(panel.Flow.State, Is.EqualTo(LoginPanelFlow.Phase.Waiting));
            yield return WaitUntil(() => opened.Count == 1, "the browser");
            yield return null;
            TestCapture.Capture("LoginPanelBrowser.png", over: new[] { LoginPanel.Instance.GetComponent<Canvas>() });
            Tap("Reopen");
            Assert.That(opened.Count, Is.EqualTo(2), "The page is opened again.");
            Tap("Cancel");
            Assert.That(panel.Flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose), "The wait is given up.");
            Assert.That(LoginPanel.IsOpen, Is.True);
            yield return null;

            Tap("Qr");
            yield return WaitUntil(() => panel.Code.Length > 0, "the account center's code");
            yield return null;
            Assert.That(Control("Reopen"), Is.Null, "A QR code has nothing to open again.");
            Assert.That(Control("Close"), Is.Null, "While a sign-in waits, turning back is giving it up.");
            Tap("Cancel");
            Assert.That(panel.Flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));
            yield return null;

            Tap("Close");
            Assert.That(LoginPanel.IsOpen, Is.False);
            Assert.That(entry.Joined1P, Is.False, "Closing the panel joins nobody.");
            Assert.That(opened.Count, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator ASavedAccountTheAccountCenterRefusesIsDroppedAndThePanelSaysSo()
        {
            yield return Save("don");
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            fixture.AccountTokens.Clear();
            yield return Strike(entry);
            var panel = LoginPanel.Instance;
            panel.Don();
            yield return WaitUntil(() => panel.Message.Length > 0, "the panel says the sign-in expired");
            Assert.That(panel.Message, Is.EqualTo(L10n.Format("Menu", "login.expired", "DON")));
            Assert.That(LoginPanel.IsOpen, Is.True, "The player is still asked.");
            Assert.That(entry.Joined1P, Is.False);
            Assert.That(online.Accounts.Saved, Is.Empty, "The account is no longer saved");
            Assert.That(panel.Accounts, Is.Empty, "nor listed.");
            Assert.That(online.TakeExpired(0), Is.False, "Entry does not say it again.");
            yield return null;
            TestCapture.Capture("LoginPanelExpired.png", over: new[] { LoginPanel.Instance.GetComponent<Canvas>() });
        }

        [UnityTest]
        public IEnumerator TheSecondPlayerCannotPlayAsTheFirstPlayersAccount()
        {
            // The account kept last faces the player first: neither has been played as yet.
            yield return Save("ka", "don");
            yield return Save("don");
            EntryScene entry = null;
            yield return OpenEntry(e => entry = e);
            yield return Strike(entry);
            LoginPanel.Instance.Don();
            yield return WaitUntil(() => !LoginPanel.IsOpen, "1P is in");
            Assert.That(online.Accounts.Seats[0].Username, Is.EqualTo("don"));
            yield return null;

            yield return Strike(entry, second: true);
            var panel = LoginPanel.Instance;
            Assert.That(panel.Seat, Is.EqualTo(1));
            Assert.That(panel.Flow.Items.Single(item => item.Kind == LoginPanelFlow.Kind.Account && panel.Accounts[item.Account].Username == "don").Enabled,
                Is.False, "1P's account is not 2P's to take.");
            Assert.That(panel.Accounts[panel.Flow.Current.Account].Username, Is.EqualTo("ka"));
            yield return null;
            TestCapture.Capture("LoginPanel2P.png", over: new[] { LoginPanel.Instance.GetComponent<Canvas>() });
            panel.Don();
            yield return WaitUntil(() => !LoginPanel.IsOpen, "2P is in");
            Assert.That(entry.TwoJoined, Is.True);
            Assert.That(online.Accounts.Seats[1].Username, Is.EqualTo("ka"));
            Assert.That(online.Client.Endpoints.Single().Seats[1].IsAuthenticated, Is.True);
            Assert.That(PlayerInfoController.Instance.SecondInfo.name, Is.EqualTo("KA"));
        }
    }
}

using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The site's presence against the fixture site (PresenceTracker, Presence, FriendOnlineOverlay):
    /// a signed-in seat reports the screen it is on, the friends the answer names come up as cards
    /// in the bottom right corner, nothing comes over a play (a friend who comes then is shown back
    /// on a menu), and a seat that is left says so.
    /// </summary>
    public sealed class PresenceFlowTests
    {
        OnlineFixture fixture;
        string language;

        [SetUp]
        public void SetUp()
        {
            language = L10n.Language;
            fixture = new OnlineFixture { PresenceOn = true };
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            FriendOnlineOverlay.Instance?.Reset();
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            // An empty scene in place of the test's.
            const string empty = "PresenceTearDown";
            var previous = SceneManager.GetActiveScene();
            if (previous.name != empty)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene(empty));
                yield return SceneManager.UnloadSceneAsync(previous);
            }
            fixture.Dispose();
            TestData.UseServers();
            L10n.SetLanguage(language);
        }

        static FriendOnlineOverlay Overlay => FriendOnlineOverlay.Instance;

        /// <summary>Signed in as "don" through a site with one source, as the built-in servers are.</summary>
        IEnumerator Connect()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers();
            var online = OnlineManager.Instance;
            online.UseUnsavedSite(TestData.OnlineCache, fixture.BaseUrl, ("Fanmade", "https://fanmade.example", "fanmade"));
            online.UseAccounts(new AccountStore(null, "test"), new AccountCenter(fixture.BaseUrl));
            online.UseProfiles(new ProfileCenter(fixture.BaseUrl));
            yield return TestData.Connect("don");
        }

        static FriendOnline Friend(string name, string kind = FriendOnline.Online)
            => new FriendOnline { UserId = OnlineFixture.UserId(name), Nickname = name, Kind = kind };

        /// <summary>Until the newest card has come all the way in.</summary>
        static IEnumerator CardsAreIn()
            => Waits.Until(() => Overlay.Stack.Cards.All(card => FriendToastStack.Shown(card, Time.realtimeSinceStartupAsDouble) >= 1), "The cards did not come in.");

        [UnityTest]
        public IEnumerator ASeatReportsItsScreenAndFriendsComeUpInTheCorner()
        {
            Assert.That(Overlay, Is.Not.Null, "The overlay is there from the start.");
            Assert.That(PresenceTracker.Instance, Is.Not.Null);
            L10n.SetLanguage("zh");
            // The site's answer to the first report names a friend who opened the game.
            fixture.CameOnline.Enqueue(new JObject { ["userId"] = OnlineFixture.UserId("katsu"), ["nickname"] = "かっちゃん", ["avatarPath"] = "", ["kind"] = "game" });
            yield return Connect();
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);

            yield return Waits.Until(() => fixture.PresenceReports.Count > 0, "The seat did not report.");
            Assert.That(fixture.PresenceReports.TryPeek(out var report), Is.True);
            Assert.That((report.User, (string)report.Body["activity"], (string)report.Body["session"]),
                Is.EqualTo(("don", PresenceActivity.Menu, Presence.Shared.SessionOf(0))));
            Assert.That(fixture.PresenceReports.Select(r => r.User), Is.All.EqualTo("don"), "2P is a guest: only 1P reports.");

            yield return Waits.Until(() => Overlay.Stack.Cards.Count == 1, "The friend's card did not come up.");
            Assert.That(Overlay.Canvas.enabled, Is.True);
            Assert.That(Overlay.AllText, Is.EqualTo("かっちゃん\n" + L10n.Get("Online", "presence.startedGame")));
            Assert.That(SceneSwitcher.Instance.IsInputBlocked, Is.False, "The screen under it keeps its keys.");
            yield return CardsAreIn();
            TestCapture.Capture("FriendOnline.png", canvas: TestCapture.SceneCanvas(), over: Overlay.Canvas);

            // More friends: three cards at most, the top one standing for the rest.
            Overlay.Clear();
            Assert.That(Overlay.Canvas.enabled, Is.False);
            Overlay.Came(Friend("どんちゃん", FriendOnline.Game));
            Overlay.Came(Friend("Katsu-chan"));
            Overlay.Came(Friend("一位名字特别特别特别特别特别长的好友"));
            Overlay.Came(Friend("Bachio"));
            Overlay.Came(Friend("Tetsuo"));
            Assert.That(Overlay.Stack.Cards.Select(card => card.Count), Is.EqualTo(new[] { 1, 1, 3 }));
            Assert.That(Overlay.AllText, Does.Contain("どんちゃん\n" + L10n.Get("Online", "presence.startedGame"))
                .And.Contain("Katsu-chan\n" + L10n.Get("Online", "presence.cameOnline"))
                .And.Contain(L10n.Format("Online", "presence.friendsOnline", 3)));
            yield return CardsAreIn();
            var scene = TestCapture.SceneCanvas();
            TestCapture.Capture("FriendOnlineStack.png", canvas: scene, over: Overlay.Canvas);
            TestCapture.Capture("FriendOnlineStackPhone.png", 2622, 1206, TestCapture.StageIsCentred(Overlay.Stage), scene, Overlay.Canvas);

            // A play: the cards go, and a friend who comes meanwhile waits, through the result too.
            Overlay.Came(Friend("Still here"));
            SceneManager.SetActiveScene(SceneManager.CreateScene(SceneSwitcher.GameScene));
            Assert.That(Overlay.Stack.Cards, Is.Empty);
            Assert.That(Overlay.Canvas.enabled, Is.False);
            Overlay.Came(Friend("During the song"));
            Overlay.Came(Friend("During the song", FriendOnline.Game));
            Assert.That((Overlay.Stack.Cards.Count, Overlay.KeptCount), Is.EqualTo((0, 1)), "Kept once, as they came last.");
            yield return null;
            Assert.That(Overlay.Stack.Cards, Is.Empty);
            Assert.That(Presence.Shared.ActivityOf(0).Kind, Is.EqualTo(PresenceActivity.Playing));
            Assert.That(Presence.Shared.ActivityOf(0).HoldSeconds, Is.GreaterThan(0), "A play's report holds, so nothing is sent during the song.");

            var play = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene(SceneSwitcher.ResultScene));
            yield return SceneManager.UnloadSceneAsync(play);
            Overlay.Came(Friend("During the result"));
            yield return null;
            Assert.That((Overlay.Stack.Cards.Count, Overlay.KeptCount), Is.EqualTo((0, 2)));

            // Back on a menu: the ones who came meanwhile come up, the oldest at the bottom; the cards from before the play do not.
            var result = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("A menu after the play"));
            yield return SceneManager.UnloadSceneAsync(result);
            yield return Waits.Until(() => Overlay.Stack.Cards.Count == 2, "The friends who came during the play were not shown on the menu.");
            Assert.That(Overlay.KeptCount, Is.Zero);
            Assert.That(Overlay.AllText, Is.EqualTo("During the song\n" + L10n.Get("Online", "presence.startedGame")
                + "\nDuring the result\n" + L10n.Get("Online", "presence.cameOnline")));

            // The player leaves the seat: the site is told at once.
            OnlineManager.Instance.LeaveSeat(0);
            yield return Waits.Until(() => fixture.PresenceLeaves.Count == 1, "Leaving was not said.");
            Assert.That(fixture.PresenceLeaves.TryPeek(out var left), Is.True);
            Assert.That(left, Is.EqualTo(("don", Presence.Shared.SessionOf(0))));
        }
    }
}

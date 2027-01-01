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
    /// The rewards a player was given (RewardInbox, RewardOverlay) against the fixture site: the
    /// header on any answer brings them, they wait for a screen that allows them, come one at a time
    /// over it, take its keys while up, and are marked seen when closed.
    /// </summary>
    public sealed class RewardOverlayFlowTests
    {
        OnlineFixture fixture;
        string language;

        [SetUp]
        public void SetUp()
        {
            language = L10n.Language;
            fixture = new OnlineFixture { RewardsOn = true };
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            RewardOverlay.Instance?.Reset();
            RewardInbox.Shared.Clear();
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            // An empty scene in place of the test's; a test that loaded none (ignored at once) is
            // still in the one the test before it left.
            const string empty = "RewardOverlayTearDown";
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
            yield return TestData.Connect(fixture.SignIn("don"));
        }

        static RewardOverlay Overlay => RewardOverlay.Instance;

        [UnityTest]
        public IEnumerator RewardsComeOneAtATimeOverAScreenThatAllowsThem()
        {
            TestData.RequireBakedNameplates();
            Assert.That(Overlay, Is.Not.Null, "The overlay is there from the start.");
            L10n.SetLanguage("zh");
            long title = fixture.GiveReward("don", Reward.TitleKind, new JObject
            {
                ["title"] = new JObject { ["id"] = "saitama", ["name"] = "さいたま2000を極めし者", ["style"] = "rainbow", ["description"] = "おに フルコンボ",
                    ["nameTranslations"] = new JObject { ["zh-Hans"] = "埼玉2000大师" },
                    ["layers"] = new JObject { ["band"] = "band/lumen-title-rainbow", ["effect"] = null, ["icon"] = "icon/lumen-title-crown_gold" } },
                ["service"] = "rule", ["courseTitle"] = "",
            });
            long dan = fixture.GiveReward("don", Reward.DanKind, new JObject { ["index"] = 22, ["verdict"] = 5, ["gold"] = true, ["combo"] = 1 });
            yield return Connect();

            // Signing in heard of them; on a screen that does not allow them (a test's own) they wait.
            yield return Waits.Until(() => RewardInbox.Shared.Queue.Count == 2, "The rewards were not fetched.");
            SceneManager.SetActiveScene(SceneManager.CreateScene("NotAMenu"));
            float until = Time.realtimeSinceStartup + (float)RewardOverlay.QuietSeconds + 1f;
            while (Time.realtimeSinceStartup < until) { Assert.That(Overlay.IsShowing, Is.False, "Shown where it may not be."); yield return null; }

            // Entry allows them, once it has settled.
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return Waits.Until(() => Overlay.IsShowing, "The rewards did not come up on Entry.");
            Assert.That((Overlay.Count, Overlay.Index, Overlay.Current.Id), Is.EqualTo((2, 0, title)));
            Assert.That(SceneSwitcher.Instance.IsInputBlocked, Is.True, "The screen under it takes no keys.");
            yield return Waits.Until(() => Overlay.IsReady, "The title did not finish coming in.");

            // Don: the 段位 badge, which a hit while it comes in shows at once.
            Overlay.Don();
            Assert.That((Overlay.Index, Overlay.Current.Id, Overlay.IsReady), Is.EqualTo((1, dan, false)));
            Overlay.Don();
            Assert.That(Overlay.IsReady, Is.True, "A hit while it comes in shows it at once.");
            Assert.That(fixture.SeenRewards, Is.Empty, "Nothing is marked before it closes.");

            // Don on the last: it closes, the press stays with it, and both are marked seen.
            Overlay.Don();
            Assert.That(Overlay.IsShowing, Is.False);
            Assert.That(SceneSwitcher.Instance.IsInputBlocked, Is.True, "The closing press does not reach the screen.");
            yield return Waits.Until(() => fixture.SeenRewards.Count == 2, "They were not marked seen.");
            Assert.That(fixture.SeenRewards.OrderBy(id => id), Is.EqualTo(new[] { title, dan }));
            Assert.That(fixture.PendingRewards("don"), Is.Zero);
            yield return null;
            Assert.That(SceneSwitcher.Instance.IsInputBlocked, Is.False, "The screen has its keys back.");
            Assert.That(RewardInbox.Shared.Queue, Is.Empty);
        }

        [UnityTest]
        public IEnumerator AKindTheGameDoesNotKnowIsDeliveredUnseen()
        {
            long odd = fixture.GiveReward("don", "frame", new JObject { ["id"] = "gold-frame" });
            yield return Connect();
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return Waits.Until(() => fixture.SeenRewards.Contains(odd), "An unknown kind was not marked seen.");
            Assert.That(Overlay.IsShowing, Is.False);
            Assert.That(RewardInbox.Shared.Queue, Is.Empty);
        }
    }
}

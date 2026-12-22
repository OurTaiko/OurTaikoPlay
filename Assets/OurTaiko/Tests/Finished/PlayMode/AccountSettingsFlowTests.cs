using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Settings › OurTaiko Accounts against a built-in fixture server that is also the account
    /// center: a sign-out row per seat, which says who sits there. Entry says when a seated
    /// account's sign-in has expired.
    /// </summary>
    public sealed class AccountSettingsFlowTests
    {
        string directory;
        OnlineFixture fixture;
        OnlineFixture.Chart chart;
        OnlineManager online;

        [SetUp]
        public void Setup()
        {
            directory = Path.Combine(Application.temporaryCachePath, "accounts-" + System.Guid.NewGuid());
            // English, so that the nameplate title below is the English one wherever the test runs.
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "settings.json"), "{\"general\":{\"language\":\"en\"}}");
            SettingManager.EnsureInstance().Load(Path.Combine(directory, "settings.json"));
            fixture = new OnlineFixture();
            fixture.Users["ka"] = "don";
            chart = new OnlineFixture.Chart { Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja()) };
            fixture.Charts.Add(chart);
            fixture.AddAccountScore("don", chart, "Oni", 1002540, 1);
            fixture.AccountPlaylists = new Newtonsoft.Json.Linq.JArray
            {
                new Newtonsoft.Json.Linq.JObject { ["id"] = "mine", ["title"] = "Mine", ["genre"] = "GAME", ["kind"] = "owned", ["owner"] = "DON",
                    ["chartIds"] = new Newtonsoft.Json.Linq.JArray(chart.Id) },
            };
            online = OnlineManager.EnsureInstance();
            fixture.Name = "Built-in";
            TestData.UseServers(fixture);
            fixture.Nameplates[OnlineFixture.UserId("don")] = new Newtonsoft.Json.Linq.JObject
            {
                ["title"] = new Newtonsoft.Json.Linq.JObject { ["id"] = "master", ["name"] = "太鼓の達人", ["nameTranslations"] = new Newtonsoft.Json.Linq.JObject { ["en"] = "Taiko Master" }, ["style"] = "gold" },
                ["dan"] = new Newtonsoft.Json.Linq.JObject { ["index"] = 20, ["verdict"] = 5, ["gold"] = true },
            };
            fixture.Nameplates[OnlineFixture.UserId("ka")] = new Newtonsoft.Json.Linq.JObject
            {
                ["title"] = new Newtonsoft.Json.Linq.JObject { ["id"] = "rainbow", ["name"] = "虹", ["nameTranslations"] = new Newtonsoft.Json.Linq.JObject(), ["style"] = "rainbow" },
                ["dan"] = null,
            };
        }

        [TearDown]
        public void Cleanup()
        {
            PlayerInfoController.Instance.UseUnsaved(new PlayerInfo());
            PlayerInfoController.Instance.SetSecond(null);
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            TestData.UseServers();
            fixture.Dispose();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        IEnumerator OpenAccounts(System.Action<SettingsOverlay> use)
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var overlay = SettingsOverlay.Open();
            overlay.Move(5);
            Assert.That(overlay.Navigator.Page.Title, Is.EqualTo(L10n.Get("Settings", "accounts.title")));
            overlay.Confirm();
            use(overlay);
        }

        /// <summary>Focuses row `index` of the open page from wherever the focus is among its rows.</summary>
        static void Select(SettingsOverlay overlay, int index) => overlay.Move(index - overlay.Navigator.RowIndex);

        /// <summary>
        /// The page has nothing to sign in with (players do that when they join): each seat's row
        /// says who sits there and signs them out, which also takes the account off the device.
        /// </summary>
        [UnityTest]
        public IEnumerator EachSeatsRowSaysWhoIsSignedInAndSignsThemOut()
        {
            var load = online.LoadSongListAsync();
            yield return WaitUntil(() => load.IsCompleted, "The song list never loaded.");
            var first = online.SignInAsync(0, "don", "katsu");
            yield return WaitUntil(() => first.IsCompleted && !online.IsBusy, "1P's sign-in never ended.");
            Assert.That(first.IsFaulted, Is.False, first.Exception?.ToString());
            var other = online.SignInAsync(1, "ka", "don");
            yield return WaitUntil(() => other.IsCompleted && !online.IsBusy, "2P's sign-in never ended.");
            Assert.That(other.IsFaulted, Is.False, other.Exception?.ToString());

            SettingsOverlay overlay = null;
            yield return OpenAccounts(o => overlay = o);
            var nav = overlay.Navigator;
            var rows = nav.Page.Rows;
            Assert.That(nav.Page.Groups.Select(g => g.Title), Is.EqualTo(new[] { "1P", "2P", L10n.Get("Settings", "accounts.group.servers") }));
            Assert.That(rows.Select(r => r.Label), Is.EqualTo(new[] { "signOut", "signOut", "serverLine", "refreshSongList", "refreshLogin" }
                .Select(key => L10n.Get("Settings", "accounts." + key))));
            Assert.That(rows[0].Display(nav.Settings), Is.EqualTo(L10n.Format("Settings", "status.signedIn", "DON")));
            Assert.That(rows[1].Display(nav.Settings), Is.EqualTo(L10n.Format("Settings", "status.signedIn", "KA")));
            var plate = PlayerInfoController.Instance.Info;
            Assert.That(plate.name, Is.EqualTo("DON"), "The nickname goes on the nameplate.");
            Assert.That(plate.title, Is.EqualTo("Taiko Master"), "The title Profile says 1P wears, in the song language (English by default).");
            Assert.That(plate.profileBand, Is.EqualTo("gold"));
            Assert.That(plate.dan, Is.EqualTo(20));
            Assert.That(plate.gold, Is.True);
            var second = PlayerInfoController.Instance.SecondInfo;
            Assert.That(second.name, Is.EqualTo("KA"));
            Assert.That(second.title, Is.EqualTo("虹"));
            Assert.That(second.profileBand, Is.EqualTo("rainbow"));
            Assert.That(second.dan, Is.EqualTo(-1), "No 段位 shown.");
            Assert.That(fixture.Requests, Has.None.EqualTo("POST /api/v2/game/login"), "No password goes to the game server.");
            Assert.That(online.Client.Endpoints.Single().IsAuthenticated, Is.True);
            Assert.That(online.Client.Endpoints.Single().Seats[1].IsAuthenticated, Is.True);
            var listed = online.ChartOf(online.Songs[0]);
            Assert.That(online.Client.Best(listed, (int)Difficulty.Oni)?.Score, Is.EqualTo(1002540));
            Assert.That(online.Client.Best(listed, (int)Difficulty.Oni, 1), Is.Null, "2P has none of 1P's scores.");
            Assert.That(online.Client.Playlists.Select(p => p.Title), Is.EqualTo(new[] { "Mine" }));
            Assert.That(online.Accounts.Saved.Select(a => a.Username), Is.EqualTo(new[] { "don", "ka" }));

            // The song list can be read again from here.
            Select(overlay, rows.ToList().FindIndex(row => row.ActionId == SettingsCatalog.RefreshSongList));
            overlay.Confirm();
            yield return WaitUntil(() => nav.Row.Status == L10n.Get("Settings", "status.done"), "The song list row never said it was done.");
            Assert.That(online.Songs.Count, Is.EqualTo(1));

            // Signing 1P out forgets it here and at the account center; 2P stays.
            Select(overlay, 0);
            overlay.Confirm();
            yield return WaitUntil(() => !online.Accounts.Seats[0].IsSignedIn && rows[0].Status == L10n.Get("Settings", "status.notSignedIn"),
                "1P's row never showed the sign-out.");
            Assert.That(overlay.Status, Is.EqualTo("1P signed out."));
            Assert.That(online.Client.Best(listed, (int)Difficulty.Oni), Is.Null, "A guest has no scores.");
            Assert.That(online.Client.Playlists, Is.Empty, "A guest has no playlists of its own.");
            Assert.That(PlayerInfoController.Instance.Info.name, Is.EqualTo(PlayerInfo.DefaultName));
            Assert.That(PlayerInfoController.Instance.Info.IsCoin, Is.True, "Signed out: the guest plate.");
            Assert.That(fixture.AccountTokens.Values, Is.EqualTo(new[] { "ka" }));
            Assert.That(online.Accounts.Saved.Select(a => a.Username), Is.EqualTo(new[] { "ka" }), "The account is off the device.");
            Assert.That(online.Client.Endpoints.Single().Seats[1].IsAuthenticated, Is.True);
            Object.Destroy(overlay.gameObject);
        }

        /// <summary>
        /// A sign-in the account center no longer knows (expired, signed out elsewhere) is dropped
        /// and Entry says so; one it cannot reach is kept for later.
        /// </summary>
        [UnityTest]
        public IEnumerator EntrySaysWhenARememberedSignInHasExpired()
        {
            var load = online.LoadSongListAsync();
            yield return WaitUntil(() => load.IsCompleted, "The song list never loaded.");
            var signIn = online.SignInAsync(0, "don", "katsu");
            yield return WaitUntil(() => signIn.IsCompleted && !online.IsBusy, "The sign-in never ended.");
            Assert.That(signIn.IsFaulted, Is.False, signIn.Exception?.ToString());
            Assert.That(online.Accounts.Seats[0].IsSignedIn, Is.True);

            // Unreachable: no expiry, the account stays.
            online.UseAccounts(online.Accounts, new AccountCenter("http://127.0.0.1:9"));
            var offline = online.LoginAsync();
            yield return WaitUntil(() => offline.IsCompleted, "The sign-in check against an unreachable account center never ended.");
            Assert.That(online.Accounts.Seats[0].IsSignedIn, Is.True);
            Assert.That(online.TakeExpired(0), Is.False);

            online.UseAccounts(online.Accounts, new AccountCenter(fixture.BaseUrl));
            fixture.AccountTokens.Clear();
            var check = online.LoginAsync();
            yield return WaitUntil(() => check.IsCompleted, "The sign-in check never ended.");
            Assert.That(online.Accounts.Seats[0].IsSignedIn, Is.False);
            Assert.That(online.Client.Endpoints.Single().IsAuthenticated, Is.False);

            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            Assert.That(entry.AccountNotice, Is.EqualTo(L10n.Format("Menu", "entry.accountExpired", "1P")));
            yield return null;
            TestCapture.Capture("EntryAccountExpired.png");
            Assert.That(online.TakeExpired(0), Is.False, "Entry says it once.");
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, string message) => Waits.Until(condition, message, 10);
    }
}

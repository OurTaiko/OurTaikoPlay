using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Keeps PlayMode tests away from the player's real scores.sqlite3, options.json, player.json, settings.json,
    /// accounts, online cache and songs folder; tests start with no online server and the test songs
    /// (TestSongs) as the only local songs.
    /// Each test assembly calls this from its own [SetUpFixture].
    /// </summary>
    public static class TestData
    {
        static string ScorePath => Path.Combine(Application.temporaryCachePath, "playmode-scores.sqlite3");
        public static string OnlineCache => Path.Combine(Application.temporaryCachePath, "playmode-fanmade");

        /// <summary>
        /// With OURTAIKO_TEST_MUTE set, a test run makes no sound: the output runs as usual, at
        /// volume zero. For a run on a machine somebody is working at. A test that measures how
        /// loud something is cannot pass under it.
        /// </summary>
        public static void MuteIfAsked()
        {
            if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("OURTAIKO_TEST_MUTE"))) return;
            // By name: this assembly does not refer to the audio library.
            var bass = System.Type.GetType("ManagedBass.Bass, ManagedBass");
            foreach (string volume in new[] { "GlobalStreamVolume", "GlobalSampleVolume", "GlobalMusicVolume" })
                bass?.GetProperty(volume)?.SetValue(null, 0);
        }

        /// <summary>
        /// Plates are drawn from the baked set, as a player's are from the one a sign-in check
        /// downloads (the game carries none). Without one in the project (it is not in the
        /// repository) plates are their text alone, as a player's before the first download, and a
        /// test that looks at the set's pictures is ignored (RequireBakedNameplates). A test that uses
        /// another set, or none, puts this one back.
        /// </summary>
        public static void UseBakedNameplates()
        {
#if UNITY_EDITOR
            NameplateItems.Use(NameplateSet.Baked());
#endif
        }

        public static void RequireBakedNameplates()
        {
#if UNITY_EDITOR
            if (NameplateSet.Baked() == null)
                Assert.Ignore("No nameplate set at " + NameplateSet.BakedFolder + ": bake it or fetch the published one (Tools/nameplate-samples/lumen/fetch.py).");
#endif
        }

        public static void Use()
        {
            MuteIfAsked();
            UseBakedNameplates();
            if (File.Exists(ScorePath)) File.Delete(ScorePath);
            ScoreStore.Shared = new ScoreStore(ScorePath);
            DanRecordStore.Shared = new DanRecordStore(ScorePath);
            PlayOptions.Shared = new PlayOptions();
            PlayerInfoController.EnsureInstance().UseUnsaved(new PlayerInfo());
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            UseServers();
            NoGitHub();
            SkipLoginPanel();
            TestSongs.Install();
        }

        /// <summary>
        /// Entry's star count gets no answer, as on a machine that cannot reach GitHub: every test
        /// that loads Entry would otherwise ask the real api.github.com, and the pill would change
        /// its width when the answer came. EntryAboutFlowTests gives its own answer and puts this
        /// one back.
        /// </summary>
        public static void NoGitHub()
        {
            GitHubProject.Ask = () => System.Threading.Tasks.Task.FromResult<string>(null);
            GitHubProject.Forget();
        }

        /// <summary>
        /// A player who joins is in at once, as whoever the test seated there (or a guest): the tests
        /// of the screens they join on are not about the login panel. Its own tests put it back
        /// (LoginPanel.Ask = LoginPanel.Open) and call this when they are done.
        /// </summary>
        public static void SkipLoginPanel()
        {
            LoginPanel.Ask = (seat, done) => done(true);
        }

        /// <summary>
        /// The fixtures stand in for the built-in servers (none: no server at all), over a fresh
        /// temporary cache and with nobody signed in. The first fixture is also the account center
        /// and OurTaikoProfile, and the site's root of public files (none: an address nothing
        /// answers), so a sign-in check reads no nameplate set or backdrops from the real root:
        /// plates keep the baked set, and nothing is fetched into the cache the next test deletes.
        /// Nothing is requested until Connect.
        /// </summary>
        public static void UseServers(params OnlineFixture[] fixtures)
        {
            var manager = OnlineManager.EnsureInstance();
            // A plate an account gave 1P goes with the account.
            bool signedIn = manager.Accounts != null && manager.Accounts.Seats.Any(seat => seat.IsSignedIn);
            manager.Disconnect();
            SongSelectManager.EnsureInstance().Reset();
            if (Directory.Exists(OnlineCache)) Directory.Delete(OnlineCache, true);
            manager.UseUnsaved(OnlineCache, fixtures.Select(fixture => (fixture.Name, fixture.BaseUrl)).ToArray());
            string files = (fixtures.Length > 0 ? fixtures[0].BaseUrl : "http://127.0.0.1:9") + "/";
            Distribution.Use(ServerConfig.Site, new FileRoot(files, files));
            if (fixtures.Length > 0)
            {
                manager.UseAccounts(new AccountStore(null, "test"), new AccountCenter(fixtures[0].BaseUrl));
                manager.UseProfiles(new ProfileCenter(fixtures[0].BaseUrl));
            }
            if (signedIn)
            {
                PlayerInfoController.EnsureInstance().UseUnsaved(new PlayerInfo());
                PlayerInfoController.EnsureInstance().SetSecond(null);
            }
        }

        /// <summary>
        /// Loads the servers' song lists as the game does at startup; with a user, 1P then signs in
        /// with that OurTaiko account. Throws when a server did not answer or refused the account.
        /// </summary>
        public static IEnumerator Connect(string user = null, string password = "katsu")
        {
            var manager = OnlineManager.Instance;
            var load = manager.LoadSongListAsync();
            while (!load.IsCompleted) yield return null;
            load.GetAwaiter().GetResult();
            if (manager.Client.Endpoints.Any(e => !e.IsConnected)) throw new InvalidOperationException("Song list: " + manager.SongListSummary);
            if (user == null) yield break;
            var signIn = manager.SignInAsync(0, user, password);
            while (!signIn.IsCompleted) yield return null;
            signIn.GetAwaiter().GetResult();
            if (manager.Client.Endpoints.Any(e => !e.Seats[0].IsAuthenticated)) throw new InvalidOperationException("Sign-in: " + manager.LoginSummary);
        }

        public static void Restore()
        {
            ScoreStore.Shared = null;
            DanRecordStore.Shared = null;
            PlayOptions.Shared = null;
            TestSongs.Uninstall();
            if (File.Exists(ScorePath)) File.Delete(ScorePath);
            if (Directory.Exists(OnlineCache)) Directory.Delete(OnlineCache, true);
            Distribution.Forget();
            LoginPanel.Ask = LoginPanel.Open;
        }
    }
}

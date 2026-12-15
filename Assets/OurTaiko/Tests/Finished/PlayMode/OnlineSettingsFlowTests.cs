using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// What each seat's player starts from (PlayerDefaults): the device's defaults from settings.json,
    /// and a signed-in player's own settings from the site instead, against a fixture server. The
    /// 演奏オプション go back to them for every song.
    /// </summary>
    public sealed class OnlineSettingsFlowTests
    {
        const string Own = "{\"scoreTableCourses\":\"hard\",\"scoreTableScope\":\"all\",\"playOptions\":{\"speed\":20,\"doron\":false,\"abekobe\":true,\"random\":\"kimagure\",\"neiro\":-1},"
            + "\"timingDisplay\":\"off\",\"judgeCounter\":false}";

        string directory;
        OnlineFixture fixture;
        OnlineManager online;

        [SetUp]
        public void Setup()
        {
            directory = Path.Combine(Application.temporaryCachePath, "online-settings-" + System.Guid.NewGuid());
            Directory.CreateDirectory(directory);
            fixture = new OnlineFixture();
            fixture.Charts.Add(new OnlineFixture.Chart { Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja()) });
            online = OnlineManager.EnsureInstance();
            fixture.Name = "Built-in";
            TestData.UseServers(fixture);
        }

        [TearDown]
        public void Cleanup()
        {
            PlayerInfoController.Instance.UseUnsaved(new PlayerInfo());
            PlayerInfoController.Instance.SetSecond(null);
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            TestData.UseServers();
            PlayOptions.Shared = new PlayOptions(); PlayOptions.Second = new PlayOptions();
            fixture.Dispose();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        static (int, bool, bool, RandomMode, int, bool) Of(PlayOptions o) => (o.speed, o.display, o.inverse, o.random, o.neiro, o.auto);

        /// <summary>What the settings overlay's Personal page shows in its banner (null: none), the overlay opened and closed for it.</summary>
        static string PersonalBanner()
        {
            var overlay = SettingsOverlay.Open();
            overlay.Move(overlay.Navigator.Pages.ToList().FindIndex(page => page.Id == SettingsCatalog.Personal) - overlay.Navigator.PageIndex);
            Assert.That(overlay.Navigator.Page.Id, Is.EqualTo(SettingsCatalog.Personal));
            string banner = overlay.View.BannerText;
            overlay.Close();
            return banner;
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, string message) => Waits.Until(condition, message, 10);

        static IEnumerator WaitForScene(string scene)
        {
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsSwitching && SceneManager.GetActiveScene().name == scene, "Never reached " + scene + ".", 20);
            yield return null;
        }

        /// <summary>
        /// settings.json from before the default options were a setting: 1P's options.json becomes
        /// the device's default, once and without its オート; 2P's file is not looked at.
        /// </summary>
        [Test]
        public void TheOptionsOfTheGamesBeforeBecomeTheDevicesDefault()
        {
            string settings = Path.Combine(directory, "settings.json"), options = Path.Combine(directory, SettingManager.LegacyOptionsFileName);
            File.WriteAllText(settings, "{\"play\":{\"audioOffsetMs\":7}}");
            File.WriteAllText(options, "{\"auto\":true,\"speed\":25,\"display\":true,\"inverse\":false,\"random\":2,\"neiro\":3}");
            File.WriteAllText(Path.Combine(directory, "options_2p.json"), "{\"speed\":40}");
            var manager = SettingManager.EnsureInstance();
            manager.Load(settings);
            Assert.That(manager.Settings.play.audioOffsetMs, Is.EqualTo(7), "The other settings stay.");
            Assert.That(Of(manager.Settings.play.DefaultOptions), Is.EqualTo((25, true, false, RandomMode.Detarame, 3, false)));
            Assert.That(GameSettings.HasDefaultOptions(File.ReadAllText(settings)), Is.True, "Written at once.");
            Assert.That(File.Exists(options), Is.True, "The old file is left where it is.");
            Assert.That(Of(PlayOptions.Shared), Is.EqualTo((25, true, false, RandomMode.Detarame, 3, false)), "Both seats start from the device's default.");
            Assert.That(Of(PlayOptions.Second), Is.EqualTo(Of(PlayOptions.Shared)));

            // Only once: the setting is the device's from then on.
            var changed = manager.Settings.Clone();
            changed.play.defaultOptions.speed = 12;
            manager.Set(changed);
            Assert.That(PlayOptions.Shared.speed, Is.EqualTo(12), "A new default is every seat's start.");
            manager.Load(settings);
            Assert.That(manager.Settings.play.DefaultOptions.speed, Is.EqualTo(12));

            // No settings file at all: the same, and the file is made with them.
            File.Delete(settings);
            manager.Load(settings);
            Assert.That(manager.Settings.play.DefaultOptions.speed, Is.EqualTo(25));
            File.Delete(settings); File.Delete(options);
            manager.Load(settings);
            Assert.That(manager.Settings.play.DefaultOptions.SameDefaults(new PlayOptions()), Is.True, "Without either file: the plain options.");
        }

        /// <summary>
        /// A signed-in player's own settings stand in for the device's at their seat only; what the
        /// option panel changes lasts for one song, another go at it included.
        /// </summary>
        [UnityTest]
        public IEnumerator ASignedInPlayerStartsEverySongFromTheirOwnSettings()
        {
            var device = new GameSettings();
            device.play.defaultOptions = new PlayOptions { speed = 15, neiro = 2 };
            device.statistics.scoreTableCourses = ScoreTallyCourses.Easy;
            SettingManager.EnsureInstance().UseUnsaved(device);
            fixture.GameSettings["don"] = JObject.Parse(Own);
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.course = "Oni";
            song.chart = new TextAsset("TITLE:Own Settings\nBPM:120\nCOURSE:Oni\nLEVEL:5\n#START\n" + string.Concat(Enumerable.Repeat("1111,\n", 8)) + "#END");
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                Assert.That(Of(PlayOptions.Shared), Is.EqualTo((15, false, false, RandomMode.Off, 2, false)), "A guest starts from the device's default.");
                Assert.That(PlayerDefaults.ScoreTableCourses(0), Is.EqualTo(ScoreTallyCourses.Easy));
                Assert.That(PlayerDefaults.ScoreTableScope(0), Is.EqualTo(ScoreTallyScope.Folder));
                Assert.That(PersonalBanner(), Is.Null, "Guests are told nothing of accounts.");

                var load = online.LoadSongListAsync();
                yield return WaitUntil(() => load.IsCompleted, "The song list never loaded.");
                var signIn = online.SignInAsync(0, "don", "katsu");
                yield return WaitUntil(() => signIn.IsCompleted && !online.IsBusy, "The sign-in never ended.");
                Assert.That(signIn.IsFaulted, Is.False, signIn.Exception?.ToString());
                Assert.That(fixture.Requests, Has.Some.EqualTo("GET " + OnlineSettings.Route));
                Assert.That(PlayerDefaults.ScoreTableCourses(0), Is.EqualTo(ScoreTallyCourses.Hard), "1P's own.");
                Assert.That(PlayerDefaults.ScoreTableCourses(1), Is.EqualTo(ScoreTallyCourses.Easy), "2P is a guest: the device's.");
                Assert.That(PlayerDefaults.ScoreTableScope(0), Is.EqualTo(ScoreTallyScope.All), "1P's own: every song is counted.");
                Assert.That(PlayerDefaults.ScoreTableScope(1), Is.EqualTo(ScoreTallyScope.Folder), "2P is a guest: the device's.");
                Assert.That((PlayerDefaults.TimingDisplayOf(0), PlayerDefaults.JudgeCounterOf(0)), Is.EqualTo((TimingDisplay.Off, false)), "1P's own play screen.");
                Assert.That((PlayerDefaults.TimingDisplayOf(1), PlayerDefaults.JudgeCounterOf(1)), Is.EqualTo((TimingDisplay.GoodAndOk, true)), "2P's is the device's.");
                Assert.That(PlayerDefaults.PracticeTimingReviewOf(0), Is.True, "Not set on the account: the device's.");
                Assert.That(Of(PlayOptions.Shared), Is.EqualTo((20, false, true, RandomMode.Kimagure, PlayOptions.Mute, false)));
                Assert.That(Of(PlayOptions.Second), Is.EqualTo((15, false, false, RandomMode.Off, 2, false)));
                // The Personal page tells the signed-in player where their own settings are changed.
                Assert.That(PersonalBanner(), Does.Contain("1P ").And.Contain("net.ourtaiko.org").And.Not.Contain("2P"));

                // The option panel's changes, オート among them, are this song's.
                PlayOptions.Shared.speed = 30; PlayOptions.Shared.random = RandomMode.Off; PlayOptions.Shared.auto = true;
                yield return TestPlay.Open(song, autoPlay: true);
                yield return WaitForScene(SceneSwitcher.GameScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                Assert.That(play.Session.Chart.Notes[0].ScrollX, Is.EqualTo(3));
                Assert.That(Of(PlayOptions.Shared), Is.EqualTo((30, false, true, RandomMode.Off, PlayOptions.Mute, true)), "They hold while the song is played.");
                Assert.That(play.firstLane.judgeCounter.gameObject.activeSelf, Is.False, "1P's account hides the judgment counter.");

                // The site answers otherwise in the middle of a song: the song keeps its options.
                fixture.GameSettings["don"] = JObject.Parse(Own.Replace("\"speed\":20", "\"speed\":35"));
                var endpoint = online.Client.Endpoints.Single();
                var fetch = online.Client.Settings.FetchAsync(0, endpoint);
                yield return WaitUntil(() => fetch.IsCompleted, "The site never answered.");
                Assert.That(fetch.Result, Is.True);
                Assert.That(PlayOptions.Shared.speed, Is.EqualTo(30));

                // Another go keeps them too.
                play.TogglePause();
                play.Restart();
                yield return Waits.Until(() => !SceneSwitcher.Instance.IsSwitching && Object.FindAnyObjectByType<PlayScene>() is { } again && again != play, "The song never started again.", 20);
                Assert.That(Of(PlayOptions.Shared), Is.EqualTo((30, false, true, RandomMode.Off, PlayOptions.Mute, true)));

                // Back at a menu: the next song starts from the player's own, as the site now has them.
                play = Object.FindAnyObjectByType<PlayScene>();
                play.TogglePause();
                play.Back();
                yield return Waits.Until(() => !SceneSwitcher.Instance.IsSwitching && !SceneSwitcher.IsPlayScene(SceneManager.GetActiveScene().name), "The play was never left.", 20);
                Assert.That(Of(PlayOptions.Shared), Is.EqualTo((35, false, true, RandomMode.Kimagure, PlayOptions.Mute, false)));

                // A setting taken back on the website follows the device again.
                fixture.GameSettings["don"] = new JObject { ["scoreTableCourses"] = "ura" };
                fetch = online.Client.Settings.FetchAsync(0, endpoint);
                yield return WaitUntil(() => fetch.IsCompleted, "The site never answered.");
                Assert.That(Of(PlayOptions.Shared), Is.EqualTo((15, false, false, RandomMode.Off, 2, false)));
                Assert.That(PlayerDefaults.ScoreTableCourses(0), Is.EqualTo(ScoreTallyCourses.Ura));
                Assert.That(PlayerDefaults.ScoreTableScope(0), Is.EqualTo(ScoreTallyScope.Folder));
                Assert.That((PlayerDefaults.TimingDisplayOf(0), PlayerDefaults.JudgeCounterOf(0)), Is.EqualTo((TimingDisplay.GoodAndOk, true)));

                // Signed out, the seat is a guest's.
                var signOut = online.SignOutAsync(0);
                yield return WaitUntil(() => signOut.IsCompleted && !online.Accounts.Seats[0].IsSignedIn, "The sign-out never ended.");
                Assert.That(online.Client.Settings.Of(0), Is.Null);
                Assert.That(PlayerDefaults.ScoreTableCourses(0), Is.EqualTo(ScoreTallyCourses.Easy));
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        /// <summary>What the option panel changed for a song that was left unplayed does not come along to the next one picked.</summary>
        [UnityTest]
        public IEnumerator PickingASongStartsFromTheDefaults()
        {
            var device = new GameSettings();
            device.play.defaultOptions = new PlayOptions { speed = 15 };
            SettingManager.EnsureInstance().UseUnsaved(device);
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                var switcher = SceneSwitcher.Instance;
                switcher.SwitchScene(SceneSwitcher.SongSelectScene);
                yield return Waits.Until(() => !switcher.IsInputBlocked && SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene, "Never reached song select.", 20);
                var select = Object.FindAnyObjectByType<SongSelectScene>();
                var manager = select.Manager;
                manager.OpenFolderAt(0); manager.Navigate(3);
                string first = manager.FocusedSong.name;
                manager.Confirm();
                Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.CourseSelect));
                Assert.That(Of(PlayOptions.Shared), Is.EqualTo((15, false, false, RandomMode.Off, 0, false)));

                // The panel's changes hold while the song's courses are open.
                PlayOptions.Shared.speed = 30; PlayOptions.Shared.inverse = true; PlayOptions.Shared.auto = true;
                PlayOptions.Second.speed = 20;
                yield return WaitUntil(() => select.CourseFade >= 1, "The courses never came up.");
                manager.Right();
                Assert.That(Of(PlayOptions.Shared), Is.EqualTo((30, false, true, RandomMode.Off, 0, true)));

                // Back to the wheel and on to another song: it starts from the defaults.
                for (int guard = 0; guard < 10 && manager.Cursor.Selected != Difficulty.Back; guard++) manager.Left();
                Assert.That(manager.Cursor.Selected, Is.EqualTo(Difficulty.Back));
                manager.Confirm();
                Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.Browsing));
                manager.Navigate(1);
                Assert.That(manager.FocusedSong.name, Is.Not.EqualTo(first));
                manager.Confirm();
                Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.CourseSelect));
                Assert.That(Of(PlayOptions.Shared), Is.EqualTo((15, false, false, RandomMode.Off, 0, false)));
                Assert.That(PlayOptions.Second.speed, Is.EqualTo(15));
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }
    }
}

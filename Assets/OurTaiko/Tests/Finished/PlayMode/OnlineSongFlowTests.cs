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
    /// The servers' songs in CourseSelect.Enso → download on the loading curtain → play → score upload, and
    /// the startup on the Presented card, against the local fixture API standing in for a built-in
    /// server.
    /// </summary>
    public sealed class OnlineSongFlowTests
    {
        OnlineFixture fixture;
        OnlineFixture.Chart chart;

        [SetUp]
        public void SetUp()
        {
            fixture = new OnlineFixture();
            // A one-measure chart and a short real OGG, so the song ends quickly.
            chart = new OnlineFixture.Chart
            {
                Title = "Fixture Song", Subtitle = "Online", AudioName = "song.ogg",
                Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja("Oni", 1, 240)),
                Audio = File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/don.ogg"),
            };
            fixture.Charts.Add(chart);
        }

        /// <summary>Unload the scene first: resetting the servers destroys the online songs it may still draw.</summary>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("OnlineSongTearDown"));
            yield return SceneManager.UnloadSceneAsync(previous);
            fixture.Dispose();
            TestData.UseServers();
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
        }

        [UnityTest]
        public IEnumerator ASignedInAccountListsOnlineChartsThenDownloadsPlaysAndUploads()
        {
            // Nothing the short song could measure here: the play takes the correction the server gives.
            chart.MeasuredOffset = new JObject { ["analyzerVersion"] = 1, ["deltaMs"] = 12.4, ["confidence"] = "high" };
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings { play = new PlaySettings { autoOffset = true } });
            fixture.AddAccountScore("don", chart, "Oni", 1002540, 1);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect("don");
            var online = OnlineManager.Instance;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, "Song select did not take input.");

            // The server's folder follows Local; inside it the categories with songs are closed folders.
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.Manager.Folders.Skip(2).Select(f => f.Title), Is.EqualTo(new[] { "Game" }), "An empty category is no folder.");
            yield return Focus(select, 1);
            select.Manager.Confirm();
            yield return Focus(select, 3);
            select.Manager.Confirm();
            var song = select.Manager.SongAt(3);
            Assert.That(online.IsOnline(song), Is.True);
            Assert.That(song.ReadDisplayInfo().Title, Is.EqualTo("Fixture Song"));
            Assert.That(song.chart, Is.Null, "Online songs list from metadata; the chart is downloaded to play.");
            yield return AtRest(select);
            select.Manager.Right();
            yield return AtRest(select);
            Assert.That(select.Manager.FocusedSong, Is.SameAs(song));

            SceneSwitcher.Instance.LastDifficulty[0] = (int)Difficulty.Oni;
            select.Manager.Confirm();
            yield return WaitUntil(() => select.CourseFade >= 1, 5);
            Assert.That(select.Manager.Cursor.Selected, Is.EqualTo(Difficulty.Oni));
            yield return null;
            Assert.That(select.view.bestScore.DisplayedScore, Is.EqualTo(1002540), "Best score comes from the account's scores.");
            Assert.That(ScoreStore.Shared.Get(song.name, Difficulty.Oni), Is.Null);
            select.Manager.Confirm();
            yield return WaitForScene(SceneSwitcher.GameScene, 30);

            // The verified copy plays: API title, downloaded audio.
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.Session.Chart.Title, Is.EqualTo("Fixture Song"));
            Assert.That(song.audioPath, Is.Not.Null.And.Not.Empty);
            Assert.That(play.music.AudioLength(), Is.GreaterThan(0));
            if (AudioEngine.Instance.Available) Assert.That(song.music, Is.Null, "Online audio must bypass Unity decoding.");
            if (AudioEngine.Instance.Available) Assert.That((song.measuredOffsetMs, play.Record.AudioOffsetMs), Is.EqualTo((12.4f, 12)));
            Assert.That(fixture.Downloads, Is.EqualTo(2));
            int pendingBeforeResult = -1;
            bool uploadedBeforeResult = true;
            SceneSwitcher.Instance.SceneChanging += scene =>
            {
                if (scene != SceneSwitcher.ResultScene) return;
                pendingBeforeResult = online.Client.PendingCount(online.Client.Endpoints[0]);
                uploadedBeforeResult = !fixture.AcceptedScores.IsEmpty;
            };
            yield return WaitUntil(() => play.SongTime > 0.2, 10);
            play.Hit(isKa: false, right: false);
            yield return null;
            play.Hit(isKa: true, right: true);
            yield return WaitForScene(SceneSwitcher.ResultScene, 20);
            Assert.That(pendingBeforeResult, Is.Zero, "PlayScene must not enqueue the score before ResultScene loads.");
            Assert.That(uploadedBeforeResult, Is.False);

            yield return WaitUntil(() => !fixture.AcceptedScores.IsEmpty, 10);
            fixture.AcceptedScores.TryDequeue(out var body);
            Assert.That((long)body["difficultyId"], Is.EqualTo(chart.BlockId("Oni")));
            Assert.That((int)body["ClearStatus"], Is.EqualTo((int)play.Result.StoredCrown));
            Assert.That((long)body["good"] + (long)body["ok"] + (long)body["bad"], Is.EqualTo(4), "Every note is judged.");
            var inputs = (JArray)body["replay_data"]["inputs"];
            Assert.That(inputs.Select(i => (int)i[1]), Is.EqualTo(new[] { 1, 3 }), "Left don, then right ka.");
            Assert.That(online.Client.PendingCount(online.Client.Endpoints[0]), Is.Zero);
            Assert.That(ScoreStore.Shared.Get(song.name, Difficulty.Oni), Is.Null, "Online plays never enter local best scores.");

            // Reopening Result retains the display but does not submit the same play again.
            int uploads = fixture.Requests.Count(r => r == "POST /api/v2/game/scores");
            int previousBest = SceneSwitcher.Instance.ResultOf(0).PreviousBest;
            yield return WaitUntil(() => !SceneSwitcher.Instance.IsInputBlocked, 10);
            SceneSwitcher.Instance.SwitchScene(SceneSwitcher.ResultScene);
            yield return WaitForScene(SceneSwitcher.ResultScene);
            var uploadTask = online.Client.WaitForUploadsAsync();
            yield return WaitUntil(() => uploadTask.IsCompleted, 10);
            uploadTask.GetAwaiter().GetResult();
            Assert.That(fixture.Requests.Count(r => r == "POST /api/v2/game/scores"), Is.EqualTo(uploads));
            Assert.That(fixture.AcceptedScores.IsEmpty, Is.True);
            Assert.That(SceneSwitcher.Instance.ResultOf(0).PreviousBest, Is.EqualTo(previousBest));

            // Back from the result: the folder is open again on the song just played.
            yield return WaitUntil(() => !SceneSwitcher.Instance.IsInputBlocked, 10);
            SceneSwitcher.Instance.ReturnToMenu();
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.Manager.FocusedSong, Is.SameAs(song));
        }

        [UnityTest]
        public IEnumerator PracticeEntryShowsHistoryAndDownloadsWithoutUploadingPracticeScores()
        {
            fixture.AddAccountScore("don", chart, "Oni", 1002540, 1);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect("don");
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            // Entry takes no don in its first moments, and no decide before the board is up.
            yield return Waits.Until(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked);
            entry.Don();
            yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now));
            entry.Ka(2);
            Assert.That(entry.Flow.SelectedMode, Is.EqualTo(2), "Two ka from 演奏ゲーム is 練習モード.");
            entry.Don();
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            Assert.That(SceneSwitcher.Instance.PracticeMode, Is.True);

            var select = Object.FindAnyObjectByType<SongSelectScene>();
            select.Manager.OpenFolderAt(1);
            select.Manager.OpenFolderAt(3);
            yield return Focus(select, 3);
            var song = select.Manager.FocusedSong;
            Assert.That(OnlineManager.Instance.IsOnline(song), Is.True);
            SceneSwitcher.Instance.LastDifficulty[0] = (int)Difficulty.Oni;
            select.Manager.Confirm();
            yield return WaitUntil(() => select.CourseFade >= 1, 5);
            yield return null;
            Assert.That(select.view.bestScore.DisplayedScore, Is.EqualTo(1002540));
            select.Manager.Confirm();
            yield return WaitForScene(SceneSwitcher.PracticeScene, 30);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.IsPractice, Is.True);
            Assert.That(play.Session.Chart.Title, Is.EqualTo("Fixture Song"));
            Assert.That(play.music.AudioLength(), Is.GreaterThan(0));
            Assert.That(fixture.Downloads, Is.EqualTo(2));
            yield return WaitUntil(() => !SceneSwitcher.Instance.IsInputBlocked, 10);
            yield return WaitUntil(() => play.pausePanel.activeSelf, 10);
            yield return null;
            play.Practice.StartAttempt();
            yield return WaitUntil(() => !play.IsPaused, 5);
            yield return WaitUntil(() => play.IsPaused, 20);
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneSwitcher.PracticeScene));
            Assert.That(fixture.AcceptedScores.IsEmpty, Is.True);
            Assert.That(OnlineManager.Instance.Client.PendingCount(OnlineManager.Instance.Client.Endpoints[0]), Is.Zero);
            Assert.That(SongScores.Get(song, Difficulty.Oni).score, Is.EqualTo(1002540), "Practice preserves server history.");
        }

        /// <summary>
        /// The built-in servers' song lists load on the Presented card before Entry, once, and
        /// nobody is signed in: a player picks an account when they join. The password an older
        /// version left in the settings signs in once at the account center and is erased, and its
        /// account is saved on the device for that. Song select then lists the songs without asking
        /// again.
        /// </summary>
        [UnityTest]
        public IEnumerator PresentedLoadsTheBuiltInSongListAndSavesAnOldPasswordsAccount()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            var manager = SettingManager.EnsureInstance();
            var online = OnlineManager.EnsureInstance();
            try
            {
                var settings = new GameSettings();
                settings.accounts.p1Username = "don"; settings.accounts.p1Password = "katsu";
                manager.UseUnsaved(settings);
                fixture.Name = "Built-in";
                TestData.UseServers(fixture);
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.PresentedScene);
                yield return null;
                var presented = Object.FindAnyObjectByType<PresentedScene>();
                for (int i = 0; i < presented.pages.Length; i++) presented.pages[i].seconds = 1;
                yield return WaitForScene(SceneSwitcher.EntryScene);
                Assert.That(fixture.Requests, Has.None.EqualTo("POST /api/v2/game/login"), "No password goes to the game server.");
                Assert.That(fixture.Requests.Count(r => r == "POST /api/v1/game/account/login"), Is.EqualTo(1));
                Assert.That(fixture.Requests, Has.None.EqualTo("POST /api/v1/game/tokens"), "Nobody is signed in before they join.");
                Assert.That(fixture.Requests.Count(r => r == "GET /api/v2/game/catalog"), Is.EqualTo(1));
                Assert.That(online.Client.Endpoints.Single().IsAuthenticated, Is.False);
                Assert.That(online.Accounts.Seats[0].IsSignedIn, Is.False);
                Assert.That(online.Accounts.Saved.Single().Username, Is.EqualTo("don"), "The old password's account is saved for the login panel.");
                Assert.That(online.Accounts.LastOf(0), Is.EqualTo(OnlineFixture.UserId("don")), "1P is offered it first.");
                Assert.That(manager.Settings.accounts.p1Password, Is.Empty, "The old saved password is erased.");
                Assert.That(manager.Settings.accounts.p1Username, Is.EqualTo("don"));
                Assert.That(online.Songs, Is.Not.Empty);

                Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
                yield return null;
                Assert.That(fixture.Requests.Count(r => r == "GET /api/v2/game/catalog"), Is.EqualTo(1), "Song select does not load the list again.");
                Assert.That(Object.FindAnyObjectByType<SongSelectScene>().Manager.Folders.Skip(2).Select(f => f.Title), Is.EqualTo(new[] { "Game" }));
            }
            finally
            {
                PlayerInfoController.Instance.UseUnsaved(new PlayerInfo());
                manager.UseUnsaved(new GameSettings());
            }
        }

        [UnityTest]
        public IEnumerator ADownloadErrorReturnsToTheSongList()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect();
            var online = OnlineManager.Instance;
            Assert.That(fixture.Requests, Is.EquivalentTo(new[] { "GET /api/v2/game/catalog" }), "A guest only reads the song list.");
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, "Song select did not take input.");

            var song = online.Folders[0].Songs.Single();
            fixture.Fail["/api/v2/charts/" + chart.Id] = 500;
            SceneSwitcher.Instance.Play(new PlayRequest(song, "Oni", false));
            yield return WaitForScene(SceneSwitcher.SongLoadingScene, 10);
            var loading = Object.FindAnyObjectByType<SongLoadingScene>();
            yield return WaitUntil(() => loading.Error != null, 10);
            Assert.That(loading.Error, Is.EqualTo("HTTP_500"));
            yield return null;
            Assert.That(SceneSwitcher.Instance.Curtain.status.text, Is.EqualTo("HTTP_500"));
            yield return WaitForScene(SceneSwitcher.SongSelectScene, 15);
            Assert.That(fixture.Downloads, Is.Zero);
        }

        /// <summary>ESE lists ~3000 charts: the wheel binds pooled board views only while boards are on screen.</summary>
        [UnityTest]
        public IEnumerator LargeCatalogsShareAFewPooledBoards()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            for (int i = 0; i < 3000; i++)
                fixture.Charts.Add(new OnlineFixture.Chart { Title = "Bulk " + i, Tja = chart.Tja, Audio = chart.Audio, Categories = new[] { i % 2 == 0 ? "game" : "pop" } });
            TestData.UseServers(fixture);
            yield return TestData.Connect();
            Assert.That(OnlineManager.Instance.Songs.Count, Is.EqualTo(3001));
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, "Song select did not take input.");

            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.Manager.BoardCount, Is.EqualTo(4));
            yield return Focus(select, 1);
            select.Manager.Confirm();
            yield return Focus(select, 4);
            select.Manager.Confirm();
            // Step through the open folder, a board a frame: views are reused, not added per song.
            yield return Waits.Until(() => select.Manager.AcceptsInput(), "Song select takes no input.");
            for (int i = 0; i < 14; i++) { select.Manager.Right(); yield return null; }
            yield return AtRest(select);
            Assert.That(select.Manager.FocusedSong.ReadDisplayInfo().Title, Is.EqualTo("Bulk 21"));
            int views = select.wheel.GetComponentsInChildren<SongBoardView>(true).Length
                + select.wheel.GetComponentsInChildren<FolderBoardView>(true).Length;
            Assert.That(views, Is.LessThan(30), "Board views are pooled.");
            Assert.That(select.wheel.GetComponentsInChildren<SongBoardView>(false).Count(v => v.title.text == "Bulk 21"), Is.EqualTo(1));
            TestCapture.Capture("SongSelectLargeFolder.png");
        }

        /// <summary>Moves the wheel to the board at `index`, as that many ka do, and waits for it to come to rest there.</summary>
        static IEnumerator Focus(SongSelectScene select, int index)
        {
            yield return Waits.Until(() => select.Manager.AcceptsInput(), "Song select takes no input.");
            if (select.Manager.Focused != index) select.Manager.Navigate(index - select.Manager.Focused);
            Assert.That(select.Manager.Focused, Is.EqualTo(index));
            yield return AtRest(select);
        }

        /// <summary>The wheel has come to rest (SongSelectScene.IsSettled) and takes input: its boards are drawn where they stay.</summary>
        static IEnumerator AtRest(SongSelectScene select)
        {
            yield return Waits.Until(() => select.IsSettled && select.Manager.AcceptsInput(), "The song wheel did not come to rest.");
        }

        static IEnumerator WaitForScene(string scene, float seconds = 20)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Waiting for " + scene); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!condition())
            {
                yield return null;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
            }
        }
    }
}

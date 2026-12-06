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
    // The servers' songs in CourseSelect.Enso → download on the loading curtain → play → score upload, and
    // the startup on the Presented card, against the local fixture API standing in for a built-in
    // server.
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
                Audio = File.ReadAllBytes("Assets/OurTaiko/Audio/don.ogg"),
            };
            chart.Branching.Add("Oni");
            fixture.Charts.Add(chart);
        }

        // Unload the scene first: resetting the servers destroys the online songs it may still draw.
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("OnlineSongTearDown"));
            yield return SceneManager.UnloadSceneAsync(previous);
            fixture.Dispose();
            TestData.UseServers();
        }

        [UnityTest]
        public IEnumerator ASignedInAccountListsOnlineChartsThenDownloadsPlaysAndUploads()
        {
            fixture.AddAccountScore("don", chart, "Oni", 1002540, 1);
            fixture.AccountScores[0]["bad"] = 10;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect("don");
            var online = OnlineManager.Instance;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return new WaitForSecondsRealtime(.6f);

            // The server's folder follows Local; inside it the categories with songs are closed folders:
            // Game (1 song). Pop has none, and is no folder though the server lists it.
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.Manager.Items.Select(i => i.Kind), Is.EqualTo(new[]
                { SongSelectManager.ItemKind.Folder, SongSelectManager.ItemKind.Folder, SongSelectManager.ItemKind.Search, SongSelectManager.ItemKind.Back }),
                "Local, the server, search and the root もどる.");
            Assert.That(select.Manager.OpenFolder, Is.Null, "Folders start closed.");
            Assert.That(select.Manager.Focused, Is.Zero, "Local is focused.");
            Assert.That(select.Manager.Folders[0].Key, Is.EqualTo(SongSelectManager.LocalKey));
            Assert.That(select.Manager.Folders[1].Server, Is.Not.Null);
            Assert.That(online.Client.Categories.Select(c => c.Title), Is.EqualTo(new[] { "Game", "Pop" }));
            Assert.That(select.Manager.Folders.Skip(2).Select(f => f.Title), Is.EqualTo(new[] { "Game" }), "An empty category is no folder.");
            Assert.That(select.Manager.Folders[2].Genre, Is.EqualTo(3), "Category genre GAME uses the game-music board.");
            yield return Focus(select, 1);
            select.Manager.Confirm();
            Assert.That(select.Manager.Items.Select(i => i.Kind), Is.EqualTo(new[]
            {
                SongSelectManager.ItemKind.Folder, SongSelectManager.ItemKind.Back, SongSelectManager.ItemKind.Search,
                SongSelectManager.ItemKind.Folder,
            }), "The server opens on もどる, its own search and its category; its search stands in for the root one.");
            yield return Focus(select, 3);
            yield return new WaitForSecondsRealtime(0.8f);
            var folderView = select.wheel.GetComponentsInChildren<FolderBoardView>(false).Single(v => v.title.text == "Game");
            Assert.That(folderView.count.text, Does.StartWith(L10n.Format("Menu", "select.folderSongs", 1, "").TrimEnd()));
            Assert.That(folderView.charaLeft.enabled, Is.True, "The open folder board shows its characters.");
            TestCapture.Capture("SongSelectFolderClosed.png");

            // Opening: the folder board becomes もどる and the song follows it, focused on もどる; the
            // server's own もどる leaves the wheel while a category is open inside it.
            select.Manager.Confirm();
            Assert.That(select.Manager.OpenFolder, Is.Not.Null);
            Assert.That(select.Manager.Items.Select(i => i.Kind), Is.EqualTo(new[]
            {
                SongSelectManager.ItemKind.Folder, SongSelectManager.ItemKind.Search, SongSelectManager.ItemKind.Back,
                SongSelectManager.ItemKind.Song,
            }), "Local, the server's search, Game's もどる and song.");
            Assert.That(select.Manager.Focused, Is.EqualTo(2));
            var song = select.Manager.SongAt(3);
            Assert.That(online.IsOnline(song), Is.True);
            Assert.That(song.ReadDisplayInfo().Title, Is.EqualTo("Fixture Song"));
            Assert.That(song.chart, Is.Null, "Online songs list from metadata; the chart is downloaded to play.");
            yield return new WaitForSecondsRealtime(0.5f);
            select.Manager.Right();
            yield return new WaitForSecondsRealtime(0.8f);
            Assert.That(select.Manager.FocusedSong, Is.SameAs(song));
            var board = select.wheel.GetComponentsInChildren<SongBoardView>().Single(v => v.title.text == "Fixture Song");
            Assert.That(board.crown.enabled, Is.True, "A server clear with misses still shows a silver crown.");
            Assert.That(board.plates.Single(p => p.difficulty == Difficulty.Oni).branch.enabled, Is.True,
                "The server's branching flag marks the plate before the chart is downloaded.");
            Assert.That(board.crown.sprite, Is.SameAs(select.crownClear[(int)Difficulty.Oni]));
            TestCapture.Capture("SongSelectOnline.png");

            SceneSwitcher.Instance.LastDifficulty[0] = (int)Difficulty.Oni;
            select.Manager.Confirm();
            yield return WaitUntil(() => select.CourseFade >= 1, 5);
            Assert.That(select.Manager.Cursor.Selected, Is.EqualTo(Difficulty.Oni));
            yield return null;
            Assert.That(select.view.bestScore.DisplayedScore, Is.EqualTo(1002540), "Best score comes from the account's scores.");
            Assert.That(select.view.bestScore.group.alpha, Is.EqualTo(1));
            Assert.That(select.view.cards[(int)Difficulty.Oni].crown.sprite, Is.SameAs(select.smallCrowns[1]));
            Assert.That(ScoreStore.Shared.Get(song.name, Difficulty.Oni), Is.Null);
            select.Manager.Confirm();
            yield return WaitForScene(SceneSwitcher.GameScene, 30);

            // The verified copy plays: API title, downloaded audio.
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.Session.Chart.Title, Is.EqualTo("Fixture Song"));
            Assert.That(song.audioPath, Is.Not.Null.And.Not.Empty);
            Assert.That(play.music.AudioLength(), Is.GreaterThan(0));
            if (AudioEngine.Instance.Available) Assert.That(song.music, Is.Null, "Online audio must bypass Unity decoding.");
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
            Assert.That(select.Manager.KindAt(2), Is.EqualTo(SongSelectManager.ItemKind.Back));
            Assert.That(select.Manager.FocusedSong, Is.SameAs(song));
            Assert.That(select.Manager.Items.Where(item => item.Kind == SongSelectManager.ItemKind.Back).Select(item => item.Folder), Is.EqualTo(new[] { 2 }),
                "Returning from a song reopens its folder with only that folder's もどる: neither the server's nor Entry's.");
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
            yield return new WaitForSecondsRealtime(.3f);
            entry.Don();
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            Assert.That(SceneSwitcher.Instance.PracticeMode, Is.True);

            var select = Object.FindAnyObjectByType<SongSelectScene>();
            select.Manager.OpenFolderAt(1);
            select.Manager.OpenFolderAt(3);
            yield return Focus(select, 3);
            yield return new WaitForSecondsRealtime(.8f);
            var song = select.Manager.FocusedSong;
            Assert.That(OnlineManager.Instance.IsOnline(song), Is.True);
            SceneSwitcher.Instance.LastDifficulty[0] = (int)Difficulty.Oni;
            select.Manager.Confirm();
            yield return WaitUntil(() => select.CourseFade >= 1, 5);
            yield return null;
            Assert.That(select.view.bestScore.DisplayedScore, Is.EqualTo(1002540));
            Assert.That(select.view.bestScore.group.alpha, Is.EqualTo(1));
            Assert.That(select.view.cards[(int)Difficulty.Oni].crown.sprite, Is.SameAs(select.smallCrowns[1]));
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

        [UnityTest]
        public IEnumerator OnlineCrownsFollowClearStatusForBoardsAndCourseCards()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            fixture.AddAccountScore("don", chart, "Oni", 500000, 0);
            // The server's rank of the best: not the 白粋 the chart's line would give 500000.
            fixture.AccountScores[0]["scoreRank"] = (int)ScoreRank.SilverSui;
            TestData.UseServers(fixture);
            yield return TestData.Connect("don");
            var online = OnlineManager.Instance;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return new WaitForSecondsRealtime(.6f);
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            select.Manager.OpenFolderAt(1);
            select.Manager.OpenFolderAt(3);
            yield return Focus(select, 3);
            yield return new WaitForSecondsRealtime(.8f);
            var song = select.Manager.FocusedSong;
            var board = select.wheel.GetComponentsInChildren<SongBoardView>().Single(v => v.title.text == "Fixture Song");
            Assert.That(board.crown.enabled, Is.False, "ClearStatus 0 wins even when bad and ok are zero.");
            Assert.That(SongScores.Rank(song, Difficulty.Oni), Is.EqualTo(ScoreRank.SilverSui), "An online best's rank is its server's.");
            int good = 100;
            foreach (int status in new[] { 1, 2, 3, 0 })
            {
                // Contradictory counters ensure the explicit status, not inferred judgments, wins.
                // One more 良 each time: the server scores every play above the one before.
                Assert.That(online.Client.Submit(online.ChartOf(song), (int)Difficulty.Oni,
                    new OnlineScore { Good = ++good, Bad = 10, ClearStatus = status }), Is.True);
                var upload = online.Client.WaitForUploadsAsync();
                yield return WaitUntil(() => upload.IsCompleted, 10);
                upload.GetAwaiter().GetResult();
                yield return null;
                Assert.That(SongScores.Get(song, Difficulty.Oni).crown, Is.EqualTo((Crown)status));
                Assert.That(SongScores.Rank(song, Difficulty.Oni), Is.EqualTo(ScoreRank.Kiwami), "The rank the server gave the upload.");
                Assert.That(board.crown.enabled, Is.EqualTo(status != 0));
                if (status != 0)
                {
                    var art = status == 1 ? select.crownClear : status == 2 ? select.crownFullCombo : select.crownDonderful;
                    Assert.That(board.crown.sprite, Is.SameAs(art[(int)Difficulty.Oni]));
                }
                select.Manager.Confirm();
                yield return WaitUntil(() => select.CourseFade >= 1, 5);
                yield return null;
                Assert.That(select.view.cards[(int)Difficulty.Oni].crown.sprite, Is.SameAs(select.smallCrowns[status]));
                for (int i = 0; i < 7 && select.Manager.Cursor.Selected != Difficulty.Back; i++) select.Manager.Left();
                Assert.That(select.Manager.Cursor.Selected, Is.EqualTo(Difficulty.Back));
                select.Manager.Confirm();
                yield return new WaitForSecondsRealtime(.8f);
            }
        }

        // The built-in servers' song lists load on the Presented card before Entry, once, and
        // nobody is signed in: a player picks an account when they join. The password an older
        // version left in the settings signs in once at the account center and is erased, and its
        // account is saved on the device for that. Song select then lists the songs without asking
        // again.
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
                presented.cardSeconds = 1;
                presented.creditsSeconds = 1;
                yield return null;
                TestCapture.Capture("Presented.png");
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
                TestCapture.Capture("EntryAfterPresented.png");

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

        // The title card crossfades to the contributors read from Contributors.txt, and a click
        // does not cut either short.
        [UnityTest]
        public IEnumerator PresentedShowsTheContributorsAfterTheCardAndCannotBeSkipped()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            fixture.Name = "Built-in";
            TestData.UseServers(fixture);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.PresentedScene);
            var presented = Object.FindAnyObjectByType<PresentedScene>();
            presented.fadeSeconds = .2f;
            presented.cardSeconds = .6f;
            presented.creditsSeconds = 1.5f;
            var names = PresentedScene.ReadContributors(presented.contributors.text);
            Assert.That(names, Is.Not.Empty);
            Assert.That(presented.names.text, Is.EqualTo(string.Join("\n", names)));
            Assert.That(presented.gameObject.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<PointerRelay>(true)),
                Is.Empty, "Nothing on the card takes a click.");

            yield return new WaitForSecondsRealtime(.45f);
            Assert.That(presented.card.alpha, Is.EqualTo(1).Within(.01f));
            Assert.That(presented.credits.alpha, Is.Zero);

            yield return new WaitForSecondsRealtime(.6f);
            Assert.That(presented.card.alpha, Is.Zero);
            Assert.That(presented.credits.alpha, Is.EqualTo(1).Within(.01f));
            TestCapture.Capture("PresentedContributors.png");
            Assert.That(presented.HasLeft, Is.False, "The contributors stay for creditsSeconds.");
            yield return WaitForScene(SceneSwitcher.EntryScene, 5);
        }

        [UnityTest]
        public IEnumerator AGuestOpensOneCategoryAtATimeAndADownloadErrorReturnsToTheSongList()
        {
            // Pop has a song of its own, so it is a folder (an empty category is none).
            fixture.Charts.Add(new OnlineFixture.Chart { Title = "Pop Song", Tja = chart.Tja, Audio = chart.Audio, Categories = new[] { "pop" } });
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect();
            var online = OnlineManager.Instance;
            Assert.That(fixture.Requests, Is.EquivalentTo(new[] { "GET /api/v2/game/catalog" }), "A guest only reads the song list.");
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return new WaitForSecondsRealtime(.6f);

            // Only one category at a time: opening Pop closes Game; もどる closes Pop again. While a
            // category is open only its もどる shows; the server's returns when the category closes.
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            yield return Focus(select, 1);
            select.Manager.Confirm();
            Assert.That(select.Manager.Items.Where(item => item.Kind == SongSelectManager.ItemKind.Back).Select(item => item.Folder), Is.EqualTo(new[] { 1 }));
            yield return Focus(select, 3);
            select.Manager.Confirm();
            Assert.That(select.Manager.BoardCount, Is.EqualTo(5));
            Assert.That(select.Manager.Items.Where(item => item.Kind == SongSelectManager.ItemKind.Back).Select(item => item.Folder), Is.EqualTo(new[] { 2 }));
            yield return Focus(select, 4);
            Assert.That(select.Manager.KindAt(4), Is.EqualTo(SongSelectManager.ItemKind.Folder));
            select.Manager.Confirm();
            Assert.That(select.Manager.OpenFolder, Does.EndWith("/pop"));
            Assert.That(select.Manager.KindAt(2), Is.EqualTo(SongSelectManager.ItemKind.Folder), "Game closed again.");
            Assert.That(select.Manager.KindAt(3), Is.EqualTo(SongSelectManager.ItemKind.Back), "Pop holds its もどる and its song.");
            Assert.That(select.Manager.SongAt(4).ReadDisplayInfo().Title, Is.EqualTo("Pop Song"));
            Assert.That(select.Manager.Focused, Is.EqualTo(3));
            Assert.That(select.Manager.BoardCount, Is.EqualTo(5));
            Assert.That(select.Manager.Items.Where(item => item.Kind == SongSelectManager.ItemKind.Back).Select(item => item.Folder), Is.EqualTo(new[] { 3 }));
            yield return new WaitForSecondsRealtime(0.4f);
            select.Manager.Confirm();
            Assert.That(select.Manager.OpenFolder, Is.EqualTo(select.Manager.Folders[1].Key));
            Assert.That(select.Manager.KindAt(4), Is.EqualTo(SongSelectManager.ItemKind.Folder));
            Assert.That(select.Manager.Focused, Is.EqualTo(4), "Closing focuses the folder board.");
            Assert.That(select.Manager.BoardCount, Is.EqualTo(5));
            Assert.That(select.Manager.Items.Where(item => item.Kind == SongSelectManager.ItemKind.Back).Select(item => item.Folder), Is.EqualTo(new[] { 1 }), "The server's もどる is back.");
            // The server's もどる closes it too.
            yield return Focus(select, 1);
            select.Manager.Confirm();
            Assert.That(select.Manager.OpenFolder, Is.Null);
            Assert.That(select.Manager.Focused, Is.EqualTo(1));
            Assert.That(select.Manager.BoardCount, Is.EqualTo(4));
            Assert.That(select.Manager.Items.Single(item => item.Kind == SongSelectManager.ItemKind.Back).Folder, Is.EqualTo(-1),
                "Closing the folder restores exactly one Entry back board.");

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

        // A playlist is one more folder after the categories, in its own genre's colours; its cover
        // (WebP, as the server stores it) is downloaded once, verified, and fills the open board
        // inside its frame.
        [UnityTest]
        public IEnumerator PlaylistsFollowTheCategoriesWithTheirCover()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            // A 1600 x 1000 WebP checkerboard, the largest cover the server keeps.
            byte[] cover = System.IO.File.ReadAllBytes("Assets/OurTaiko/Tests/Fixtures/playlist-cover.webp");
            int coverRequests = 0;
            fixture.CustomRequest = context =>
            {
                if (context.Request.Url.AbsolutePath != "/files/playlist-cover") return false;
                System.Threading.Interlocked.Increment(ref coverRequests);
                context.Response.ContentLength64 = cover.Length;
                context.Response.OutputStream.Write(cover, 0, cover.Length);
                context.Response.Close();
                return true;
            };
            fixture.ChangeBootstrap = reply => reply["playlists"] = new JArray
            {
                new JObject { ["id"] = "mine", ["title"] = "Festival Set", ["genre"] = "VOCALOID", ["kind"] = "owned", ["owner"] = "DON",
                    ["chartIds"] = new JArray(chart.Id),
                    ["songListCoverPath"] = "files/playlist-cover", ["songListCoverSha256"] = OnlineFixture.Sha(cover), ["songListCoverSize"] = cover.Length },
                new JObject { ["id"] = "daily", ["title"] = "Daily Challenge", ["genre"] = "VARIETY", ["kind"] = "system", ["owner"] = "", ["chartIds"] = new JArray(chart.Id) },
            };
            TestData.UseServers(fixture);
            yield return TestData.Connect();
            var online = OnlineManager.Instance;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return new WaitForSecondsRealtime(.6f);

            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.Manager.Folders.Skip(2).Select(f => (f.Title, f.Genre, f.Songs.Length)),
                Is.EqualTo(new[] { ("Game", 3, 1), ("Festival Set", 8, 1), ("Daily Challenge", 6, 1) }), "The empty Pop is no folder.");
            Assert.That(select.Manager.BoardCount, Is.EqualTo(4));
            yield return Focus(select, 1);
            select.Manager.Confirm();
            Assert.That(select.Manager.BoardCount, Is.EqualTo(6), "Local, the server's もどる and search, a category and 2 playlists.");
            yield return WaitUntil(() => online.Folders[1].Cover != null, 10);
            // Decoded from WebP and scaled down to the kept size, proportions kept.
            Assert.That(online.Folders[1].Cover.rect.size, Is.EqualTo(new Vector2(OnlineManager.CoverSide, 320)));
            Assert.That(online.Folders[1].Cover.texture.isReadable, Is.False);
            Assert.That(online.Folders[2].Cover, Is.Null);
            yield return Focus(select, 4);
            yield return new WaitForSecondsRealtime(0.8f);
            var board = select.wheel.GetComponentsInChildren<FolderBoardView>(false).Single(v => v.title.text == "Festival Set");
            Assert.That(board.coverMask.gameObject.activeSelf, Is.True);
            Assert.That(board.cover.sprite, Is.SameAs(online.Folders[1].Cover));
            // Cropped to cover the board: no narrower or shorter than its mask, proportions kept.
            Vector2 area = board.coverMask.rectTransform.sizeDelta, drawn = board.cover.rectTransform.sizeDelta;
            Assert.That(area, Is.EqualTo(board.panelOpen.rectTransform.sizeDelta - board.coverInset));
            Assert.That(drawn.x, Is.GreaterThanOrEqualTo(area.x - 0.01f));
            Assert.That(drawn.y, Is.GreaterThanOrEqualTo(area.y - 0.01f));
            Assert.That(drawn.x / drawn.y, Is.EqualTo(1.6f).Within(0.001f));
            Assert.That(board.count.text, Does.StartWith(L10n.Format("Menu", "select.folderSongs", 1, "").TrimEnd()));
            TestCapture.Capture("SongSelectPlaylistCover.png");
            // Other folders show no picture, and a closed one hides it.
            yield return Focus(select, 5);
            yield return new WaitForSecondsRealtime(0.8f);
            Assert.That(select.wheel.GetComponentsInChildren<FolderBoardView>(false).Count(v => v.coverMask.gameObject.activeSelf), Is.Zero);
            TestCapture.Capture("SongSelectPlaylistSystem.png");

            // The playlist opens like a category, and the cached picture is not fetched again.
            yield return Focus(select, 4);
            select.Manager.Confirm();
            Assert.That(select.Manager.OpenFolder, Is.EqualTo(online.Folders[1].Key));
            Assert.That(select.Manager.SongAt(4).ReadDisplayInfo().Title, Is.EqualTo("Fixture Song"));
            online.RefreshSongs();
            Assert.That(online.Folders[1].Cover, Is.Not.Null, "A decoded picture is reused at once.");
            Assert.That(coverRequests, Is.EqualTo(1));
        }

        // ESE lists ~3000 charts: the wheel binds pooled board views only while boards are on screen.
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
            yield return new WaitForSecondsRealtime(.6f);

            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.Manager.BoardCount, Is.EqualTo(4));
            yield return Focus(select, 1);
            select.Manager.Confirm();
            yield return Focus(select, 4);
            select.Manager.Confirm();
            // Pop holds the 1500 odd charts: もどる and ランダム (it holds songs only), then the two again
            // after every seven songs (OpenTaiko's もどる).
            // Before it: Local, the server's search and Game (its もどる hidden while Pop is open); no
            // root search after, the server's own standing in for it.
            Assert.That(select.Manager.BoardCount, Is.EqualTo(3 + 1500 + 2 * 215));
            Assert.That(select.Manager.KindAt(3), Is.EqualTo(SongSelectManager.ItemKind.Back));
            Assert.That(select.Manager.KindAt(4), Is.EqualTo(SongSelectManager.ItemKind.Random));
            Assert.That(select.Manager.SongAt(5).ReadDisplayInfo().Title, Is.EqualTo("Bulk 1"));
            Assert.That(select.Manager.KindAt(12), Is.EqualTo(SongSelectManager.ItemKind.Back));
            Assert.That(select.Manager.KindAt(13), Is.EqualTo(SongSelectManager.ItemKind.Random));
            Assert.That(select.Manager.SongAt(14).ReadDisplayInfo().Title, Is.EqualTo("Bulk 15"));
            Assert.That(select.Manager.SongAt(17).ReadDisplayInfo().Title, Is.EqualTo("Bulk 21"));
            float started = Time.realtimeSinceStartup;
            int frames = 0;
            while (Time.realtimeSinceStartup - started < 1) { frames++; yield return null; }
            Debug.Log($"SongSelect with a 1500-song folder open: {frames} frames in 1 s");
            // Step through the open folder: views are reused, not added per song.
            for (int i = 0; i < 14; i++) { select.Manager.Right(); yield return new WaitForSecondsRealtime(0.2f); }
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(select.Manager.FocusedSong.ReadDisplayInfo().Title, Is.EqualTo("Bulk 21"));
            int views = select.wheel.GetComponentsInChildren<SongBoardView>(true).Length
                + select.wheel.GetComponentsInChildren<FolderBoardView>(true).Length;
            Assert.That(views, Is.LessThan(30), "Board views are pooled.");
            Assert.That(select.wheel.GetComponentsInChildren<SongBoardView>(false).Count(v => v.title.text == "Bulk 21"), Is.EqualTo(1));
            TestCapture.Capture("SongSelectLargeFolder.png");
        }

        [UnityTest]
        public IEnumerator WithoutServersSongSelectListsLocalSearchAndTheRootBack()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.Manager.BoardCount, Is.EqualTo(3), "The Local folder, the search folder and the root もどる.");
            Assert.That(select.Manager.Focused, Is.Zero, "Local is focused, not もどる.");
            // The wheel wraps: one step back from Local is the root もどる, which leaves for Entry.
            yield return new WaitForSecondsRealtime(0.3f);
            select.Manager.Left();
            Assert.That(select.Manager.KindAt(select.Manager.Focused), Is.EqualTo(SongSelectManager.ItemKind.Back));
            Assert.That(select.Manager.FocusedSong, Is.Null);
            yield return new WaitForSecondsRealtime(0.8f);
            TestCapture.Capture("SongSelectRootBack.png");
            select.Manager.Confirm();
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

        // Steps the wheel with ka until the board at `index` is focused.
        static IEnumerator Focus(SongSelectScene select, int index)
        {
            for (int guard = 0; select.Manager.Focused != index && guard < 20; guard++)
            {
                if (index > select.Manager.Focused) select.Manager.Right(); else select.Manager.Left();
                yield return new WaitForSecondsRealtime(0.25f);
            }
            Assert.That(select.Manager.Focused, Is.EqualTo(index));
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

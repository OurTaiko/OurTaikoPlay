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
    /// The result screen's "how was this chart?" prompt (ChartRatingPrompt, ResultScene.Rating.cs)
    /// against the fixture server: when it is asked, its three answers and the vote each one sends,
    /// and the playlists offered after an upvote (ChartPlaylistPrompt).
    /// ゴーストバトル's and マルチ演奏's results ask it in their own flow tests.
    /// </summary>
    public sealed class ChartRatingFlowTests
    {
        OnlineFixture fixture;
        OnlineFixture.Chart chart;

        [SetUp]
        public void SetUp()
        {
            fixture = new OnlineFixture { Votes = true };
            chart = new OnlineFixture.Chart
            {
                Title = "Rated Song", Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja("Oni", 1, 240)),
                Audio = File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/don.ogg"),
            };
            fixture.Charts.Add(chart);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("ChartRatingTearDown"));
            yield return SceneManager.UnloadSceneAsync(previous);
            fixture.Dispose();
            TestData.UseServers();
        }

        /// <summary>Don presses until the result is left or asks its question. True when it asked.</summary>
        public static IEnumerator Leave(ResultScene result, float seconds = 20)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!result.IsLeaving && !(result.Rating?.IsOpen ?? false))
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "The result neither left nor asked.");
                if (result.RatingKnown) result.Don();
                yield return null;
            }
        }

        /// <summary>Opens the result screen on a finished play of the song, with a second seat's result if given.</summary>
        IEnumerator Result(SongDefinition song, bool autoPlay = false, PlayResult second = null)
        {
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked);
            SceneSwitcher.Instance.ShowResult(song, new SeatResult(new PlayResult
            {
                Title = "Rated Song", Course = "Oni", Difficulty = Difficulty.Oni, Level = 8, Score = 876540, Good = 3, Ok = 1, MaxCombo = 4,
                GaugePoints = 9000, AutoPlay = autoPlay,
            }, null), new SeatResult(second, null));
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.ResultScene && !SceneSwitcher.Instance.IsSwitching);
            yield return null;
        }

        static ResultScene Scene => Object.FindAnyObjectByType<ResultScene>();
        string Vote => "don/" + chart.Id;

        [UnityTest]
        public IEnumerator LeavingAResultAsksOnceAndSendsTheAnswer()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect("don");
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var online = OnlineManager.Instance;
            var song = online.Songs.Single(s => online.ChartOf(s).Id == chart.Id);

            // The first leave asks: liked it, not now (focused), did not like it, and round the ends.
            yield return Result(song);
            var result = Scene;
            yield return Leave(result);
            Assert.That(result.IsLeaving, Is.False);
            var prompt = result.Rating;
            Assert.That(prompt.Focused, Is.EqualTo(ChartRatingPrompt.Skip), "The focus starts on not now.");
            result.Don(); result.ChangePage(1);
            Assert.That(prompt.IsOpen && !result.IsLeaving, Is.True, "The screen under the prompt takes nothing.");
            prompt.Move(1);
            Assert.That(prompt.Focused, Is.EqualTo(ChartRatingPrompt.Bad));
            prompt.Move(1);
            Assert.That(prompt.Focused, Is.EqualTo(ChartRatingPrompt.Good));
            prompt.Press();
            Assert.That(prompt.IsOpen, Is.False);
            Assert.That(result.IsLeaving, Is.True, "An answer leaves the result.");
            yield return Waits.Until(() => fixture.ChartVotes.TryGetValue(Vote, out int value) && value == 1, "The vote did not arrive.");
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.ResultScene && !SceneSwitcher.Instance.IsSwitching);

            // A chart the player has voted on is not asked about again.
            yield return Result(song);
            yield return Leave(Scene);
            Assert.That(Scene.Rating, Is.Null);
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.ResultScene && !SceneSwitcher.Instance.IsSwitching);

            // Not now sends nothing, and the next play asks again; did not like it is the down vote.
            fixture.ChartVotes.Clear();
            int puts = fixture.Requests.Count(r => r.StartsWith("PUT "));
            yield return Result(song);
            yield return Leave(Scene);
            Scene.Rating.Choose(ChartRatingPrompt.Skip);
            Assert.That(Scene.IsLeaving, Is.True);
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.ResultScene && !SceneSwitcher.Instance.IsSwitching);
            Assert.That(fixture.Requests.Count(r => r.StartsWith("PUT ")), Is.EqualTo(puts));
            yield return Result(song);
            yield return Leave(Scene);
            Scene.Rating.Choose(ChartRatingPrompt.Bad);
            yield return Waits.Until(() => fixture.ChartVotes.TryGetValue(Vote, out int value) && value == -1, "The down vote did not arrive.");
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.ResultScene && !SceneSwitcher.Instance.IsSwitching);

            // Not asked: auto play, two players at one screen, a server without the call.
            fixture.ChartVotes.Clear();
            yield return Result(song, autoPlay: true);
            yield return Leave(Scene);
            Assert.That(Scene.Rating, Is.Null, "Auto play.");
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.ResultScene && !SceneSwitcher.Instance.IsSwitching);
            fixture.Votes = false;
            yield return Result(song);
            yield return Leave(Scene);
            Assert.That(Scene.Rating, Is.Null, "A server without votes.");
        }

        [UnityTest]
        public IEnumerator AnUpvoteOffersThePlayersPlaylists()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            fixture.MaxPlaylistItems = 3;
            fixture.OwnPlaylists = new JArray
            {
                OnlineFixture.OwnPlaylist("empty", "お気に入り"), OnlineFixture.OwnPlaylist("has", "已经有这张谱的歌单", chart.Id),
                OnlineFixture.OwnPlaylist("full", "Full of songs", "a", "b", "c"), OnlineFixture.OwnPlaylist("broken", "A playlist with a long name that has to be squeezed into its plate"),
                OnlineFixture.OwnPlaylist("last", "Last", "a"),
            };
            TestData.UseServers(fixture);
            yield return TestData.Connect("don");
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var online = OnlineManager.Instance;
            var song = online.Songs.Single(s => online.ChartOf(s).Id == chart.Id);
            int Puts() => fixture.Requests.Count(r => r.StartsWith("PUT ") && r.Contains("/playlists/"));

            yield return Result(song);
            var result = Scene;
            yield return Leave(result);
            yield return Waits.Until(() => result.PlaylistsKnown);
            result.Rating.Choose(ChartRatingPrompt.Good);
            var prompt = result.Playlists;
            Assert.That(prompt.IsOpen && !result.IsLeaving && !result.IsSettled, Is.True, "An upvote offers the playlists before the result is left.");
            Assert.That(prompt.Focused, Is.EqualTo(ChartPlaylistPrompt.Done), "The focus starts on the way on.");
            Assert.That(prompt.AllText, Does.Contain("お気に入り").And.Not.Contains("Last"), "Four at a time.");
            yield return null;
            TestCapture.Capture("ChartPlaylists.png");

            // One that has the chart and one that is full take nothing.
            prompt.Move(2);
            Assert.That(prompt.Focused, Is.EqualTo("playlist:has"));
            prompt.Press();
            prompt.Move(1);
            Assert.That(prompt.Focused, Is.EqualTo("playlist:full"));
            prompt.Press();
            // An addition that fails says so and can be tried again.
            fixture.Fail["/api/v2/game/playlists/broken/items/" + chart.Id] = 500;
            prompt.Move(1);
            prompt.Press();
            yield return Waits.Until(() => prompt.AllText.Contains(L10n.Get("Result", "playlist.failed")), "The failure did not show.");
            Assert.That(prompt.Focused, Is.EqualTo("playlist:broken"));
            // The list follows the focus, round the end.
            prompt.Move(1);
            Assert.That(prompt.Focused, Is.EqualTo("playlist:last"));
            Assert.That(prompt.AllText, Does.Contain("Last").And.Not.Contains("お気に入り"));
            prompt.Move(2);
            Assert.That(prompt.Focused, Is.EqualTo("playlist:empty"));

            // Added: the plate says so, the focus goes to the way on, and song select has the folder.
            Assert.That(online.Folders.Any(f => f.Title == "お気に入り"), Is.False);
            fixture.AccountPlaylists = new JArray
            {
                new JObject { ["id"] = "empty", ["title"] = "お気に入り", ["genre"] = "VARIETY", ["kind"] = "owned", ["owner"] = "don", ["chartIds"] = new JArray(chart.Id) },
            };
            prompt.Press();
            yield return Waits.Until(() => prompt.Focused == ChartPlaylistPrompt.Done, "The chart was not added.");
            Assert.That(fixture.OwnPlaylists[0]["chartIds"].Select(id => (string)id), Is.EqualTo(new[] { chart.Id }));
            Assert.That(prompt.AllText, Does.Contain(L10n.Get("Result", "playlist.done")));
            yield return Waits.Until(() => online.Folders.Any(f => f.Title == "お気に入り" && f.Songs.Contains(song)), "Song select has no folder of the playlist.");
            yield return null;
            TestCapture.Capture("ChartPlaylistsAdded.png");
            Assert.That(Puts(), Is.EqualTo(2), "Only the failed and the made addition were sent.");

            Assert.That(result.IsLeaving, Is.False);
            prompt.Press();
            Assert.That(!prompt.IsOpen && result.IsLeaving, Is.True, "The way on leaves the result.");
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.ResultScene && !SceneSwitcher.Instance.IsSwitching);

            // Not asked: another answer than the upvote, and a player without playlists.
            fixture.ChartVotes.Clear();
            yield return Result(song);
            yield return Leave(Scene);
            yield return Waits.Until(() => Scene.PlaylistsKnown);
            Scene.Rating.Choose(ChartRatingPrompt.Bad);
            Assert.That(Scene.Playlists == null && Scene.IsLeaving, Is.True);
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.ResultScene && !SceneSwitcher.Instance.IsSwitching);
            yield return Waits.Until(() => fixture.ChartVotes.ContainsKey(Vote), "The vote did not arrive.");
            fixture.ChartVotes.Clear();
            fixture.OwnPlaylists = new JArray();
            yield return Result(song);
            yield return Leave(Scene);
            yield return Waits.Until(() => Scene.PlaylistsKnown);
            Scene.Rating.Choose(ChartRatingPrompt.Good);
            Assert.That(Scene.Playlists == null && Scene.IsLeaving, Is.True);
        }
    }
}

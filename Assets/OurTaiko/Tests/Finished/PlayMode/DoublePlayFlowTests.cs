using System.Collections;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Two-player play (issue #5): Play.Double drives one lane per seat, each reading its own
    /// block of the course and its own drum with its own once-per-frame input lock.
    /// </summary>
    public sealed class DoublePlayFlowTests
    {
        Keyboard keyboard;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;
        PlayOptions originalFirst, originalSecond;
        double clock;
        /// <summary>The test's own song, destroyed with its chart however the test ends.</summary>
        SongDefinition song;

        [SetUp]
        public void SetUp()
        {
            var settings = InputSystem.settings;
            originalBackground = settings.backgroundBehavior;
            originalEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("DoublePlayKeyboard");
            keyboard.MakeCurrent();
            clock = InputState.currentTime;
            originalFirst = PlayOptions.Shared; originalSecond = PlayOptions.Second;
            PlayOptions.Shared = new PlayOptions(); PlayOptions.Second = new PlayOptions();
        }

        [TearDown]
        public void TearDown()
        {
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = originalBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
            PlayOptions.Shared = originalFirst; PlayOptions.Second = originalSecond;
            if (SceneSwitcher.Instance != null)
            {
                SceneSwitcher.Instance.SetSeats(Side.P1);
                Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
            if (song != null) { Object.Destroy(song.chart); Object.Destroy(song); song = null; }
        }

        void Press(params Key[] order)
        {
            for (int i = 1; i <= order.Length; i++)
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(order.Take(i).ToArray()), clock += 0.001);
        }
        void ReleaseAll() => InputSystem.QueueStateEvent(keyboard, new KeyboardState(), clock += 0.001);

        static IEnumerator PlayBoth(SongDefinition song, bool auto1P = false)
        {
            // A switcher an earlier test left may be in practice.
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, "Entry never took input.");
            SceneSwitcher.Instance.SetSeats(Side.P1, Side.P2);
            yield return TestPlay.Open(song, new SeatPlay("Oni", auto1P), new SeatPlay("Oni", false));
            float deadline = Time.realtimeSinceStartup + 20;
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.DoublePlayScene)
            {
                yield return null;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Still in " + SceneManager.GetActiveScene().name);
            }
        }

        [UnityTest]
        public IEnumerator EachSeatJudgesItsOwnDrumAndItsOwnBlock()
        {
            // 1P's block is one drumroll 0–4 s; 2P's block adds a don after it, so the seats read different blocks.
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Two Players\nBPM:120\nCOURSE:Oni\nLEVEL:1\n"
                + "#START P1\n5,\n0,\n8,\n#END\n#START P2\n5,\n0,\n8,\n1,\n#END");
            yield return PlayBoth(song);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.secondLane, Is.Not.Null);
            Assert.That(play.Lanes.Count, Is.EqualTo(2));
            var first = play.Lanes[0].Session; var second = play.Lanes[1].Session;
            Assert.That(first.Chart.Notes.Count(n => n.Kind == NoteKind.Don), Is.Zero, "1P reads the P1 block.");
            Assert.That(second.Chart.Notes.Count(n => n.Kind == NoteKind.Don), Is.EqualTo(1), "2P reads the P2 block.");
            Assert.That((SceneSwitcher.Instance.Request.Seats[0].Side, SceneSwitcher.Instance.Request.Seats[1].Side), Is.EqualTo(("p1", "p2")), "decided before the play");

            float deadline = Time.realtimeSinceStartup + 10;
            while (play.SongTime < 0.5)
            {
                if (play.IsPaused) play.TogglePause();
                yield return null;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
            }
            TestCapture.Capture("DoublePlay.png");

            // Both drums in one frame: each seat judges its own earliest press.
            Press(Key.D, Key.F, Key.Z, Key.X, Key.J, Key.C);
            yield return null;
            Assert.That(InputManager.P1.PressesThisFrame.Select(p => p.Key), Is.EqualTo(new[] { InputKey.LeftKa, InputKey.LeftDon, InputKey.RightDon }));
            Assert.That(InputManager.P2.PressesThisFrame.Select(p => p.Key), Is.EqualTo(new[] { InputKey.LeftKa, InputKey.LeftDon, InputKey.RightDon }),
                "2P's presses are named as drum faces.");
            Assert.That(first.Rolls, Is.EqualTo(1));
            Assert.That(second.Rolls, Is.EqualTo(1), "1P's lock does not take 2P's press.");

            // Only 2P strikes: 1P's lane does not move.
            ReleaseAll(); yield return null;
            Press(Key.V); yield return null;
            Assert.That(first.Rolls, Is.EqualTo(1));
            Assert.That(second.Rolls, Is.EqualTo(2));
            Assert.That(play.Lanes[1].Record.Inputs.Count, Is.EqualTo(2));
            Assert.That(play.Lanes[0].Record.Inputs.Count, Is.EqualTo(1));
            ReleaseAll(); yield return null;
        }

        [UnityTest]
        public IEnumerator BothResultsReachTheResultScene()
        {
            // A one-measure chart at 240 BPM ends a second after its last note (no audio).
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.name = "Two Players End " + System.Guid.NewGuid();
            song.chart = new TextAsset("TITLE:Two Players End\nBPM:240\nCOURSE:Oni\nLEVEL:1\n#START\n1,\n#END");
            var scores = ScoreStore.Shared;
            ScoreStore.Shared = new ScoreStore(System.IO.Path.Combine(Application.temporaryCachePath, "two-players-" + System.Guid.NewGuid() + ".sqlite3"));
            try
            {
                yield return PlayBoth(song, auto1P: true);
                float deadline = Time.realtimeSinceStartup + 30;
                while (SceneManager.GetActiveScene().name != SceneSwitcher.ResultScene)
                {
                    var play = Object.FindAnyObjectByType<PlayScene>();
                    if (play != null && play.IsPaused) play.TogglePause();
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                }
                Assert.That(SceneSwitcher.Instance.ResultOf(0), Is.Not.Null);
                Assert.That(SceneSwitcher.Instance.ResultOf(1), Is.Not.Null);
                Assert.That(SceneSwitcher.Instance.ResultOf(0).Good, Is.EqualTo(1), "1P played automatically.");
                Assert.That(SceneSwitcher.Instance.ResultOf(1).Bad, Is.EqualTo(1), "2P did not hit the don.");
                Assert.That((SceneSwitcher.Instance.ResultOf(0).Side, SceneSwitcher.Instance.ResultOf(1).Side), Is.EqualTo(("single", "single")),
                    "each result keeps the side its seat played");

                // result_2p: both boards show, and reveal and skip together.
                var result = Object.FindAnyObjectByType<ResultScene>();
                Assert.That(result.Boards.Count, Is.EqualTo(2));
                Assert.That(result.view.secondBoard.gameObject.activeSelf, Is.True);
                // Local charts keep every seat's score; 1P played automatically and is not saved.
                Assert.That(ScoreStore.Shared.Get(song.ScoreKey, Difficulty.Oni)?.bad, Is.EqualTo(1));
                deadline = Time.realtimeSinceStartup + 10;
                while (!result.Sequence.FadeInFinished) { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
                result.Don();
                Assert.That(result.Boards.All(b => b.Sequence.RevealEndMs > 0), Is.True, "One don skips both boards.");
                yield return new WaitForSecondsRealtime(0.5f);
                TestCapture.Capture("ResultTwoPlayers.png");
            }
            finally { ScoreStore.Shared = scores; }
        }

        /// <summary>
        /// The two scores of one play go up as one (ScoreMatch) when both are kept and each seat has an
        /// account: 1P's as seat 1, 2P's as seat 2, a new id every play. Any other play names none.
        /// </summary>
        [UnityTest]
        public IEnumerator TwoSignedInPlayersScoresGoUpAsOnePlay()
        {
            var fixture = new OnlineFixture();
            fixture.Users["ka"] = "katsu";
            var chart = new OnlineFixture.Chart { Tja = System.Text.Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja()), Audio = new byte[] { 1, 2, 3 } };
            fixture.Charts.Add(chart);
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                TestData.UseServers(fixture);
                yield return TestData.Connect("don");
                var online = OnlineManager.Instance;
                var signIn = online.SignInAsync(1, "ka", "katsu");
                yield return Waits.Until(() => signIn.IsCompleted, "2P never signed in.");
                signIn.GetAwaiter().GetResult();
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                var switcher = SceneSwitcher.Instance;
                switcher.SetSeats(Side.P1, Side.P2);
                var played = online.Songs.Single();

                // One play's results shown, and the scores that went up for it by account.
                var sent = new System.Collections.Generic.Dictionary<string, Newtonsoft.Json.Linq.JObject>();
                IEnumerator Finish(int uploads, PlayResult one, PlayResult two)
                {
                    sent.Clear();
                    yield return Waits.Until(() => !switcher.IsInputBlocked, "The scene kept its input blocked.");
                    var last = Object.FindAnyObjectByType<ResultScene>();
                    switcher.ShowResult(played, new SeatResult(one, new PlayRecord()), new SeatResult(two, new PlayRecord()));
                    yield return Waits.Until(() => { var now = Object.FindAnyObjectByType<ResultScene>(); return now != null && now != last && !switcher.IsSwitching; }, "The result never came.");
                    yield return Waits.Until(() => fixture.AcceptedScores.Count >= uploads && !online.Client.IsUploading, "The scores did not go up.");
                    Assert.That(fixture.AcceptedScores.Count, Is.EqualTo(uploads));
                    while (fixture.AcceptedScores.TryDequeue(out var body) && fixture.AcceptedUsers.TryDequeue(out string user)) sent.Add(user, body);
                }
                PlayResult Result(bool auto = false, bool customJudge = false) =>
                    new PlayResult { ChartKey = played.ScoreKey, Good = 3, Ok = 1, MaxCombo = 4, AutoPlay = auto, CustomJudge = customJudge };

                yield return Finish(2, Result(), Result());
                string id = (string)sent["don"]["match"]["id"];
                Assert.That(id, Does.Match("^[0-9a-f]{32}$"));
                Assert.That((string)sent["ka"]["match"]["id"], Is.EqualTo(id));
                Assert.That(((int)sent["don"]["match"]["seat"], (int)sent["ka"]["match"]["seat"]), Is.EqualTo((1, 2)));

                yield return Finish(2, Result(), Result());
                Assert.That((string)sent["don"]["match"]["id"], Is.Not.EqualTo(id).And.EqualTo((string)sent["ka"]["match"]["id"]), "Played again is another play.");

                yield return Finish(1, Result(auto: true), Result());
                Assert.That(sent["ka"].ContainsKey("match"), Is.False, "オート's score is not kept.");
                yield return Finish(1, Result(), Result(customJudge: true));
                Assert.That(sent["don"].ContainsKey("match"), Is.False, "Nor is one at the player's own judge windows.");

                online.Client.SignOut(online.Client.Endpoints.Single(), 1);
                yield return Finish(1, Result(), Result());
                Assert.That(sent["don"].ContainsKey("match"), Is.False, "A guest's score does not go up.");
            }
            finally
            {
                TestData.UseServers();
                fixture.Dispose();
            }
        }
    }
}

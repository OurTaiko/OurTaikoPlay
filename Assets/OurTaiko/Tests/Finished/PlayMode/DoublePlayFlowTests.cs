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

        /// <summary>A rect's box in screen-space world coordinates.</summary>
        static Rect Corners(Transform target)
        {
            var corners = new Vector3[4];
            ((RectTransform)target).GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }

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
            Assert.That(play.stage.dancers, Is.Null, "Two players have no dancers.");
            // The play option badges sit where 1P's do on its own lane, flipped inside the mirrored score cover.
            Assert.That(play.secondLane.modifierBadges.flipped && !play.firstLane.modifierBadges.flipped, Is.True);
            Assert.That(Corners(play.secondLane.modifierBadges.transform).center.y - Corners(play.secondLane.transform).yMax,
                Is.EqualTo(Corners(play.firstLane.modifierBadges.transform).center.y - Corners(play.firstLane.noteLayer.parent.parent).yMax).Within(0.01f));
            // SoulGaugeView places the gold zone every frame: 2P's mirrored gauge keeps its own heights.
            var gauge2P = play.secondLane.soulGauge;
            Assert.That(gauge2P.goldTopY, Is.Not.EqualTo(play.firstLane.soulGauge.goldTopY));
            Assert.That(gauge2P.goldTopY, Is.EqualTo(((RectTransform)gauge2P.transform.Find("GoldTop")).anchoredPosition.y));
            // 2P's timing feedback and judge counter mirror 1P's across the line between the lanes.
            float split = (Corners(play.firstLane.noteLayer.parent.parent).yMin + Corners(play.secondLane.transform).yMax) / 2;
            // So does the play ScoreRank, which would otherwise cover 2P's nameplate.
            foreach (var (one, two) in new[] { ((Component)play.firstLane.timingFeedback, (Component)play.secondLane.timingFeedback), (play.firstLane.judgeCounter, play.secondLane.judgeCounter),
                (play.firstLane.scoreCounter.scoreRank.transform.Find("ScoreRank"), play.secondLane.scoreCounter.scoreRank.transform.Find("ScoreRank")) })
            {
                Assert.That(two, Is.Not.Null);
                var a = Corners(one.transform); var b = Corners(two.transform);
                Assert.That(b.center.y, Is.EqualTo(2 * split - a.center.y).Within(0.5f), two.name + " mirrors " + one.name);
                Assert.That(b.center.x, Is.EqualTo(a.center.x).Within(0.5f));
            }
            // 2P's score additions rise below its lane: the row's digit line mirrors 1P's (DigitTop - 58.5 below the row's top).
            float below = ScoreCounterLayout.DigitTop - 58.5f + ScoreCounterLayout.DigitHeight / 2;
            float scale = Corners(play.firstLane.noteLayer.parent.parent).height / 264;
            float line1 = Corners(play.firstLane.scoreCounter.additionTemplate.transform).yMax - below * scale;
            float line2 = Corners(play.secondLane.scoreCounter.additionTemplate.transform).yMax - below * scale;
            Assert.That(line2, Is.EqualTo(2 * split - line1).Within(0.5f));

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
            Assert.That(play.Lanes[0].Views.drumFlashes.Select(f => f.enabled), Is.EqualTo(new[] { false, false, true, false }));
            Assert.That(play.Lanes[1].Views.drumFlashes.Select(f => f.enabled), Is.EqualTo(new[] { false, false, true, false }));

            // Only 2P strikes: 1P's lane does not move.
            ReleaseAll(); yield return null;
            Press(Key.V); yield return null;
            Assert.That(first.Rolls, Is.EqualTo(1));
            Assert.That(second.Rolls, Is.EqualTo(2));
            Assert.That(play.Lanes[1].Record.Inputs.Count, Is.EqualTo(2));
            Assert.That(play.Lanes[0].Record.Inputs.Count, Is.EqualTo(1));
            Assert.That(play.secondLane.judgeCounter.gameObject.activeInHierarchy, Is.True);
            ReleaseAll(); yield return null;
        }

        /// <summary>
        /// Both seats' soul gauges are one design: the seat picks the colour (red or teal art) and the
        /// clear cell (30, 35, 40 on 60, 70, 80 %) moves the step up to the gold cells, its long dividers
        /// and the クリア label. Only 段位 draws a border.
        /// </summary>
        [UnityTest]
        public IEnumerator EachSeatsGaugeTakesItsColourAndEachDifficultyItsStep()
        {
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Gauges\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n0,\n0,\n#END");
            yield return PlayBoth(song);
            var play = Object.FindAnyObjectByType<PlayScene>();
            if (!play.IsPaused) play.TogglePause();
            var gauges = new[] { play.firstLane.soulGauge, play.secondLane.soulGauge };
            for (int seat = 0; seat < 2; seat++)
            {
                Assert.That(gauges[seat].empty.Current.sprite.name, Is.EqualTo(seat == 0 ? "1p_unfilled" : "2p_unfilled"));
                Assert.That(gauges[seat].red.sprite.name, Is.EqualTo(seat == 0 ? "1p_bar" : "2p_bar"));
                Assert.That(gauges[seat].border.enabled, Is.False);
                Assert.That(gauges[seat].ticks.color.a, Is.EqualTo(0.68f).Within(0.001f), "The same dividers as 段位's.");
            }
            foreach (var (threshold, clearCell, labelX) in new[] { (0.6, 30, 1350f), (0.7, 35, 1455f), (0.8, 40, 1560f) })
            {
                for (int seat = 0; seat < 2; seat++)
                {
                    var gauge = gauges[seat];
                    gauge.Initialize(threshold, seat);
                    var art = gauge.empty.Current;
                    Assert.That(art.FullWidth, Is.EqualTo(1200), "The art spans the gauge.");
                    // The step's left edge: 21 px a cell, 15 px before the clear cell's right edge.
                    Assert.That(art.stretches[0].column + art.stretches[0].width, Is.EqualTo(21 * clearCell - 15));
                    Assert.That(art.stretches[2].width, Is.EqualTo(136), "The 魂 block does not move.");
                    Assert.That(gauge.ticks.LongFrom, Is.EqualTo(clearCell));
                    Assert.That(gauge.clearLabel.rectTransform.anchoredPosition.x, Is.EqualTo(labelX));
                    Assert.That(gauge.rainbowSampler.clip.name, Does.EndWith(threshold < 0.7 ? "Easy" : threshold < 0.8 ? "Normal" : "Hard"));
                    gauge.SetPoints(seat == 0 ? 9000 : 5000, -1e6);
                }
                yield return null;
                TestCapture.Capture($"DoublePlayGauge{clearCell}.png");
            }
        }

        /// <summary>
        /// 手つなぎ (OpenTaiko's A and B): partner notes at the same time on both lanes hold hands, 1P's
        /// arms hanging down toward 2P's lane and 2P's reaching up; a plain big don stays as it is.
        /// </summary>
        [UnityTest]
        public IEnumerator PartnerNotesHoldHandsAcrossTheLanes()
        {
            // At 120 BPM: A at 2 s, B at 2.5 s, a plain 3 at 3 s, on both seats' one block.
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Hand in Hand\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n0,\nA0B03000,\n#END");
            yield return PlayBoth(song);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.Lanes[0].Session.HoldsHands(0) && play.Lanes[1].Session.HoldsHands(1), Is.True);

            IEnumerator Until(double time)
            {
                float deadline = Time.realtimeSinceStartup + 10;
                while (play.SongTime < time)
                {
                    if (play.IsPaused) play.TogglePause();
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                }
            }
            string Face(PlayerLane lane, int note)
            {
                var root = lane.NoteRoot(note);
                Assert.That(root, Is.Not.Null, $"Note {note} is not on the lane at {play.SongTime:F3} s.");
                return root.Find("Head").GetComponent<LaneSprite>().sprite.name;
            }
            LaneSprite[] Arms(PlayerLane lane, int note) => lane.NoteRoot(note).GetComponentsInChildren<LaneSprite>().Where(s => s.name == "Arm").ToArray();

            yield return Until(1.6);
            for (int seat = 0; seat < 2; seat++)
            {
                var lane = play.Lanes[seat];
                Assert.That(Face(lane, 0), Does.StartWith("PartnerDon"));
                Assert.That(Face(lane, 1), Does.StartWith("PartnerKa"));
                Assert.That(Face(lane, 2), Does.StartWith("Note3"), "a plain big don");
                Assert.That(Arms(lane, 2), Is.Empty);
                var arms = Arms(lane, 0);
                Assert.That(arms.Length, Is.EqualTo(2));
                Assert.That(arms.Select(a => a.sprite.name), Is.All.EqualTo("PartnerArm0"));
                Assert.That(arms.All(a => a.Renderer.sortingOrder < 0), Is.True, "the arms are drawn under the face");
                // 1P's arms hang out under its note; 2P's reach out above it, flipped.
                var note = Corners(lane.NoteRoot(0));
                foreach (var arm in arms)
                {
                    // A flipped arm's corners come upside down.
                    var box = Corners(arm.transform);
                    float low = Mathf.Min(box.yMin, box.yMax), high = Mathf.Max(box.yMin, box.yMax);
                    Assert.That(seat == 0 ? low < note.yMin : high > note.yMax, Is.True, "seat " + seat);
                }
                Assert.That(arms.All(a => a.transform.localScale.y == (seat == 0 ? 1 : -1)), Is.True);
            }
            TestCapture.Capture("DoublePlayPartnerNotes.png");

            // Nobody hits: once A's window passes it shuts its eyes and lets go.
            double missedAt = 2 + play.Lanes[0].Session.BadWindowMs / 1000 + 0.15;
            yield return Until(missedAt);
            // The capture above may have run the song on past A's leaving the lane: draw this moment.
            play.RenderNotes(missedAt);
            for (int seat = 0; seat < 2; seat++)
            {
                var lane = play.Lanes[seat];
                Assert.That(lane.Session.Missed[0], Is.True);
                Assert.That(Face(lane, 0), Is.EqualTo("PartnerDon2"));
                Assert.That(Arms(lane, 0).Select(a => a.sprite.name), Is.All.EqualTo("PartnerArm2"));
            }
            TestCapture.Capture("DoublePlayPartnerNotesMissed.png");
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

                // result_2p: 2P's board on the right with its nameplate; both reveal and skip together.
                var result = Object.FindAnyObjectByType<ResultScene>();
                Assert.That(result.Boards.Count, Is.EqualTo(2));
                Assert.That(result.view.secondBoard.gameObject.activeSelf, Is.True);
                Assert.That(result.view.secondBoard.nameplate.seat, Is.EqualTo(1));
                Assert.That(((RectTransform)result.view.secondBoard.transform).position.x, Is.GreaterThan(((RectTransform)result.view.crown.transform.parent).position.x));
                // Local charts keep every seat's score; 1P played automatically and is not saved.
                Assert.That(ScoreStore.Shared.Get(song.ScoreKey, Difficulty.Oni)?.bad, Is.EqualTo(1));
                deadline = Time.realtimeSinceStartup + 10;
                while (!result.Sequence.FadeInFinished) { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
                result.Don();
                Assert.That(result.Boards.All(b => b.Sequence.RevealEndMs > 0), Is.True, "One don skips both boards.");
                yield return new WaitForSecondsRealtime(0.5f);
                // Each board draws its seat's play-lane gauge (its step is in EachSeatsGaugeTakesItsColourAndEachDifficultyItsStep).
                foreach (var board in result.Boards)
                {
                    var art = board.View.unfilled.Current;
                    Assert.That(art.sprite.name, Is.EqualTo(board.Seat == 0 ? "1p_unfilled" : "2p_unfilled"));
                    Assert.That(board.View.unfilled.enabled && board.View.ticks.enabled, Is.True);
                }
                TestCapture.Capture("ResultTwoPlayers.png");

                // Each seat's ka turns only its own board's pages.
                yield return null;
                result.ChangePage(1, 1);
                Assert.That(result.view.secondAnalysis.Details, Is.True);
                Assert.That(result.view.analysis.Details, Is.False);
                yield return new WaitForSecondsRealtime(0.3f);
                TestCapture.Capture("ResultTwoPlayersDetail2P.png");
                result.ChangePage(0, 1);
                Assert.That(result.view.analysis.Details && result.view.secondAnalysis.Details, Is.True);
                result.ChangePage(1, -1);
                Assert.That(result.view.secondAnalysis.Details, Is.False);
                Assert.That(result.view.analysis.Details, Is.True);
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

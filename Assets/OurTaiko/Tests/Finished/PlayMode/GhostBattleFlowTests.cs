using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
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
    /// ゴーストバトル (issue #53): a recorded play picked on the servers' list is raced in Play.Double,
    /// the player in the lane of their side and the recording striking the other, both on the
    /// recording's block with its options; only the player's play goes up, and the screen then shows
    /// the two results side by side. A player who joined alone with the 2P drum sits below, on 2P's
    /// drum and account.
    /// </summary>
    public sealed class GhostBattleFlowTests
    {
        OnlineFixture fixture;
        OnlineFixture.Chart chart;
        GameSettings saved;
        PlayOptions originalFirst, originalSecond;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;
        double clock;
        const string Tja = "TITLE:Ghost\nBPM:240\nOFFSET:0\nCOURSE:Oni\nLEVEL:3\n#START\n1111,\n1111,\n#END\n";

        [SetUp]
        public void SetUp()
        {
            fixture = new OnlineFixture();
            fixture.Users["ka"] = "katsu";
            chart = new OnlineFixture.Chart
            {
                Title = "Ghost Song", Subtitle = "Recorded", AudioName = "song.ogg",
                Tja = Encoding.UTF8.GetBytes(Tja), Audio = File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/don.ogg"),
            };
            fixture.Charts.Add(chart);
            saved = SettingManager.EnsureInstance().Settings.Clone();
            var settings = new GameSettings();
            settings.play.audioOffsetMs = 7;
            settings.play.judgeOffsetMs = 30;
            SettingManager.EnsureInstance().UseUnsaved(settings);
            originalFirst = PlayOptions.Shared; originalSecond = PlayOptions.Second;
            PlayOptions.Shared = new PlayOptions { speed = 30 }; PlayOptions.Second = new PlayOptions { speed = 35 };
            var input = InputSystem.settings;
            originalBackground = input.backgroundBehavior;
            originalEditorBehavior = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("GhostKeyboard");
            keyboard.MakeCurrent();
            clock = InputState.currentTime;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("GhostTearDown"));
            yield return SceneManager.UnloadSceneAsync(previous);
            fixture.Dispose();
            TestData.UseServers();
            SceneSwitcher.EnsureInstance().SetSeats(Side.P1);
            if (saved != null) SettingManager.EnsureInstance().UseUnsaved(saved);
            PlayOptions.Shared = originalFirst; PlayOptions.Second = originalSecond;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = originalBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
        }

        /// <summary>The rival's play: ×1.5, every note 良 but the fourth, which it left alone.</summary>
        PlayRecord Recording()
        {
            var record = new PlayRecord { Speed = 15, AudioOffsetMs = -50, VisualOffsetMs = 20 };
            var notes = TjaParser.Parse(Tja).Notes;
            for (int i = 0; i < notes.Count; i++)
                if (i != 3) record.Inputs.Add((notes[i].Time * 1000, PlayRecord.TypeOf(notes[i].IsKa, i % 2 == 1)));
            return PlayRecord.FromJson(record.ToJson());
        }

        /// <summary>Entry → (1P or a lone 2P joins) → ゴーストバトル → the list, with the replay listed.</summary>
        IEnumerator OpenList(bool lone2P)
        {
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return Waits.Until(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked, "Entry did not take a player.");
            if (lone2P) entry.Join2P(); else entry.Don();
            Assert.That(entry.Lone2P, Is.EqualTo(lone2P));
            yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now), seconds: 3);
            yield return new WaitForSecondsRealtime(1);
            Assert.That(entry.Modes[3].Scene, Is.EqualTo(SceneSwitcher.GhostSelectScene));
            entry.Ka(3);
            yield return new WaitForSecondsRealtime(.7f);
            TestCapture.Capture(lone2P ? "EntryGhostBoard2P.png" : "EntryGhostBoard.png");
            // A lone 2P's own don picks the board (1P's would join 1P).
            if (lone2P) entry.Don2P(); else entry.Don();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.GhostSelectScene && !SceneSwitcher.Instance.IsInputBlocked, seconds: 10);
            Assert.That(SceneSwitcher.Instance.Seated, Is.EquivalentTo(new[] { lone2P ? Side.P2 : Side.P1 }));
            Assert.That(InputManager.Lead, Is.EqualTo(lone2P ? Side.P2 : Side.P1));
        }

        /// <summary>The first play listed is picked: don on its plate.</summary>
        static IEnumerator Race(GhostSelectScene list)
        {
            list.Press("play:" + list.Rows[0].ScoreId);
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.DoublePlayScene && !SceneSwitcher.Instance.IsInputBlocked,
                () => "Still in " + SceneManager.GetActiveScene().name + ": " + list.Status, 40);
        }

        /// <summary>The screen has its servers and how many plays each lists.</summary>
        static IEnumerator Listed(GhostSelectScene list)
        {
            yield return Waits.Until(() => list.Servers.Count > 0 && !list.IsLoading, () => "Servers: " + list.Status, 10);
            yield return null; yield return null;
        }

        /// <summary>Into the only server and its すべて, with its plays on the page.</summary>
        static IEnumerator OpenAll(GhostSelectScene list, int plays)
        {
            yield return Listed(list);
            list.Press("server:" + list.Servers[0].Id);
            yield return null; yield return null;
            list.Press("category:");
            yield return Waits.Until(() => list.Rows.Count == plays && !list.IsLoading, () => "Rows: " + list.Rows.Count + " " + list.Status, 10);
            yield return null; yield return null;
        }

        [UnityTest]
        public IEnumerator APickedPlayIsRacedToTheEndAndOnlyThePlayerUploads()
        {
            var record = Recording();
            var row = fixture.AddReplay(chart, "Oni", record, "Rival", 978000);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect("don");
            yield return OpenList(false);

            var list = Object.FindAnyObjectByType<GhostSelectScene>();
            yield return OpenAll(list, 1);
            Assert.That(list.Rows.Single().ScoreId, Is.EqualTo((string)row["id"]));
            TestCapture.Capture("GhostSelectPlays.png");
            yield return Race(list);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.Ghost, Is.Not.Null);
            Assert.That(play.Lane1.Views, Is.SameAs(play.firstLane), "1P races in the upper lane.");
            Assert.That(play.Ghost.Lane.Views, Is.SameAs(play.secondLane));
            Assert.That(play.Ghost.Lane.Replay, Is.Not.Null);
            Assert.That(play.Lane1.Replay, Is.Null);
            Assert.That(play.Lane1.AutoPlay || play.Ghost.Lane.AutoPlay, Is.False);
            // Both lanes play the recording's block with its options, not the player's ×3.0.
            Assert.That(play.Lane1.Options.speed, Is.EqualTo(15));
            Assert.That(play.Ghost.Lane.Options.speed, Is.EqualTo(15));
            Assert.That(play.Ghost.Lane.Options.neiro, Is.EqualTo(PlayOptions.Mute), "The recording's drum is silent.");
            Assert.That(play.Lane1.Session.Chart.Notes.Count, Is.EqualTo(8));
            Assert.That(play.Ghost.Lane.Session.Chart.Notes.Count, Is.EqualTo(8));
            // The player's offsets are their own (7 ms + the 30 ms judgment offset), not the recording's.
            Assert.That(play.Lane1.Record.AudioOffsetMs, Is.EqualTo(37));
            Assert.That(play.Lane1.Record.Speed, Is.EqualTo(15));

            yield return new WaitForSecondsRealtime(1);
            TestCapture.Capture("GhostPlay.png");
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.ResultScene, seconds: 40);
            var switcher = SceneSwitcher.Instance;
            // The player struck nothing; the recording hit all but the fourth.
            Assert.That((switcher.ResultOf(0).Good, switcher.ResultOf(0).Bad), Is.EqualTo((0, 8)));
            Assert.That((switcher.ResultOf(1).Good, switcher.ResultOf(1).Ok, switcher.ResultOf(1).Bad), Is.EqualTo((7, 0, 1)));
            yield return null;
            var result = Object.FindAnyObjectByType<ResultScene>();
            TestCapture.Capture("GhostResult.png");

            // Only the player's play goes up, on the recording's block, with the player's recording.
            yield return Waits.Until(() => fixture.AcceptedScores.Count == 1, seconds: 10);
            yield return new WaitForSecondsRealtime(1);
            Assert.That(fixture.AcceptedScores.Count, Is.EqualTo(1));
            var sent = fixture.AcceptedScores.Single();
            Assert.That((long)sent["difficultyId"], Is.EqualTo(chart.BlockId("Oni")));
            Assert.That((int)sent["bad"], Is.EqualTo(8));
            Assert.That(sent.ContainsKey("match"), Is.False, "A recording is no second player.");
            Assert.That((int)sent["replay_data"]["options"]["speed"], Is.EqualTo(15));
            Assert.That(fixture.AcceptedUsers.Single(), Is.EqualTo("don"));

            yield return ChartRatingFlowTests.Leave(result);
            // Leaving the result returns to the screen, which shows the two results: the recording won.
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.GhostSelectScene && !SceneSwitcher.Instance.IsInputBlocked, seconds: 10);
            list = Object.FindAnyObjectByType<GhostSelectScene>();
            yield return null; yield return null;
            Assert.That((list.LastOutcome.PlayerWon, list.LastOutcome.IsDraw), Is.EqualTo((false, false)));
            Assert.That((list.LastOutcome.Player.Bad, list.LastOutcome.Ghost.Good), Is.EqualTo((8, 7)));
            TestCapture.Capture("GhostBattleResult.png");
        }

        [UnityTest]
        public IEnumerator ALone2PRacesInTheLowerLaneOnTheTwoPDrumAndAccount()
        {
            fixture.AddReplay(chart, "Oni", Recording(), "Rival", 978000);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect();
            var signIn = OnlineManager.Instance.SignInAsync(1, "ka", "katsu");
            yield return Waits.Until(() => signIn.IsCompleted, seconds: 10);
            signIn.GetAwaiter().GetResult();
            yield return OpenList(true);
            // A lone 2P is 2P: their own drum, nothing remapped.
            Assert.That(InputManager.Player, Is.SameAs(InputManager.P2));

            var list = Object.FindAnyObjectByType<GhostSelectScene>();
            yield return OpenAll(list, 1);
            yield return Race(list);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.Lane1.Views, Is.SameAs(play.secondLane), "A lone 2P races in the lower lane.");
            Assert.That(play.Ghost.Lane.Views, Is.SameAs(play.firstLane));

            // 1P's drum key does nothing for a lone 2P; 2P's strikes the player's lane.
            yield return Waits.Until(() => play.Lane1.Session != null && play.SongTime > 0.5, seconds: 10);
            Assert.That(play.Lane1.DrumSeat, Is.EqualTo(1));
            Assert.That((play.Lane1.Account, play.Lane1.Place), Is.EqualTo((1, 1)));
            Assert.That((play.Ghost.Lane.Account, play.Ghost.Lane.Place), Is.EqualTo((0, 0)));
            var p1Don = InputManager.GetBinding(InputKey.LeftDon)[0];
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(p1Don), clock += 0.001);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(), clock += 0.001);
            yield return null; yield return null;
            Assert.That(play.Lane1.Record.Inputs, Is.Empty, "1P's drum is not the lone 2P's.");
            var p2Don = InputManager.GetBinding(InputKey.P2LeftDon)[0];
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(p2Don), clock += 0.001);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(), clock += 0.001);
            yield return null; yield return null;
            Assert.That(play.Lane1.Record.Inputs.Count, Is.EqualTo(1));
            Assert.That(PlayRecord.IsKa(play.Lane1.Record.Inputs[0].Type), Is.False);

            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.ResultScene, seconds: 40);
            var switcher = SceneSwitcher.Instance;
            Assert.That((switcher.ResultOf(0).Good, switcher.ResultOf(0).Bad), Is.EqualTo((7, 1)), "The recording's result is above.");
            Assert.That(switcher.ResultOf(1).Good + switcher.ResultOf(1).Ok + switcher.ResultOf(1).Bad, Is.EqualTo(8));
            yield return Waits.Until(() => fixture.AcceptedScores.Count == 1, seconds: 10);
            Assert.That(fixture.AcceptedUsers.Single(), Is.EqualTo("ka"), "The lone 2P's play is 2P's account's.");
            // The best a lone 2P sees is their own account's; 1P is a guest and has none.
            var played = switcher.Request.Song;
            yield return Waits.Until(() => SongScores.Get(played, Difficulty.Oni) != null, seconds: 10);
            Assert.That(SongScores.Get(played, Difficulty.Oni, 0), Is.Null);
            TestCapture.Capture("GhostResult2P.png");
        }
    }
}

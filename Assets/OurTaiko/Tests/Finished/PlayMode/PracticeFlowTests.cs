using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    public sealed class PracticeFlowTests
    {
        Keyboard keyboard;
        Mouse mouse;
        SongDefinition song;
        PlayScene play;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
        PlayOptions playerOptions;
        /// <summary>The settings the test found, put back when it is over (StartPractice replaces them and the audio output).</summary>
        GameSettings saved;
        [SetUp]
        public void Setup()
        {
            // Practice plays with 1P's song options; the player's own must neither change the tests nor be changed by them.
            saved = SettingManager.EnsureInstance().Settings.Clone();
            playerOptions = PlayOptions.Shared;
            PlayOptions.Shared = new PlayOptions();
            background = InputSystem.settings.backgroundBehavior;
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>(); keyboard.MakeCurrent();
            mouse = InputSystem.AddDevice<Mouse>(); mouse.MakeCurrent();
        }
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (play != null) Object.Destroy(play.gameObject);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            if (song != null) { Object.Destroy(song.chart); Object.Destroy(song); }
            InputSystem.RemoveDevice(keyboard); InputSystem.RemoveDevice(mouse);
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
            PlayOptions.Shared = playerOptions;
            SettingManager.EnsureInstance().UseUnsaved(saved);
            var restore = AudioEngine.EnsureInstance().ApplyPendingSettingsAsync();
            yield return Waits.Until(() => restore.IsCompleted, "The audio settings were still being put back.");
            Assert.That(restore.IsFaulted, Is.False, "The audio output was not put back: " + restore.Exception);
        }
        [UnityTest, Category("SpriteRendering")] public IEnumerator NativePlaybackAndTheDrawersActions() => ExercisePlayback(AudioBackend.BassSimple);

        IEnumerator ExercisePlayback(AudioBackend backend)
        {
            yield return StartPractice(backend, true, throughEntry: true);
            var menu = play.pauseMenu;
            Assert.That(play.pausePanel.activeSelf && menu.SelectedIndex == 1 && !menu.Adjusting, Is.True, "Practice opens on the drawer, on the measure.");
            Assert.That(menu.routes[0].gameObject.activeInHierarchy, Is.False, "A chart without branches has no route row.");
            Assert.That(play.drumPad.enabled, Is.False);
            Assert.That(play.BarRoot(0).anchoredPosition.x, Is.EqualTo(120).Within(0.1));
            double before = play.RenderedTime;
            yield return Press(Key.F);
            yield return Press(Key.K);
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(2));
            Assert.That(play.Practice.Progress.Scrolling, Is.True, "Measure skip must animate, not teleport.");
            Assert.That(play.RenderedTime, Is.InRange(before, 1.99), "Measure skip must animate, not teleport.");
            yield return Scrolled();
            Assert.That(play.BarRoot(1).anchoredPosition.x, Is.EqualTo(120).Within(0.1));
            Assert.That(play.Session.Bad, Is.Zero);
            TestCapture.Capture("PracticeMeasures-" + backend + ".png");
            TestCapture.Capture("PracticeMeasures720-" + backend + ".png", 1280, 720);
            yield return Click(menu.measure.previous);
            yield return Scrolled();
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(0));
            Assert.That(play.BarRoot(0).anchoredPosition.x, Is.EqualTo(120).Within(0.1));
            yield return Click(menu.measure.next);
            yield return Scrolled();
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(2));
            yield return Press(Key.DownArrow);
            yield return Press(Key.F);
            Assert.That(menu.SelectedIndex == 2 && menu.Adjusting, Is.True, "Don on the speed row starts adjusting it.");
            yield return Press(Key.D); yield return Press(Key.D);
            Assert.That(play.Practice.Progress.Speed, Is.EqualTo(0.8));
            TestCapture.Capture("PracticeSpeed-" + backend + ".png");
            yield return Press(Key.J);
            Assert.That(menu.SelectedIndex == 2 && !menu.Adjusting, Is.True, "Keeping the speed leaves the focus on it.");
            yield return Press(Key.K);
            Assert.That(menu.SelectedIndex, Is.EqualTo(3));
            yield return Press(Key.J);
            Assert.That(menu.IsClosing, Is.True);
            yield return Waits.Until(() => !play.pausePanel.activeSelf);
            yield return null;
            Assert.That(play.IsPaused, Is.True, "The lane scrolls back to the preparation start before playback.");
            Assert.That(play.RenderedTime, Is.InRange(0.4, 2), "Starting must animate like a measure skip, not teleport.");
            play.Practice.MoveMeasure(-1); play.Practice.StartAttempt();
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(2), "The scroll back accepts no menu input.");
            yield return Waits.Until(() => !play.IsPaused);
            Assert.That(play.drumPad.enabled, Is.True);
            Assert.That(play.RenderedTime, Is.EqualTo(0.4).Within(0.05));
            yield return null;
            for (int i = 0; i < 4; i++)
                Assert.That(play.NoteRoot(i), Is.Null, "Notes before the chosen measure stay hidden during the preparation.");
            Assert.That(play.NoteRoot(4), Is.Not.Null);
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(play.music.IsAudioPlaying(), Is.True);
            double songStart = play.SongTime, audioStart = play.music.AudioPosition();
            double realStart = GameTimeline.AudioNow;
            yield return new WaitForSecondsRealtime(0.65f);
            double elapsed = GameTimeline.AudioNow - realStart;
            Assert.That(play.SongTime - songStart, Is.EqualTo(elapsed * 0.8).Within(0.08));
            Assert.That(play.music.AudioPosition() - audioStart, Is.EqualTo(elapsed * 0.8).Within(0.12));
            Assert.That(play.music.AudioPosition(), Is.EqualTo(play.SongTime).Within(0.15));
            play.pauseButton.onClick.Invoke(); yield return null;
            Assert.That(play.IsPaused && play.pausePanel.activeSelf, Is.True, "The pause button stops the attempt on the drawer.");
            Assert.That(play.Lane1.Shown.Good + play.Lane1.Shown.Ok + play.Lane1.Shown.Bad + play.Lane1.Shown.Rolls, Is.Zero);
            Assert.That(play.music.IsAudioPlaying(), Is.False);
            Assert.That(play.drumPad.enabled, Is.False);
            yield return MenuOpen();
            // The first tap gives the speed row the focus; the next four change it.
            for (int i = 0; i < 5; i++) yield return Click(menu.speed.next);
            Assert.That(play.Practice.Progress.Speed, Is.EqualTo(1.2));
            yield return Click(menu.resume); yield return Click(menu.resume);
            // Playback has begun and the music has run on, as before the first measurement.
            yield return Waits.Until(() => !play.IsPaused && play.music.IsAudioPlaying(), "Playback did not start.");
            double heard = play.music.AudioPosition();
            yield return Waits.Until(() => play.music.AudioPosition() >= heard + 0.3, "The music did not run on.");
            songStart = play.SongTime; audioStart = play.music.AudioPosition(); realStart = GameTimeline.AudioNow;
            yield return new WaitForSecondsRealtime(0.5f);
            elapsed = GameTimeline.AudioNow - realStart;
            Assert.That(play.SongTime - songStart, Is.EqualTo(elapsed * 1.2).Within(0.08));
            Assert.That(play.music.AudioPosition() - audioStart, Is.EqualTo(elapsed * 1.2).Within(0.12));
            play.TogglePause(); yield return MenuOpen();
            // Restart throws the attempt away where it is: no reload, and the drawer stays open.
            menu.restart.onClick.Invoke(); yield return null;
            Assert.That(SceneSwitcher.Instance.IsSwitching, Is.False);
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(0));
            Assert.That(play.IsPaused && play.pausePanel.activeSelf && !menu.IsClosing, Is.True);
            Assert.That(menu.SelectedIndex == 1 && !menu.Adjusting, Is.True, "After a restart the menu is where it opens.");
            Assert.That(play.music.IsAudioPlaying(), Is.False);
            menu.back.onClick.Invoke();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene && !SceneSwitcher.Instance.IsInputBlocked);
            Assert.That(SceneSwitcher.Instance.PracticeMode, Is.True, "Another song must still enter practice.");
            Assert.That(SceneSwitcher.Instance.ResultOf(0), Is.Null);
        }
        [UnityTest, Category("SpriteRendering")]
        public IEnumerator SwitchingModesStartsFreshAttemptsAndPersistsTheSelectedMode()
        {
            yield return StartPractice(AudioBackend.BassSimple, false, throughEntry: true);
            var switcher = SceneSwitcher.Instance;
            for (int i = 0; i < 4; i++) play.Practice.StepSpeed(-1);
            Assert.That(play.Practice.Progress.Speed, Is.EqualTo(.6));
            play.Session.Hit(false, 0);
            play.Record.Inputs.Add((0, Online.PlayRecord.TypeOf(false, false)));
            Assert.That(play.pauseMenu.modeSwitch.interactable, Is.True);
            TestCapture.Capture("PracticeModeSwitchMenu.png");
            var old = play;
            play.pauseMenu.modeSwitch.onClick.Invoke();
            play.pauseMenu.modeSwitch.onClick.Invoke();
            Assert.That(old.pauseMenu.IsClosing, Is.True);
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.GameScene && !switcher.IsInputBlocked
                && Object.FindAnyObjectByType<PlayScene>()?.SongTime < 0);
            play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(old == null, Is.True, "Mode switching must destroy the old scene/session.");
            Assert.That(switcher.PracticeMode, Is.False);
            Assert.That(play.IsPractice, Is.False);
            Assert.That(play.Session.ForcedBranch, Is.Null);
            Assert.That(play.Session.Rate, Is.EqualTo(1));
            Assert.That(play.music.pitch, Is.EqualTo(1));
            Assert.That(play.Session.Score + play.Session.Bad + play.Session.Rolls, Is.Zero);
            Assert.That(play.Record.Inputs, Is.Empty);
            Assert.That(switcher.Request.Song, Is.SameAs(song));
            Assert.That(switcher.Request.Seats[0].Course, Is.EqualTo("Oni"));

            yield return Waits.Until(() => play.SongTime >= 2.2);
            play.TogglePause(); yield return MenuOpen();
            play.pauseMenu.modeSwitch.onClick.Invoke();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.PracticeScene && !switcher.IsInputBlocked
                && Object.FindAnyObjectByType<PlayScene>()?.IsPaused == true);
            play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(2).Within(.001), "Normal play enters practice at its current measure.");
            Assert.That(play.Practice.Progress.Speed, Is.EqualTo(1), "The old practice speed must not survive a round trip.");
            Assert.That(play.Session.Score + play.Session.Bad + play.Session.Rolls, Is.Zero);
            Assert.That(play.Record.Inputs, Is.Empty);
            Assert.That(switcher.TakePracticeEntry(out _, out _), Is.False, "The entry position is consumed only once.");

            yield return MenuOpen();
            play.Back();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene && !switcher.IsInputBlocked);
            Assert.That(switcher.PracticeMode, Is.True);
            TestCapture.Capture("PracticeModeSongSelect.png");
            switcher.Play(new PlayRequest(song, "Oni", false));
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.PracticeScene && !switcher.IsInputBlocked
                && Object.FindAnyObjectByType<PlayScene>()?.IsPaused == true);
            play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(play.Practice.Progress.First), "A later song must not reuse the mode-switch position.");
            yield return MenuOpen();
            play.pauseMenu.modeSwitch.onClick.Invoke();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.GameScene && !switcher.IsInputBlocked
                && Object.FindAnyObjectByType<PlayScene>()?.SongTime < 0);
            play = Object.FindAnyObjectByType<PlayScene>();
            play.TogglePause(); yield return MenuOpen();
            play.Back();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene && !switcher.IsInputBlocked);
            Assert.That(switcher.PracticeMode, Is.False);
            Assert.That(ScoreStore.Shared.Get(song.name, Difficulty.Oni), Is.Null);
        }
        [UnityTest]
        public IEnumerator SongOptionsRemakeThePreviewedChart()
        {
            PlayOptions.Shared = new PlayOptions();
            yield return StartPractice(AudioBackend.BassSimple, false, "TITLE:Practice Test\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1212,\n1111,\n2222,\n#END");
            var menu = play.pauseMenu;
            var options = play.Lane1.Options;
            Assert.That(options, Is.Not.SameAs(PlayOptions.Shared), "Practice changes a copy of the player's options.");
            // From the measure: speed, Start Practice, restart, the mode switch and オート come first.
            int speedRow = menu.modeSwitch.interactable ? 6 : 5;
            for (int i = 0; i < speedRow; i++) yield return Press(Key.K);
            Assert.That(menu.SelectedIndex, Is.EqualTo(speedRow + 1));
            var chart = play.Session.Chart;
            double scroll = chart.Notes[0].ScrollX;
            yield return Press(Key.F);
            Assert.That(menu.Adjusting, Is.True);
            yield return Press(Key.K);
            Assert.That(options.speed, Is.EqualTo(11));
            Assert.That(play.Session.Chart, Is.Not.SameAs(chart), "A new speed makes the chart again.");
            Assert.That(play.Session.Chart.Notes[0].ScrollX, Is.EqualTo(scroll * 1.1).Within(1e-9));
            Assert.That(play.Lane1.Shown.Chart, Is.SameAs(play.Session.Chart), "The paused lane previews the new chart.");
            yield return Press(Key.Escape);
            Assert.That(options.speed, Is.EqualTo(PlayOptions.DefaultSpeed), "The pause key puts the old speed back.");
            Assert.That(play.Session.Chart, Is.SameAs(chart), "Giving the change up returns to the chart played before.");
            Assert.That(menu.IsClosing, Is.False);

            play.Practice.StepOption(OptionRow.Inverse, 1);
            Assert.That(options.inverse, Is.True);
            Assert.That(play.Session.Chart.Notes.Select(n => n.Kind).Take(4),
                Is.EqualTo(new[] { NoteKind.Ka, NoteKind.Don, NoteKind.Ka, NoteKind.Don }), "あべこべ swaps the colours.");
            play.Practice.StepOption(OptionRow.Neiro, 1);
            Assert.That(options.neiro, Is.EqualTo(1));
            Assert.That(play.Lane1.Don, Is.SameAs(play.hitSounds.don[1]), "The 音色 changes the drum sounds at once.");

            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            Assert.That(play.Session.Chart.Notes[0].Kind, Is.EqualTo(NoteKind.Ka), "The attempt plays the remade chart.");
            yield return Press(Key.Escape);
            play.Back();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.PracticeScene && !SceneSwitcher.Instance.IsInputBlocked);
            Assert.That(PlayOptions.Shared.inverse, Is.False, "The next play has the player's own options.");
            Assert.That(PlayOptions.Shared.neiro, Is.Zero);
        }

        [UnityTest, Category("SpriteRendering")]
        public IEnumerator DraggingThePausedLaneStartsInsideAMeasure()
        {
            // The second measure scrolls at twice the speed.
            yield return StartPractice(AudioBackend.BassSimple, false, "TITLE:Practice Test\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1111,\n#SCROLL 2\n1111,\n1111,\n#END");
            var progress = play.Practice.Progress;
            yield return Press(Key.F);
            Assert.That(play.pauseMenu.Adjusting, Is.True);
            // A beat is 360 units of the lane: 500 is into the second one.
            yield return DragLane(-500, () =>
            {
                Assert.That(play.NoteRoot(2).anchoredPosition.x, Is.EqualTo(120 + 720 - 500).Within(2), "The notes stay under the finger.");
                Assert.That(play.IsPaused && !play.pauseMenu.Adjusting, Is.True, "A drag keeps the value being adjusted.");
            });
            TestCapture.Capture("PracticeLaneDrag.png");
            Assert.That(progress.Target, Is.EqualTo(500 / 720.0).Within(0.003));
            Assert.That(progress.Measure, Is.Zero);
            // Let go 10 units short of the second note, which goes onto the judge circle.
            yield return DragLane(130);
            yield return Scrolled();
            Assert.That(progress.Target, Is.EqualTo(0.5));
            Assert.That(play.NoteRoot(1).anchoredPosition.x, Is.EqualTo(120).Within(0.1));

            play.Practice.StartAttempt();
            yield return DragLane(-300);
            Assert.That(progress.Target, Is.EqualTo(0.5), "A lane that is playing cannot be dragged.");
            yield return Waits.Until(() => !play.IsPaused);
            Assert.That(play.Session.Skipped.Take(3), Is.EqualTo(new[] { true, false, false }), "The attempt starts on the note, inside the measure.");
            yield return Press(Key.Escape); yield return MenuOpen();

            // Paused in the lead-in, before the first bar.
            play.Practice.MoveMeasure(1); play.Practice.MoveMeasure(1); yield return Scrolled();
            Assert.That(progress.Target, Is.EqualTo(2));
            yield return DragLane(-500, () =>
                Assert.That(play.NoteRoot(5).anchoredPosition.x, Is.EqualTo(120 + 720 - 500).Within(2), "The notes stay under the finger whatever their SCROLL."));
            Assert.That(progress.Target, Is.EqualTo(2 + 500 / 1440.0).Within(0.003));
        }

        // A measure a second. Measures 3 to 5 have the movie begin in their lead-in, the routes part at measure 4,
        // a drumroll, and a balloon that goes on past their end.
        const string Staged = "TITLE:Practice Test\nBPM:240\nMOVIEOFFSET:1\nBALLOON:5\nCOURSE:Oni\nLEVEL:1\n#START\n1000,\n1000,\n1050008000000000,\n#BRANCHSTART p,0,0\n"
            + "#N\n1000,\n1000,\n1000,\n#E\n2000,\n2000,\n2000,\n#M\n1111,\n1000000070000000,\n0000000080000000,\n#BRANCHEND\n1000,\n#END";

        [UnityTest]
        public IEnumerator EveryPassBringsBackTheMovieTheLyricsTheRouteAndTheDrum()
        {
            string lyrics = System.IO.Path.Combine(Application.temporaryCachePath, "practice-flow.lrc");
            System.IO.File.WriteAllText(lyrics, "[00:00.50]first\n[00:03.00]\n[00:03.50]second\n[00:07.00]\n");
            try
            {
                yield return StartPractice(AudioBackend.BassSimple, true, Staged, dress: s =>
                {
                    s.moviePath = System.IO.Path.GetFullPath("Assets/OurTaiko/Tests/Fixtures/Movie~/testsrc.mp4");
                    s.lyrics = new[] { LyricSource.FromFile(lyrics) };
                });
                var practice = play.Practice;
                var movie = play.backdrop;
                var route = play.Lane1.Views.branchLane;
                string Line() => string.Join("+", play.Lyrics.Shown.Select(line => line.Text));
                yield return Waits.Until(() => movie.player.IsPrepared, "The movie did not open.");
                practice.StepOption(OptionRow.Auto, 1);
                practice.StepBranch(1); practice.StepBranch(1);
                for (int i = 0; i < 10; i++) practice.StepSpeed(1);
                practice.StepScope(-1);
                practice.StepFirst(1); practice.StepFirst(1); practice.StepLast(1);
                Assert.That(MeasuresOf(practice), Is.EqualTo((2, 4)));
                practice.ToggleRepeats();
                practice.StartAttempt();
                int struck = 0;
                for (int pass = 1; pass <= 3; pass++)
                {
                    yield return Playing();
                    int before = play.DrumSounds;
                    Assert.That((movie.IsShowing, Line(), route.currentLabel.sprite), Is.EqualTo((false, "", route.normalLabel)), "Before the movie, the lyrics and the routes, pass " + pass);
                    yield return Waits.Until(() => play.SongTime >= 2.5);
                    Assert.That((movie.IsShowing, Line(), route.currentLabel.sprite), Is.EqualTo((true, "first", route.normalLabel)), "Pass " + pass);
                    Assert.That(movie.player.Position, Is.EqualTo(play.SongTime - 1).Within(.1));
                    yield return Waits.Until(() => play.SongTime >= 4.3);
                    Assert.That((movie.IsShowing, Line(), route.currentLabel.sprite), Is.EqualTo((true, "second", route.masterLabel)), "Pass " + pass);
                    Assert.That(movie.player.Position, Is.EqualTo(play.SongTime - 1).Within(.1));
                    if (pass == 3) break;
                    yield return Waits.Until(() => practice.Passes.Completed == pass);
                    Assert.That(play.hitAudio.IsAudioPlaying(), Is.True, "The last strike rings out over the seam.");
                    if (pass == 1) struck = play.DrumSounds - before;
                    else Assert.That(play.DrumSounds - before, Is.EqualTo(struck), "オート strikes the same in every pass.");
                }

                // On the drawer they stand where the lane does.
                play.TogglePause();
                yield return MenuOpen();
                Assert.That(movie.player.IsPlaying, Is.False);
                Assert.That(movie.player.Position, Is.EqualTo(practice.Progress.Target - 1).Within(.1));
                Assert.That(Line(), Is.EqualTo("second"));
                for (int i = 0; i < 3; i++) practice.MoveMeasure(-1);
                yield return Scrolled();
                yield return Waits.Until(() => !movie.player.IsSeeking && Math.Abs(movie.player.Position - (practice.Progress.Target - 1)) < .1, "The movie did not follow the lane.");
                Assert.That((practice.Progress.Target, Line(), route.currentLabel.sprite), Is.EqualTo((2.0, "first", route.normalLabel)));
            }
            finally { System.IO.File.Delete(lyrics); }
        }

        // A measure a second; the presets are measures 1-2, 3-4 and 5-6, and the song goes on for three more.
        const string Sections = "TITLE:Practice Test\nBPM:240\nCOURSE:Oni\nLEVEL:1\n#START\n1000,\n1000,\n1001,\n1001,\n1000,\n1000,\n0,\n0,\n0,\n#END";

        [UnityTest]
        public IEnumerator ARangeIsPlayedFromItsStartToItsEndAndRetriedAtAnyTime()
        {
            yield return StartPractice(AudioBackend.BassSimple, true, Sections);
            var practice = play.Practice;
            var progress = practice.Progress;
            var menu = play.pauseMenu;
            yield return Press(Key.F1);
            Assert.That(menu.IsClosing, Is.False, "Free practice has nothing for the restart key.");
            // UseRetry gives the button there is.
            var touch = practice.View.UseRetry(null).gameObject;
            for (int i = 0; i < 3; i++) practice.MoveMeasure(1);
            yield return Scrolled();
            // The drum alone: ka to the row over the measure, don, ka to the sections.
            yield return Press(Key.D); yield return Press(Key.F); yield return Press(Key.K); yield return Press(Key.F);
            Assert.That((practice.Ranges.Scope, practice.Ranges.Section), Is.EqualTo((PracticeScope.Preset, 1)), "The section the cursor is in.");
            Assert.That(progress.Target, Is.EqualTo(3), "Choosing the sections leaves the lane where it is.");
            var ends = new System.Collections.Generic.List<PlaySession>();
            practice.AttemptStopped += ends.Add;

            // On the drawer the key is its first action, from the section's start wherever the lane stands.
            yield return Press(Key.F1);
            Assert.That(menu.IsClosing, Is.True);
            yield return Playing();
            yield return null;
            Assert.That(touch.activeSelf, Is.True, "The touch button is there while the section plays.");
            Assert.That(play.SongTime, Is.EqualTo(0).Within(.06));
            Assert.That(play.Session.Skipped, Is.EqualTo(new[] { true, true, false, false, false, false, true, true }), "Only the section's notes are played.");

            // Halfway: the attempt is thrown away and the section starts over.
            yield return Waits.Until(() => play.SongTime >= 3.2);
            Assert.That(play.Session.Bad, Is.EqualTo(3));
            for (int i = 6; i < 8; i++) Assert.That(play.NoteRoot(i), Is.Null, "The notes after the section are not shown.");
            var abandoned = play.Session;
            yield return Press(Key.F1);
            Assert.That(play.Session, Is.Not.SameAs(abandoned));
            Assert.That(play.IsPaused && !play.pausePanel.activeSelf, Is.True, "The lane scrolls back without the menu.");
            Assert.That(progress.Target, Is.EqualTo(2));
            var retried = play.Session;
            practice.Retry(); practice.Retry();
            Assert.That(play.Session, Is.SameAs(retried), "Presses while the lane scrolls back do not queue.");
            yield return Playing();
            Assert.That(play.SongTime, Is.EqualTo(0).Within(.06));
            // The touch button is the same.
            yield return Waits.Until(() => play.SongTime >= 1);
            yield return Click(touch.transform);
            yield return Playing();
            Assert.That(play.SongTime, Is.EqualTo(0).Within(.06), "In the lead-in it starts the lead-in over.");
            Assert.That((ends.Count, practice.Passes.Completed), Is.EqualTo((0, 0)));

            // The scroll back can be stopped, by the button and by losing the focus; the drawer sliding away comes back.
            practice.Retry();
            Assert.That(play.IsPaused && play.pauseButton.interactable, Is.True);
            play.pauseButton.onClick.Invoke();
            Assert.That(play.pausePanel.activeSelf, Is.True);
            yield return MenuOpen();
            Assert.That(progress.Target, Is.EqualTo(2));
            practice.Retry();
            Assert.That(menu.IsClosing, Is.True);
            LoseFocus();
            yield return Waits.Until(() => !menu.IsClosing);
            yield return MenuOpen();
            practice.Retry();
            yield return Waits.Until(() => !play.pausePanel.activeSelf);
            LoseFocus();
            Assert.That(play.IsPaused && play.pausePanel.activeSelf, Is.True);
            yield return MenuOpen();

            // To its end: the last note is hit, and the menu is back at the start with one pass finished.
            Assert.That(menu.SelectedIndex, Is.EqualTo(4), "The menu waits on its first action, under the scope, the section, the repeat and the speed.");
            yield return Press(Key.F);
            yield return Playing();
            yield return Waits.Until(() => play.SongTime >= 2);
            yield return Press(Key.F);
            yield return Waits.Until(() => play.SongTime >= 3.75);
            yield return Press(Key.F);
            ends.Clear();
            float quietest = 1;
            while (!play.IsPaused) { quietest = Mathf.Min(quietest, play.music.AudioFade()); yield return null; }
            Assert.That(quietest, Is.LessThan(1), "The music fades out at the end.");
            Assert.That(play.music.AudioFade(), Is.EqualTo(1));
            Assert.That(play.pausePanel.activeSelf, Is.True);
            yield return Press(Key.F);
            Assert.That(menu.IsClosing, Is.False, "A strike right after the last note is still the song's.");
            yield return Press(Key.UpArrow);
            Assert.That(menu.SelectedIndex, Is.EqualTo(3), "Only the drum waits.");
            Assert.That(progress.Target, Is.EqualTo(2));
            Assert.That((play.Session.Good + play.Session.Ok, play.Session.Bad), Is.EqualTo((2, 2)));
            yield return MenuOpen();
            Assert.That(ends, Is.EqualTo(new[] { play.Session }), "An attempt ends once.");
            Assert.That(practice.Passes.Completed, Is.EqualTo(1));
            Assert.That(practice.Passes.Last, Is.SameAs(play.Session));

            // The drawer's restart is another action: it forgets the passes and stays open.
            practice.MoveMeasure(1);
            menu.restart.onClick.Invoke(); yield return null;
            Assert.That(play.IsPaused && play.pausePanel.activeSelf && !menu.IsClosing, Is.True);
            Assert.That((progress.Target, practice.Passes.Completed, practice.Passes.Last), Is.EqualTo((2.0, 0, (PlaySession)null)));

            // Measures past the last note: the song's end comes first, and ends the pass once.
            for (int i = 0; i < 10; i++) practice.StepSpeed(1);
            practice.StepScope(1);
            Assert.That(practice.Ranges.Scope, Is.EqualTo(PracticeScope.Custom));
            for (int i = 0; i < 6; i++) practice.StepLast(1);
            for (int i = 0; i < 3; i++) practice.StepFirst(1);
            yield return Scrolled();
            Assert.That(MeasuresOf(practice), Is.EqualTo((5, 8)));
            Assert.That(progress.Target, Is.EqualTo(5).Within(1e-6));
            practice.StartAttempt();
            yield return Playing();
            double last = 0;
            while (!play.IsPaused) { last = play.SongTime; yield return null; }
            Assert.That(last, Is.EqualTo(7).Within(.15), "Two seconds after the last note.");
            yield return MenuOpen();
            Assert.That((practice.Passes.Completed, play.Session.Bad), Is.EqualTo((1, 1)));

            // An empty measure that begins after that is played to its own end.
            for (int i = 0; i < 3; i++) practice.StepFirst(1);
            yield return Scrolled();
            Assert.That(MeasuresOf(practice), Is.EqualTo((8, 8)));
            practice.StartAttempt();
            yield return Playing();
            while (!play.IsPaused) { last = play.SongTime; yield return null; }
            Assert.That(last, Is.EqualTo(practice.Ranges.Selected.Value.End).Within(.3));
            Assert.That(practice.Passes.Completed, Is.EqualTo(1), "Another range counts its own passes.");
            yield return MenuOpen();
        }

        [UnityTest]
        public IEnumerator ARepeatingRangeGoesOnUntilThePlayerStops()
        {
            // The judge offset puts every note's press 100 ms late, the last one's too.
            yield return StartPractice(AudioBackend.BassSimple, true, Sections, judgeOffset: 100);
            var practice = play.Practice;
            var progress = practice.Progress;
            for (int i = 0; i < 10; i++) practice.StepSpeed(1);
            Assert.That(progress.Speed, Is.EqualTo(2));
            practice.StepScope(1);
            practice.ToggleRepeats();
            practice.StartAttempt();
            for (int pass = 1; pass <= 2; pass++)
            {
                yield return Playing();
                Assert.That((play.Session.Good, play.Session.Bad, play.Session.Combo), Is.EqualTo((0, 0, 0)), "Every pass starts afresh.");
                Assert.That(play.SongTime, Is.EqualTo(-4).Within(.15));
                Assert.That(play.music.AudioPosition(), Is.EqualTo(play.SongTime).Within(.15), "The music comes behind silence, with the clock on it before the first note.");
                Assert.That(play.music.AudioFade(), Is.EqualTo(1));
                yield return Waits.Until(() => play.SongTime >= .2);
                yield return Press(Key.F);
                yield return Waits.Until(() => practice.Passes.Completed == pass);
                Assert.That(play.IsPaused && !play.pausePanel.activeSelf, Is.True, "The next pass begins without the menu.");
                Assert.That(play.SongTime, Is.EqualTo(-4).Within(1e-6), "The movie and the lyrics go back as the lane does.");
                Assert.That((practice.Passes.Last.Good + practice.Passes.Last.Ok, practice.Passes.Last.Bad), Is.EqualTo((1, 1)));
            }

            // Paused in the third lead-in, the lane shows the second pass's timing.
            yield return Playing();
            yield return Press(Key.Escape); yield return MenuOpen();
            practice.MoveMeasure(1); yield return Scrolled();
            Assert.That(progress.Target, Is.Zero);
            Assert.That(TimingOf(0), Is.EqualTo(TimingOffsetText.Format(practice.Passes.Last.TimingOffsetMs(0).Value)));
            practice.MoveMeasure(1); yield return Scrolled();
            Assert.That(TimingOf(1), Is.EqualTo("×"));

            // Another speed or range is another practice; giving the change up puts the passes back.
            var second = practice.Passes.Last;
            yield return Press(Key.D); yield return Press(Key.F); yield return Press(Key.K);
            Assert.That((progress.SpeedTenths, practice.Passes.Completed, practice.Passes.Last), Is.EqualTo((21, 0, (PlaySession)null)));
            Assert.That(TimingOf(1), Is.Null);
            yield return Press(Key.Escape);
            Assert.That((progress.SpeedTenths, practice.Passes.Completed, practice.Passes.Last), Is.EqualTo((20, 2, second)));
            Assert.That(TimingOf(1), Is.EqualTo("×"));
            for (int i = 0; i < 3; i++) yield return Press(Key.D);
            yield return Press(Key.F); yield return Press(Key.D);
            Assert.That((practice.Ranges.Scope, practice.Passes.Completed), Is.EqualTo((PracticeScope.Free, 0)));
            yield return Press(Key.Escape);
            Assert.That((practice.Ranges.Scope, practice.Ranges.Repeats, practice.Passes.Completed), Is.EqualTo((PracticeScope.Preset, true, 2)));

            // Looking elsewhere, starting again, a retry and a pause change neither the range nor the count.
            for (int i = 0; i < 3; i++) practice.MoveMeasure(1);
            yield return Scrolled();
            yield return DragLane(-200);
            Assert.That(progress.Target, Is.GreaterThan(4));
            Assert.That(practice.Ranges.Selected?.Start, Is.Zero);
            practice.StartAttempt();
            yield return Playing();
            Assert.That(play.Session.Skipped.Take(3), Is.EqualTo(new[] { false, false, true }));
            yield return Waits.Until(() => play.SongTime >= .6);
            yield return Press(Key.F1);
            yield return Playing();
            yield return Waits.Until(() => play.SongTime >= .6);
            yield return Press(Key.Escape); yield return MenuOpen();
            Assert.That(practice.Passes.Completed, Is.EqualTo(2));
            practice.MoveMeasure(-1); yield return Scrolled();
            Assert.That(TimingOf(0), Is.EqualTo("×"), "An attempt with something judged shows its own.");

            // Sticks down: striking in the lead-in is being there, a whole pass without a strike is not.
            practice.StartAttempt();
            yield return Playing();
            for (int i = 0; i < 4; i++) yield return Press(Key.F);
            Assert.That(play.IsPaused, Is.False);
            yield return Waits.Until(() => practice.Passes.Completed == 3);
            yield return Waits.Until(() => play.pausePanel.activeSelf);
            Assert.That((practice.Passes.Completed, progress.Target), Is.EqualTo((3, 0.0)), "The pass nobody struck in does not count.");
            yield return MenuOpen();

            // オート plays by itself; the player's own strike stops it, but not in the lead-in.
            practice.StepOption(OptionRow.Auto, 1);
            Assert.That(practice.Passes.Completed, Is.Zero);
            practice.StartAttempt();
            yield return Playing();
            yield return Press(Key.F);
            Assert.That(play.IsPaused, Is.False);
            yield return Waits.Until(() => practice.Passes.Completed == 1);
            Assert.That(practice.Passes.Last.Good, Is.EqualTo(2));
            yield return Playing();
            yield return Waits.Until(() => play.SongTime >= .1);
            yield return Press(Key.K);
            Assert.That(play.pausePanel.activeSelf, Is.True);
            // The player goes on striking: the menu takes the drum once it has been silent.
            int focus = play.pauseMenu.SelectedIndex;
            for (int i = 0; i < 3; i++)
            {
                yield return Press(i == 1 ? Key.D : Key.F);
                Assert.That((play.pauseMenu.IsClosing, play.pauseMenu.SelectedIndex), Is.EqualTo((false, focus)));
                yield return new WaitForSecondsRealtime(.2f);
            }
            yield return new WaitForSecondsRealtime(.3f);
            yield return Press(Key.D);
            Assert.That(play.pauseMenu.SelectedIndex, Is.EqualTo(focus - 1));
            yield return MenuOpen();
            Assert.That(practice.Passes.Completed, Is.EqualTo(1));
            practice.StepOption(OptionRow.Auto, 1);

            // One measure of the player's own.
            practice.StepScope(1);
            Assert.That(practice.Passes.Completed, Is.Zero);
            practice.StepLast(-1);
            Assert.That(MeasuresOf(practice), Is.EqualTo((0, 0)));
            practice.StartAttempt();
            for (int pass = 1; pass <= 2; pass++)
            {
                yield return Playing();
                yield return Waits.Until(() => play.SongTime >= .2);
                yield return Press(Key.F);
                yield return Waits.Until(() => practice.Passes.Completed == pass);
            }
            Assert.That((practice.Passes.Last.Good + practice.Passes.Last.Ok, practice.Passes.Last.Bad), Is.EqualTo((1, 0)));

            // The whole song at its own speed: the sticks are down for five seconds and eight notes before its end.
            yield return Playing();
            yield return Press(Key.Escape); yield return MenuOpen();
            for (int i = 0; i < 10; i++) practice.StepSpeed(-1);
            for (int i = 0; i < 8; i++) practice.StepLast(1);
            practice.StartAttempt();
            yield return Playing();
            yield return Waits.Until(() => play.IsPaused);
            Assert.That(play.pausePanel.activeSelf, Is.True);
            Assert.That((play.Session.Bad, practice.Passes.Completed), Is.EqualTo((8, 0)));
            Assert.That(progress.Target, Is.EqualTo(5.2).Within(.15), "It stops where the player stopped.");
        }

        /// <summary>
        /// The Expert route has one long measure where Normal has two. Half speed and presses 100 ms early:
        /// the range has its first and last notes, and not the one on its end.
        /// </summary>
        [UnityTest]
        public IEnumerator ARangeFollowsTheRouteAndEndsOnItsOwnNotes()
        {
            yield return StartPractice(AudioBackend.BassSimple, true, "TITLE:Practice Test\nBPM:240\nCOURSE:Oni\nLEVEL:1\n#START\n1000,\n1000,\n#BRANCHSTART p,50,80\n"
                + "#N\n1000,\n1000,\n#E\n#MEASURE 8/4\n1001,\n#M\n1000,\n1000,\n#BRANCHEND\n#MEASURE 4/4\n1000,\n1000,\n#END", judgeOffset: -100);
            var practice = play.Practice;
            for (int i = 0; i < 5; i++) practice.StepSpeed(-1);
            practice.StepScope(1); practice.StepSection(1);
            Assert.That(MeasuresOf(practice), Is.EqualTo((2, 3)));
            practice.StepBranch(1);
            Assert.That(MeasuresOf(practice), Is.EqualTo((2, 2)), "The section is found again in the route's measures.");
            practice.StepBranch(-1);
            practice.StepScope(1); practice.StepFirst(1);
            Assert.That(MeasuresOf(practice), Is.EqualTo((3, 3)));
            practice.StepBranch(1);
            Assert.That(MeasuresOf(practice), Is.EqualTo((2, 2)), "A range from inside the long measure takes all of it.");
            Assert.That(practice.Ranges.Selected.Value.Start, Is.EqualTo(2).Within(1e-6));

            practice.ToggleRepeats();
            practice.StartAttempt();
            yield return Playing();
            Assert.That(play.SongTime, Is.EqualTo(.95).Within(.1), "Two real seconds before the first press.");
            var notes = play.Session.Chart.Notes;
            Assert.That(notes.Where((note, i) => !play.Session.Skipped[i] && play.Session.IsShown(note)).Select(note => Math.Round(note.Time, 3)), Is.EqualTo(new[] { 2, 3.5 }));
            foreach (double at in new[] { 1.95, 3.45, 3.97 })
            {
                yield return Waits.Until(() => play.SongTime >= at);
                yield return Press(Key.F);
            }
            yield return Waits.Until(() => practice.Passes.Completed == 1);
            var pass = practice.Passes.Last;
            Assert.That((pass.Good + pass.Ok, pass.Bad), Is.EqualTo((2, 0)), "The note on the range's end is not played.");
            yield return Playing();
            Assert.That(play.SongTime, Is.EqualTo(.95).Within(.1));
            Assert.That(play.Session.DisplayBranchAt(2.5), Is.EqualTo(BranchRoute.Expert));
            yield return Press(Key.Escape); yield return MenuOpen();
        }

        const string Plain = "TITLE:Practice Test\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1111,\n1111,\n1111,\n#END";
        /// <summary>
        /// Opens Play.Practice on `chart` with the audio backend applied, paused with its menu open.
        /// </summary>
        /// <param name="dress">Gives the song more than its chart and music: a movie, lyrics.</param>
        /// <param name="throughEntry">
        /// Walks Entry's 練習モード board, the song select and the curtain, for the tests about that
        /// route or about going back to the song select; the others open the scene directly.
        /// </param>
        IEnumerator StartPractice(AudioBackend backend, bool withAudio, string chart = Plain, bool timingReview = true, bool throughEntry = false, int judgeOffset = 0,
            Action<SongDefinition> dress = null)
        {
            var settings = new GameSettings(); settings.audio.backend = backend; settings.play.inputDelayMs = 0;
            settings.play.judgeOffsetMs = judgeOffset;
            settings.play.singlePlayerDrumPad = true;
            settings.play.practiceTimingReview = timingReview;
            SettingManager.EnsureInstance().UseUnsaved(settings);
            var apply = AudioEngine.EnsureInstance().ApplyPendingSettingsAsync();
            yield return Waits.Until(() => apply.IsCompleted, "The audio settings were still being applied.");
            Assert.That(apply.IsFaulted, Is.False);
            Assert.That(AudioEngine.Instance.Backend, Is.EqualTo(backend));
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene); yield return null;
            song = ScriptableObject.CreateInstance<SongDefinition>(); song.name = "Practice Test";
            song.chart = new TextAsset(chart);
            if (withAudio) song.music = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            dress?.Invoke(song);
            if (throughEntry) yield return EnterThroughEntry();
            else { SceneSwitcher.Instance.PracticeMode = true; yield return TestPlay.Open(song, "Oni", false); }
            play = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => play.Practice?.Progress != null && play.IsPaused);
            yield return MenuOpen();
        }
        /// <summary>The paused lane has scrolled to the measure the cursor was moved to, and has been drawn there.</summary>
        IEnumerator Scrolled()
        {
            yield return Waits.Until(() => !play.Practice.Progress.Scrolling, "The lane did not finish scrolling.");
            yield return null;
        }
        /// <summary>The lane has scrolled back and the attempt plays, from its lead-in.</summary>
        IEnumerator Playing() => Waits.Until(() => !play.IsPaused, "The attempt did not start.");
        static (int first, int last) MeasuresOf(PracticeMode practice) => (practice.Ranges.Selected.Value.First, practice.Ranges.Selected.Value.Last);
        void LoseFocus() => play.SendMessage("OnApplicationFocus", false);
        /// <summary>What the review writes over a note of the paused lane; null for nothing.</summary>
        string TimingOf(int note) => play.NoteRoot(note).GetComponentsInChildren<TMPro.TMP_Text>().FirstOrDefault(text => text.name == "PracticeTiming")?.text;
        /// <summary>The drawer has slid in: its buttons are where a pointer will find them.</summary>
        IEnumerator MenuOpen()
        {
            // However practice was stopped, the touch button that starts a range over is gone.
            if (play.Practice?.Progress != null && play.pausePanel.activeSelf)
            {
                yield return null;
                Assert.That(play.Practice.View.UseRetry(null).gameObject.activeSelf, Is.False);
            }
            yield return Waits.Until(() => play.IsPaused && play.pausePanel.activeSelf && play.pauseMenu.group.alpha >= 1 && !play.pauseMenu.IsClosing);
            yield return null;
        }
        IEnumerator EnterThroughEntry()
        {
            var entry = Object.FindAnyObjectByType<EntryScene>();
            Assert.That(entry.view.boards.Count(b => b.practice), Is.EqualTo(1));
            Assert.That(entry.view.boards[2].practice, Is.True, "練習モード follows 演奏ゲーム and 段位道場.");
            Assert.That(entry.view.boards[2].scene, Is.EqualTo(SceneSwitcher.SongSelectScene));
            yield return Waits.Until(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked);
            entry.Don(); yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now));
            entry.Ka(2);
            Assert.That(entry.Flow.SelectedMode, Is.EqualTo(2), "Two ka from 演奏ゲーム is 練習モード.");
            entry.Don();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene && !SceneSwitcher.Instance.IsInputBlocked);
            Assert.That(SceneSwitcher.Instance.PracticeMode, Is.True);
            SceneSwitcher.Instance.Play(new PlayRequest(song, "Oni", false));
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.PracticeScene && !SceneSwitcher.Instance.IsInputBlocked);
        }
        IEnumerator Click(Component target, float x = 0.5f) => Hold(target, 0, x);
        /// <summary>Presses the mouse on `target` (x across it, 0 to 1) and lets go after `seconds`.</summary>
        IEnumerator Hold(Component target, float seconds, float x = 0.5f)
        {
            var rect = (RectTransform)target.transform;
            var point = new Vector2(Mathf.Lerp(rect.rect.xMin, rect.rect.xMax, x), rect.rect.center.y);
            var screen = RectTransformUtility.WorldToScreenPoint(rect.GetComponentInParent<Canvas>().rootCanvas.worldCamera, rect.TransformPoint(point));
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }); yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }.WithButton(MouseButton.Left)); yield return null;
            if (seconds > 0) yield return new WaitForSecondsRealtime(seconds);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }); yield return null;
            yield return null;
        }
        /// <summary>Drags the lane beside the drawer by `distance` stage units with the mouse; `held` runs before it is let go.</summary>
        IEnumerator DragLane(float distance, Action held = null)
        {
            var rect = (RectTransform)play.pauseMenu.LaneDrag.transform;
            var camera = rect.GetComponentInParent<Canvas>().rootCanvas.worldCamera;
            Vector2 At(float moved) => RectTransformUtility.WorldToScreenPoint(camera,
                rect.TransformPoint(new Vector2(rect.rect.center.x - distance / 2 + moved, rect.rect.center.y)));
            InputSystem.QueueStateEvent(mouse, new MouseState { position = At(0) }); yield return null;
            const int steps = 5;
            for (int i = 0; i <= steps; i++)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = At(distance * i / steps) }.WithButton(MouseButton.Left));
                yield return null;
            }
            yield return null;
            held?.Invoke();
            InputSystem.QueueStateEvent(mouse, new MouseState { position = At(distance) }); yield return null;
            yield return null;
        }
        IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key)); yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
        }
    }
}

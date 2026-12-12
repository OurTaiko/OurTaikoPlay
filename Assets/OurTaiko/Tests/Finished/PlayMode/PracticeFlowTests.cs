using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using TMPro;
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
        Touchscreen touchscreen;
        SongDefinition song;
        PlayScene play;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
        PlayOptions playerOptions;
        /// <summary>Where a test that saves the song options keeps them; never the player's options.json.</summary>
        string optionsFile;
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
            if (touchscreen != null) { InputSystem.RemoveDevice(touchscreen); touchscreen = null; }
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
            PlayOptions.Shared = playerOptions;
            if (optionsFile != null && System.IO.File.Exists(optionsFile)) System.IO.File.Delete(optionsFile);
            SettingManager.EnsureInstance().UseUnsaved(saved);
            var restore = AudioEngine.EnsureInstance().ApplyPendingSettingsAsync();
            yield return Waits.Until(() => restore.IsCompleted, "The audio settings were still being put back.");
            Assert.That(restore.IsFaulted, Is.False, "The audio output was not put back: " + restore.Exception);
        }
        [UnityTest, Category("SpriteRendering")] public IEnumerator NativePlaybackAndTheDrawersActions() => ExercisePlayback(AudioBackend.BassSimple);

        [UnityTest]
        public IEnumerator MeasureNavigationSoundsOnceForKeyboardMouseAndTouch()
        {
            yield return StartPractice(AudioBackend.BassSimple, false);
            var menuAudio = play.pauseMenu.Sfx.GetComponent<AudioBus>();
            Assert.That(menuAudio.PreparedEffects, Is.EqualTo(2));
            Assert.That(menuAudio.EffectPlays, Is.Zero);
            yield return Press(Key.D);
            Assert.That(play.pauseMenu.SelectedIndex, Is.Zero);
            Assert.That(menuAudio.EffectPlays, Is.Zero, "The top of the list is silent.");
            yield return Press(Key.F);
            Assert.That(play.pauseMenu.Adjusting, Is.True, "Don opens the measure for ka to change.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(1), "Opening the row plays one don.");
            yield return Press(Key.D);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(1), "The first-measure boundary is silent.");
            yield return Press(Key.K);
            Assert.That(play.Practice.Progress.Measure, Is.EqualTo(1), "Ka changes the measure being adjusted.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(2), "One keyboard move plays one ka.");
            yield return Click(play.pauseMenu.measure.previous);
            Assert.That(play.Practice.Progress.Measure, Is.Zero);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(3), "One mouse move plays one ka.");
            Assert.That(play.pauseMenu.Adjusting, Is.False, "A tap changes the row at once, without adjusting it by ka.");
            yield return Tap(play.pauseMenu.measure.next);
            Assert.That(play.Practice.Progress.Measure, Is.EqualTo(1));
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(4), "One touch move plays one ka.");
            play.Practice.MoveMeasure(1);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(5));
            play.Practice.MoveMeasure(1);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(5), "The last-measure boundary is silent.");
            double bar = play.Practice.Progress.Target;
            play.Practice.Progress.PauseAt(bar + .5, GameTimeline.FrameTime);
            play.Practice.MoveMeasure(-1);
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(bar));
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(6), "Returning from mid-measure to its bar also plays ka.");
            Assert.That(play.hitAudio.IsAudioPlaying(), Is.False, "Browsing must not use the gameplay drum bus.");
            play.TogglePause();
            Assert.That(play.pauseMenu.IsClosing, Is.True, "With nothing being adjusted, the pause key chooses Start Practice.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(7), "Choosing it plays don once.");
            play.Practice.MoveMeasure(-1); play.Practice.StartAttempt();
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(bar));
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(7), "The closing menu takes no more practice input.");
            yield return Waits.Until(() => !play.pausePanel.activeSelf);
            Assert.That(play.pauseMenu.Sfx.gameObject.activeInHierarchy, Is.True);
        }

        [UnityTest]
        public IEnumerator SetupRowsSoundDonAndKaAndStartingSurvivesHidingTheDrawer()
        {
            yield return StartPractice(AudioBackend.BassSimple, false, Branched);
            var menu = play.pauseMenu;
            var menuAudio = menu.Sfx.GetComponent<AudioBus>();
            Assert.That(!menu.Adjusting && menu.SelectedIndex == 0, Is.True, "The menu opens on the measure, changing nothing yet.");
            yield return Press(Key.F);
            Assert.That(menu.Adjusting, Is.True);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(1), "Opening a row plays one don.");
            yield return Press(Key.F);
            Assert.That(menu.SelectedIndex == 0 && !menu.Adjusting, Is.True, "Keeping the value leaves the focus on its row.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(2), "Keeping the measure plays one don.");
            yield return Press(Key.K); yield return Press(Key.K);
            Assert.That(menu.SelectedIndex, Is.EqualTo(2), "Ka moves between the rows.");
            Assert.That(play.Practice.Progress.Measure, Is.Zero, "Ka changes nothing that don has not opened.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(4), "Moving the focus plays one ka.");
            yield return Press(Key.F);
            Assert.That(menu.Adjusting, Is.True);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(5), "Starting to adjust the route plays one don.");
            yield return Press(Key.K);
            Assert.That(play.Practice.Branch, Is.EqualTo(BranchRoute.Expert));
            yield return Press(Key.Escape);
            Assert.That(play.Practice.Branch, Is.EqualTo(BranchRoute.Normal), "The pause key puts the old value back.");
            Assert.That(menu.Adjusting || menu.IsClosing, Is.False, "Giving a change up neither keeps adjusting nor leaves the menu.");
            Assert.That(menu.SelectedIndex, Is.EqualTo(2));
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(7), "One ka for the change and one for giving it up.");
            yield return Press(Key.K);
            Assert.That(menu.SelectedIndex, Is.EqualTo(3), "Under the three setup rows is Start Practice.");
            yield return Tap(menu.resume);
            Assert.That(menu.IsClosing, Is.True);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(9), "A tap on Start Practice plays one don.");
            Assert.That(menu.Sfx.gameObject.activeInHierarchy, Is.True);
            play.Practice.MoveMeasure(1); play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.pausePanel.activeSelf);
            play.Practice.MoveMeasure(1); play.Practice.StartAttempt();
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(9), "Closing and rewinding ignore practice actions without sound.");
            Assert.That(menu.Sfx.gameObject.activeInHierarchy, Is.True, "Hiding the drawer must not silence the don it just played.");
            yield return Waits.Until(() => !play.IsPaused);
            Assert.That(play.Practice.Progress.Measure, Is.Zero);
            play.Practice.MoveMeasure(1); play.Practice.StartAttempt();
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(9), "Playback ignores practice actions without sound.");
            play.TogglePause();
            play.Practice.StartAttempt();
            Assert.That(menu.IsClosing, Is.False, "The opening frame cannot start the next attempt.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(9), "The opening-frame input lock is silent.");
        }

        IEnumerator ExercisePlayback(AudioBackend backend)
        {
            yield return StartPractice(backend, true, throughEntry: true);
            var menu = play.pauseMenu;
            Assert.That(play.pausePanel.activeSelf && menu.SelectedIndex == 0 && !menu.Adjusting, Is.True, "Practice opens on the drawer, on the measure.");
            Assert.That(menu.routes[0].gameObject.activeInHierarchy, Is.False, "A chart without branches has no route row.");
            Assert.That(menu.resume.GetComponentInChildren<TMP_Text>().text, Is.EqualTo(L10n.Get("Play", "practice.start")));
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
            Assert.That(menu.SelectedIndex == 1 && menu.Adjusting, Is.True, "Don on the speed row starts adjusting it.");
            yield return Press(Key.D); yield return Press(Key.D);
            Assert.That(play.Practice.Progress.Speed, Is.EqualTo(0.8));
            Assert.That(menu.speed.value.text, Is.EqualTo("0.8×"));
            Assert.That(menu.measure.value.text, Is.EqualTo("2 / 3"));
            TestCapture.Capture("PracticeSpeed-" + backend + ".png");
            yield return Press(Key.J);
            Assert.That(menu.SelectedIndex == 1 && !menu.Adjusting, Is.True, "Keeping the speed leaves the focus on it.");
            yield return Press(Key.K);
            Assert.That(menu.SelectedIndex, Is.EqualTo(2));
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
            Assert.That(menu.SelectedIndex == 0 && !menu.Adjusting, Is.True, "After a restart the menu is where it opens.");
            Assert.That(play.music.IsAudioPlaying(), Is.False);
            menu.back.onClick.Invoke();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene && !SceneSwitcher.Instance.IsInputBlocked);
            Assert.That(SceneSwitcher.Instance.PracticeMode, Is.True, "Another song must still enter practice.");
            Assert.That(SceneSwitcher.Instance.ResultOf(0), Is.Null);
        }
        [UnityTest, Category("SpriteRendering")]
        public IEnumerator FinishedPracticePreservesTimingReviewUntilTheNextAttempt()
        {
            yield return StartPractice(AudioBackend.BassSimple, false, Plain.Replace("#START", "#START\n#SCROLL 0.3"));
            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            var completed = play.Session;
            completed.Hit(false, completed.Chart.Notes[0].Time - .008);
            var settingsManager = SettingManager.EnsureInstance();
            var settings = settingsManager.Settings.Clone();
            settings.play.practiceTimingReview = false;
            settingsManager.Set(settings);
            // Let the remaining notes miss and exercise Finish(), rather than manually pausing.
            yield return Waits.Until(() => play.IsPaused);
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(play.Practice.Progress.First));
            Assert.That(play.Session, Is.SameAs(completed), "The completed attempt stays until the next one starts.");
            Assert.That(play.Lane1.Shown.HitTimings, Is.Empty, "The browsing session must not inherit judgments.");
            Assert.That(play.practiceView.judgments.Text(0), Is.EqualTo(completed.Good.ToString()),
                "Song end must keep the completed attempt's counts on the HUD.");
            Assert.That(SceneSwitcher.Instance.ResultOf(0), Is.Null);
            Assert.That(play.firstLane.noteLayer.GetComponentsInChildren<TMP_Text>(true)
                .Any(t => t.name == "PracticeTiming" && t.gameObject.activeInHierarchy), Is.False);
            settings.play.practiceTimingReview = true;
            settingsManager.Set(settings);
            yield return new WaitForSecondsRealtime(.15f);
            Canvas.ForceUpdateCanvases();
            var hit = play.NoteRoot(0).Find("PracticeTiming").GetComponent<TMP_Text>();
            var missed = play.NoteRoot(1).Find("PracticeTiming").GetComponent<TMP_Text>();
            Assert.That(hit.gameObject.activeInHierarchy, Is.True, "Song end must preserve the completed attempt's review.");
            Assert.That(hit.text, Is.EqualTo("-8"));
            Assert.That(hit.rectTransform.anchoredPosition.y, Is.EqualTo(-72));
            Assert.That(missed.gameObject.activeInHierarchy, Is.True);
            Assert.That(missed.text, Is.EqualTo("×"));
            Assert.That(missed.color, Is.EqualTo((Color)new Color32(200, 200, 200, 255)));
            TestCapture.Capture("PracticeTimingReviewAfterFinish.png");
            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            Assert.That(play.firstLane.noteLayer.GetComponentsInChildren<TMP_Text>(true)
                .Where(t => t.name == "PracticeTiming").All(t => !t.gameObject.activeInHierarchy), Is.True,
                "Starting another attempt must clear the completed attempt's review.");
            yield return Press(Key.Escape);
            Assert.That(play.firstLane.noteLayer.GetComponentsInChildren<TMP_Text>(true)
                .Where(t => t.name == "PracticeTiming").All(t => !t.gameObject.activeInHierarchy), Is.True,
                "Pausing a fresh attempt must not restore the completed attempt's review.");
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
            Assert.That(play.pauseMenu.buttons.Length, Is.EqualTo(4));
            Assert.That(play.pauseMenu.buttons[2], Is.SameAs(play.pauseMenu.modeSwitch));
            Assert.That(play.pauseMenu.modeSwitch.interactable, Is.True);
            Assert.That(play.pauseMenu.modeSwitch.GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo(L10n.Get("Play", "pause.switchToNormal")));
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
            Assert.That(play.pauseMenu.modeSwitch.GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo(L10n.Get("Play", "pause.switchToPractice")));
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
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.view.ModeLabel.text, Is.EqualTo(L10n.Get("Menu", "select.practiceMode")));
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
            Assert.That(Object.FindAnyObjectByType<SongSelectScene>().view.ModeLabel, Is.Null, "Normal play is the default and shows no mode.");
            Assert.That(ScoreStore.Shared.Get(song.name, Difficulty.Oni), Is.Null);
        }
        [UnityTest]
        public IEnumerator SongOptionsRemakeThePreviewedChartAndTheDrawerScrollsToThem()
        {
            optionsFile = System.IO.Path.Combine(Application.temporaryCachePath, "practice-options-test.json");
            if (System.IO.File.Exists(optionsFile)) System.IO.File.Delete(optionsFile);
            PlayOptions.Shared = PlayOptions.Load(optionsFile);
            yield return StartPractice(AudioBackend.BassSimple, false, "TITLE:Practice Test\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1212,\n1111,\n2222,\n#END");
            var menu = play.pauseMenu;
            var options = play.Lane1.Options;
            var badges = play.firstLane.modifierBadges;
            Assert.That(options, Is.Not.SameAs(PlayOptions.Shared), "Practice changes a copy of the player's options.");
            Assert.That(badges.Count, Is.Zero);
            var viewport = menu.GetComponentsInChildren<UnityEngine.UI.RectMask2D>().Single(m => m.name == "Rows").rectTransform;
            var neiroRow = (RectTransform)menu.Option(OptionRow.Neiro).value.transform.parent;
            Assert.That(PracticeMode.OptionRows.All(row => menu.Option(row) != null), Is.True, "Practice offers the select screen's options.");
            Assert.That(menu.Option(OptionRow.Auto), Is.Not.Null, "オート is one of them.");
            Assert.That(Inside(neiroRow, viewport), Is.False, "The drawer is taller than the stage: the last option starts out of view.");
            var list = (RectTransform)viewport.Find("List");
            yield return Wheel(viewport, -1);
            yield return Waits.Until(() => list.anchoredPosition.y > 0, "The wheel scrolls the rows, as on the settings page.");
            Assert.That(menu.SelectedIndex, Is.Zero, "Scrolling moves no focus.");

            // Measure, speed, Start Practice, restart, the mode switch and オート come first.
            int speedRow = menu.modeSwitch.interactable ? 6 : 5;
            for (int i = 0; i < speedRow; i++) yield return Press(Key.K);
            Assert.That(menu.SelectedIndex, Is.EqualTo(speedRow));
            var chart = play.Session.Chart;
            double scroll = chart.Notes[0].ScrollX;
            yield return Press(Key.F);
            Assert.That(menu.Adjusting, Is.True);
            yield return Press(Key.K);
            Assert.That(options.speed, Is.EqualTo(11));
            Assert.That(menu.Option(OptionRow.Speed).value.text, Is.EqualTo("1.1"));
            Assert.That(play.Session.Chart, Is.Not.SameAs(chart), "A new speed makes the chart again.");
            Assert.That(play.Session.Chart.Notes[0].ScrollX, Is.EqualTo(scroll * 1.1).Within(1e-9));
            Assert.That(play.Lane1.Shown.Chart, Is.SameAs(play.Session.Chart), "The paused lane previews the new chart.");
            Assert.That(badges.Count, Is.EqualTo(1), "The lane's badges follow: x1.1 has one.");
            yield return Press(Key.Escape);
            Assert.That(options.speed, Is.EqualTo(PlayOptions.DefaultSpeed), "The pause key puts the old speed back.");
            Assert.That(play.Session.Chart, Is.SameAs(chart), "Giving the change up returns to the chart played before.");
            Assert.That(menu.IsClosing, Is.False);
            Assert.That(badges.Count, Is.Zero, "The badge goes with the change.");

            play.Practice.StepOption(OptionRow.Display, 1);
            Assert.That(badges.Count, Is.EqualTo(1), "ドロン has a badge.");
            play.Practice.StepOption(OptionRow.Random, 1);
            Assert.That(badges.Count, Is.EqualTo(2), "ランダム has a badge.");
            play.Practice.StepOption(OptionRow.Random, -1);
            play.Practice.StepOption(OptionRow.Display, 1);
            Assert.That(badges.Count, Is.Zero);

            play.Practice.StepOption(OptionRow.Inverse, 1);
            Assert.That(badges.Count, Is.EqualTo(1), "あべこべ has a badge.");
            Assert.That(options.inverse, Is.True);
            Assert.That(play.Session.Chart.Notes.Select(n => n.Kind).Take(4),
                Is.EqualTo(new[] { NoteKind.Ka, NoteKind.Don, NoteKind.Ka, NoteKind.Don }), "あべこべ swaps the colours.");
            play.Practice.StepOption(OptionRow.Neiro, 1);
            Assert.That(options.neiro, Is.EqualTo(1));
            Assert.That(play.Lane1.Don, Is.SameAs(play.hitSounds.don[1]), "The 音色 changes the drum sounds at once.");

            for (int i = 0; i < 4; i++) yield return Press(Key.K);
            Assert.That(menu.SelectedIndex, Is.EqualTo(speedRow + 4), "The focus walks down to the 音色.");
            yield return Waits.Until(() => Inside(neiroRow, viewport), "The list scrolls to keep the focused row in view.");
            TestCapture.Capture("PracticeSongOptions.png");

            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            Assert.That(play.Session.Chart.Notes[0].Kind, Is.EqualTo(NoteKind.Ka), "The attempt plays the remade chart.");
            yield return Press(Key.Escape);
            play.Back();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name != SceneSwitcher.PracticeScene && !SceneSwitcher.Instance.IsInputBlocked);
            Assert.That(System.IO.File.Exists(optionsFile), Is.False, "Nothing changed in practice is saved.");
            Assert.That(PlayOptions.Shared.inverse, Is.False, "The next play has the player's own options.");
            Assert.That(PlayOptions.Shared.neiro, Is.Zero);
        }

        /// <summary>オート from the drawer only strikes the drum: the attempt is timed and reviewed like any other.</summary>
        [UnityTest]
        public IEnumerator AutoIsSwitchedInTheDrawerAndItsAttemptIsReviewed()
        {
            yield return StartPractice(AudioBackend.BassSimple, false);
            var menu = play.pauseMenu;
            var badges = play.firstLane.modifierBadges;
            var chart = play.Session.Chart;
            Assert.That(play.Lane1.AutoPlay, Is.False);
            play.Practice.StepOption(OptionRow.Auto, 1);
            Assert.That(play.Lane1.AutoPlay, Is.True);
            Assert.That(menu.Option(OptionRow.Auto).value.text, Is.EqualTo(L10n.Get("Menu", "options.on")));
            Assert.That(badges.Count, Is.EqualTo(1), "The オート badge shows at once.");
            Assert.That(badges.GetComponentsInChildren<UnityEngine.UI.Image>().First(i => i.enabled).sprite, Is.SameAs(badges.auto));
            Assert.That(play.Session.Chart, Is.SameAs(chart), "オート leaves the chart as it is.");
            Assert.That(PlayOptions.Shared.auto, Is.False, "The player's own option is untouched.");

            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            var attempt = play.Session;
            yield return Waits.Until(() => attempt.Good >= 2);
            Assert.That(play.firstLane.timingFeedback.label.text, Is.EqualTo("+0ms"), "Its strikes are timed like the player's.");
            yield return Press(Key.Escape);
            yield return MenuOpen();
            play.Practice.StepOption(OptionRow.Auto, 1);
            Assert.That(play.Lane1.AutoPlay, Is.False);
            Assert.That(badges.Count, Is.Zero);
            play.Practice.MoveMeasure(-1); play.Practice.MoveMeasure(-1);
            yield return Scrolled();
            var label = play.NoteRoot(0).Find("PracticeTiming").GetComponent<TMP_Text>();
            Assert.That(label.gameObject.activeInHierarchy, Is.True, "The review stays up when オート is switched after the attempt.");
            Assert.That(label.text, Is.EqualTo("+0"));
            TestCapture.Capture("PracticeAutoReview.png");

            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            yield return Waits.Until(() => play.Session.Bad >= 1);
            Assert.That(play.Session.Good, Is.Zero, "The next attempt is the player's to strike.");
        }

        /// <summary>Turns the mouse wheel over the middle of `over` (negative: towards the player, down the list).</summary>
        IEnumerator Wheel(RectTransform over, float notches)
        {
            var screen = RectTransformUtility.WorldToScreenPoint(over.GetComponentInParent<Canvas>().rootCanvas.worldCamera, over.TransformPoint(over.rect.center));
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }); yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screen, scroll = new Vector2(0, notches * 120) }); yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }); yield return null;
        }

        /// <summary>Whether `row` lies wholly within `viewport` on screen.</summary>
        static bool Inside(RectTransform row, RectTransform viewport)
        {
            var a = new Vector3[4]; var b = new Vector3[4];
            row.GetWorldCorners(a); viewport.GetWorldCorners(b);
            return a[0].y >= b[0].y - 0.01f && a[1].y <= b[1].y + 0.01f;
        }

        const string Plain = "TITLE:Practice Test\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1111,\n1111,\n1111,\n#END";
        [UnityTest, Category("SpriteRendering")]
        public IEnumerator PausedPracticeShowsNoteTimingAboveAndBelowDenseNotes()
        {
            yield return StartPractice(AudioBackend.BassSimple, false,
                "TITLE:Timing Review\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n#SCROLL 0.3\n1111111111111111,\n1111,\n1111,\n#END");
            Assert.That(play.firstLane.noteLayer.GetComponentsInChildren<TMP_Text>(true)
                .Any(t => t.name == "PracticeTiming" && t.gameObject.activeInHierarchy), Is.False);
            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            var attempt = play.Session;
            var hitIndices = Enumerable.Range(0, 12).Where(i => i != 3 && i != 8).ToArray();
            foreach (int i in hitIndices)
                attempt.Hit(false, attempt.Chart.Notes[i].Time + (i % 2 == 0 ? .012 : -.008));
            Assert.That(attempt.HitTimings.Count, Is.EqualTo(hitIndices.Length));
            yield return Press(Key.Escape);
            Assert.That(play.IsPaused, Is.True);
            Assert.That(play.pausePanel.activeSelf && play.pauseMenu.SelectedIndex == 0, Is.True, "Escape stops the attempt on the drawer, on the measure.");
            Assert.That(play.Lane1.Shown.HitTimings.Count, Is.Zero, "Review must not carry judgments into the browsing session.");
            // The synthetic judgments were seeded during preparation; browse to their measure.
            var browsingSession = play.Lane1.Shown;
            play.Practice.MoveMeasure(1);
            yield return Scrolled();
            Canvas.ForceUpdateCanvases();
            Assert.That(play.Lane1.Shown, Is.SameAs(browsingSession), "Measure browsing must not rebuild chart-sized judgment state.");
            var labels = hitIndices.Select(i => play.NoteRoot(i).Find("PracticeTiming").GetComponent<TMP_Text>()).ToArray();
            for (int i = 0; i < labels.Length; i++)
            {
                Assert.That(labels[i].gameObject.activeInHierarchy, Is.True);
                Assert.That(labels[i].text, Is.EqualTo(hitIndices[i] % 2 == 0 ? "+12" : "-8"));
                Assert.That(labels[i].color, Is.EqualTo(hitIndices[i] % 2 == 0 ? TimingOffsetText.LateColor : TimingOffsetText.EarlyColor));
                Assert.That(labels[i].rectTransform.anchoredPosition.x, Is.Zero, "Labels stay attached to their own note.");
                Assert.That(labels[i].rectTransform.anchoredPosition.y, Is.EqualTo(hitIndices[i] % 2 == 0 ? 72 : -72),
                    "Late hits appear above their note and early hits below it.");
                Assert.That(labels[i], Is.TypeOf<TextMeshPro>(), "Timing shares the note's world-space sorting group.");
            }
            foreach (int missed in new[] { 3, 8 })
            {
                var label = play.NoteRoot(missed).Find("PracticeTiming").GetComponent<TMP_Text>();
                Assert.That(label.gameObject.activeInHierarchy, Is.True);
                Assert.That(label.text, Is.EqualTo("×"));
                Assert.That(label.color, Is.EqualTo((Color)new Color32(200, 200, 200, 255)));
                Assert.That(label.rectTransform.anchoredPosition.y, Is.EqualTo(72));
            }
            Assert.That(play.NoteRoot(12).Find("PracticeTiming")?.gameObject.activeSelf ?? false, Is.False,
                "An unhit note has no timing value.");
            TestCapture.Capture("PracticeTimingReview.png");
            yield return new WaitForSecondsRealtime(.6f);
            Assert.That(labels.All(t => t.gameObject.activeInHierarchy), Is.True, "Review does not fade like live hit feedback.");
            play.Practice.MoveMeasure(1); yield return Scrolled();
            play.Practice.MoveMeasure(-1); yield return Scrolled();
            Assert.That(play.NoteRoot(0).Find("PracticeTiming").GetComponent<TMP_Text>().text, Is.EqualTo("+12"),
                "Browsing measures must preserve the last attempt's review.");
            Assert.That(play.NoteRoot(0).Find("PracticeTiming").GetComponent<TMP_Text>().rectTransform.anchoredPosition.y,
                Is.EqualTo(72), "Returning to an earlier measure preserves the above/below assignment.");
            Assert.That(play.NoteRoot(1).Find("PracticeTiming").GetComponent<TMP_Text>().rectTransform.anchoredPosition.y,
                Is.EqualTo(-72));
            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            Assert.That(play.firstLane.noteLayer.GetComponentsInChildren<TMP_Text>(true)
                .Where(t => t.name == "PracticeTiming").All(t => !t.gameObject.activeInHierarchy), Is.True,
                "Starting the next attempt hides the old review, including pooled notes.");
            yield return Press(Key.Escape);
            Assert.That(play.firstLane.noteLayer.GetComponentsInChildren<TMP_Text>(true)
                .Where(t => t.name == "PracticeTiming").All(t => !t.gameObject.activeInHierarchy), Is.True,
                "Pausing a new attempt with no hits must not show the previous attempt's values.");
        }
        [UnityTest]
        public IEnumerator LastAttemptStatsStayUntilTheNextAttemptStarts()
        {
            yield return StartPractice(AudioBackend.BassSimple, false,
                "TITLE:Practice Test\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n#SCROLL 0.3\n1110,\n5008,\n1111,\n#END");
            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            var attempt = play.Session;
            var notes = attempt.Chart.Notes;
            attempt.Hit(false, notes[0].Time + .09);
            attempt.Hit(false, notes[1].Time);
            attempt.Hit(false, notes[2].Time + .05);
            attempt.Hit(false, notes[3].Time + .01);
            Assert.That((attempt.Good, attempt.Ok, attempt.Bad, attempt.Rolls), Is.EqualTo((1, 1, 1, 1)));
            string score = play.firstLane.scoreCounter.Text;
            int combo = play.Lane1.DisplayCombo;
            double gauge = play.Lane1.GaugePoints;
            Assert.That(score, Is.Not.EqualTo("0"));
            Assert.That(combo, Is.GreaterThan(0));
            Assert.That(gauge, Is.GreaterThan(0));
            void AssertAttemptShown()
            {
                AssertShownStats(score, "1", "1", "1", "1");
                Assert.That(play.Session, Is.SameAs(attempt));
                Assert.That(play.Lane1.DisplayCombo, Is.EqualTo(combo));
                Assert.That(play.Lane1.GaugePoints, Is.EqualTo(gauge));
            }

            yield return Press(Key.Escape);
            Assert.That(play.IsPaused, Is.True);
            Assert.That(play.Lane1.Shown, Is.Not.SameAs(attempt));
            Assert.That(play.Lane1.Shown.Good, Is.Zero, "The browsing session must not inherit judgments.");
            AssertAttemptShown();

            yield return null;
            play.Practice.MoveMeasure(1);
            yield return null;
            AssertAttemptShown();

            play.Practice.StartAttempt();
            AssertAttemptShown();
            yield return Waits.Until(() => !play.pausePanel.activeSelf);
            Assert.That(play.Session, Is.Not.SameAs(attempt));
            Assert.That(play.Lane1.Preview, Is.Null);
            AssertShownStats("0", "0", "0", "0", "0");
            Assert.That(play.Lane1.DisplayCombo, Is.Zero);
            Assert.That(play.Lane1.GaugePoints, Is.Zero);
            yield return Waits.Until(() => !play.IsPaused);
            AssertShownStats("0", "0", "0", "0", "0");
        }
        void AssertShownStats(string score, string good, string ok, string bad, string rolls)
        {
            Assert.That(play.firstLane.scoreCounter.Text, Is.EqualTo(score));
            // Practice's judge counter is the one in the corner; the lane's is hidden and not updated.
            var panel = play.practiceView.judgments;
            Assert.That((panel.Text(0), panel.Text(1), panel.Text(2), panel.Text(3)), Is.EqualTo((good, ok, bad, rolls)));
        }
        /// <summary>
        /// YataiDON draws its JudgeCounter in the bottom-left corner in practice, where the practice stage
        /// has no picture, and the speed and measure in the band under the lane. Play.Practice keeps a larger
        /// copy of the lane's counter in that corner, flush with the stage's picture (x 489, y 588 of the
        /// 1920 × 1080 viewport), with 良率 on top and each judgement's share beside its count; and
        /// 曲テンポ / 小節 in the band (y 540 to 588) above it.
        /// </summary>
        [UnityTest]
        public IEnumerator JudgementPanelFillsTheCornerThePracticeStageLeavesEmpty()
        {
            // An empty second measure (a GOGO section): the attempt can play into it without judging anything more.
            yield return StartPractice(AudioBackend.BassSimple, false,
                Plain.Replace("#START\n1111,\n1111,", "#START\n1111,\n#GOGOSTART\n0000,\n#GOGOEND"));
            var panel = play.practiceView.judgments;
            Assert.That(panel, Is.Not.Null);
            Assert.That(panel, Is.Not.SameAs(play.firstLane.judgeCounter));
            Assert.That(panel.digits, Is.EqualTo(play.firstLane.judgeCounter.digits));
            Assert.That(panel.shares, Has.Length.EqualTo(3));
            // Viewport rects from its top-left corner, y down.
            var viewport = (RectTransform)panel.transform.parent.parent;
            Rect InViewport(Transform t)
            {
                var corners = new Vector3[4];
                ((RectTransform)t).GetWorldCorners(corners);
                Vector2 min = viewport.InverseTransformPoint(corners[0]), max = viewport.InverseTransformPoint(corners[2]);
                var top = viewport.rect.yMax;
                return Rect.MinMaxRect(min.x - viewport.rect.xMin, top - max.y, max.x - viewport.rect.xMin, top - min.y);
            }
            var box = InViewport(panel.transform);
            Assert.That(new[] { box.xMin, box.yMin, box.xMax, box.yMax }, Is.EqualTo(new[] { 0f, 588f, 489f, 1080f }).Within(.01f));
            var view = play.practiceView;
            var band = InViewport(view.tempoValue.transform.parent);
            Assert.That(new[] { band.xMin, band.yMin, band.yMax }, Is.EqualTo(new[] { 0f, 540f, 588f }).Within(.01f));
            Assert.That((view.tempoValue.text, view.measureValue.text), Is.EqualTo(("1.0×", "1 / 3")));
            Assert.That(play.firstLane.judgeCounter.gameObject.activeInHierarchy, Is.False, "The corner panel replaces the counter beside the Don.");
            // The progress bar in the band, right of the panel: nothing played yet, the cursor on the first bar.
            var track = InViewport(view.progressNow.parent);
            Assert.That(new[] { track.xMin, track.yMin, track.yMax }, Is.EqualTo(new[] { 501f, 551f, 578f }).Within(.01f));
            Assert.That((view.ProgressNow, view.ProgressMax), Is.EqualTo((0f, 0f)));
            var chart = play.Session.Chart;
            double first = chart.Bars[0].Time, gogo = chart.Gogos.First(g => g.On).Time;
            Assert.That(view.GogoMarkers, Has.Count.EqualTo(1));
            Assert.That(view.GogoMarkers[0].anchorMin.x, Is.EqualTo((gogo - first) / (chart.Duration - first)).Within(1e-4));
            // The marker's pivot is its spike's tip: on the GOGO start, at the track's bottom edge.
            Vector2 tip = viewport.InverseTransformPoint(view.GogoMarkers[0].position);
            Assert.That(tip.x - viewport.rect.xMin, Is.EqualTo(track.xMin + (float)((gogo - first) / (chart.Duration - first)) * track.width).Within(.5f));
            Assert.That(viewport.rect.yMax - tip.y, Is.EqualTo(track.yMax).Within(.5f));
            Assert.That(panel.transform.parent.GetChild(0), Is.SameAs(panel.transform), "Under the touch drum and the rest of the HUD.");
            Assert.That((panel.Text(0), panel.RateText, panel.ShareText(0)), Is.EqualTo(("0", "100.0", "0.0")));

            play.Practice.MoveMeasure(1); yield return Scrolled();
            Assert.That(view.measureValue.text, Is.EqualTo("2 / 3"), "Paused, the band follows the cursor.");
            play.Practice.MoveMeasure(-1); yield return Scrolled();
            yield return Press(Key.DownArrow);
            yield return Press(Key.LeftArrow);
            Assert.That(view.tempoValue.text, Is.EqualTo("0.9×"));
            yield return Press(Key.RightArrow);
            Assert.That(view.tempoValue.text, Is.EqualTo("1.0×"));
            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            var attempt = play.Session;
            var notes = attempt.Chart.Notes;
            Assert.That(view.measureValue.text, Is.EqualTo("1 / 3"));
            attempt.Hit(false, notes[0].Time);
            attempt.Hit(false, notes[1].Time);
            attempt.Hit(false, notes[2].Time + 0.07);   // outside 良, inside 可
            attempt.Advance(notes[3].Time + 0.5, false); // the fourth times out
            yield return Waits.Until(() => play.SongTime > attempt.Chart.Bars[1].Time + .05);
            Assert.That(view.measureValue.text, Is.EqualTo("2 / 3"), "Playing, the band follows the measure being played.");
            Assert.That(view.ProgressNow, Is.EqualTo((play.SongTime - first) / (chart.Duration - first)).Within(.05));
            Assert.That(view.ProgressMax, Is.GreaterThanOrEqualTo(view.ProgressNow - 1e-4f));
            float played = view.ProgressMax;
            Assert.That((attempt.Good, attempt.Ok, attempt.Bad), Is.EqualTo((2, 1, 1)));
            yield return Press(Key.Escape);
            Assert.That(play.IsPaused, Is.True);
            AssertShownStats(play.firstLane.scoreCounter.Text, "2", "1", "1", "0");
            Assert.That(view.ProgressMax, Is.GreaterThanOrEqualTo(played), "The furthest played stays when the attempt stops.");
            // 良率 (2 + 1 / 2) / 4 = 62.5; the shares 2 / 4, 1 / 4, 1 / 4.
            Assert.That(panel.RateText, Is.EqualTo("62.5"));
            Assert.That(new[] { panel.ShareText(0), panel.ShareText(1), panel.ShareText(2) },
                Is.EqualTo(new[] { "50.0", "25.0", "25.0" }));
            var share = panel.shares[0];
            Assert.That(share.Find("Glyph5").GetComponent<UnityEngine.UI.Image>().sprite, Is.SameAs(panel.ratePercent));
            TestCapture.Capture("PracticeJudgments.png");
        }

        [UnityTest]
        public IEnumerator AFirstTapOnlyGivesARowTheFocus()
        {
            yield return StartPractice(AudioBackend.BassSimple, false);
            var menu = play.pauseMenu;
            var menuAudio = menu.Sfx.GetComponent<AudioBus>();
            Assert.That(menu.SelectedIndex, Is.Zero);
            yield return Click(menu.resume);
            Assert.That(menu.IsClosing, Is.False, "A tap on a row without the focus does not choose it.");
            Assert.That(menu.SelectedIndex, Is.EqualTo(2), "Under measure and speed is Start Practice.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(1), "Taking the focus plays one ka.");
            yield return Click(menu.speed.next);
            Assert.That(menu.SelectedIndex == 1 && play.Practice.Progress.Speed == 1.0, Is.True, "The first tap on an arrow only focuses its row.");
            yield return Click(menu.speed.next);
            Assert.That(play.Practice.Progress.Speed, Is.EqualTo(1.1), "On the focused row an arrow changes the value.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(3));
            var measureRow = menu.measure.value.transform.parent;
            yield return Click(measureRow, 0.15f);
            Assert.That(menu.SelectedIndex == 0 && !menu.Adjusting, Is.True, "A tap on a setup row's name focuses it.");
            yield return Click(measureRow, 0.15f);
            Assert.That(menu.Adjusting, Is.True, "A tap on the focused setup row opens it, like don.");
            // Back is under the song options, scrolled out of view; Restart is in view.
            yield return Click(menu.restart);
            Assert.That(menu.SelectedIndex == 3 && !menu.Adjusting, Is.True, "Tapping elsewhere keeps the value and moves the focus.");
            Assert.That(SceneSwitcher.Instance.IsSwitching || menu.IsClosing, Is.False);
            yield return Click(menu.resume); yield return Click(menu.resume);
            Assert.That(menu.IsClosing, Is.True, "A tap on the focused action chooses it.");
        }

        /// <summary>Misses would select 普通 at both branches; practice must keep the menu's route instead.</summary>
        const string Branched = "TITLE:Practice Test\nBPM:240\nCOURSE:Oni\nLEVEL:1\n#START\n1111,\n1111,\n#BRANCHSTART p,10,20\n#N\n1111,\n#E\n2222,\n#M\n3333,\n#BRANCHEND\n#BRANCHSTART p,10,20\n#N\n1111,\n#E\n2222,\n#M\n#MEASURE 2/4\n33,\n33,\n#MEASURE 4/4\n#BRANCHEND\n1111,\n#END";
        [UnityTest]
        public IEnumerator TheRouteRowFixesTheRoute()
        {
            yield return StartPractice(AudioBackend.BassSimple, false, Branched);
            var menu = play.pauseMenu;
            Assert.That(menu.routes.All(route => route.gameObject.activeInHierarchy), Is.True, "A chart with branches has the route row.");
            Assert.That(menu.routes.Select(route => route.GetComponentInChildren<TMP_Text>().text), Is.EqualTo(
                new[] { "practice.branch.normal", "practice.branch.expert", "practice.branch.master" }.Select(key => L10n.Get("Play", key))));
            Assert.That(play.Practice.Branch, Is.EqualTo(BranchRoute.Normal));
            int bars = play.Practice.Progress.Count;
            play.Practice.StepBranch(-1);
            Assert.That(play.Practice.Branch, Is.EqualTo(BranchRoute.Normal), "The route list stops at 普通.");
            yield return Click(menu.routes[2]);
            Assert.That(play.Practice.Branch, Is.EqualTo(BranchRoute.Normal), "The first tap only gives the route row the focus.");
            yield return Click(menu.routes[2]);
            Assert.That(play.Practice.Branch, Is.EqualTo(BranchRoute.Master), "A tap takes its route, past the one between.");
            play.Practice.StepBranch(1);
            Assert.That(play.Practice.Branch, Is.EqualTo(BranchRoute.Master), "The route list stops at 達人.");
            Assert.That(play.Practice.Progress.Count, Is.EqualTo(bars + 1), "達人's two half measures replace one bar line list entry.");
            yield return Click(menu.routes[1]);
            Assert.That(play.Practice.Branch, Is.EqualTo(BranchRoute.Expert));
            Assert.That(play.Practice.Progress.Count, Is.EqualTo(bars));
            var notes = play.Session.Chart.Notes;
            Assert.That(notes.Where(n => n.BranchId >= 0).All(n => play.Lane1.Shown.IsPracticePreviewActive(n) == (n.Route == BranchRoute.Expert)), Is.True);
            play.Practice.MoveMeasure(1);
            Assert.That(play.Practice.Progress.Target, Is.EqualTo(1));
            yield return Scrolled();
            play.Practice.StartAttempt();
            yield return Waits.Until(() => !play.IsPaused);
            yield return Waits.Until(() => play.Session.BranchHistory.Count == 2);
            Assert.That(play.Session.BranchHistory, Is.EqualTo(new[] { BranchRoute.Expert, BranchRoute.Expert }));
            Assert.That(play.Session.CurrentBranch, Is.EqualTo(BranchRoute.Expert));
            // A new pause opens on the measure again and keeps the chosen route.
            play.TogglePause(); yield return null;
            Assert.That(menu.SelectedIndex == 0 && !menu.Adjusting, Is.True);
            Assert.That(play.Practice.Branch, Is.EqualTo(BranchRoute.Expert));
        }
        /// <summary>
        /// Opens Play.Practice on `chart` with the audio backend applied, paused with its menu open.
        /// </summary>
        /// <param name="throughEntry">
        /// Walks Entry's 練習モード board, the song select and the curtain, for the tests about that
        /// route or about going back to the song select; the others open the scene directly.
        /// </param>
        IEnumerator StartPractice(AudioBackend backend, bool withAudio, string chart = Plain, bool timingReview = true, bool throughEntry = false)
        {
            var settings = new GameSettings(); settings.audio.backend = backend; settings.play.inputDelayMs = 0;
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
        /// <summary>The drawer has slid in: its buttons are where a pointer will find them.</summary>
        IEnumerator MenuOpen()
        {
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
        IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key)); yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
        }
        IEnumerator Tap(UnityEngine.UI.Button button)
        {
            // A device added this frame does not deliver this frame's events in the Editor.
            if (touchscreen == null) { touchscreen = InputSystem.AddDevice<Touchscreen>(); yield return null; }
            var rect = (RectTransform)button.transform;
            var screen = RectTransformUtility.WorldToScreenPoint(rect.GetComponentInParent<Canvas>().rootCanvas.worldCamera, rect.TransformPoint(rect.rect.center));
            InputSystem.QueueStateEvent(touchscreen, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = screen, pressure = 1 });
            yield return null;
            InputSystem.QueueStateEvent(touchscreen, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = screen });
            yield return null;
        }
    }
}

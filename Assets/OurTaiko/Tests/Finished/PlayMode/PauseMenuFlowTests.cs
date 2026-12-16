using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The pause menu in the real play scenes, opened and worked by keyboard, mouse and touch.
    /// TestScoreStore gives this assembly temporary scores, options and player information.
    /// </summary>
    public sealed class PauseMenuFlowTests
    {
        Keyboard keyboard;
        Mouse mouse;
        Touchscreen touchscreen;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;
        SongDefinition song;
        PlayScene play;
        DrumPad pad;
        int nextTouchId;
        GameSettings saved;

        [SetUp]
        public void SetUp()
        {
            originalBackground = InputSystem.settings.backgroundBehavior;
            originalEditorBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("PauseTestKeyboard");
            mouse = InputSystem.AddDevice<Mouse>("PauseTestMouse");
            touchscreen = InputSystem.AddDevice<Touchscreen>("PauseTestTouchscreen");
            keyboard.MakeCurrent();
            mouse.MakeCurrent();
            touchscreen.MakeCurrent();
            // These tests check a press on the very next frame.
            saved = SettingManager.EnsureInstance().Settings.Clone();
            var settings = saved.Clone();
            settings.play.inputDelayMs = 0;
            settings.play.singlePlayerDrumPad = true;
            SettingManager.EnsureInstance().UseUnsaved(settings);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (play != null) Object.Destroy(play.gameObject);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            if (song != null)
            {
                Object.Destroy(song.chart);
                // The test uses an imported clip; it is not owned by the test.
                Object.Destroy(song);
            }
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            if (touchscreen != null && touchscreen.added) InputSystem.RemoveDevice(touchscreen);
            InputSystem.settings.backgroundBehavior = originalBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
            if (saved != null) SettingManager.EnsureInstance().UseUnsaved(saved);
            saved = null;
        }

        [UnityTest, Category("SpriteRendering")]
        public IEnumerator PauseFreezesAudioAndNotesAndBlocksDrumsUntilFadeOutCompletes()
        {
            yield return StartPlay();
            Assert.That(play.music.IsAudioPlaying(), Is.True);
            Assert.That(pad.enabled, Is.True);
            play.TogglePause();
            float openingAt = Time.realtimeSinceStartup;
            double frozenTime = play.SongTime;
            double renderedTime = play.RenderedTime;
            Vector3 notePosition = play.NoteRoot(0).localPosition;
            Assert.That(play.IsPaused, Is.True, "Pause must freeze gameplay at the start of the fade.");
            Assert.That(pad.enabled, Is.False);
            Assert.That(play.music.IsAudioPlaying() || play.hitAudio.IsAudioPlaying(), Is.False);
            Assert.That(play.pausePanel.activeInHierarchy, Is.True);
            Assert.That(play.pauseMenu.group.alpha, Is.LessThan(0.01f));

            yield return Press(Key.K);
            var background = ScreenPoint((RectTransform)play.pausePanel.transform, new Vector2(0.05f, 0.85f));
            AssertMenuReceivesPointer(background);
            yield return Click(background);
            yield return Tap(background);
            yield return WaitUntil(() => play.pauseMenu.group.alpha >= 1, "Pause menu did not finish fading in.");
            Assert.That(Time.realtimeSinceStartup - openingAt, Is.GreaterThanOrEqualTo(PauseMenuView.OpenDuration - .02f),
                "The drawer slides in over its opening time.");
            var drawer = (RectTransform)play.pauseMenu.resume.transform.parent;
            var corners = new Vector3[4];
            drawer.GetWorldCorners(corners);
            var viewport = (RectTransform)drawer.parent;
            Assert.That(viewport.InverseTransformPoint(corners[0]).x - viewport.rect.xMin, Is.EqualTo(0).Within(.5f),
                "Open, the drawer stands at the stage's left edge.");
            Assert.That(viewport.InverseTransformPoint(corners[2]).x - viewport.rect.xMin, Is.EqualTo(PauseMenuView.Width).Within(.5f),
                "It is as wide as the HUD column, so the lane stays in view.");
            Assert.That(play.SongTime, Is.EqualTo(frozenTime));
            Assert.That(play.RenderedTime, Is.EqualTo(renderedTime));
            Assert.That(play.NoteRoot(0).localPosition, Is.EqualTo(notePosition));
            Assert.That(play.Session.Rolls, Is.Zero, "Paused drum keys and background pointers must not hit the roll.");
            Assert.That(play.firstLane.drumFlashes.Any(f => f.enabled), Is.False);
            Assert.That(play.hitAudio.IsAudioPlaying(), Is.False);
            Assert.That(pad.drum.localScale, Is.EqualTo(Vector3.one), "Disabled drum pads must not animate on pointer presses.");

            play.Resume();
            float closingAt = Time.realtimeSinceStartup;
            yield return null;
            Assert.That(play.pauseMenu.IsClosing, Is.True);
            Assert.That(play.IsPaused, Is.True);
            Assert.That(play.pauseMenu.group.blocksRaycasts, Is.True);
            Assert.That(pad.enabled, Is.False);
            // A drum key and a pointer press while the menu closes. Both are in before it has gone:
            // the shade is part-way through its fade, and nothing they would do happens until it ends.
            yield return Press(Key.F);
            yield return Click(background);
            Assert.That(play.pauseMenu.IsClosing, Is.True, "The presses came after the menu had closed: these frames took longer than its whole fade.");
            Assert.That(play.pauseMenu.group.alpha, Is.GreaterThan(0f).And.LessThan(1f), "Closing must also fade over 0.5 seconds.");
            while (play.pauseMenu.IsClosing)
            {
                Assert.That(play.IsPaused, Is.True, "Gameplay remains frozen while the closing menu is visible.");
                Assert.That(play.SongTime, Is.EqualTo(frozenTime));
                Assert.That(play.Session.Rolls, Is.Zero);
                Assert.That(pad.enabled, Is.False);
                yield return null;
            }
            yield return WaitUntil(() => !play.IsPaused, "Resume did not complete.");
            Assert.That(Time.realtimeSinceStartup - closingAt, Is.GreaterThanOrEqualTo(0.48f));
            Assert.That(play.Session.Rolls, Is.Zero, "A press made while the menu closed is not judged once the song goes on.");
            Assert.That(play.pausePanel.activeInHierarchy, Is.False);
            Assert.That(pad.enabled, Is.True);
            Assert.That(play.music.IsAudioPlaying(), Is.True);
            yield return Press(Key.F);
            Assert.That(play.Session.Rolls, Is.EqualTo(1), "The first new drum press after resume must be playable.");
        }

        [UnityTest, Category("SpriteRendering")]
        public IEnumerator TopmostMenuOwnsAllFourActionsAndKeyboardNavigation()
        {
            yield return StartPlay();
            yield return Press(Key.Escape);
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneSwitcher.GameScene), "Escape opens pause instead of leaving the song.");
            yield return WaitForOpen();
            var menu = play.pausePanel.transform;
            var buttons = new[] { play.pauseMenu.resume, play.pauseMenu.restart, play.pauseMenu.modeSwitch, play.pauseMenu.back };
            var labels = new[] { "pause.resume", "pause.restart", "pause.switchToPractice", "pause.backToSelect" }.Select(key => L10n.Get("Play", key)).ToArray();
            Assert.That(play.pauseMenu.buttons, Is.EqualTo(buttons), "Keyboard navigation follows the drawn order.");
            float previousY = float.PositiveInfinity;
            for (int i = 0; i < buttons.Length; i++)
            {
                Assert.That(buttons[i].transform.IsChildOf(menu), Is.True, "Every action belongs inside the pause menu.");
                Assert.That(buttons[i].GetComponentInChildren<TMP_Text>().text, Is.EqualTo(labels[i]).IgnoreCase);
                Assert.That(buttons[i].navigation.mode, Is.EqualTo(Navigation.Mode.None), "InputManager owns navigation; uGUI must not move twice.");
                Vector2 point = ScreenPoint((RectTransform)buttons[i].transform);
                Assert.That(point.y, Is.LessThan(previousY), "Actions must be ordered Resume, Restart, Switch to Practice, Back to Song Select.");
                previousY = point.y;
                AssertMenuReceivesPointer(point, buttons[i]);
            }
            Assert.That(play.pauseMenu.SelectedIndex, Is.Zero);
            Assert.That(play.pauseMenu.measure.previous.gameObject.activeInHierarchy || play.pauseMenu.routes[0].gameObject.activeInHierarchy,
                Is.False, "Practice's setup rows are not drawn in a normal play.");
            Assert.That(play.pauseMenu.Sfx, Is.Not.Null);
            Assert.That(play.pauseMenu.Sfx.transform.IsChildOf(play.pausePanel.transform), Is.False,
                "The menu's sounds live outside the panel, which Hide deactivates while a don may still ring.");
            var menuAudio = play.pauseMenu.Sfx.GetComponent<AudioBus>();
            Assert.That(menuAudio, Is.Not.Null);
            Assert.That(play.pauseMenu.don, Is.Not.Null);
            Assert.That(play.pauseMenu.ka, Is.Not.Null);
            Assert.That(menuAudio.PreparedEffects, Is.EqualTo(2), "Pause prepares its don and ka before the first press.");
            Assert.That(menuAudio.EffectPlays, Is.Zero, "Opening pause must not play a menu sound.");
            yield return Press(Key.DownArrow);
            Assert.That(play.pauseMenu.SelectedIndex, Is.EqualTo(1));
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(1), "Changing the selected action must play ka while gameplay stays paused.");
            Assert.That(play.music.IsAudioPlaying() || play.hitAudio.IsAudioPlaying(), Is.False);
            yield return Press(Key.UpArrow);
            Assert.That(play.pauseMenu.SelectedIndex, Is.Zero);
            yield return Press(Key.K);
            Assert.That(play.pauseMenu.SelectedIndex, Is.EqualTo(1));
            yield return Press(Key.D);
            Assert.That(play.pauseMenu.SelectedIndex, Is.Zero);
            yield return Press(Key.RightArrow);
            Assert.That(play.pauseMenu.SelectedIndex, Is.EqualTo(1));
            yield return Press(Key.LeftArrow);
            Assert.That(play.pauseMenu.SelectedIndex, Is.Zero);
            Assert.That(play.Session.Rolls, Is.Zero, "Menu drum-key navigation must not judge gameplay notes.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(6), "Each of the six moves plays ka once.");
            yield return Press(Key.J);
            Assert.That(play.pauseMenu.IsClosing, Is.True);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(7), "Confirming an action plays don.");
            yield return WaitUntil(() => !play.IsPaused, "Keyboard confirmation did not resume.");
            Assert.That(play.Session.Rolls, Is.Zero, "The confirm press must not leak into gameplay.");
            Assert.That(play.pausePanel.activeInHierarchy, Is.False);
            Assert.That(play.pauseMenu.Sfx.gameObject.activeInHierarchy, Is.True, "Hiding the panel must not silence the don it just played.");
        }

        [UnityTest, Category("SpriteRendering")]
        public IEnumerator MouseAndTouchCanOpenAndResumeTheMenu()
        {
            yield return StartPlay();
            var pauseRect = (RectTransform)play.pauseButton.transform;
            var fpsRect = pauseRect.parent.Find("FpsPanel") as RectTransform;
            Assert.That(pauseRect.rect.width, Is.EqualTo(pauseRect.rect.height));
            Assert.That(pauseRect.anchoredPosition.x + pauseRect.rect.width, Is.LessThan(fpsRect.anchoredPosition.x));
            Assert.That(play.pauseButton.GetComponentInChildren<TMP_Text>(), Is.Null, "The pause trigger is an icon, not a text button.");
            // It wears the round icon button's look (RoundButton), which the Button tints.
            Assert.That(pauseRect.Find("Face/PauseLeft"), Is.Not.Null);
            Assert.That(play.pauseButton.targetGraphic, Is.SameAs(pauseRect.Find("Face/Fill").GetComponent<UnityEngine.UI.Image>()));
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = ScreenPoint(pauseRect) }, hits);
            Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.SameAs(play.pauseButton), "The transparent centre of the circle must remain clickable.");
            hits.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = ScreenPoint(pauseRect, new Vector2(.02f, .02f)) }, hits);
            Assert.That(hits.Any(hit => hit.gameObject.GetComponentInParent<Button>() == play.pauseButton), Is.False, "The square corners are outside the round button.");
            TestCapture.Capture("CircularPauseButton.png");
            yield return Click(ScreenPoint((RectTransform)play.pauseButton.transform));
            yield return WaitForOpen();
            Assert.That(pad.enabled, Is.False);
            var menuAudio = play.pauseMenu.Sfx.GetComponent<AudioBus>();
            Assert.That(menuAudio.EffectPlays, Is.Zero);
            yield return Click(ScreenPoint((RectTransform)play.pauseMenu.resume.transform));
            Assert.That(play.pauseMenu.IsClosing, Is.True);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(1), "A mouse click on an action plays don.");
            yield return WaitUntil(() => !play.IsPaused, "Mouse click did not resume.");
            Assert.That(play.Session.Rolls, Is.Zero);

            yield return Tap(ScreenPoint((RectTransform)play.pauseButton.transform));
            yield return WaitForOpen();
            Assert.That(pad.enabled, Is.False);
            yield return Tap(ScreenPoint((RectTransform)play.pauseMenu.resume.transform));
            Assert.That(play.pauseMenu.IsClosing, Is.True);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(2), "A touch tap on an action plays don.");
            yield return WaitUntil(() => !play.IsPaused, "Touch tap did not resume.");
            Assert.That(play.Session.Rolls, Is.Zero, "Pointer menu clicks must never be drum hits.");
        }

        [UnityTest]
        public IEnumerator RestartAndBackWaitForTheFadeAndBackAlwaysReturnsToSongSelect()
        {
            yield return StartPlay();
            Assert.That(SceneSwitcher.Instance.ReturnScene, Is.EqualTo(SceneSwitcher.MenuScene),
                "This test deliberately starts at Entry to distinguish Song Select from the old return destination.");
            yield return Press(Key.Escape);
            yield return WaitForOpen();
            yield return Press(Key.DownArrow);
            var oldPlay = play;
            var restart = new SceneChange(oldPlay);
            float chosenAt = Time.realtimeSinceStartup;
            yield return Press(Key.Enter);
            Assert.That(oldPlay.pauseMenu.IsClosing, Is.True);
            Assert.That(oldPlay.pauseMenu.Sfx.GetComponent<AudioBus>().EffectPlays, Is.EqualTo(2), "Restart plays ka for the move and don for the choice.");
            Assert.That(restart.Came || SceneSwitcher.Instance.IsSwitching, Is.False, "Restart must wait for the menu to fade away.");
            Assert.That(Object.FindAnyObjectByType<PlayScene>(), Is.SameAs(oldPlay));
            yield return WaitUntil(() => restart.Came, "Restart did not change the scene.", 15);
            Assert.That(restart.MenuGone, Is.True, "Restart must wait for the menu to fade away.");
            Assert.That(restart.At - chosenAt, Is.GreaterThanOrEqualTo(0.48f), "The menu takes its whole fade before the scene changes.");
            yield return WaitUntil(() => oldPlay == null, "Restart did not reload the play scene.", 15);
            yield return WaitForScene(SceneSwitcher.GameScene);
            play = Object.FindAnyObjectByType<PlayScene>();
            pad = Object.FindAnyObjectByType<DrumPad>();
            Assert.That(play.Session.Chart.Title, Is.EqualTo("Pause Menu Test"));
            Assert.That(play.Session.Rolls, Is.Zero);
            Assert.That(play.SongTime, Is.LessThan(0), "Restart begins a new countdown.");
            Assert.That(play.IsPaused, Is.False);

            yield return Press(Key.Escape);
            yield return WaitForOpen();
            yield return Tap(ScreenPoint((RectTransform)play.pauseMenu.back.transform));
            Assert.That(play.pauseMenu.IsClosing, Is.False, "The first tap on Back only gives it the focus.");
            var leave = new SceneChange(play);
            chosenAt = Time.realtimeSinceStartup;
            yield return Tap(ScreenPoint((RectTransform)play.pauseMenu.back.transform));
            Assert.That(play.pauseMenu.IsClosing, Is.True);
            Assert.That(leave.Came || SceneSwitcher.Instance.IsSwitching, Is.False, "Back must wait for the menu to fade away.");
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneSwitcher.GameScene));
            Assert.That(pad.enabled, Is.False);
            yield return WaitUntil(() => leave.Came, "Back did not change the scene.", 15);
            Assert.That(leave.MenuGone, Is.True, "Back must wait for the menu to fade away.");
            Assert.That(leave.At - chosenAt, Is.GreaterThanOrEqualTo(0.48f), "The menu takes its whole fade before the scene changes.");
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            Assert.That(Object.FindAnyObjectByType<SongSelectScene>(), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator OpeningFrameInputCannotConfirmAndFocusLossCancelsResume()
        {
            yield return StartPlay();
            // Model the valid uGUI execution order: its Pause callback can run after InputManager
            // publishes this frame's keyboard events but before PlayScene.Update consumes them.
            var physicalKeys = new[] { Key.F, Key.Escape, Key.F1 };
            var logicalKeys = new[] { InputKey.LeftDon, InputKey.Back, InputKey.Restart };
            for (int i = 0; i < physicalKeys.Length; i++)
            {
                var callback = play.gameObject.AddComponent<PauseClickBeforePlayUpdate>();
                callback.target = play;
                callback.trigger = logicalKeys[i];
                yield return Press(physicalKeys[i]);
                Assert.That(callback.Fired, Is.True);
                Object.Destroy(callback);
                Assert.That(play.IsPaused, Is.True);
                Assert.That(play.pauseMenu.IsClosing, Is.False,
                    $"The opening frame's {physicalKeys[i]} must not resume, restart, or leave the new menu.");
                Assert.That(SceneSwitcher.Instance.IsSwitching, Is.False);
                Assert.That(play.Session.Rolls, Is.Zero);
                yield return WaitForOpen();
                if (i + 1 < physicalKeys.Length)
                {
                    play.Resume();
                    yield return WaitUntil(() => !play.IsPaused, "Could not resume between opening-frame input cases.");
                }
            }
            double frozenTime = play.SongTime;
            var menuAudio = play.pauseMenu.Sfx.GetComponent<AudioBus>();
            Assert.That(menuAudio.EffectPlays, Is.Zero, "Opening-frame presses and direct Resume calls make no menu sound.");

            yield return Press(Key.Escape);
            Assert.That(play.pauseMenu.IsClosing, Is.True);
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(1), "Closing with Escape chooses Resume, so it plays don.");
            yield return new WaitForSecondsRealtime(0.15f);
            play.SendMessage("OnApplicationFocus", false);
            Assert.That(play.IsPaused, Is.True);
            Assert.That(pad.enabled, Is.False);
            yield return WaitForOpen();
            Assert.That(play.SongTime, Is.EqualTo(frozenTime),
                "Losing focus during the fade must leave the song frozen and reopen the menu.");
            Assert.That(play.music.IsAudioPlaying() || play.hitAudio.IsAudioPlaying(), Is.False);
            Assert.That(pad.enabled, Is.False);
            Assert.That(play.pauseButton.interactable, Is.False);

            play.SendMessage("OnApplicationFocus", true);
            yield return Press(Key.Enter);
            Assert.That(play.pauseMenu.IsClosing, Is.True, "A new keyboard confirmation can resume after focus returns.");
            Assert.That(menuAudio.EffectPlays, Is.EqualTo(2));
            yield return WaitUntil(() => !play.IsPaused, "Resume stayed blocked after focus returned.");
            Assert.That(pad.enabled && play.pauseButton.interactable, Is.True);
            Assert.That(play.music.IsAudioPlaying(), Is.True);
            Assert.That(play.Session.Rolls, Is.Zero);
        }

        [UnityTest, Category("DrawOrder")]
        public IEnumerator PauseDrawsAboveSplitCanvasesAndSprites()
        {
            yield return StartPlay(waitForPlayback: false);
            if (!play.pausePanel.activeSelf) play.TogglePause();
            yield return WaitForOpen();
            var menuCanvas = play.pausePanel.GetComponent<Canvas>();
            Assert.That(menuCanvas, Is.Not.Null, "Pause needs an independently sorted Canvas.");
            Assert.That(menuCanvas.overrideSorting, Is.True);
            Assert.That(menuCanvas.GetComponent<GraphicRaycaster>(), Is.Not.Null);
            foreach (var canvas in menuCanvas.rootCanvas.GetComponentsInChildren<Canvas>(true))
            {
                if (canvas.transform.IsChildOf(menuCanvas.transform)) continue;
                Assert.That(menuCanvas.sortingOrder, Is.GreaterThan(canvas.sortingOrder), canvas.name);
            }
            foreach (var layer in menuCanvas.rootCanvas.GetComponentsInChildren<LaneSpriteLayer>(true))
                Assert.That(menuCanvas.sortingOrder,
                    Is.GreaterThan(layer.GetComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder));
            AssertMenuReceivesPointer(ScreenPoint((RectTransform)play.pauseMenu.resume.transform), play.pauseMenu.resume);
            TestCapture.Capture("SinglePlayPauseFront.png");
            yield return Click(ScreenPoint((RectTransform)play.pauseMenu.resume.transform));
            yield return WaitUntil(() => !play.pausePanel.activeSelf, "Pause menu did not close.");
            Assert.That(play.IsPaused, Is.False, "Resume goes on with the song once the menu has closed.");
        }

        /// <summary>
        /// The next scene change: when it came (At, real seconds), and whether the pause menu of the
        /// play it leaves had closed by then.
        /// </summary>
        sealed class SceneChange
        {
            public bool Came { get; private set; }
            public bool MenuGone { get; private set; }
            public float At { get; private set; }
            readonly PlayScene leaving;
            readonly SceneSwitcher switcher;

            public SceneChange(PlayScene leaving)
            {
                this.leaving = leaving;
                switcher = SceneSwitcher.Instance;
                switcher.SceneChanging += Note;
            }

            void Note(string scene)
            {
                switcher.SceneChanging -= Note;
                Came = true;
                At = Time.realtimeSinceStartup;
                MenuGone = !leaving.pauseMenu.IsClosing && !leaving.pauseMenu.gameObject.activeSelf;
            }
        }

        IEnumerator StartPlay(bool waitForPlayback = true)
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            song = ScriptableObject.CreateInstance<SongDefinition>();
            song.name = "PauseMenuTest";
            // A long roll makes every accepted drum input observable and avoids natural song completion.
            song.chart = new TextAsset("TITLE:Pause Menu Test\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n#MEASURE 4/1\n5,\n0,\n8,\n#END");
            song.music = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/OurTaiko/DefaultSkin/Sounds/entry/bgm.ogg");
            PlayOptions.Shared = new PlayOptions();
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            var switcher = SceneSwitcher.EnsureInstance();
            switcher.PracticeMode = false;
            yield return TestPlay.Open(song);
            yield return WaitForScene(SceneSwitcher.GameScene);
            play = Object.FindAnyObjectByType<PlayScene>();
            pad = Object.FindAnyObjectByType<DrumPad>();
            Assert.That(play.pauseMenu, Is.Not.Null, "The saved play scene must contain the pause menu.");
            Assert.That(pad, Is.Not.Null);
            if (waitForPlayback)
                yield return WaitUntil(() => play.SongTime >= 0.2, "Gameplay did not start.", 10);
            Assert.That(play.Session.Rolls, Is.Zero);
        }

        IEnumerator WaitForOpen()
        {
            yield return WaitUntil(() => play.IsPaused && play.pausePanel.activeInHierarchy
                && play.pauseMenu.group.alpha >= 1 && !play.pauseMenu.IsClosing, "Pause menu did not open.");
        }

        IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        IEnumerator Click(Vector2 position)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            yield return null;
        }

        IEnumerator Tap(Vector2 position)
        {
            int id = ++nextTouchId;
            InputSystem.QueueStateEvent(touchscreen, new TouchState { touchId = id, phase = TouchPhase.Began, position = position, pressure = 1 });
            yield return null;
            InputSystem.QueueStateEvent(touchscreen, new TouchState { touchId = id, phase = TouchPhase.Ended, position = position });
            yield return null;
        }

        void AssertMenuReceivesPointer(Vector2 position, Button expected = null)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, hits);
            Assert.That(hits, Is.Not.Empty);
            Assert.That(hits[0].gameObject.transform.IsChildOf(play.pausePanel.transform), Is.True,
                "The topmost pointer target must belong to the menu, including its background blocker.");
            if (expected != null) Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.SameAs(expected));
        }

        /// <summary>
        /// The screen point of a place in a rect: `relative` is 0..1 from its bottom left, its centre
        /// when left out.
        /// </summary>
        static Vector2 ScreenPoint(RectTransform rect, Vector2? relative = null)
        {
            var normalized = relative ?? new Vector2(0.5f, 0.5f);
            var local = rect.rect.min + Vector2.Scale(rect.rect.size, normalized);
            var canvas = rect.GetComponentInParent<Canvas>().rootCanvas;
            return RectTransformUtility.WorldToScreenPoint(canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera,
                rect.TransformPoint(local));
        }

        static IEnumerator WaitForScene(string scene)
        {
            yield return WaitUntil(() => SceneSwitcher.Instance != null && !SceneSwitcher.Instance.IsInputBlocked
                && SceneManager.GetActiveScene().name == scene, "Scene did not become ready: " + scene, 20);
            yield return null;
        }

        static IEnumerator WaitUntil(Func<bool> condition, string message, float seconds = 3)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!condition())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), message);
                yield return null;
            }
        }
    }
    /// <summary>
    /// Runs between GameLoop (-32000) and the default-order PlayScene, reproducing
    /// a pointer callback that opens Pause in the same frame as a previously published keyboard shortcut.
    /// </summary>
    [DefaultExecutionOrder(-31000)]
    public sealed class PauseClickBeforePlayUpdate : MonoBehaviour
    {
        public PlayScene target;
        public InputKey trigger;
        public bool Fired { get; private set; }

        void Update()
        {
            if (!InputManager.GetKeyDown(trigger)) return;
            Fired = true;
            target.pauseButton.onClick.Invoke();
            enabled = false;
        }
    }

}

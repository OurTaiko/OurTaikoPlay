using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>Arcade-like input delay: a drum press is published, judged and shown only after the delay.</summary>
    public sealed class InputDelayFlowTests
    {
        Keyboard keyboard;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;

        [SetUp]
        public void SetUp()
        {
            var settings = InputSystem.settings;
            originalBackground = settings.backgroundBehavior;
            originalEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("DelayTestKeyboard");
            keyboard.MakeCurrent();
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
        }

        [TearDown]
        public void TearDown()
        {
            InputManager.DrumDelay = 0;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            var settings = InputSystem.settings;
            settings.backgroundBehavior = originalBackground;
            settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
        }

        [UnityTest]
        public IEnumerator DrumPressesWaitOutTheDelayAndOtherKeysDoNot()
        {
            yield return TestScenes.Alone("InputDelay");
            yield return null;

            const double delay = 0.2;
            InputManager.DrumDelay = delay;
            double pressed = InputState.currentTime;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F, Key.Enter), pressed);
            yield return null;
            Assert.That(InputManager.PressesThisFrame.Select(p => p.Key), Is.EqualTo(new[] { InputKey.Confirm }));
            Assert.That(InputManager.GetKeyDown(InputKey.LeftDon), Is.False);
            Assert.That(InputManager.GetKey(InputKey.LeftDon), Is.True, "Held state is not delayed.");

            // A second press that will share the first one's frame.
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F, Key.Enter, Key.K), pressed);
            yield return null;
            Assert.That(InputManager.PressesThisFrame, Is.Empty);

            int published = 0;
            float deadline = Time.realtimeSinceStartup + 5;
            while (published == 0)
            {
                yield return null;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                published = InputManager.PressesThisFrame.Count(p => p.Key == InputKey.LeftDon);
            }
            Assert.That(published, Is.EqualTo(1));
            Assert.That(InputManager.GetKeyDown(InputKey.LeftDon), Is.True);
            Assert.That(InputManager.PressesThisFrame.Select(p => p.Key), Is.EqualTo(new[] { InputKey.LeftDon, InputKey.RightKa }));
            Assert.That(InputManager.PressesThisFrame[0].Time, Is.EqualTo(pressed), "The press keeps the time it happened.");
            Assert.That(InputState.currentTime - pressed, Is.GreaterThanOrEqualTo(delay));
            yield return null;
            Assert.That(InputManager.PressesThisFrame, Is.Empty, "A delayed press is published once.");

            // A waiting press can be dropped.
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.J), InputState.currentTime); yield return null;
            InputManager.DropDelayed();
            InputManager.DrumDelay = 0;
            yield return null;
            Assert.That(InputManager.PressesThisFrame, Is.Empty);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;

            // Without a delay the frame's presses come in the order they happened.
            double clock = InputState.currentTime;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D), clock);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D, Key.J), clock);
            yield return null;
            Assert.That(InputManager.PressesThisFrame.Select(p => p.Key), Is.EqualTo(new[] { InputKey.LeftKa, InputKey.RightDon }));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
        }

        /// <summary>
        /// Without a delay: a press is judged where the chart was when it happened, between the frame
        /// before and the frame that learned of it, not at that frame's time.
        /// </summary>
        [UnityTest]
        public IEnumerator PlaySceneJudgesAPressWhereTheChartWasWhenItHappened()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Press Time\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n5,\n0,\n0,\n0,\n8,\n#END");
            int vSync = QualitySettings.vSyncCount, frameRate = Application.targetFrameRate;
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                yield return TestPlay.Open(song);
                float deadline = Time.realtimeSinceStartup + 20;
                while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.GameScene)
                {
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                }
                var play = Object.FindAnyObjectByType<PlayScene>();
                // Frames long enough to tell a press inside one from its end.
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 30;
                deadline = Time.realtimeSinceStartup + 10;
                while (play.SongTime < 0.5)
                {
                    if (play.IsPaused) play.TogglePause();
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                }
                Key[] keys = { Key.F, Key.J, Key.F, Key.J, Key.F, Key.J };
                double[] into = { 0.002, 0.006, 0.010, 0.014, 0.018, 0.022 };
                int early = 0;
                for (int i = 0; i < keys.Length; i++)
                {
                    // This frame's time on the input clock and in the song; the press comes a little after it.
                    double frame = GameTimeline.InputFrameTime, frameSong = play.SongTime, pressed = frame + into[i];
                    while (GameTimeline.InputNow < pressed) { }
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys[i]), pressed);
                    yield return null;
                    Assert.That(play.Record.Inputs.Count, Is.EqualTo(i + 1));
                    double next = GameTimeline.InputFrameTime, nextSong = play.SongTime;
                    Assert.That(next, Is.GreaterThan(pressed), "The next frame came after the press.");
                    double expected = frameSong + (nextSong - frameSong) * (pressed - frame) / (next - frame);
                    Assert.That(play.Record.Inputs[i].Ms, Is.EqualTo(expected * 1000).Within(1.01), "press " + i);
                    if (play.Record.Inputs[i].Ms < (double)TjaTime.Ms(nextSong) - 5) early++;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(), GameTimeline.InputNow);
                    yield return null;
                }
                Assert.That(play.Session.Rolls, Is.EqualTo(keys.Length));
                Assert.That(early, Is.GreaterThanOrEqualTo(4), "At 30 frames a second most of these are well before their frame's time.");
            }
            finally
            {
                QualitySettings.vSyncCount = vSync; Application.targetFrameRate = frameRate;
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        [UnityTest]
        public IEnumerator PlaySceneJudgesAHitAfterTheConfiguredDelay()
        {
            Assert.That(new GameSettings().play.inputDelayMs, Is.Zero, "The delay is off unless the player turns it on.");
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings { play = new PlaySettings { inputDelayMs = 100 } });
            // One drumroll from 0 s to 4 s: every accepted press adds one roll hit.
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Input Delay\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n5,\n0,\n8,\n#END");
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                yield return TestPlay.Open(song);
                float deadline = Time.realtimeSinceStartup + 20;
                while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.GameScene)
                {
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                }
                var play = Object.FindAnyObjectByType<PlayScene>();
                deadline = Time.realtimeSinceStartup + 10;
                while (play.SongTime < 0.3)
                {
                    if (play.IsPaused) play.TogglePause();
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                }
                Assert.That(InputManager.DrumDelay, Is.EqualTo(0.1).Within(1e-9));

                // This frame's time on the input clock and in the song; the press comes a little after it.
                double frame = GameTimeline.InputFrameTime, pressedSong = play.SongTime, pressed = InputState.currentTime;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F), pressed);
                // However long the frames are, the hit waits until its delay has passed, and its sound and flash with it.
                deadline = Time.realtimeSinceStartup + 5;
                do
                {
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                    if (play.Session.Rolls != 0) break;
                    Assert.That(play.DrumSounds, Is.Zero, "Its sound waits with it.");
                    Assert.That(play.firstLane.drumFlashes.Any(f => f.enabled), Is.False);
                }
                while (true);
                Assert.That(InputState.currentTime - pressed, Is.GreaterThanOrEqualTo(0.1), "The hit waited out its delay.");
                Assert.That(play.Session.Rolls, Is.EqualTo(1));
                Assert.That(play.DrumSounds, Is.EqualTo(1), "The judged hit sounds once, in the frame it is judged.");
                Assert.That(play.firstLane.drumFlashes[0].enabled, Is.True);
                Assert.That(play.Record.Inputs[0].Ms, Is.LessThanOrEqualTo((double)TjaTime.Ms(play.SongTime)),
                    "The hit is judged where the chart was once its delay had passed, not at the frame that found that out.");
                Assert.That(play.Record.Inputs[0].Ms, Is.EqualTo((pressedSong + (pressed - frame) + 0.1) * 1000).Within(8),
                    "That is the delay after the press, whatever the frame rate.");
                Assert.That(play.SongTime - pressedSong, Is.GreaterThanOrEqualTo(0.09));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;

                // Two presses that are published in one frame (same time, so no frame can split them):
                // one hit, one sound.
                double both = InputState.currentTime;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D), both);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D, Key.K), both);
                deadline = Time.realtimeSinceStartup + 5;
                do
                {
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                    if (play.Session.Rolls != 1) break;
                    Assert.That(play.DrumSounds, Is.EqualTo(1), "Neither sounds before it is judged.");
                }
                while (true);
                Assert.That(InputState.currentTime - both, Is.GreaterThanOrEqualTo(0.1));
                yield return null;
                Assert.That(play.Session.Rolls, Is.EqualTo(2));
                Assert.That(play.DrumSounds, Is.EqualTo(2));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;

                // Pausing drops a hit that is still waiting.
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.J), InputState.currentTime);
                yield return null;
                play.TogglePause();
                yield return new WaitForSecondsRealtime(0.2f);
                Assert.That(play.Session.Rolls, Is.EqualTo(2));
                Assert.That(play.IsPaused, Is.True);

                Object.Destroy(play.gameObject);
                yield return null;
                Assert.That(InputManager.DrumDelay, Is.Zero, "The delay ends with the play scene.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }
    }
}

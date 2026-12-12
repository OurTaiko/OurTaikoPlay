using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The arrow keys on song select, after CStageSongSelect: held, an arrow keeps stepping the wheel
    /// once per slide; while the wheel slides a fresh press is ignored; on the option panel up/down
    /// walk the rows.
    /// </summary>
    public sealed class SongSelectKeyRepeatFlowTests
    {
        Keyboard keyboard;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editorInput;

        [SetUp]
        public void Setup()
        {
            background = InputSystem.settings.backgroundBehavior;
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>(); keyboard.MakeCurrent();
            InputManager.ResetBindings();
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            Press();
            yield return null;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
        }

        void Press(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

        IEnumerator OpenSongSelect(System.Action<SongSelectScene> body)
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            float deadline = Time.realtimeSinceStartup + 20;
            while (SceneSwitcher.Instance.IsInputBlocked) { Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); yield return null; }
            select.Manager.OpenFolderAt(0);
            yield return Waits.Until(() => select.IsSettled, "The wheel did not come to rest in the folder.");
            body(select);
        }

        [UnityTest]
        public IEnumerator HeldArrowStepsOncePerSlideAndAPressDuringASlideIsIgnored()
        {
            SongSelectScene select = null;
            yield return OpenSongSelect(s => select = s);
            var manager = select.Manager;
            // The screen's own answer to "is the wheel sliding" (120 ms from a step). The test reads it,
            // and holds it true where a press has to land mid-slide however slow the frames are.
            var sliding = manager.WheelScrolling;
            Assert.That(sliding, Is.Not.Null, "The song select tells its manager while the wheel slides.");
            bool hold = false;
            manager.WheelScrolling = () => hold || sliding();
            try
            {
                // Held: the press, then one step per slide. A step is taken only in a frame the slide
                // before it is over, so two steps are never closer than a slide is long.
                const double SlideSeconds = 0.12;
                var steps = new List<double>();
                int seen = manager.Focused;
                Press(Key.RightArrow);
                yield return Waits.Until(() =>
                {
                    if (manager.Focused != seen) { seen = manager.Focused; steps.Add(GameTimeline.FrameTime); }
                    return steps.Count >= 3;
                }, "A held arrow did not keep stepping the wheel.", 10);
                Press();
                for (int i = 1; i < steps.Count; i++)
                    Assert.That(steps[i] - steps[i - 1], Is.GreaterThanOrEqualTo(SlideSeconds - 0.001), $"step {i + 1} came before the slide of step {i} was over");
                // The slide over, and a frame with the key up, so that the next press is a fresh one.
                yield return Waits.Until(() => !sliding(), "The wheel's slide did not end.", 2);
                yield return null;

                // A fresh press steps once and starts the slide.
                int start = manager.Focused;
                Press(Key.LeftArrow);
                yield return Waits.Until(() => manager.Focused != start, "A fresh press did not move the wheel.");
                Assert.That(manager.Focused - start, Is.EqualTo(-1));
                Assert.That(sliding(), Is.True, "A step starts the wheel's slide.");
                // A second press while it slides is dropped.
                hold = true;
                Press(); yield return null;
                Press(Key.LeftArrow); yield return null; yield return null;
                Press(); yield return null;
                Assert.That(manager.Focused - start, Is.EqualTo(-1), "The press during the slide is ignored.");
                hold = false;
                yield return Waits.Until(() => !sliding(), "The wheel's slide did not end.", 2);
                yield return null;
                Press(Key.LeftArrow);
                yield return Waits.Until(() => manager.Focused - start != -1, "Once the slide is over it moves again.");
                Assert.That(manager.Focused - start, Is.EqualTo(-2), "Once the slide is over it moves again.");
            }
            finally
            {
                manager.WheelScrolling = sliding;
            }
        }

    }
}

using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class TimingAnalysisFlowTests
    {
        [UnityTest]
        public IEnumerator ResultSupportsManualExitCyclicPagesAndReadOnlyChart()
        {
            Keyboard keyboard = null;
            var oldBackground = InputSystem.settings.backgroundBehavior;
            var oldEditor = InputSystem.settings.editorInputBehaviorInPlayMode;
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene); yield return null;
                var switcher = SceneSwitcher.Instance;
                var rng = new System.Random(17);
                var samples = Enumerable.Range(0, 820).Select(i => new HitTiming(i,
                    Enumerable.Range(0, 12).Sum(_ => rng.NextDouble() * 12) - 66, Judgment.Good)).ToArray();
                var stats = new TimingStatistics(samples, 6, 25.025, 75.075, 108.442);
                var run = new PlayResult { Title = "Timing Analysis", Score = 1006540, Good = 780, Ok = 40, Bad = 6,
                    MaxCombo = 233, Rolls = 41, GaugePoints = 10000, IsClear = true, IsGaugeFull = true,
                    Timing = stats };
                switcher.ShowResult(run);
                yield return WaitForScene(SceneSwitcher.ResultScene);
                var result = Object.FindAnyObjectByType<ResultScene>(); var view = result.view.analysis;
                yield return Waits.Until(() => result.Sequence.CanSkip, "The result did not finish fading in.");
                Assert.That(view, Is.Not.Null);
                int revision = ScoreStore.Shared.Revision;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                keyboard = InputSystem.AddDevice<Keyboard>(); keyboard.MakeCurrent();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter)); yield return null; yield return null;
                Assert.That(result.Sequence.Skipped, Is.False, "Enter is not an exit/skip shortcut.");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F)); yield return null; yield return null;
                Assert.That(result.Sequence.Skipped, Is.True);
                Assert.That(result.IsLeaving, Is.False, "The skip press never exits.");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
                yield return new WaitForSecondsRealtime(.25f);
                TestCapture.Capture("TimingResultScore.png");
                // Both Ka keys in a frame are one action, not two toggles that cancel out.
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D, Key.K)); yield return null; yield return null;
                Assert.That(view.Details, Is.True);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
                yield return Waits.Until(() => !view.IsTransitioning, "The details page did not finish sliding in.");
                Assert.That(view.scorePage.gameObject.activeSelf, Is.False);
                Assert.That(view.detailPage.gameObject.activeSelf, Is.True);
                Assert.That(view.counts.text, Is.EqualTo(L10n.Format("Result", "analysis.counts", 820, 6)));
                TestCapture.Capture("TimingResultDetails.png");
                TestCapture.Capture("TimingResultDetails720.png", 1280, 720);

                Swipe(view.swipeArea, new Vector2(-180, 0)); yield return Waits.Until(() => !view.IsTransitioning, "The page did not finish turning.");
                Assert.That(view.Details, Is.False, "Left swipe wraps details back to score.");
                Swipe(view.swipeArea, new Vector2(180, 0)); yield return Waits.Until(() => !view.IsTransitioning, "The page did not finish turning.");
                Assert.That(view.Details, Is.True, "Right swipe wraps score back to details.");
                Swipe(view.swipeArea, new Vector2(10, 160)); yield return null;
                Assert.That(view.Details, Is.True, "Vertical gestures do not flip.");
                Swipe(view.swipeArea, new Vector2(8, 0)); yield return null;
                Assert.That(view.Details, Is.True, "A small movement does not flip.");
                Assert.That(result.IsLeaving, Is.False);
                view.previous.Clicked(); yield return Waits.Until(() => !view.IsTransitioning, "The page did not finish turning.");
                Assert.That(view.Details, Is.False);
                view.detailTab.Clicked(); yield return Waits.Until(() => !view.IsTransitioning, "The page did not finish turning.");
                Assert.That(view.Details, Is.True);
                Assert.That(ScoreStore.Shared.Revision, Is.EqualTo(revision), "Page changes never resubmit scores.");
                Swipe(view.action, new Vector2(180, 0)); yield return null;
                Assert.That(result.IsLeaving, Is.False, "Dragging the exit button is not a click.");
                Click(view.action); yield return null;
                Assert.That(result.IsLeaving, Is.True);
            }
            finally
            {
                if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.backgroundBehavior = oldBackground;
                InputSystem.settings.editorInputBehaviorInPlayMode = oldEditor;
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

        static void Click(ResultPointerControl control)
        {
            var data = Pointer(control); control.OnPointerDown(data); control.OnPointerUp(data); control.OnPointerClick(data);
        }
        static void Swipe(ResultPointerControl control, Vector2 delta)
        {
            var data = Pointer(control); control.OnPointerDown(data);
            var rect = (RectTransform)control.transform;
            data.position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint((Vector3)delta));
            control.OnBeginDrag(data); control.OnDrag(data); control.OnPointerUp(data); control.OnEndDrag(data); control.OnPointerClick(data);
        }
        static PointerEventData Pointer(ResultPointerControl control) => new PointerEventData(EventSystem.current)
        {
            pointerId = 3, button = PointerEventData.InputButton.Left,
            position = RectTransformUtility.WorldToScreenPoint(null, control.transform.position),
        };
        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsInputBlocked || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}

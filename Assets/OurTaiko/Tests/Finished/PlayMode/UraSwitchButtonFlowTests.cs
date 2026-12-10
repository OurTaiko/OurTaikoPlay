using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Issue #179: on touch screens a button under the Oni card turns the column between おに and
    /// おに(裏); there is no long press. It shows only for a song with both charts, and not under the option panel.
    /// </summary>
    public sealed class UraSwitchButtonFlowTests
    {
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ButtonUnderTheOniCardFlipsTheColumnBothWays()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, seconds: 20);
            var manager = select.Manager;
            var button = select.UraButton;
            manager.OpenFolderAt(0);
            yield return new WaitForSecondsRealtime(0.6f);
            Focus(manager, TestSongs.TestPulse);
            yield return null;
            Assert.That(button.Visible, Is.False, "No button while browsing.");

            manager.Confirm();
            yield return Waits.Until(() => manager.AcceptsInput() && select.CourseFade >= 1, seconds: 5);
            yield return null;
            Assert.That(manager.Cursor.IsUra, Is.False);
            Assert.That(button.Visible, Is.True);
            Assert.That(button.Target, Is.EqualTo(Difficulty.Ura));
            Assert.That(Label(button), Is.EqualTo(L10n.Get("Menu", "select.uraSwitch.toUra")));
            AssertOwnsTap(button.Relay);
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null) TestCapture.Capture("SongSelectUraSwitch.png");

            button.Relay.Clicked();
            Assert.That((manager.Cursor.Selected, manager.Cursor.IsUra), Is.EqualTo((Difficulty.Ura, true)));
            yield return null;
            Assert.That(button.Target, Is.EqualTo(Difficulty.Oni));
            Assert.That(Label(button), Is.EqualTo(L10n.Get("Menu", "select.uraSwitch.toOni")));
            yield return new WaitForSecondsRealtime(1.6f);
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null) TestCapture.Capture("SongSelectUraSwitchUra.png");

            button.Relay.Clicked();
            Assert.That((manager.Cursor.Selected, manager.Cursor.IsUra), Is.EqualTo((Difficulty.Oni, false)));
            yield return null;
            Assert.That(button.Target, Is.EqualTo(Difficulty.Ura));

            // The option panel covers the cards: the button goes and a stray tap changes nothing.
            manager.SelectCourse(Difficulty.Modifier);
            Assert.That(manager.IsOptionPanelOpen, Is.True);
            yield return null;
            Assert.That(button.Visible, Is.False);
            manager.SwitchUra();
            Assert.That(manager.Cursor.IsUra, Is.False);
            manager.CloseOptions();
            yield return Waits.Until(() => !manager.IsOptionPanelOpen, seconds: 3);
            yield return null;
            Assert.That(button.Visible, Is.True);

            // Input Calibration has no Ura chart: no button.
            manager.SelectCourse(Difficulty.Back);
            yield return Waits.Until(() => manager.Phase == SongSelectManager.State.Browsing && manager.AcceptsInput(), seconds: 5);
            yield return new WaitForSecondsRealtime(0.6f);
            Focus(manager, TestSongs.Calibration);
            yield return new WaitForSecondsRealtime(0.6f);
            manager.Confirm();
            yield return Waits.Until(() => manager.AcceptsInput() && select.CourseFade >= 1, seconds: 5);
            yield return null;
            Assert.That(manager.FocusedSong.name, Is.EqualTo(TestSongs.Calibration));
            Assert.That(button.Visible, Is.False);

            // Two players: the button goes when 2P joins, and a stray call changes nobody's column.
            manager.SelectCourse(Difficulty.Back);
            yield return Waits.Until(() => manager.Phase == SongSelectManager.State.Browsing && manager.AcceptsInput(), seconds: 5);
            yield return new WaitForSecondsRealtime(0.6f);
            Focus(manager, TestSongs.TestPulse);
            yield return new WaitForSecondsRealtime(0.6f);
            manager.Confirm();
            yield return Waits.Until(() => manager.AcceptsInput() && select.CourseFade >= 1, seconds: 5);
            yield return null;
            Assert.That(button.Visible, Is.True);
            manager.JoinSecond();
            Assert.That(SceneSwitcher.Instance.Seated.Count, Is.EqualTo(2));
            yield return null;
            Assert.That(button.Visible, Is.False);
            manager.SwitchUra();
            Assert.That((manager.CursorOf(0).IsUra, manager.CursorOf(1).IsUra), Is.EqualTo((false, false)));
        }

        static void Focus(SongSelectManager manager, string song)
        {
            int index = manager.Items.ToList().FindIndex(item => item.Song != null && item.Song.name == song);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), song + " is in the open folder.");
            manager.Navigate(index - manager.Focused);
            Assert.That(manager.FocusedSong.name, Is.EqualTo(song));
        }

        static string Label(UraSwitchButton button) => button.Root.GetComponentInChildren<TMPro.TextMeshProUGUI>().text;

        /// <summary>Nothing drawn over the button takes a tap at its centre.</summary>
        static void AssertOwnsTap(PointerRelay relay)
        {
            Canvas.ForceUpdateCanvases();
            var canvas = relay.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var rect = (RectTransform)relay.transform;
            var point = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
            var results = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, results);
            Assert.That(results.Count, Is.GreaterThan(0));
            Assert.That(results[0].gameObject, Is.SameAs(relay.gameObject), "The visible button must own the tap.");
        }
    }
}

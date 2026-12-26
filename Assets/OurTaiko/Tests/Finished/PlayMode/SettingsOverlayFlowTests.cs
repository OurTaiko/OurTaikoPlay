using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    public sealed class SettingsOverlayFlowTests
    {
        static SettingManager Settings => SettingManager.EnsureInstance();

        [TearDown]
        public void RestoreDefaults()
        {
            StopCapture();
            if (SettingsOverlay.Instance != null) Object.Destroy(SettingsOverlay.Instance.gameObject);
            Settings.UseUnsaved(new GameSettings());
            StageLibrary.Forget();
        }

        static IEnumerator WaitUntil(Func<bool> done, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!done())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(until), "Timed out.");
                yield return null;
            }
        }

        /// <summary>Entry with 1P joined and the ゲーム設定 board selected.</summary>
        static IEnumerator OpenEntrySettingsBoard(Action<EntryScene> use)
        {
            Settings.UseUnsaved(new GameSettings());
            // The engine started with the player's settings file; run it with the defaults.
            var apply = AudioEngine.EnsureInstance().ApplyPendingSettingsAsync();
            yield return WaitUntil(() => apply.IsCompleted, 10);
            if (apply.IsFaulted) throw apply.Exception;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            // The credit screen takes no don in its first 120 ms.
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked && entry.Flow.CanJoin(entry.Now), "Entry did not open for a don.");
            entry.Don();
            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 3);
            // Ka walks the boards at once, as far as the ゲーム設定 one; the list stops at its last board.
            string board = L10n.Get("Menu", "entry.settings.title");
            for (int i = 0; i < entry.Modes.Length && entry.Modes[entry.Flow.SelectedMode].Title != board; i++) entry.Ka(1);
            Assert.That(entry.Modes[entry.Flow.SelectedMode].Title, Is.EqualTo(board));
            use(entry);
        }

        /// <summary>On the rail: moves the focus to the page with this id.</summary>
        static void FocusPage(SettingsOverlay overlay, string id)
        {
            var nav = overlay.Navigator;
            int index = nav.Pages.ToList().FindIndex(page => page.Id == id);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "Settings has no page " + id + ".");
            overlay.Move(index - nav.PageIndex);
            Assert.That(nav.Page.Id, Is.EqualTo(id));
        }

        /// <summary>On a page's rows: moves the focus to the row with this id.</summary>
        static void Focus(SettingsOverlay overlay, string id)
        {
            var nav = overlay.Navigator;
            int index = nav.Page.Rows.ToList().FindIndex(row => row.Id == id);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "The page has no row " + id + ".");
            overlay.Move(index - nav.RowIndex);
            Assert.That(nav.Row.Id, Is.EqualTo(id));
        }

        /// <summary>
        /// Captures render the overlay through its own camera at 1920x1080, as it is laid out on a
        /// 16:9 screen (the batchmode screen is not 16:9), over Entry rendered by the main camera.
        /// </summary>
        static Camera overlayCamera;
        static RenderTexture overlayTarget;

        static void StartCapture()
        {
            overlayTarget = new RenderTexture(1920, 1080, 24);
            overlayCamera = new GameObject("OverlayCaptureCamera").AddComponent<Camera>();
            overlayCamera.enabled = false;
            overlayCamera.clearFlags = CameraClearFlags.Depth;
            overlayCamera.cullingMask = 1 << LayerMask.NameToLayer("UI");
            overlayCamera.targetTexture = overlayTarget;
            var canvas = SettingsOverlay.Instance.View.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = overlayCamera; canvas.planeDistance = 1;
        }

        static void StopCapture()
        {
            if (overlayCamera != null) Object.Destroy(overlayCamera.gameObject);
            if (overlayTarget != null) Object.Destroy(overlayTarget);
        }

        static void Capture(string name)
        {
            if (!TestCapture.Enabled) return;
            var scene = TestCapture.SceneCanvas();
            var camera = Camera.main;
            var previous = (scene.renderMode, scene.worldCamera, scene.planeDistance, camera.targetTexture);
            var texture = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = overlayTarget;
                scene.renderMode = RenderMode.ScreenSpaceCamera; scene.worldCamera = camera; scene.planeDistance = 1;
                scene.GetComponent<CanvasScaler>().SendMessage("Handle");
                Canvas.ForceUpdateCanvases();
                UnityEngine.Rendering.SortingGroup.UpdateAllSortingGroups();
                camera.Render();
                overlayCamera.Render();
                var active = RenderTexture.active;
                RenderTexture.active = overlayTarget;
                texture.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); texture.Apply();
                RenderTexture.active = active;
                Directory.CreateDirectory("TestResults"); File.WriteAllBytes("TestResults/" + name, texture.EncodeToPNG());
            }
            finally
            {
                (scene.renderMode, scene.worldCamera, scene.planeDistance, camera.targetTexture) = previous;
                scene.GetComponent<CanvasScaler>().SendMessage("Handle");
                Object.Destroy(texture);
            }
        }

        static IEnumerator Settle() { yield return new WaitForSecondsRealtime(0.35f); }

        [UnityTest]
        public IEnumerator TheSettingsBoardOpensTheOverlayOverEntry()
        {
            StageLibrary.UseFolder(Path.Combine(Application.temporaryCachePath, "settings-stage-none"));
            string cached = ObjectCache.PathOf(OnlineManager.EnsureInstance().Client.CacheRoot, new string('a', 64));
            ObjectCache.Store(cached, new byte[3 << 20]);
            EntryScene entry = null;
            yield return OpenEntrySettingsBoard(e => entry = e);
            entry.Don();
            Assert.That(SettingsOverlay.IsOpen, Is.True);
            Assert.That(SceneSwitcher.Instance.IsInputBlocked, Is.True, "Entry ignores its keys under the overlay.");
            Assert.That(entry.Flow.IsSelected, Is.False, "Entry stays on the mode list.");
            var overlay = SettingsOverlay.Instance;
            var nav = overlay.Navigator;
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Rail));
            StartCapture();
            yield return Settle();
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneSwitcher.EntryScene));
            Capture("SettingsOverlayRail.png");

            // Play: adjust Offset A with ka and keep it with don; it is saved at once.
            FocusPage(overlay, "play");
            overlay.Confirm();
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Rows));
            Assert.That(nav.Row.Id, Is.EqualTo("audio-offset"));
            overlay.Confirm();
            for (int i = 0; i < 12; i++) overlay.Move(-1);
            yield return Settle();
            Capture("SettingsOverlayAdjust.png");
            overlay.Confirm();
            Assert.That(Settings.Settings.play.audioOffsetMs, Is.EqualTo(-12));

            Focus(overlay, "drum-pad");
            bool drumPad = Settings.Settings.play.singlePlayerDrumPad;
            overlay.Confirm();
            Assert.That(Settings.Settings.play.singlePlayerDrumPad, Is.EqualTo(!drumPad), "Don flips the drum pad.");
            yield return Settle();
            Capture("SettingsOverlayPlay.png");

            // Storage: what the files take, and a cache that takes two dons to clear.
            overlay.Back();
            FocusPage(overlay, SettingsCatalog.Storage);
            yield return Waits.Until(() => overlay.Storage != null, "The files were not measured.");
            Assert.That(overlay.Storage.Clearable, Is.GreaterThanOrEqualTo(3 << 20));
            overlay.Confirm();
            yield return Settle();
            Capture("SettingsOverlayStorage.png");
            yield return Waits.Until(() => !OnlineManager.Instance.IsBusy, "Entry went on signing in.");
            overlay.Confirm();
            Assert.That(File.Exists(cached), Is.True, "The first don only asks.");
            Assert.That(overlay.Status, Is.EqualTo(L10n.Get("Settings", "storage.confirm")));
            overlay.Confirm();
            yield return Waits.Until(() => overlay.Storage.Clearable == 0, "The cache was not cleared.");
            Assert.That(File.Exists(cached), Is.False);
            yield return Settle();
            Capture("SettingsOverlayStorageCleared.png");

            // Leaving the rows and closing returns to Entry's mode list, which takes keys again
            // from the next frame on.
            overlay.Back();
            overlay.Move(nav.Pages.Count - nav.PageIndex);
            Assert.That(nav.OnClose, Is.True);
            overlay.Confirm();
            Assert.That(SettingsOverlay.IsOpen, Is.False);
            Assert.That(SceneSwitcher.Instance.IsInputBlocked, Is.True, "The closing key does not reach Entry.");
            yield return null;
            Assert.That(SceneSwitcher.Instance.IsInputBlocked, Is.False);
            yield return Waits.Until(() => !overlay.View.IsShown, "The closed overlay did not fade out.");
            Assert.That(overlay.View.IsShown, Is.False);
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneSwitcher.EntryScene));
        }
    }
}

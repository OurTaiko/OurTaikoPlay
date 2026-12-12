using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class SettingsBoardFlowTests
    {
        static SettingManager Settings => SettingManager.EnsureInstance();
        /// <summary>Each tear-down's empty scene has a name of its own: the last one may still be loaded.</summary>
        static int tornDown;

        /// <summary>
        /// The defaults again, and no scene left under the next test: the play the drum pad test
        /// opens would go on playing to its result.
        /// </summary>
        [UnityTearDown]
        public IEnumerator RestoreDefaults()
        {
            if (SettingsOverlay.Instance != null) Object.Destroy(SettingsOverlay.Instance.gameObject);
            Settings.UseUnsaved(new GameSettings());
            yield return TestScenes.Alone("SettingsBoardTearDown" + tornDown++);
        }

        /// <summary>Display › Frame Rate (120 by default, 60 or Unlimited) and VSync (off by default) apply at once.</summary>
        [UnityTest]
        public IEnumerator FrameRateAndVSyncApplyAtOnce()
        {
            Settings.UseUnsaved(new GameSettings());
            SceneSwitcher.EnsureInstance();
            try
            {
                var overlay = SettingsOverlay.Open();
                yield return null;
                var nav = overlay.Navigator;
                var view = overlay.View;
                Assert.That(Application.targetFrameRate, Is.EqualTo(120));
                view.TapPage(3);
                view.TapPage(3);
                Assert.That(nav.Row.Label, Is.EqualTo(L10n.Get("Settings", "display.frameRate")));
                overlay.Side(1);
                Assert.That(Settings.Settings.display.targetFrameRate, Is.EqualTo(60));
                Assert.That(Application.targetFrameRate, Is.EqualTo(60));
                view.SetRow(0, 2);
                Assert.That(Application.targetFrameRate, Is.EqualTo(-1));
                Assert.That(QualitySettings.vSyncCount, Is.Zero);
                view.SetRow(0, 0);
                Assert.That(Application.targetFrameRate, Is.EqualTo(120));

                overlay.Move(1);
                Assert.That(nav.Row.Label, Is.EqualTo(L10n.Get("Settings", "display.vsync")));
                overlay.Confirm();
                Assert.That(Settings.Settings.display.vSync, Is.True);
                Assert.That(QualitySettings.vSyncCount, Is.EqualTo(1));
                overlay.Confirm();
                Assert.That(QualitySettings.vSyncCount, Is.Zero);
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator DrumPadSettingEnablesOrHidesTheTouchDrum([Values(false)] bool enabled)
        {
            Settings.UseUnsaved(new GameSettings { play = new PlaySettings { singlePlayerDrumPad = enabled } });
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            try
            {
                TestSongs.Select();
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.GameScene);
                yield return null;
                yield return null;
                var play = Object.FindAnyObjectByType<PlayScene>();
                Assert.That(play.drumPad, Is.Not.Null);
                Assert.That(play.drumPad.gameObject.activeSelf, Is.EqualTo(enabled));
                Assert.That(play.drumPad.isActiveAndEnabled, Is.EqualTo(enabled));
                if (!enabled) TestCapture.Capture("SinglePlayNoDrumPad.png");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

    }
}

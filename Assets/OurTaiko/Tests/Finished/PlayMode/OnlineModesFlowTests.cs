using System.Collections;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Remote;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class OnlineModesFlowTests
    {
        GameSettings saved;

        [SetUp]
        public void SetUp()
        {
            saved = SettingManager.EnsureInstance().Settings.Clone();
            var settings = new GameSettings();
            settings.general.language = "zh";
            SettingManager.Instance.UseUnsaved(settings);
        }

        [TearDown]
        public void TearDown()
        {
            SettingManager.EnsureInstance().UseUnsaved(saved);
            // It is made with the remote room and keeps to the switcher it was made with.
            if (RemoteDirector.Instance != null) Object.Destroy(RemoteDirector.Instance.gameObject);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
        }

        static OnlineModesScene Picker => Object.FindAnyObjectByType<OnlineModesScene>();

        [UnityTest]
        public IEnumerator EntrysBoardOpensTheRowOfModesAndAModeIsLeftForIt()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return Waits.Until(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked, "Entry never took the join.");
            // A lone 2P stays 2P through it.
            entry.Join2P();
            yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now), "Entry's mode list never came up.");
            entry.Ka(System.Array.FindIndex(entry.Modes, mode => mode.Scene == SceneSwitcher.OnlineModesScene));
            yield return new WaitForSecondsRealtime(1);
            TestCapture.Capture("EntryOnlineModes.png");
            entry.Don2P();
            yield return OnlineModePicks.Arrive(SceneSwitcher.OnlineModesScene);

            string[] scenes = { SceneSwitcher.MultiRoomScene, SceneSwitcher.RemoteRoomScene, SceneSwitcher.EntryScene, SceneSwitcher.WorldScene };
            Assert.That(Picker.Modes.Select(mode => mode.scene), Is.EqualTo(scenes));
            Assert.That(SceneSwitcher.Instance.Lead, Is.EqualTo(Side.P2));
            Assert.That(Picker.Front, Is.Zero);
            TestCapture.Capture("OnlineModes.png");

            // The row goes round, the way back among the modes.
            Picker.Turn(-1);
            Assert.That(Picker.Front, Is.EqualTo(3));
            Picker.Turn(-1);
            Assert.That(Picker.Front, Is.EqualTo(2));
            yield return Waits.Until(() => Picker.IsSettled, "The row did not come to rest.", 3);
            TestCapture.Capture("OnlineModesBack.png");
            TestCapture.Capture("OnlineModesTablet.png", 2048, 1536);
            Picker.Turn(1);
            Picker.Turn(1);
            Assert.That(Picker.Front, Is.Zero);

            // A tap brings a card to the front, and the next one enters it.
            Picker.Tap(1);
            Assert.That((Picker.Front, Picker.HasLeft), Is.EqualTo((1, false)));
            Picker.Tap(1);
            yield return OnlineModePicks.Arrive(SceneSwitcher.RemoteRoomScene);
            Object.FindAnyObjectByType<RemoteRoomScene>().Exit();
            yield return OnlineModePicks.Arrive(SceneSwitcher.OnlineModesScene);
            Assert.That(Picker.Front, Is.EqualTo(1), "The mode left is in front.");
            // A drum alone leaves by the card of the way back.
            Picker.Turn(1);
            Picker.Decide();
            yield return OnlineModePicks.Arrive(SceneSwitcher.EntryScene);
        }
    }
}

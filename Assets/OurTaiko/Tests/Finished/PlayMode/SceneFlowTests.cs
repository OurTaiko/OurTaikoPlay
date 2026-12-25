using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class SceneFlowTests
    {
        [UnityTest, Category("SpriteRendering")]
        public IEnumerator BranchMasterIsShownAndARestartClearsIt()
        {
            const BranchRoute expected = BranchRoute.Master;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            var menu = Object.FindAnyObjectByType<SongSelectScene>();
            var song = menu.Manager.Songs.Single(s => s.name == TestSongs.BranchTraining);
            SceneSwitcher.Instance.Play(new PlayRequest(song, autoPlay: true));
            yield return WaitForScene(SceneSwitcher.GameScene);
            var play = Object.FindAnyObjectByType<PlayScene>();
            float deadline = Time.realtimeSinceStartup + 40;
            while (play.Session.BranchHistory.Count == 0)
            {
                if (play.IsPaused) play.TogglePause();
                yield return null;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
            }
            // Route decisions preload notes before the authored branch starts; the label
            // intentionally remains Normal in the preceding common measure.
            while (play.RenderedTime < play.Session.Chart.Branches[0].Time + .35)
            {
                if (play.IsPaused) play.TogglePause();
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                yield return null;
            }
            Assert.That(play.Session.CurrentBranch, Is.EqualTo(expected));
            var branch = play.firstLane.branchLane;
            Assert.That(branch.gameObject.activeInHierarchy, Is.True);
            Assert.That(branch.background.enabled, Is.True);
            Assert.That(play.Session.Chart.Notes.Select((n, i) => n.BranchId != 0 || n.Route == expected || play.NoteRoot(i) == null).All(x => x), Is.True);
            Assert.That(play.Session.Chart.Notes.Select((n, i) => n.BranchId == 0 && n.Route == expected && play.NoteRoot(i) != null).Any(x => x), Is.True);
            Assert.That(play.Session.Chart.Bars.Select((n, i) => n.BranchId != 0 || n.Route == expected || play.BarRoot(i) == null).All(x => x), Is.True);
            play.TogglePause(); double pausedAt = play.SongTime;
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(play.SongTime, Is.EqualTo(pausedAt).Within(0.001));
            Assert.That(play.Session.CurrentBranch, Is.EqualTo(expected));
            // Playing on to the result is EndingFlowTests' part, and the later route decisions are
            // BranchTests'; here a restart on the branch must bring back the normal lane.
            play.Restart(); yield return WaitForRestart(play);
            var restarted = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(restarted.Session.BranchHistory.Count, Is.Zero);
            Assert.That(restarted.Session.Score, Is.Zero);
            Assert.That(restarted.firstLane.branchLane.background.enabled, Is.False);
            restarted.Back(); yield return WaitForScene(SceneSwitcher.SongSelectScene);
        }

        /// <summary>Checks real audio output timing; CI containers have no audio device.</summary>
        [UnityTest, Category("AudioDevice")]
        public IEnumerator SongSelectPlayPauseResumeRestartAndReturn()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            var menu = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(menu, Is.Not.Null, "SongSelect is the menu scene.");
            SceneSwitcher.Instance.Play(new PlayRequest(menu.Manager.Songs[0], autoPlay: true));
            yield return WaitForScene(SceneSwitcher.GameScene);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.Session.Chart.Notes.Count, Is.GreaterThan(50));
            Assert.That(play.firstLane.branchLane.gameObject.activeSelf, Is.False, "Non-branch charts must not show route labels or tints.");
            Assert.That(Object.FindObjectsByType<EventSystem>().Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsByType<AudioListener>().Length, Is.EqualTo(1));
            if (play.IsPaused) { play.Resume(); yield return WaitForResume(play); }
            yield return Waits.Until(() => play.Session.Good > 0, "オート hit nothing.");
            Assert.That(play.music.IsAudioPlaying(), Is.True);
            Assert.That(play.music.AudioPosition(), Is.EqualTo(play.SongTime).Within(0.15));
            play.TogglePause(); double pausedAt = play.SongTime;
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(play.SongTime, Is.EqualTo(pausedAt).Within(0.001));
            Assert.That(play.music.IsAudioPlaying(), Is.False);
            play.TogglePause();
            yield return WaitForResume(play);
            yield return new WaitForSecondsRealtime(0.4f);
            Assert.That(play.music.AudioPosition(), Is.EqualTo(play.SongTime).Within(0.15));
            TestCapture.Capture("SinglePlayScene.png");
            play.Restart();
            yield return WaitForRestart(play);
            var restarted = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(restarted, Is.Not.SameAs(play));
            Assert.That(restarted.Session.Score, Is.Zero);
            Assert.That(Object.FindObjectsByType<SceneSwitcher>().Length, Is.EqualTo(1));
            restarted.Back();
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            Assert.That(Object.FindAnyObjectByType<PlayScene>(), Is.Null);
            Assert.That(Object.FindObjectsByType<SceneSwitcher>().Length, Is.EqualTo(1));
        }

        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }

        static IEnumerator WaitForResume(PlayScene play)
        {
            float deadline = Time.realtimeSinceStartup + 3;
            while (play.IsPaused)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "The pause menu did not finish fading out.");
                yield return null;
            }
        }

        static IEnumerator WaitForRestart(PlayScene oldPlay)
        {
            // A paused restart first fades its menu; the scene name is unchanged during that wait.
            float deadline = Time.realtimeSinceStartup + 20;
            while (oldPlay != null)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Restart did not replace the play scene.");
                yield return null;
            }
            yield return WaitForScene(SceneSwitcher.GameScene);
        }
    }
}

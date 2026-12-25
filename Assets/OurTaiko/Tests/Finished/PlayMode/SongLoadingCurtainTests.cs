using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class SongLoadingCurtainTests
    {
        [UnityTest]
        public IEnumerator PlayClosesTheCurtainLoadsBehindItAndOpensOverThePlayScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene); yield return null;
            var switcher = SceneSwitcher.Instance;
            var curtain = switcher.Curtain;
            Assert.That(curtain, Is.Not.Null, "The SceneSwitcher prefab carries the song loading curtain.");
            Assert.That(curtain.IsVisible, Is.False);
            var song = Object.FindAnyObjectByType<SongSelectScene>().Manager.Songs.Single(s => s.name == TestSongs.TestPulse);
            // A local song plays its WAVE file; drop any decode left by an earlier test.
            Assert.That(song.audioPath, Does.EndWith("TEST PULSE.ogg"));
            song.SetPreparedAudio(null);

            switcher.Play(new PlayRequest(song));
            Assert.That(switcher.IsSwitching && curtain.IsVisible && !curtain.IsClosed, Is.True);
            Assert.That(curtain.title.text, Is.EqualTo("TEST PULSE"));
            yield return WaitUntil(() => curtain.Frame >= 30);
            Assert.That(SceneSwitcher.CurrentScene, Is.EqualTo(SceneSwitcher.SongSelectScene), "The close runs over the old scene.");

            yield return WaitUntil(() => SceneSwitcher.CurrentScene == SceneSwitcher.SongLoadingScene && !switcher.IsSwitching);
            var loader = Object.FindAnyObjectByType<SongLoadingScene>();
            Assert.That(switcher.IsCurtainClosed && switcher.IsCovered && switcher.IsInputBlocked, Is.True);
            yield return WaitUntil(() => loader.IsLoaded);
            Assert.That(song.HasPreparedAudio, Is.True, "The native song is ready before play.");

            yield return WaitUntil(() => SceneSwitcher.CurrentScene == SceneSwitcher.GameScene);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(switcher.TakePreparedChart(song, null), Is.Null, "The play scene took the prepared chart.");
            Assert.That(play.Session, Is.Not.Null);
            Assert.That(play.Session.Chart.Title, Is.EqualTo("TEST PULSE"));
            yield return WaitUntil(() => curtain.Frame >= 75);
            Assert.That(curtain.IsVisible && !curtain.IsClosed && switcher.IsInputBlocked, Is.True, "The open runs over the play scene.");
            yield return WaitUntil(() => !switcher.IsSwitching);
            Assert.That(curtain.IsVisible || switcher.IsInputBlocked, Is.False);
            Assert.That(switcher.ReturnScene, Is.EqualTo(SceneSwitcher.SongSelectScene));

            // Restarting from the play scene keeps the ordinary fade.
            play.Restart();
            yield return null;
            Assert.That(switcher.IsSwitching && !curtain.IsVisible, Is.True);
            yield return WaitUntil(() => !switcher.IsSwitching);
            Assert.That(SceneSwitcher.CurrentScene, Is.EqualTo(SceneSwitcher.GameScene));
            Assert.That(Object.FindAnyObjectByType<PlayScene>().Session.Chart.Title, Is.EqualTo("TEST PULSE"));
        }

        static IEnumerator WaitUntil(System.Func<bool> done, float seconds = 20)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!done()) { Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); yield return null; }
        }
    }
}

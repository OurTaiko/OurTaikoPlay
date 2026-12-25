using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class EndingFlowTests
    {
        [UnityTest]
        public IEnumerator NaturalAutoplayCompletionRunsEndingBeforeResult()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.name = "NaturalEnding";
            song.chart = new TextAsset("TITLE:Ending\nBPM:120\nCOURSE:Easy\nLEVEL:1\n#START\n1111,\n#END");
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene); yield return null;
                var switcher = SceneSwitcher.Instance;
                yield return TestPlay.Open(song, "Easy", true);
                yield return WaitForScene(SceneSwitcher.GameScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                float deadline = Time.realtimeSinceStartup + 15;
                while (!play.IsFinished)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                    yield return null;
                }
                Assert.That(play.Result.AutoPlay, Is.True);
                Assert.That(play.Result.ResultCrown, Is.EqualTo(Crown.DonderfulCombo));
                Assert.That(play.firstLane.ending.gameObject.activeSelf, Is.True);
                Assert.That(switcher.IsSwitching, Is.False);
                double songTime = play.SongTime;
                int version = play.Session.Version;
                double observeUntil = GameTimeline.FrameTime + .45;
                yield return Waits.Until(() =>
                {
                    Assert.That(play.Session.Version, Is.EqualTo(version), "Presentation must not advance judgment after the result is captured.");
                    return GameTimeline.FrameTime >= observeUntil;
                }, "The frame clock stopped under the ending.", 2);
                Assert.That(play.SongTime, Is.GreaterThan(songTime), "The song clock plays on under the ending.");
                Assert.That(play.music.AudioFade(), Is.LessThan(1), "The music fades out under the ending.");
                yield return new WaitForSecondsRealtime(3.05f);
                TestCapture.Capture("EndingNatural-Donderful.png");
                yield return WaitForScene(SceneSwitcher.ResultScene);
                Assert.That(switcher.ResultOf(0).Good, Is.EqualTo(4));
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsInputBlocked || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}

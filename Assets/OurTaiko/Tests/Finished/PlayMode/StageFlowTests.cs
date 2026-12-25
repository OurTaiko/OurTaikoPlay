using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The play backdrop in a real play: its bands loop from the start, and crossing the clear line
    /// brings each band's clear clip in over them, with the fifth dancer.
    /// </summary>
    public sealed class StageFlowTests
    {
        /// <summary>
        /// 32 notes in two measures, then nothing for a long while: an autoplayed full combo is over
        /// the clear line with the song still running.
        /// </summary>
        static string Chart(string course) =>
            $"TITLE:Stage\nBPM:240\nCOURSE:{course}\nLEVEL:1\n#START\n1111111111111111,\n1111111111111111,\n" + string.Concat(Enumerable.Repeat("0,\n", 60)) + "#END";

        [UnityTest]
        public IEnumerator TheBandsChangeWhenThePlayerClears()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("SCENEPRESET:TOHO\n" + Chart("Oni"));
            try
            {
                TestStage.Require("TOHO");
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                yield return TestPlay.Open(song, autoPlay: true);
                yield return WaitForScene(SceneSwitcher.GameScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                Assert.That((play.stage.Choice.Preset, play.stage.Choice.Header, play.stage.Choice.Scene, play.stage.Choice.Troupe), Is.EqualTo(("TOHO", "toho", "toho", "toho")),
                    "The chart names its backdrop.");
                yield return Until(() => Bands(play).All(b => b.Seconds > 0.3), 5);
                Assert.That(play.Lane1.Shown.IsClear, Is.False);
                Assert.That(Bands(play).Select(b => (b.ClearAlpha, b.Clear.RunCount)), Has.All.EqualTo((0f, 0)), "Only the everyday clips before the clear.");
                Assert.That(Bands(play).Select(b => b.Layers[0].RunCount), Has.All.EqualTo(1));
                TestCapture.Capture("StageNormal.png");

                yield return Until(() => play.Lane1.Shown.IsClear, 15);
                yield return Until(() => Bands(play).All(b => b.ClearAlpha >= 1), 2);
                // The clear scene is in, and the fifth dancer has come.
                yield return Until(() => play.stage.scene.ClearSeconds > 2 && play.stage.dancers.Troupe.Active == 5
                    && Enumerable.Range(0, 5).All(slot => play.stage.dancers.Troupe.FrameOf(slot) >= 80), 10);
                Assert.That(Bands(play).Select(b => b.Clear.RunCount), Has.All.GreaterThan(0));
                TestCapture.Capture("StageClear.png");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

        static StageBandView[] Bands(PlayScene play) => new[] { play.stage.headers[0], play.stage.scene };

        static IEnumerator Until(System.Func<bool> done, float seconds) =>
            Waits.Until(done, "Timed out waiting for the backdrop.", seconds);

        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}

using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class NameplateFlowTests
    {
        static PlayerInfoController Controller => PlayerInfoController.EnsureInstance();

        [TearDown]
        public void RestoreDefaultPlayer() => Controller.UseUnsaved(new PlayerInfo());

        [UnityTest, Category("SpriteRendering")]
        public IEnumerator PlaySceneShowsNameplateAndScoreCounter()
        {
            TestData.RequireBakedNameplates();
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Plate\nBPM:120\nCOURSE:Oni\nLEVEL:5\n#START\n1111,\n1111,\n#END");
            // Exercise the set's art independently of the items in this device's Nameplate folder.
            NameplateItems.UseFolder(Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N")));
            Controller.UseUnsaved(new PlayerInfo { name = "Don-chan", title = "Taiko Master", plateTitle = "purple", dan = 24, gold = true, danCombo = 2 });
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                yield return TestPlay.Open(song, autoPlay: true);
                yield return WaitForScene(SceneSwitcher.GameScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                if (!play.IsPaused) play.TogglePause();
                play.pausePanel.SetActive(false);
                var lane = (RectTransform)play.firstLane.scoreCounter.transform.parent;

                var plate = lane.GetComponentInChildren<NameplateView>();
                Assert.That(plate, Is.Not.Null);
                Assert.That(plate.GetComponentsInChildren<OurTaiko.Chara.OtanimView>().Any(v => v.clip == "14dan_gold"), Is.True);
                Assert.That(plate.title.gameObject.activeSelf, Is.True);
                Assert.That(plate.title.text, Is.EqualTo("Taiko Master"));

                var counter = play.firstLane.scoreCounter;
                Assert.That(counter.Text, Is.EqualTo("0"));
                var session = play.Session;
                for (int i = 0; i < 4; i++) session.Hit(false, session.Chart.Notes[i].Time);
                string expected = session.Score.ToString();
                Assert.That(counter.Text, Is.EqualTo(expected));
                TestCapture.Capture("NameplatePlay.png");

                // An info change reaches the plate already on screen: back to the coin plate.
                Controller.UseUnsaved(new PlayerInfo { name = "Katsu-chan" });
                Assert.That(plate.GetComponentsInChildren<OurTaiko.Chara.OtanimView>().Any(v => v.clip == "14dan_gold"), Is.False);
                Assert.That(plate.title.text, Is.Empty);
                Assert.That(plate.playerName.text, Is.EqualTo("Katsu-chan"));
                yield return null;
                TestCapture.Capture("NameplatePlayCoin.png");
                play.Back();
                yield return WaitForScene(SceneSwitcher.SongSelectScene);
            }
            finally
            {
                NameplateItems.UseFolder(null);
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}

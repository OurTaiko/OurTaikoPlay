using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class ScoreAdditionFlowTests
    {
        [UnityTest, Category("DrawOrder")] public IEnumerator SinglePlayShowsActualScoreIncreases() => Check(false);
        [UnityTest, Category("DrawOrder")] public IEnumerator PracticeShowsIncreasesAndClearsThemOnSeek() => Check(true);

        static IEnumerator Check(bool practice)
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Score Addition\nBPM:120\nCOURSE:Oni\nLEVEL:1\nBALLOON:2,2\n#START\n"
                + "1110,\n5008,\n7008,\n9008,\n0000,\n#END");
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene); yield return null;
                var switcher = SceneSwitcher.Instance; switcher.PracticeMode = practice;
                yield return TestPlay.Open(song, "Oni", false);
                float deadline = Time.realtimeSinceStartup + 20;
                string scene = practice ? SceneSwitcher.PracticeScene : SceneSwitcher.GameScene;
                while (SceneManager.GetActiveScene().name != scene || switcher.IsInputBlocked)
                { Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); yield return null; }
                yield return null;
                var play = Object.FindAnyObjectByType<PlayScene>();
                if (!play.IsPaused) play.TogglePause();
                // Hide the ordinary pause menu only for inspecting the saved score UI underneath.
                play.pausePanel.SetActive(false);
                var counter = play.firstLane.scoreCounter;
                Assert.That(counter.additionTemplate, Is.Not.Null);
                Assert.That(counter.Additions.Count, Is.Zero, "The initial total is not an earned score.");
                var notes = play.Session.Chart.Notes;
                double startedAt = GameTimeline.FrameTime;
                play.Session.Hit(false, notes[0].Time);
                Assert.That(counter.Additions.Single(a => a.gameObject.activeSelf).Text, Is.EqualTo(play.Session.BaseScore.ToString()));
                int before = play.Session.Score;
                play.Session.Hit(false, notes[1].Time + .05);
                var active = counter.Additions.Where(a => a.gameObject.activeSelf).ToArray();
                Assert.That(active.Length, Is.EqualTo(2), "Successive hits each have their own animation.");
                Assert.That(active[1].Text, Is.EqualTo((play.Session.Score - before).ToString()));
                play.Session.Hit(false, notes[2].Time + .09);
                Assert.That(counter.Additions.Count(a => a.gameObject.activeSelf), Is.EqualTo(2), "Bad judgments award no points.");
                play.Session.Hit(false, notes[3].Time);
                play.Session.Hit(false, notes[4].Time);
                play.Session.Hit(false, notes[4].Time + .01);
                play.Session.Hit(false, notes[5].Time);
                play.Session.Hit(false, notes[5].Time + .01);
                Assert.That(counter.Additions.Count(a => a.gameObject.activeSelf && a.Text == "100"), Is.EqualTo(5));
                Assert.That(play.Session.Resolved[4] && play.Session.Resolved[5], Is.True);
                Assert.That(counter.Text, Is.EqualTo(play.Session.Score.ToString()));
                Assert.That(counter.Additions.All(a => a.digits.All(d => !d.raycastTarget)), Is.True);
                foreach (var row in counter.Additions) row.ShowTime(startedAt + .2);
                var visible = counter.Additions.First(a => a.gameObject.activeSelf);
                Assert.That(visible.GetComponent<Canvas>().overrideSorting, Is.True, "Floating digits must render above JudgeCounter.");
                Assert.That(visible.GetComponent<Canvas>().sortingOrder,
                    Is.GreaterThan(play.firstLane.judgeCounter.GetComponentInParent<Canvas>().sortingOrder));
                Assert.That(visible.GetComponent<Canvas>().sortingOrder,
                    Is.LessThan(play.firstLane.scoreCounter.scoreRank.GetComponent<Canvas>().sortingOrder));
                Assert.That(visible.GetComponent<CanvasGroup>().alpha, Is.GreaterThan(.99f));
                Assert.That(visible.digits[0].color, Is.EqualTo((Color)new Color32(254, 102, 0, 255)));
                TestCapture.Capture("ScoreAddition-" + scene + ".png");
                TestCapture.Capture("ScoreAddition720-" + scene + ".png", 1280, 720);
                if (practice)
                {
                    // Moving the paused lane only previews; the next attempt clears the additions.
                    play.Practice.MoveMeasure(1);
                    yield return TestPlay.StartPracticeAttempt(play);
                    Assert.That(counter.Additions.All(a => !a.gameObject.activeSelf), Is.True, "A new practice attempt clears old additions.");
                    Assert.That(counter.Text, Is.EqualTo("0"));
                }
                else
                {
                    yield return new WaitForSecondsRealtime(counter.additionTemplate.GetComponent<ClipSampler>().clip.length);
                    yield return null;
                    Assert.That(counter.Additions.All(a => !a.gameObject.activeSelf), Is.True);
                }
                int pooled = counter.Additions.Count;
                counter.Show(play.Session.Score + 100);
                Assert.That(counter.Additions.Count, Is.EqualTo(pooled), "Expired rows are reused.");
                Assert.That(counter.Additions.Where(a => a.gameObject.activeSelf).All(a =>
                    a.GetComponent<Canvas>().sortingOrder == counter.additionTemplate.GetComponent<Canvas>().sortingOrder),
                    Is.True, "Pool reuse must retain the authored overlay order.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }
    }
}

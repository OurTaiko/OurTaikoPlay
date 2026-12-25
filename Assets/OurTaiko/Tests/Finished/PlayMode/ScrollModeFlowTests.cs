using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Stage 3 of the BM/HB-scroll plan (T9): the play and practice scenes draw notes and bar
    /// lines where NoteScroll.Distance puts them, through a BPM change that moves every BM/HB
    /// note on the lane together.
    /// </summary>
    public sealed class ScrollModeFlowTests
    {
        const float JudgeX = 120, JudgeY = -110, BarDrop = 4;
        const string Chart = "TITLE:Scroll Modes\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#BMSCROLL\n#START\n" +
            "#SCROLL 3\n1111,\n#BPMCHANGE 240\n1111,\n#HBSCROLL\n#SCROLL 2+0.5i\n1111,\n1111,\n#NMSCROLL\n#SCROLL 1\n1111,\n#END";

        /// <summary>#SUDDEN: notes appear 1.5 s ahead and stand until 0.8 s ahead; HB ones on the clock.</summary>
        const string SuddenChart = "TITLE:Sudden\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n" +
            "#SUDDEN 1.5 0.8\n#SCROLL 1+0.5i\n1111,\n#HBSCROLL\n#BPMCHANGE 180\n1111,\n1111,\n#END";

        [UnityTest]
        public IEnumerator SinglePlayDrawsEveryModeAndSuddenNotesWhereOpenTaikoDoes()
        {
            yield return Verify(Chart);
            yield return Verify(SuddenChart);
        }

        IEnumerator Verify(string text)
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(text);
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                SceneSwitcher.Instance.PracticeMode = false;
                yield return TestPlay.Open(song, true);
                float deadline = Time.realtimeSinceStartup + 40;
                while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.GameScene)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                    yield return null;
                }
                var play = Object.FindAnyObjectByType<PlayScene>();
                int checkedFrames = 0;
                // Before and after the change to 240 BPM (2 s), in HB (3–5 s) and back in NM (5–6 s).
                foreach (double at in new[] { 0.5, 1.8, 2.6, 3.3, 4.3 })
                {
                    while (play.RenderedTime < at)
                    {
                        if (play.IsPaused) play.TogglePause();
                        Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                        yield return null;
                    }
                    checkedFrames += Check(play, "at " + play.RenderedTime.ToString("F3")) > 0 ? 1 : 0;
                }
                Assert.That(checkedFrames, Is.EqualTo(5), "Every sampled frame had notes on the lane.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        /// <summary>Every drawn note and bar line against the formula; returns how many were drawn.</summary>
        static int Check(PlayScene play, string when)
        {
            var chart = play.Session.Chart;
            var clocks = new ScrollClockTimeline(chart);
            double time = play.RenderedTime, travel = NoteScroll.MeasureWidth;
            Assert.That(time * 1000, Is.EqualTo(System.Math.Round(time * 1000)).Within(1e-6), "Drawn at a whole millisecond " + when);
            int drawn = 0;
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var root = play.NoteRoot(i);
                if (!NoteScroll.Appeared(chart.Notes[i], time))
                    Assert.That(root, Is.Null, $"note {i} drawn before #SUDDEN shows it {when}");
                if (root == null) continue;
                drawn++;
                var (x, y) = NoteScroll.Distance(chart.Notes[i], time, clocks, travel);
                Assert.That(root.anchoredPosition.x, Is.EqualTo(JudgeX + (float)x).Within(0.01), $"note {i} x {when}");
                Assert.That(root.anchoredPosition.y, Is.EqualTo(JudgeY - (float)y).Within(0.01), $"note {i} y {when}");
            }
            for (int i = 0; i < chart.Bars.Count; i++)
            {
                var root = play.BarRoot(i);
                if (root == null) continue;
                var (x, y) = NoteScroll.Distance(chart.Bars[i], time, clocks, travel);
                Assert.That(root.anchoredPosition.x, Is.EqualTo(JudgeX + (float)x).Within(0.01), $"bar {i} x {when}");
                Assert.That(root.anchoredPosition.y, Is.EqualTo(JudgeY - (float)y - BarDrop).Within(0.01), $"bar {i} y {when}");
            }
            return drawn;
        }
    }
}

using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class ResultScoreFlowTests
    {
        [UnityTest]
        public IEnumerator LocalScoreIsSavedOnlyOnEnteringResultAndOnlyOnce()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.name = "Result Persistence Test";
            song.localChartSha256 = new string('a', 64);
            song.chart = new TextAsset("TITLE:Result Persistence Test\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1111,\n#END");
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
                yield return null;
                var switcher = SceneSwitcher.Instance;
                switcher.Play(new PlayRequest(song, "Oni", false));
                yield return WaitForScene(SceneSwitcher.GameScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                play.TogglePause();
                Assert.That(play.IsPaused, Is.True);
                play.Session.Advance(play.Session.Chart.Duration, true);
                Assert.That(play.Session.Score, Is.GreaterThan(0));
                play.SendMessage("Finish");
                Assert.That(ScoreStore.Shared.Get(song.ScoreKey, Difficulty.Oni), Is.Null,
                    "Finishing gameplay must not write a score while ResultScene is still loading.");
                yield return WaitForScene(SceneSwitcher.ResultScene);
                var result = switcher.ResultOf(0);
                Assert.That(result.ChartKey, Is.EqualTo(song.ScoreKey));
                Assert.That(ScoreStore.Shared.Get(song.ScoreKey, Difficulty.Oni).score, Is.EqualTo(result.Score));
                Assert.That(ScoreStore.Shared.Get(song.name, Difficulty.Oni), Is.Null, "Entry names no longer key disk-chart scores.");
                Assert.That(result.PreviousBest, Is.Zero);
                int revision = ScoreStore.Shared.Revision;

                switcher.SwitchScene(SceneSwitcher.ResultScene);
                yield return WaitForScene(SceneSwitcher.ResultScene);
                Assert.That(ScoreStore.Shared.Revision, Is.EqualTo(revision));
                Assert.That(result.PreviousBest, Is.Zero, "Reopening must not replace the pre-play best with this run.");

                switcher.ShowResult(song, new SeatResult(new PlayResult { ChartKey = song.ScoreKey, Difficulty = Difficulty.Oni,
                    Score = result.Score + 1, AutoPlay = true }, null));
                yield return WaitForScene(SceneSwitcher.ResultScene);
                Assert.That(ScoreStore.Shared.Revision, Is.EqualTo(revision), "Auto play remains unsaved.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        /// <summary>
        /// The boards draw the play lanes' gauge art (SoulGaugeArt): the seat's colour, with the step up
        /// to the gold cells at the difficulty's clear cell (かんたん 30, ふつう 35), and long dividers from it.
        /// </summary>
        [UnityTest]
        public IEnumerator EachBoardsGaugeStepsAtItsDifficultysClearCell()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            try
            {
                var easy = new PlayResult { Title = "Gauges", Difficulty = Difficulty.Easy, AutoPlay = true, GaugePoints = 9000, IsClear = true };
                var normal = new PlayResult { Title = "Gauges", Difficulty = Difficulty.Normal, AutoPlay = true, GaugePoints = 7600, IsClear = true };
                SceneSwitcher.Instance.ShowResult(null, new SeatResult(easy, null), new SeatResult(normal, null));
                yield return WaitForScene(SceneSwitcher.ResultScene);
                var result = Object.FindAnyObjectByType<ResultScene>();
                float deadline = Time.realtimeSinceStartup + 10;
                while (!result.Sequence.FadeInFinished) { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
                result.Don();
                yield return Waits.Until(() => result.Boards[0].View.bar.enabled && result.Boards[1].View.bar.enabled, "The gauges did not fill.");
                Assert.That(result.Boards[0].View.bar.enabled && result.Boards[1].View.bar.enabled, Is.True, "Both gauges have filled.");
                foreach (var (board, clearCell, sprite) in new[] { (result.Boards[0], 30, "1p_unfilled"), (result.Boards[1], 35, "2p_unfilled") })
                {
                    var art = board.View.unfilled.Current;
                    Assert.That(art.sprite.name, Is.EqualTo(sprite));
                    Assert.That(art.FullWidth, Is.EqualTo(1200));
                    Assert.That(art.stretches[0].column + art.stretches[0].width, Is.EqualTo(21 * clearCell - 15));
                    Assert.That(board.View.ticks.LongFrom, Is.EqualTo(clearCell));
                }
                TestCapture.Capture("ResultGaugeEasyNormal.png");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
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

using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>Kusudama (issue #29): the play scene shares one ball between both seats.</summary>
    public sealed class KusudamaFlowTests
    {
        PlayOptions originalFirst, originalSecond;

        [SetUp]
        public void SetUp()
        {
            originalFirst = PlayOptions.Shared; originalSecond = PlayOptions.Second;
            PlayOptions.Shared = new PlayOptions(); PlayOptions.Second = new PlayOptions();
        }

        [TearDown]
        public void TearDown()
        {
            PlayOptions.Shared = originalFirst; PlayOptions.Second = originalSecond;
            if (SceneSwitcher.Instance != null) SceneSwitcher.Instance.SetSeats(Side.P1);
        }

        static IEnumerator Play(SongDefinition song)
        {
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, "The menu never took input.");
            SceneSwitcher.Instance.SetSeats(Side.P1, Side.P2);
            yield return TestPlay.Open(song, new SeatPlay("Oni", false), new SeatPlay("Oni", false));
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.DoublePlayScene);
            yield return null;
            // Judge by hand on a paused song.
            var play = Object.FindAnyObjectByType<PlayScene>();
            // The pause is refused until the song clock has started.
            yield return Waits.Until(() =>
            {
                if (!play.IsPaused) play.TogglePause();
                return play.IsPaused;
            }, "The play could not be paused.");
            play.pausePanel.SetActive(false);
        }

        [UnityTest]
        public IEnumerator BothSeatsBreakOneSharedBall()
        {
            // Both blocks have a kusudama 0–1.5 s; only 1P's block has the second one, so it is a balloon.
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Kusudama Two\nBPM:120\nCOURSE:Oni\nLEVEL:1\nBALLOON:2,2\n"
                + "#START P1\n9008,\n9008,\n#END\n#START P2\n9008,\n0,\n#END");
            try
            {
                yield return Play(song);
                var play = Object.FindAnyObjectByType<PlayScene>();
                var first = play.Lanes[0].Session; var second = play.Lanes[1].Session;
                var ball = first.KusudamaOf(0);
                Assert.That(second.KusudamaOf(0), Is.SameAs(ball));
                Assert.That(ball.Required, Is.EqualTo(4));
                Assert.That(first.Chart.Notes[1].Kind, Is.EqualTo(NoteKind.Balloon), "No partner: OpenTaiko downgrades it.");

                first.Hit(false, 0.1);
                first.Hit(false, 0.2);
                second.Hit(false, 0.2);
                Assert.That(play.kusudama.Ball, Is.SameAs(ball));
                play.kusudama.ShowTime(0.6);
                Assert.That(play.kusudama.Remaining, Is.EqualTo(1));
                foreach (var lane in play.Lanes) lane.RenderNotes(0.6, false, false);
                Assert.That(play.Lanes.All(lane => lane.NoteRoot(0) == null), Is.True, "Both lanes hide the struck kusudama.");
                second.Hit(false, 0.7);
                Assert.That(ball.IsBroken && first.Resolved[0] && second.Resolved[0], Is.True);
                Assert.That(new[] { first.Score, second.Score }, Is.EqualTo(new[] { 200, 200 }));
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }
    }
}

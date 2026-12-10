using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class PlayOptionsFlowTests
    {
        [UnityTest]
        public IEnumerator PlaySceneAppliesTheSavedOptions()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.course = "Oni";
            song.chart = new TextAsset("TITLE:Options\nBPM:120\nCOURSE:Oni\nLEVEL:5\n#START\n"
                + string.Concat(Enumerable.Repeat("1111,\n", 8)) + "#END");
            PlayOptions.Shared = new PlayOptions { display = true, inverse = true, speed = 20, neiro = PlayOptions.Mute };
            var scores = ScoreStore.Shared;
            ScoreStore.Shared = new ScoreStore(System.IO.Path.Combine(Application.temporaryCachePath, "play-options-" + System.Guid.NewGuid() + ".sqlite3"));
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                yield return TestPlay.Open(song);
                yield return WaitForScene(SceneSwitcher.GameScene);
                var play = Object.FindAnyObjectByType<PlayScene>();
                var notes = play.Session.Chart.Notes;
                Assert.That(notes.All(n => n.Kind == NoteKind.Ka && !n.Display), Is.True, "あべこべ swaps, ドロン hides.");
                Assert.That(notes[0].ScrollX, Is.EqualTo(2));
                Assert.That(play.don == null && play.ka == null, Is.True, "無音 has no hit sounds.");
                Assert.That(play.firstLane.modifierBadges.Count, Is.EqualTo(3), "Speed, doron and abekobe badges.");
                // At x2.0 the first note is on screen half a second before it is due.
                float deadline = Time.realtimeSinceStartup + 10;
                while (play.RenderedTime < -0.4) { Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); yield return null; }
                Assert.That(play.firstLane.noteLayer.Cast<Transform>().Any(t => t.gameObject.activeSelf), Is.False);
                SceneFlowTests.Capture("PlayOptionsBadges.png");
                Assert.That(play.Session.Hit(true, notes[0].Time), Is.EqualTo(Judgment.Good), "Hidden notes are still judged.");

                // The result board shows what the play ran with, even when the options change meanwhile.
                var laneSpeedBadge = play.firstLane.modifierBadges.speed[PlayOptions.SpeedBadge(20)];
                play.TogglePause();
                play.Session.Advance(play.Session.Chart.Duration, true);
                play.SendMessage("Finish");
                PlayOptions.Shared.inverse = false;
                yield return WaitForScene(SceneSwitcher.ResultScene);
                var result = Object.FindAnyObjectByType<ResultScene>();
                var board = result.view;
                Assert.That(board.optionPlate.enabled, Is.True);
                Assert.That(board.optionPlate.sprite, Is.SameAs(result.optionPlates[2]), "The plate for three icons.");
                Assert.That(board.optionIcons.Select(i => i.enabled ? i.sprite : null), Is.EqualTo(new[] {
                    result.optionBadges.speed[PlayOptions.SpeedBadge(20)], result.optionBadges.doron, result.optionBadges.abekobe, null }));
                // result/score texture.json: the plate at (248, 177) and the icons from (280, 189), 43 apart
                // (the HudAtlas badges lack the skin's empty top row, so a pixel lower).
                Assert.That(TopLeft(board.optionPlate), Is.EqualTo(new Vector2(248, 177)));
                Assert.That(TopLeft(board.optionIcons[1]), Is.EqualTo(new Vector2(323, 190)));
                Assert.That(board.optionPlate.transform.GetSiblingIndex(), Is.LessThan(board.difficulty.transform.GetSiblingIndex()),
                    "The difficulty's rounded end lies over the plate.");
                Assert.That(board.optionIcons[0].transform.GetSiblingIndex(), Is.GreaterThan(board.difficulty.transform.GetSiblingIndex()));
                Assert.That(board.optionIcons[0].sprite, Is.SameAs(laneSpeedBadge), "The lane's badges from HudAtlas, the same pictures.");
            }
            finally
            {
                ScoreStore.Shared = scores;
                PlayOptions.Shared = new PlayOptions();
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        [UnityTest]
        public IEnumerator EachResultBoardShowsItsOwnSeatsOptions()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            try
            {
                var first = new PlayResult { Title = "Options", AutoPlay = true };
                var second = new PlayResult { Title = "Options", AutoPlay = true,
                    Options = new PlayOptions { speed = 40, random = RandomMode.Kimagure } };
                SceneSwitcher.Instance.ShowResult(null, new SeatResult(first, null), new SeatResult(second, null));
                yield return WaitForScene(SceneSwitcher.ResultScene);
                var result = Object.FindAnyObjectByType<ResultScene>();
                Assert.That(result.Boards.Count, Is.EqualTo(2));
                Assert.That(result.view.optionPlate.enabled || result.view.optionIcons.Any(i => i.enabled), Is.False, "1P played with no options.");
                var board = result.view.secondBoard;
                Assert.That(board.optionPlate.sprite, Is.SameAs(result.optionPlates[1]));
                Assert.That(board.optionIcons.Select(i => i.enabled ? i.sprite : null), Is.EqualTo(new[] {
                    result.optionBadges.speed[result.optionBadges.speed.Length - 1], result.optionBadges.kimagure, null, null }));
                // 2P's: the plate at (1203, 177) and the icons from (1235, 189), a pixel lower.
                Assert.That(TopLeft(board.optionPlate), Is.EqualTo(new Vector2(1203, 177)));
                Assert.That(TopLeft(board.optionIcons[0]), Is.EqualTo(new Vector2(1235, 190)));
                Assert.That(board.optionPlate.transform.GetSiblingIndex(), Is.LessThan(board.difficulty.transform.GetSiblingIndex()));
                yield return new WaitForSecondsRealtime(0.5f);
                TestCapture.Capture("ResultOptions2P.png");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

        /// <summary>An image's top-left corner on the result's 1920 x 1080 stage, in skin pixels (y down).</summary>
        static Vector2 TopLeft(UnityEngine.UI.Image image)
        {
            var stage = Object.FindAnyObjectByType<ResultScene>().stage;
            var corners = new Vector3[4];
            image.rectTransform.GetWorldCorners(corners);
            var local = stage.InverseTransformPoint(corners[1]);
            var rect = stage.rect;
            return new Vector2(Mathf.Round(local.x - rect.xMin), Mathf.Round(rect.yMax - local.y));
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

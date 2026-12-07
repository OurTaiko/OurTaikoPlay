using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class ScoreRankFlowTests
    {
        [UnityTest]
        public IEnumerator SongBoardAndDifficultyCardUseTheSameDynamicLineAsResults()
        {
            var store = ScoreStore.Shared;
            string path = System.IO.Path.Combine(Application.temporaryCachePath, "rank-select-" + System.Guid.NewGuid() + ".sqlite3");
            SongDefinition song = null;
            TextAsset original = null;
            var chart = new TextAsset("TITLE:Dynamic Rank\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1110,\n#END");
            try
            {
                ScoreStore.Shared = new ScoreStore(path);
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
                var select = Object.FindAnyObjectByType<SongSelectScene>();
                var overlays = select.coursePanel.parent.Find("GlobalOverlays");
                Assert.That(overlays, Is.Not.Null);
                // draw_overlays comes after the player's course and option panels.
                Assert.That(overlays.GetSiblingIndex(), Is.EqualTo(select.coursePanel.GetSiblingIndex() + 1));
                Assert.That(select.Coins.FreePlay, Is.Null, "Song select shows no credit line.");
                Assert.That(GameObject.Find("QrChip"), Is.Null, "Song select shows no QR chip.");
                Assert.That(select.Coins.HasInvite, Is.True);
                Assert.That(overlays.Find("Timer"), Is.Null, "Song select shows no timer.");
                select.Manager.OpenFolderAt(0); select.Manager.Navigate(3);
                yield return new WaitForSecondsRealtime(1f);
                song = select.Manager.FocusedSong; original = song.chart; song.chart = chart;
                var board = select.view.songBoards[System.Array.IndexOf(select.Manager.Songs, song)].scoreRank;
                var session = new PlaySession(song.Parse("Oni"));
                session.Advance(3, true);
                Assert.That(session.Score, Is.EqualTo(1000020));
                var resultData = PlayResult.From(session, song.ScoreKey, false);
                Assert.That(resultData.KiwamiThreshold, Is.EqualTo(1000020));
                resultData.Score = 1000000;
                ScoreStore.Shared.Save(resultData);
                yield return null;
                Assert.That(board.DisplayedRank, Is.EqualTo(resultData.Rank));
                Assert.That(board.DisplayedRank, Is.EqualTo(ScoreRank.PurpleMiyabi));
                // An unplayed neighbour's board shows no rank.
                select.Manager.Right();
                yield return new WaitForSecondsRealtime(.6f);
                Assert.That((int)select.view.songBoards[System.Array.IndexOf(select.Manager.Songs, select.Manager.FocusedSong)].scoreRank.DisplayedRank, Is.Zero);
                select.Manager.Left();
                yield return new WaitForSecondsRealtime(.6f);
                select.Manager.Confirm();
                yield return new WaitForSecondsRealtime(1.4f);
                var card = select.view.cards[(int)Difficulty.Oni].scoreRank;
                Assert.That(card.DisplayedRank, Is.EqualTo(resultData.Rank));
                Assert.That(card.image.sprite.name, Is.EqualTo("s84"));

                resultData.Score = session.Score;
                ScoreStore.Shared.Save(resultData);
                yield return new WaitForSecondsRealtime(.1f);
                Assert.That(card.DisplayedRank, Is.EqualTo(resultData.Rank));
                Assert.That(card.image.sprite.name, Is.EqualTo("s86"));
                // The focused board is released while the course panel is open.
                for (int i = 0; i < 6; i++) select.Manager.Left();
                Assert.That(select.Manager.Cursor.Selected, Is.EqualTo(Difficulty.Back));
                select.Manager.Confirm();
                yield return new WaitForSecondsRealtime(.6f);
                Assert.That(board.DisplayedRank, Is.EqualTo(ScoreRank.Kiwami));
                SceneSwitcher.Instance.ShowResult(resultData);
                double deadline = Time.realtimeSinceStartupAsDouble + 20;
                while (SceneManager.GetActiveScene().name != SceneSwitcher.ResultScene || SceneSwitcher.Instance.IsInputBlocked)
                { Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline)); yield return null; }
                var result = Object.FindAnyObjectByType<ResultScene>();
                Assert.That(result.Coins, Is.Not.Null);
                Assert.That(result.Coins.FreePlay.text, Is.EqualTo(L10n.Get("Menu", "overlay.freePlay")));
                Assert.That(result.Coins.HasInvite, Is.False);
                // The credit line is drawn over the result's wipe.
                Assert.That(result.Coins.FreePlay.transform.parent.GetSiblingIndex(), Is.GreaterThan(result.stage.Find("FadeIn").GetSiblingIndex()));
                while (!result.Sequence.CanSkip)
                { Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline)); yield return null; }
                result.Don(); yield return null; yield return null;
                Assert.That(result.view.scoreRank.DisplayedRank, Is.EqualTo(ScoreRank.Kiwami));
            }
            finally
            {
                if (song != null) song.chart = original;
                Object.Destroy(chart);
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                ScoreStore.Shared = store;
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            }
        }

    }
}

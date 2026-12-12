using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Utils;

namespace OurTaiko.Tests
{
    public sealed class DanPlayFlowTests
    {
        static string Folder => Path.Combine(TestSongs.Root, "DanCharts");

        /// <summary>
        /// The course's two songs, this one and ChartB below. At BPM 240 a measure is a second. A's branch is decided on its first measure (four 良
        /// under auto: 達人); B's on no notes at all, so it must start from 普通 (accuracy 0) unless
        /// A's counts leaked into it.
        /// </summary>
        const string ChartA = "TITLE:Dan Branch A\nBPM:240\nCOURSE:Oni\nLEVEL:8\n#START\n1111,\n#BRANCHSTART p,50,90\n#N\n1000,\n#E\n1100,\n#M\n1110,\n#BRANCHEND\n1111,\n#END\n";
        const string ChartB = "TITLE:Dan Branch B\nBPM:240\nCOURSE:Oni\nLEVEL:8\n#START\n#BRANCHSTART p,50,90\n#N\n1000,\n#E\n1100,\n#M\n1110,\n#BRANCHEND\n1111,\n#END\n";

        [SetUp]
        public void WriteCharts()
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, "a.tja"), ChartA);
            File.WriteAllText(Path.Combine(Folder, "b.tja"), ChartB);
            LocalSongLibrary.EnsureInstance().UseRoot(TestSongs.Root);
        }

        [TearDown]
        public void Cleanup()
        {
            PlayOptions.ForSeat(0).auto = false;
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            LocalSongLibrary.EnsureInstance().UseRoot(TestSongs.Root);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
        }

        static DanCourseEntry Course(string exams)
        {
            var library = LocalSongLibrary.EnsureInstance();
            var course = DanCourse.Parse("{\"id\":\"local:play-test\",\"title\":\"十段\",\"color\":3,\"songs\":["
                + "{\"chart\":{\"course\":\"Oni\"},\"title\":\"Dan Branch A\"},{\"chart\":{\"course\":\"Oni\"},\"title\":\"Dan Branch B\"}],"
                + "\"exams\":" + exams + "}");
            var entry = new DanCourseResolver(library.Songs.Concat(library.Folders.SelectMany(f => f.AllSongs())).ToList(), null).Resolve(course);
            Assert.That(entry.IsPlayable, Is.True, entry.Error);
            return entry;
        }

        [UnityTest]
        public IEnumerator ACoursePlaysItsSongsInTurnAndEachStartsOnTheNormalRoute()
        {
            PlayOptions.ForSeat(0).auto = true;
            var entry = Course("[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[10]},{\"type\":\"bad\",\"range\":\"less\",\"value\":[5]},"
                + "{\"type\":\"good\",\"range\":\"more\",\"value\":[[3],[3]]}]");
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.DanSelectScene);
            yield return null;
            SceneSwitcher.EnsureInstance().PlayDan(entry);
            // The course's loading cover: black, then the night sky with its plaque and name.
            yield return WaitUntil(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongLoadingScene, 10);
            var cover = SceneSwitcher.Instance.DanCover;
            Assert.That(cover.IsVisible && SceneSwitcher.Instance.IsCovered, Is.True);
            Assert.That(SceneSwitcher.Instance.Curtain.IsVisible, Is.False, "Not the rainbow curtain.");
            yield return new WaitForSecondsRealtime(1f);
            Assert.That(cover.rank.text, Is.EqualTo("十\n段"));
            Assert.That(cover.plaque.color.a, Is.EqualTo(1));
            TestCapture.Capture("DanLoading.png", canvas: cover.GetComponentInParent<Canvas>().rootCanvas);
            yield return WaitForScene(SceneSwitcher.DanPlayScene, 30);
            Assert.That(cover.IsVisible, Is.False, "It fades away over the play scene.");
            var scene = Object.FindAnyObjectByType<DanPlayScene>();
            Assert.That(scene.SongIndex, Is.Zero);
            // The dojo's own top band: its cloud layers slide.
            var band = Object.FindObjectsByType<StageBandView>().Single(b => b.name == "DanBackground");
            Assert.That(band.Layers.Select(l => l.clip), Is.EqualTo(new[] { "normal_back", "normal_mid_b", "normal_mid_c", "normal_petals", "normal_front" }));
            Assert.That(band.Layers.Select(l => l.Clip.Frames.Length), Is.EqualTo(new[] { 1280, 1599, 1759, 320, 1280 }), "Each layer comes round in its own time.");
            double cloud = band.Seconds;
            Assert.That(scene.view.rows.Count(r => r.root.gameObject.activeSelf), Is.EqualTo(2), "The gauge exam has its plate, not a row.");
            Assert.That(scene.view.gaugePlate.gameObject.activeSelf, Is.True);
            Assert.That(scene.view.gaugeValue.text, Is.EqualTo(L10n.Format("Dan", "exam.gaugeMore", 10)));
            // The doors close before the first song too, with its title.
            yield return WaitUntil(() => scene.BetweenElapsedMs > 1500, 5);
            Assert.That(scene.view.between.gameObject.activeSelf, Is.True);
            Assert.That(scene.view.betweenTitle.text, Is.EqualTo("Dan Branch A"));
            Assert.That(scene.view.doorRight.parent.Find("Fill"), Is.Null, "No black behind the doors.");
            TestCapture.Capture("DanPlayDoors.png");
            // Parted: the title is on the lane under them until the song starts.
            yield return WaitUntil(() => scene.BetweenElapsedMs > DanBetween.OpenMs + 600, 6);
            Assert.That(scene.view.betweenTitle.gameObject.activeInHierarchy, Is.True);
            Assert.That(scene.view.betweenTitle.color.a, Is.EqualTo(1));
            TestCapture.Capture("DanPlayTitle.png");
            // No note shows while the title is up; the song begins once it has gone.
            yield return Waits.Until(() =>
            {
                if (!scene.view.betweenTitle.gameObject.activeInHierarchy) return true;
                Assert.That(scene.firstLane.noteLayer.Cast<Transform>().Count(t => t.gameObject.activeSelf), Is.Zero, "A note under the title.");
                return false;
            }, "The first song's title never left the lane.");

            // Song A: its first measure (auto, all 良) takes it to 達人.
            yield return WaitUntil(() => scene.ChartTime > 1.6, 15);
            Assert.That(scene.Session.CurrentBranch, Is.EqualTo(BranchRoute.Master));
            Assert.That(scene.view.between.gameObject.activeSelf, Is.False, "The song starts once the doors' black fill and title have cleared.");
            Assert.That(scene.BetweenElapsedMs, Is.GreaterThan(DanBetween.TotalMs + 2000), "The title goes, then the song's 2 s lead.");
            var first = scene.Session;
            Assert.That(band.Seconds, Is.GreaterThan(cloud));
            // The petals are out of the band for part of their clip, so that layer may draw nothing.
            Assert.That(band.Layers.Where(l => l.clip != "normal_petals").Select(l => l.RunCount), Has.All.EqualTo(1), "Every layer is drawn.");
            TestCapture.Capture("DanPlay.png");

            // The doors close over the lane with song B's title.
            yield return WaitUntil(() => scene.SongIndex == 1, 15);
            // Nothing of song A stays on the lane; the course's gauge carries on.
            Assert.That(scene.firstLane.noteLayer.Cast<Transform>().Count(t => t.gameObject.activeSelf), Is.Zero);
            Assert.That(scene.Gauge.Points, Is.GreaterThan(0));
            Assert.That(scene.firstLane.soulGauge.FilledCells, Is.GreaterThan(0));
            Assert.That(scene.Lane.Carry.Good, Is.EqualTo(11), "Song A's 良 carry into the course's counts.");
            // 段位道場 has no score rank badge (issue #70), whatever the course's score.
            Assert.That(ScoreRankUtil.FromScore(scene.Lane.Carry.Score, 1000000), Is.Not.EqualTo(ScoreRank.None), "A score that has a rank in a normal play.");
            Assert.That(scene.firstLane.scoreCounter.scoreRank, Is.Null);
            var badge = scene.firstLane.scoreCounter.GetComponentInChildren<PlayScoreRankView>(true);
            Assert.That(badge.gameObject.activeSelf, Is.False);
            Assert.That(badge.rank.image.enabled, Is.False);
            Assert.That(scene.Lane.DisplayCombo, Is.EqualTo(11), "The combo runs on into song B.");
            // As before the first song: the doors have closed 1.5 s into their clip.
            yield return WaitUntil(() => scene.BetweenElapsedMs > 1500, 5, "The doors before song B never closed.");
            Assert.That(scene.view.between.gameObject.activeSelf, Is.True);
            Assert.That(scene.view.betweenTitle.text, Is.EqualTo("Dan Branch B"));
            TestCapture.Capture("DanPlayBetween.png");

            // Song B: a new session, decided on its own (no notes yet: 普通).
            yield return WaitUntil(() => scene.ChartTime > 0.3, 15);
            Assert.That(scene.Session, Is.Not.SameAs(first));
            Assert.That(scene.Session.CurrentBranch, Is.EqualTo(BranchRoute.Normal), "The branch counters start over with each song.");
            yield return WaitUntil(() => scene.view.between.gameObject.activeSelf == false, 5);

            // The course passed: 合格 over the lane, on the clear ending's dancers.
            yield return WaitUntil(() => scene.IsFinished, 30);
            yield return WaitUntil(() => scene.firstLane.ending.danWord.isActiveAndEnabled, 5, "合格 never showed over the lane.");
            Assert.That(scene.firstLane.ending.danWord.enabled, Is.True, "合格");
            Assert.That(scene.firstLane.ending.GetComponentsInChildren<UnityEngine.UI.Image>().Any(i => i.enabled && System.Array.IndexOf(scene.firstLane.ending.clearText, i.sprite) >= 0), Is.False, "No クリア成功.");
            TestCapture.Capture("DanPlayPass.png");

            yield return WaitForScene(SceneSwitcher.DanResultScene, 40);
            var result = SceneSwitcher.Instance.LastDan;
            Assert.That(result, Is.Not.Null);
            Assert.That(result.Songs.Length, Is.EqualTo(2));
            Assert.That(result.Songs.Select(s => s.Good), Is.EqualTo(new[] { 11, 5 }));
            Assert.That(result.Progress.Total.Good, Is.EqualTo(16));
            Assert.That(result.MaxCombo, Is.EqualTo(16));
            Assert.That(result.Verdict, Is.EqualTo(6), "Gold, no 可, no 不可.");

            // The result: under オート nothing is recorded, and the plate says so.
            var screen = Object.FindAnyObjectByType<DanResultScene>();
            Assert.That(screen.Recorded, Is.False);
            Assert.That(screen.view.noSave.gameObject.activeSelf, Is.True);
            Assert.That(DanRecordStore.Shared.Get(DanRecordStore.Key(entry)), Is.Null);
            yield return UntilThePlatesHaveLanded(screen);
            Assert.That(screen.view.plates[0].title.text, Is.EqualTo("Dan Branch A"));
            Assert.That(screen.view.plates[1].unreached.enabled, Is.False);
            TestCapture.Capture("DanResultSongs.png");
            screen.Don();
            yield return new WaitForSecondsRealtime(0.4f);
            Assert.That(screen.Flow.State, Is.EqualTo(DanResultFlow.Phase.Totals));
            Assert.That(screen.view.exams[0].gauge.gameObject.activeSelf, Is.True, "The gauge exam is the soul gauge row.");
            Assert.That(screen.view.exams[2].root.gameObject.activeSelf, Is.False, "The rows land after the totals have counted up.");
            // The totals count up from the ones; the soul gauge fills alongside.
            yield return new WaitForSecondsRealtime(1.9f);
            Assert.That(screen.view.scoreDigits.Count(d => d.enabled), Is.InRange(1, 6));
            Assert.That(screen.view.exams[0].fill.rectTransform.sizeDelta.x, Is.GreaterThan(0));
            TestCapture.Capture("DanResultCountUp.png");
            // Left alone, the rows land and fill one by one and the stamp follows.
            yield return WaitUntil(() => screen.Flow.StampShown(GameTimeline.FrameTime * 1000), 25);
            Assert.That(screen.view.exams[2].songs[1].root.gameObject.activeInHierarchy, Is.True, "A per-song exam shows both songs.");
            Assert.That(screen.view.stamp.enabled, Is.True);
            Assert.That(screen.view.stamp.sprite.name, Is.EqualTo("gold_clear_03"));
            Assert.That(screen.view.exams[0].flame.enabled, Is.True, "A full gauge's soul burns.");
            Assert.That(screen.Celebrates, Is.False, "オート records nothing, so nothing to celebrate.");
            // Settled: the stamp's voice has been said, long after a hit may leave.
            yield return WaitUntil(() => screen.IsSettled, 5, "The result never settled after its stamp.");
            TestCapture.Capture("DanResultTotals.png");
            screen.Don();
            Assert.That(screen.HasLeft, Is.True, "A hit after the stamp leaves.");
            yield return WaitForScene(SceneSwitcher.DanSelectScene, 10);
        }

        [UnityTest]
        public IEnumerator AFailedExamEndsTheCourseAfterItsSong()
        {
            var entry = Course("[{\"type\":\"bad\",\"range\":\"less\",\"value\":[1]}]");
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.DanSelectScene);
            yield return null;
            SceneSwitcher.EnsureInstance().PlayDan(entry);
            yield return WaitForScene(SceneSwitcher.DanPlayScene, 30);
            var scene = Object.FindAnyObjectByType<DanPlayScene>();
            // Nobody plays: the first note is a 不可 and the exam fails at once, but the song plays on.
            yield return WaitUntil(() => scene.Progress.AnyFailed, 15);
            Assert.That(scene.SongEnded, Is.False);
            Assert.That(scene.view.rows[0].failed.enabled, Is.True);
            TestCapture.Capture("DanPlayFailed.png");
            // The course failed: 不合格 over the lane two seconds after its last note, the music fading out.
            yield return WaitUntil(() => scene.IsFinished, 30);
            Assert.That(scene.ChartTime, Is.EqualTo(scene.SongEndNow()).Within(0.1), "The song's end, as a normal play's.");
            double endedAt = scene.SongTime;
            yield return WaitUntil(() => scene.SongTime > endedAt + 1, 5, "The song clock did not run on under the ending.");
            Assert.That(scene.SongTime, Is.GreaterThan(endedAt + 1), "The song clock runs on under the ending.");
            Assert.That(scene.music.AudioFade(), Is.LessThan(1).And.GreaterThan(0), "The music is fading out.");
            yield return WaitUntil(() => scene.firstLane.ending.GetComponentsInChildren<UnityEngine.UI.Image>().Any(i => i.enabled && i.sprite == scene.firstLane.ending.danFail), 5,
                "不合格 never showed over the lane.");
            Assert.That(scene.firstLane.ending.GetComponentsInChildren<UnityEngine.UI.Image>().Any(i => i.enabled && i.sprite == scene.firstLane.ending.danFail), Is.True, "不合格");
            Assert.That(scene.firstLane.ending.danWord.gameObject.activeSelf, Is.False);
            TestCapture.Capture("DanPlayFailEnding.png");
            yield return WaitForScene(SceneSwitcher.DanResultScene, 30);
            var result = SceneSwitcher.Instance.LastDan;
            Assert.That(result.Songs.Length, Is.EqualTo(1), "The course stopped after its first song.");
            Assert.That(result.Verdict, Is.Zero);

            // Played for real: the attempt is recorded, and song A's score with it.
            var screen = Object.FindAnyObjectByType<DanResultScene>();
            Assert.That(screen.Recorded, Is.True);
            var best = DanRecordStore.Shared.Get(DanRecordStore.Key(entry));
            Assert.That(best.HasValue, Is.True);
            Assert.That((best.Value.Verdict, best.Value.Arrival), Is.EqualTo((0, 1)));
            var songA = entry.Songs[0].Song;
            Assert.That(ScoreStore.Shared.Get(songA.ScoreKey, Difficulty.Oni)?.bad, Is.EqualTo(9), "Unplayed on the normal route: 4 + 1 + 4 不可.");
            yield return UntilThePlatesHaveLanded(screen);
            Assert.That(screen.view.plates[1].unreached.enabled, Is.True, "Song B was never reached.");
            screen.Don();
            Assert.That(screen.Flow.State, Is.EqualTo(DanResultFlow.Phase.Totals));
            yield return UntilTheDrumIsFree(screen);
            screen.Don();
            Assert.That(screen.Flow.Skipped, Is.True, "The second hit landed page 2 at once.");
            yield return WaitUntil(() => screen.Flow.StampShown(Now), 5, "The stamp never landed after the skip.");
            Assert.That(screen.view.stamp.enabled, Is.True);
            Assert.That(screen.view.stamp.sprite.name, Is.EqualTo("fail"));
            TestCapture.Capture("DanResultFailed.png");
            yield return UntilTheStampHasStood(screen);
            screen.Don();
            Assert.That(screen.HasLeft, Is.True, "A hit after the stamp leaves.");
            yield return WaitForScene(SceneSwitcher.DanSelectScene, 10);
        }

        [UnityTest]
        public IEnumerator TheGaugeIsRedUpToTheGaugeExamsBorderAndNeverStepsUp()
        {
            PlayOptions.ForSeat(0).auto = true;
            // 60 % is 30 cells: the red track ends there and the gold one goes on to the end.
            var entry = Course("[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[60]}]");
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.DanSelectScene);
            yield return null;
            SceneSwitcher.EnsureInstance().PlayDan(entry);
            yield return WaitForScene(SceneSwitcher.DanPlayScene, 40);
            var scene = Object.FindAnyObjectByType<DanPlayScene>();
            var gauge = scene.firstLane.soulGauge;
            Assert.That(gauge.DanBorderCell, Is.EqualTo(30));
            Assert.That(gauge.border.enabled && gauge.danTrack.enabled, Is.True, "The gold track and the red one.");
            Assert.That(gauge.empty.enabled, Is.False);
            Assert.That(gauge.clearLabel.gameObject.activeSelf, Is.False, "No クリア mark.");
            Assert.That(gauge.border.Current.sprite, Is.SameAs(gauge.dan.housing.sprite));
            Assert.That(gauge.border.rectTransform.sizeDelta.y, Is.EqualTo(88), "The cabinet's frame is 88 px tall, not squeezed.");
            Assert.That(gauge.danTrack.color, Is.EqualTo(new Color(105 / 255f, 0, 0)).Using(ColorEqualityComparer.Instance), "The other gauges' red cell colour.");
            Assert.That(gauge.danTrack.rectTransform.sizeDelta.x, Is.EqualTo(20.88f * 30).Within(0.01f));
            Assert.That(gauge.ticks.LongFrom, Is.GreaterThan(SoulGaugeView.Cells), "Only short dividers: the gauge never steps up.");
            Assert.That(gauge.ticks.color.a, Is.EqualTo(0.68f).Within(0.001f), "The other gauges' dividers.");
            Assert.That(gauge.rainbowSampler.clip, Is.SameAs(gauge.dan.rainbow), "The flat rainbow.");

            // Before the first note, so no judgment moves the gauge under the pictures.
            yield return Waits.Until(() => !scene.view.betweenTitle.gameObject.activeInHierarchy, "The first song's title never left the lane.");
            // `ago`: the value is shown as if set that many seconds before, so an animation it starts
            // (the rainbow's intro) is already over without waiting on the play's clock: the song's first
            // note is close, and once auto hits it the play sets the gauge to its own value.
            void Show(double value, double ago = 0)
            {
                Assert.That(scene.ChartTime, Is.LessThan(0), "Still in the song's lead.");
                // Twice, so no cell is fading in.
                gauge.SetValue(value, scene.ChartTime - ago);
                gauge.SetValue(value, scene.ChartTime - ago);
            }

            Show(0.4);
            yield return null;
            Assert.That(gauge.red.sprite.name, Is.EqualTo("1p_bar"), "The other gauges' lit bar.");
            Assert.That(gauge.red.rectTransform.sizeDelta.x, Is.EqualTo(20 * SoulGaugeView.CellWidth));
            Assert.That(gauge.soul.sprite, Is.SameAs(gauge.soulDark));
            Assert.That(gauge.goldTop.enabled || gauge.goldBottom.enabled || gauge.clearCap.enabled, Is.False);
            TestCapture.Capture("DanGaugeBelowBorder.png");

            Show(0.7);
            yield return null;
            // All of it turns to the gold bar's upper part, on the red bar's rows: no step.
            Assert.That(gauge.red.enabled, Is.False);
            Assert.That(gauge.goldTop.enabled, Is.True, "Yellow once the border cell is lit.");
            Assert.That(gauge.goldTop.sprite.name, Is.EqualTo("bar_clear_top"));
            Assert.That(gauge.goldTop.rectTransform.anchoredPosition, Is.EqualTo(new Vector2(738, gauge.redFadeY)));
            Assert.That(gauge.goldTop.rectTransform.sizeDelta, Is.EqualTo(new Vector2(35 * SoulGaugeView.CellWidth, 33)));
            Assert.That(gauge.soul.sprite, Is.SameAs(gauge.soulLit));
            Assert.That(gauge.goldBottom.enabled || gauge.clearCap.enabled, Is.False);
            TestCapture.Capture("DanGaugeAboveBorder.png");

            Show(1, 0.7);
            yield return null;
            Assert.That(scene.ChartTime, Is.LessThan(0), "No judgment has moved the gauge since.");
            Assert.That(gauge.rainbowA.enabled, Is.True);
            Assert.That(gauge.rainbowA.rectTransform.sizeDelta, Is.EqualTo(new Vector2(1080, 48)));
            Assert.That(gauge.goldTop.rectTransform.sizeDelta.x, Is.EqualTo(1044), "The cells stop at the frame.");
            TestCapture.Capture("DanGaugeFull.png");
        }

        /// <summary>The 段位 result's clock (DanResultScene's own), in milliseconds.</summary>
        static double Now => GameTimeline.FrameTime * 1000;

        /// <summary>The result takes a drum hit again: every change locks the drum for DanResultFlow.InputLockMs.</summary>
        static IEnumerator UntilTheDrumIsFree(DanResultScene screen) =>
            Waits.Until(() => screen.Flow != null && Now - screen.Flow.ChangedAt >= DanResultFlow.InputLockMs, "The result's drum lock never ended.");

        /// <summary>The stamp has shown for DanResultFlow.WaitMs, so a hit moves on from the totals.</summary>
        static IEnumerator UntilTheStampHasStood(DanResultScene screen) =>
            Waits.Until(() => screen.Flow.PageTime(Now) >= screen.Flow.StampAt + DanResultFlow.WaitMs && Now - screen.Flow.ChangedAt >= DanResultFlow.InputLockMs,
                "The stamp never stood long enough for a hit to move on.");

        /// <summary>
        /// Page 1's plates have all slid in by themselves and the drum is free, so the next hit turns
        /// to the totals (before that it would only land the plates).
        /// </summary>
        static IEnumerator UntilThePlatesHaveLanded(DanResultScene screen) =>
            Waits.Until(() => screen.Flow != null && screen.Flow.SongsTime(Now) >= DanResultFlow.LandMs(screen.Flow.Songs - 1) + DanResultFlow.SlideMs
                && Now - screen.Flow.ChangedAt >= DanResultFlow.InputLockMs, "The result's plates never landed.");

        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds, string message = "Timed out waiting on the 段位 play.") =>
            Waits.Until(condition, message, seconds);

        static IEnumerator WaitForScene(string scene, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Waiting for " + scene); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}

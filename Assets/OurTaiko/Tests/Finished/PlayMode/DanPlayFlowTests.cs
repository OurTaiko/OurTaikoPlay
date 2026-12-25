using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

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
            var entry = Course("[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[10]},{\"type\":\"bad\",\"range\":\"less\",\"value\":[5]},"
                + "{\"type\":\"good\",\"range\":\"more\",\"value\":[[3],[3]]}]");
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.DanSelectScene);
            yield return null;
            // On the menu, as a player turns it on: coming to a menu after a play (an earlier test's)
            // puts the options back to the defaults (PlayerDefaults).
            PlayOptions.ForSeat(0).auto = true;
            SceneSwitcher.EnsureInstance().PlayDan(entry);
            yield return WaitForScene(SceneSwitcher.DanPlayScene, 30);
            var scene = Object.FindAnyObjectByType<DanPlayScene>();
            Assert.That(scene.SongIndex, Is.Zero);

            // Song A: its first measure (auto, all 良) takes it to 達人.
            yield return WaitUntil(() => scene.ChartTime > 1.6, 30);
            Assert.That(scene.Session.CurrentBranch, Is.EqualTo(BranchRoute.Master));
            var first = scene.Session;

            yield return WaitUntil(() => scene.SongIndex == 1, 15);
            // Nothing of song A stays on the lane; the course's gauge carries on.
            Assert.That(scene.firstLane.noteLayer.Cast<Transform>().Count(t => t.gameObject.activeSelf), Is.Zero);
            Assert.That(scene.Gauge.Points, Is.GreaterThan(0));
            Assert.That(scene.Lane.Carry.Good, Is.EqualTo(11), "Song A's 良 carry into the course's counts.");
            Assert.That(scene.Lane.DisplayCombo, Is.EqualTo(11), "The combo runs on into song B.");

            // Song B: a new session, decided on its own (no notes yet: 普通).
            yield return WaitUntil(() => scene.ChartTime > 0.3, 30);
            Assert.That(scene.Session, Is.Not.SameAs(first));
            Assert.That(scene.Session.CurrentBranch, Is.EqualTo(BranchRoute.Normal), "The branch counters start over with each song.");

            yield return WaitForScene(SceneSwitcher.DanResultScene, 40);
            var result = SceneSwitcher.Instance.LastDan;
            Assert.That(result, Is.Not.Null);
            Assert.That(result.Songs.Length, Is.EqualTo(2));
            Assert.That(result.Songs.Select(s => s.Good), Is.EqualTo(new[] { 11, 5 }));
            Assert.That(result.Progress.Total.Good, Is.EqualTo(16));
            Assert.That(result.MaxCombo, Is.EqualTo(16));
            Assert.That(result.Verdict, Is.EqualTo(6), "Gold, no 可, no 不可.");

            // The result: under オート nothing is recorded.
            var screen = Object.FindAnyObjectByType<DanResultScene>();
            Assert.That(screen.Recorded, Is.False);
            Assert.That(DanRecordStore.Shared.Get(DanRecordStore.Key(entry)), Is.Null);
            yield return UntilThePlatesHaveLanded(screen);
            screen.Don();
            Assert.That(screen.Flow.State, Is.EqualTo(DanResultFlow.Phase.Totals));
            // Left alone, the totals count up and the stamp follows.
            yield return WaitUntil(() => screen.Flow.StampShown(GameTimeline.FrameTime * 1000), 25);
            Assert.That(screen.view.stamp.enabled, Is.True);
            Assert.That(screen.Celebrates, Is.False, "オート records nothing, so nothing to celebrate.");
            // Settled: the stamp's voice has been said, long after a hit may leave.
            yield return WaitUntil(() => screen.IsSettled, 5, "The result never settled after its stamp.");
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
            screen.Don();
            Assert.That(screen.Flow.State, Is.EqualTo(DanResultFlow.Phase.Totals));
            yield return UntilTheDrumIsFree(screen);
            screen.Don();
            Assert.That(screen.Flow.Skipped, Is.True, "The second hit landed page 2 at once.");
            yield return WaitUntil(() => screen.Flow.StampShown(Now), 5, "The stamp never landed after the skip.");
            Assert.That(screen.view.stamp.enabled, Is.True);
            yield return UntilTheStampHasStood(screen);
            screen.Don();
            Assert.That(screen.HasLeft, Is.True, "A hit after the stamp leaves.");
            yield return WaitForScene(SceneSwitcher.DanSelectScene, 10);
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

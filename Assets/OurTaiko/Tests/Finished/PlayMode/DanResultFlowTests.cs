using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class DanResultFlowTests
    {
        static string Folder => Path.Combine(TestSongs.Root, "DanResultCharts");

        [SetUp]
        public void WriteCharts()
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, "a.tja"), "TITLE:Result A\nBPM:240\nCOURSE:Oni\nLEVEL:8\n#START\n1111,1111,\n#END\n");
            File.WriteAllText(Path.Combine(Folder, "b.tja"), "TITLE:Result B\nBPM:240\nCOURSE:Oni\nLEVEL:9\n#START\n1111,\n#END\n");
            LocalSongLibrary.EnsureInstance().UseRoot(TestSongs.Root);
        }

        [TearDown]
        public void Cleanup()
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            LocalSongLibrary.EnsureInstance().UseRoot(TestSongs.Root);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
        }

        static DanCourseEntry Course(string exams)
        {
            var library = LocalSongLibrary.EnsureInstance();
            var songs = library.Songs.Concat(library.Folders.SelectMany(f => f.AllSongs())).ToList();
            var course = DanCourse.Parse("{\"id\":\"local:result-test\",\"title\":\"名人\",\"color\":5,\"songs\":["
                + "{\"chart\":{\"course\":\"Oni\"},\"title\":\"Result A\"},{\"chart\":{\"course\":\"Oni\"},\"title\":\"Result B\",\"hidden\":true}],"
                + "\"exams\":" + exams + "}");
            var entry = new DanCourseResolver(songs, null).Resolve(course);
            Assert.That(entry.IsPlayable, Is.True, entry.Error);
            return entry;
        }

        /// <summary>A course that failed out on its first song.</summary>
        static DanPlayResult FailedOut(DanCourseEntry entry)
        {
            var progress = new DanProgress(entry.Course, new[] { 8, 4 });
            progress.Update(new DanSongStats { Bad = 8 }, 0);
            progress.EndSong();
            return new DanPlayResult
            {
                Run = new DanRun(entry), Progress = progress, Verdict = progress.Verdict(),
                Songs = new[] { new PlayResult { ChartKey = entry.Songs[0].Song.ScoreKey, Bad = 8 } },
            };
        }

        /// <summary>Issue #72: touch and the mouse step through the result like the drum, down to leaving.</summary>
        [UnityTest]
        public IEnumerator ATapAnywhereIsADrumHit()
        {
            var entry = Course("[{\"type\":\"bad\",\"range\":\"less\",\"value\":[1]}]");
            var result = FailedOut(entry);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.DanSelectScene);
            yield return null;
            SceneSwitcher.EnsureInstance().ShowDanResult(result);
            yield return WaitForScene(SceneSwitcher.DanResultScene);
            var screen = Object.FindAnyObjectByType<DanResultScene>();
            var tap = screen.view.tapArea;
            Assert.That(tap, Is.Not.Null);
            // Nothing else on the screen catches the tap, in the middle or at a corner.
            foreach (var at in new[] { new Vector2(Screen.width / 2f, Screen.height / 2f), new Vector2(4, 4) })
            {
                Canvas.ForceUpdateCanvases();
                var hits = new System.Collections.Generic.List<RaycastResult>();
                EventSystem.current.RaycastAll(Pointer(at), hits);
                Assert.That(hits.FirstOrDefault().gameObject, Is.SameAs(tap.gameObject), "Top hit at " + at);
            }

            yield return UntilTheDrumIsFree(screen);
            Tap(tap);
            Assert.That(screen.Flow.State, Is.EqualTo(DanResultFlow.Phase.Songs), "The first tap lands the plates.");
            yield return UntilTheDrumIsFree(screen);
            Tap(tap);
            Assert.That(screen.Flow.State, Is.EqualTo(DanResultFlow.Phase.Totals));
            yield return UntilTheDrumIsFree(screen);
            Tap(tap);
            Assert.That(screen.Flow.Skipped, Is.True, "A tap before the stamp lands everything.");
            yield return UntilTheStampHasStood(screen);
            Tap(tap);
            Assert.That(screen.HasLeft, Is.True, "不合格: a tap after the stamp leaves.");
            yield return WaitForScene(SceneSwitcher.DanSelectScene);
        }

        static PointerEventData Pointer(Vector2 at) => new PointerEventData(EventSystem.current)
        {
            pointerId = 3, button = PointerEventData.InputButton.Left, position = at,
        };

        static void Tap(ResultPointerControl control)
        {
            var data = Pointer(new Vector2(Screen.width / 2f, Screen.height / 2f));
            control.OnPointerDown(data); control.OnPointerUp(data); control.OnPointerClick(data);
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

        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Waiting for " + scene); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}

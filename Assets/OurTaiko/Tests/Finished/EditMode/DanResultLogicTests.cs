using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class DanResultLogicTests
    {
        [Test]
        public void HitsShowThePlatesTurnThePageLandItAndLeave()
        {
            var flow = new DanResultFlow(3, 0);
            Assert.That(flow.Hit(100), Is.False, "Input lock.");
            Assert.That(flow.Hit(600), Is.True);
            Assert.That(flow.State, Is.EqualTo(DanResultFlow.Phase.Songs), "The first hit lands every plate.");
            Assert.That(flow.SongsTime(600), Is.GreaterThanOrEqualTo(DanResultFlow.LandMs(2) + DanResultFlow.SlideMs));
            Assert.That(flow.Hit(700), Is.False, "Each change locks the drum for 500 ms.");
            flow.Hit(1100);
            Assert.That(flow.State, Is.EqualTo(DanResultFlow.Phase.Totals));
            Assert.That(flow.StampShown(1200), Is.False);
            double stamp = 1100 + flow.StampAt;
            Assert.That(flow.StampShown(stamp), Is.True, "The stamp lands on its own.");
            Assert.That(flow.Hit(stamp + 100), Is.False, "The stamp stays up 500 ms.");
            flow.Hit(stamp + 600);
            Assert.That(flow.State, Is.EqualTo(DanResultFlow.Phase.Left));

            var quick = new DanResultFlow(1, 0);
            quick.Hit(5000); quick.Hit(5600);
            Assert.That(quick.Skipped, Is.True, "A hit before the stamp lands everything.");
            Assert.That(quick.StampShown(5600 + DanResultFlow.WaitMs), Is.True, "The stamp follows 500 ms on.");
            Assert.That(quick.Hit(5600 + DanResultFlow.WaitMs + 100), Is.False);
        }

        [Test]
        public void RecordsKeepEveryAttemptAndAChangedCourseIsAnother()
        {
            string path = Path.Combine(Path.GetTempPath(), "dan-records-" + Guid.NewGuid().ToString("N") + ".sqlite3");
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            var chart = new TextAsset("TITLE:x\nBPM:120\nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END");
            try
            {
                song.name = "x"; song.localChartSha256 = "abc"; song.chart = chart;
                DanCourseEntry Entry(string exams) => new DanCourseResolver(new[] { song }, null).Resolve(DanCourse.Parse(
                    "{\"id\":\"local:r\",\"title\":\"x\",\"songs\":[{\"chart\":{\"sha256\":\"abc\"}}],\"exams\":" + exams + "}"));
                Assert.That(Entry("[]").IsPlayable, Is.True);
                var store = new DanRecordStore(path);
                string key = DanRecordStore.Key(Entry("[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[100]}]"));
                Assert.That(store.Get(key), Is.Null);
                Assert.That(store.Save(key, "x", 1, 900000, 300, 10000, 3), Is.Null, "No best before the first attempt.");
                var before = store.Save(key, "x", 0, 950000, 200, 5000, 1);
                Assert.That(before?.Verdict, Is.EqualTo(1));
                var best = new DanRecordStore(path).Get(key).Value;
                Assert.That((best.Verdict, best.Score, best.Arrival, best.Attempts), Is.EqualTo((1, 950000, 3, 2)));
                Assert.That(DanRecordStore.Key(Entry("[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[90]}]")), Is.Not.EqualTo(key));
                // The bests under each exam: the gauge's percentage, per-song counts where the song
                // was reached (less keeps the lowest), course-wide counts over the songs played; rows
                // from before the counts were kept do not count.
                var course = DanCourse.Parse("{\"id\":\"local:b\",\"title\":\"b\",\"songs\":[{\"chart\":{\"sha256\":\"abc\"}},{\"chart\":{\"sha256\":\"abc\"}}],"
                    + "\"exams\":[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[100]},{\"type\":\"ok\",\"range\":\"less\",\"value\":[[10],[10]]},{\"type\":\"combo\",\"range\":\"more\",\"value\":[50]}]}");
                var bests = store.ExamBests(key, course);
                Assert.That(bests.Select(b => b.All(v => v == null)), Is.All.True, "nothing counted yet");
                store.Save(key, "b", 1, 1, 1, 9900, 2, new[] { new DanSongStats { Ok = 7, MaxCombo = 40 }, new DanSongStats { Ok = 3, MaxCombo = 44 } }, 99);
                store.Save(key, "b", 0, 1, 1, 5000, 1, new[] { new DanSongStats { Ok = 2, MaxCombo = 60 } }, 50);
                bests = store.ExamBests(key, course);
                Assert.That(bests[0], Is.EqualTo(new int?[] { 99 }));
                Assert.That(bests[1], Is.EqualTo(new int?[] { 2, 3 }));
                Assert.That(bests[2], Is.EqualTo(new int?[] { 60 }));
                song.localChartSha256 = "def";
                // The same song file edited: the course now finds it by its title (x) under the new hash.
                Assert.That(DanRecordStore.Key(new DanCourseResolver(new[] { song }, null).Resolve(DanCourse.Parse(
                    "{\"id\":\"local:r\",\"title\":\"x\",\"songs\":[{\"chart\":{\"sha256\":\"abc\"},\"title\":\"x\"}],\"exams\":[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[100]}]}"))),
                    Is.Not.EqualTo(key), "Another chart is another course.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(song);
                UnityEngine.Object.DestroyImmediate(chart);
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class SongSearchTests
    {
        [Test]
        public void LocalKeywordsIncludeEveryTranslationAndMakerButNotChartCommands()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Original\nTITLEJA:夜の歌\nSUBTITLEZH:中文副标题\nMAKER:Alice\nCOURSE:Easy\nLEVEL:3\n#START\n1000,\n#END\nCOURSE:Oni\nLEVEL:8\n#START\n#SCROLL 123\n1000,\n#END");
            try
            {
                foreach (var word in new[] { "original", "夜の", "中文", "ALICE" }) Assert.That(new SongSearchQuery(word).MatchesLocal(song), Is.True, word);
                Assert.That(new SongSearchQuery("SCROLL").MatchesLocal(song), Is.False);
                Assert.That(new SongSearchQuery("", Difficulty.Easy, 8).MatchesLocal(song), Is.False, "Difficulty and stars must be from the same course.");
                Assert.That(new SongSearchQuery("", Difficulty.Oni, 8).MatchesLocal(song), Is.True);
            }
            finally { UnityEngine.Object.DestroyImmediate(song.chart); UnityEngine.Object.DestroyImmediate(song); }
        }

        /// <summary>A server's songs are searched from the song list it gave, by what the site's own search matches.</summary>
        [Test]
        public void ServerSongsAreFoundByTitlesMakersAndTheSongsNumbers()
        {
            var fixture = new OnlineFixture.Chart { Title = "夜 & ? song", Subtitle = "Second line", Maker = "Alice", NumberId = 4821, NijiiroId = 77, OfficialId = "abc_night" };
            var chart = OnlineChart.From(fixture.ToJson(), "server");
            Assert.That((chart.NumberId, chart.NijiiroId, chart.OfficialId), Is.EqualTo((4821L, 77L, "abc_night")));
            foreach (string word in new[] { "", "夜 & ?", "SONG ja", "second", "alice", "C_NIGHT", "4821", "77", "+77" })
                Assert.That(new SongSearchQuery(word).MatchesOnline(chart), Is.True, word);
            foreach (string word in new[] { "morning", "482", "78", "-77" })
                Assert.That(new SongSearchQuery(word).MatchesOnline(chart), Is.False, word);
            var course = fixture.Difficulties[0];
            var difficulty = (Difficulty)SongInfo.CourseNames.IndexOf(course.Course);
            Assert.That(new SongSearchQuery("夜", difficulty, course.Level).MatchesOnline(chart), Is.True);
            Assert.That(new SongSearchQuery("夜", difficulty, course.Level == 10 ? 9 : course.Level + 1).MatchesOnline(chart), Is.False,
                "Difficulty and stars must be from the same course.");

            // A chart described before the numbers were read (an older cached one) has none, and is still found by its words.
            var json = fixture.ToJson(); json.Remove("numberId"); json.Remove("nijiiroId"); json.Remove("officialId");
            var old = OnlineChart.From(json, "server");
            Assert.That((old.NumberId, old.NijiiroId, old.OfficialId), Is.EqualTo((0L, 0L, "")));
            Assert.That(new SongSearchQuery("夜").MatchesOnline(old), Is.True);
            Assert.That(new SongSearchQuery("4821").MatchesOnline(old), Is.False);
        }

        /// <summary>Issue #216.</summary>
        [Test]
        public void UnclearedFirstReadsTheClearFromThePlays()
        {
            using var fixture = new OnlineFixture();
            string cache = Path.Combine(Path.GetTempPath(), "ourtaiko-search-" + Guid.NewGuid().ToString("N"));
            using var client = new OnlineClient(cache);
            var failed = new OnlineFixture.Chart { Title = "Failed" };
            var cleared = new OnlineFixture.Chart { Title = "Cleared" };
            var unplayed = new OnlineFixture.Chart { Title = "Unplayed" };
            fixture.Charts.AddRange(new[] { failed, cleared, unplayed });
            string course = failed.Difficulties[0].Course;
            fixture.AddAccountScore("don", failed, course, 3000, 0);
            // A clear with a miss, under a better-scoring failed play.
            fixture.AddAccountScore("don", cleared, course, 1000, 1);
            fixture.AccountScores[1]["bad"] = 1;
            fixture.AddAccountScore("don", cleared, course, 2000, 0);
            fixture.AccountScores[2]["bad"] = 5;
            try
            {
                Task.Run(async () =>
                {
                    await fixture.ConnectAsync(client, client.Add(fixture.Server()), "don");
                    bool Needs(OnlineFixture.Chart chart, SongSearchOrder order) =>
                        client.SearchNeedsClear(client.Charts.Single(c => c.Title == chart.Title), new SongSearchQuery(order: order));
                    Assert.That(Needs(failed, SongSearchOrder.UnCleared), Is.True);
                    Assert.That(Needs(unplayed, SongSearchOrder.UnCleared), Is.True);
                    Assert.That(Needs(cleared, SongSearchOrder.UnCleared), Is.False, "Any clear counts, even under a better failed play.");
                    Assert.That(Needs(cleared, SongSearchOrder.UnFullCombo), Is.True);
                    Assert.That(Needs(cleared, SongSearchOrder.Default), Is.False);
                }).GetAwaiter().GetResult();
            }
            finally { client.Dispose(); Directory.Delete(cache, true); }
        }
    }
}

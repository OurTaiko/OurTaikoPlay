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

        [Test]
        public void KeywordLimitCountsUtf8Bytes()
        {
            Assert.DoesNotThrow(() => new SongSearchQuery(new string('歌', 66)));
            Assert.Throws<ArgumentException>(() => new SongSearchQuery(new string('歌', 67)));
            Assert.That(new SongSearchQuery(" a%b_ ").MatchesText("Axxb1"), Is.True);
            Assert.That(new SongSearchQuery(@"100\%").MatchesText("100 percent"), Is.False);
            Assert.That(new SongSearchQuery(@"100\%").MatchesText("100% complete"), Is.True);
            Assert.That(new SongSearchQuery(@"tail\").MatchesText("tail%"), Is.True, "Match the backend wildcard wrapper even for a trailing escape.");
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
            Assert.That(new SongSearchQuery("夜").MatchesOnline(null), Is.False);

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
            Assert.That(new[] { SongSearchOrder.Default, SongSearchOrder.UnCleared, SongSearchOrder.UnFullCombo, SongSearchOrder.UnPerfect }
                .Select(o => new SongSearchQuery(order: o).Wanted), Is.EqualTo(new[] { Crown.None, Crown.Clear, Crown.FullCombo, Crown.DonderfulCombo }));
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

        [Test]
        public void DifficultySearchReadsThePlayedSideAndUsesAnyQualifyingScore()
        {
            using var fixture = new OnlineFixture();
            string cache = Path.Combine(Path.GetTempPath(), "ourtaiko-search-" + Guid.NewGuid().ToString("N"));
            using var client = new OnlineClient(cache);
            var chart = new OnlineFixture.Chart { Title = "Double", Difficulties = { } };
            chart.Difficulties.Clear(); chart.Difficulties.Add(("Oni", 8, "P1")); chart.Difficulties.Add(("Hard", 6, "P2"));
            fixture.Charts.Add(chart);
            fixture.AddAccountScore("don", chart, "Oni", 1000, 2, "P1");
            fixture.AccountScores[0]["good"] = 10; fixture.AccountScores[0]["ok"] = 1; fixture.AccountScores[0]["bad"] = 0;
            fixture.AddAccountScore("don", chart, "Oni", 2000, 1, "P1");
            fixture.AccountScores[1]["bad"] = 1;
            try
            {
                Task.Run(async () =>
                {
                    await fixture.ConnectAsync(client, client.Add(fixture.Server()), "don");
                    var query = new SongSearchQuery("", Difficulty.Oni, 8, SongSearchOrder.UnFullCombo);
                    // One song: single play reads the 1P Oni block; Hard has only a 2P block, which it never reads.
                    var found = client.Charts.Single();
                    Assert.That(query.Matches(found.ToSongInfo(null)), Is.True);
                    Assert.That(found.ToSongInfo(null).Courses().Select(c => c.Difficulty), Is.EqualTo(new[] { Difficulty.Oni }));
                    Assert.That(client.SearchNeedsClear(found, query), Is.False, "Earlier FC counts even though the highest score has a miss.");
                    Assert.That(client.SearchNeedsClear(found, new SongSearchQuery("", Difficulty.Oni, 8, SongSearchOrder.UnPerfect)), Is.True);
                }).GetAwaiter().GetResult();
            }
            finally { client.Dispose(); Directory.Delete(cache, true); }
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading;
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

        [Test]
        public void SearchQueriesEveryServerKeepsDuplicateIdsAcrossServersAndReportsPartialFailure()
        {
            using var a = new OnlineFixture(); using var b = new OnlineFixture();
            string cache = Path.Combine(Path.GetTempPath(), "ourtaiko-search-" + Guid.NewGuid().ToString("N"));
            using var client = new OnlineClient(cache);
            var first = new OnlineFixture.Chart { Title = "夜 & ? song" };
            a.Charts.Add(first); b.Charts.Add(new OnlineFixture.Chart { Id = first.Id, Title = first.Title });
            try
            {
                Task.Run(async () =>
                {
                    await client.LoadCatalogAsync(client.Add(a.Server()));
                    await client.LoadCatalogAsync(client.Add(b.Server()));
                    var results = await client.SearchAsync(new SongSearchQuery("夜 & ?", Difficulty.Oni, 8));
                    Assert.That(results.Length, Is.EqualTo(2)); Assert.That(results.All(r => r.Error == null && r.Charts.Count == 1), Is.True);
                    Assert.That(results[0].Charts[0].Server, Is.Not.EqualTo(results[1].Charts[0].Server));
                    b.Fail["/api/v2/game/search"] = 500;
                    results = await client.SearchAsync(new SongSearchQuery("夜"));
                    Assert.That(results[0].Charts.Count, Is.EqualTo(1)); Assert.That(results[1].Error, Is.EqualTo("HTTP_500"));
                    using var cancel = new CancellationTokenSource(); cancel.Cancel();
                    Assert.CatchAsync<OperationCanceledException>(async () => await client.SearchAsync(new SongSearchQuery(), cancel.Token));
                }).GetAwaiter().GetResult();
            }
            finally { client.Dispose(); Directory.Delete(cache, true); }
        }

        // Issue #216. The server knows no such order, so the game asks for the default and orders itself.
        [Test]
        public void UnclearedFirstAsksTheServerForTheDefaultAndReadsTheClearFromThePlays()
        {
            Assert.That(new[] { SongSearchOrder.Default, SongSearchOrder.UnCleared, SongSearchOrder.UnFullCombo, SongSearchOrder.UnPerfect }
                .Select(o => new SongSearchQuery(order: o)).Select(q => (q.ApiOrder, q.Wanted)), Is.EqualTo(new[]
                { ("default", Crown.None), ("default", Crown.Clear), ("unfc", Crown.FullCombo), ("unperfect", Crown.DonderfulCombo) }));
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
                    var query = new SongSearchQuery(order: SongSearchOrder.UnCleared);
                    var reply = (await client.SearchAsync(query)).Single();
                    Assert.That(reply.Error, Is.Null, "The server must not be asked for an order it refuses.");
                    bool Needs(OnlineFixture.Chart chart, SongSearchOrder order) =>
                        client.SearchNeedsClear(reply.Charts.Single(c => c.Title == chart.Title), new SongSearchQuery(order: order));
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
        public void DifficultySearchCoversEverySideAndUsesAnyQualifyingScore()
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
                    var reply = (await client.SearchAsync(query)).Single();
                    Assert.That(reply.Error, Is.Null); Assert.That(reply.Charts.Count, Is.EqualTo(1));
                    // One song: single play reads the 1P Oni block; Hard has only a 2P block, which it never reads.
                    var found = reply.Charts[0];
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

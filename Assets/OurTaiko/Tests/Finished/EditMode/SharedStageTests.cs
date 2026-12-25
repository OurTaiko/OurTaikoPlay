using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World;
using OurTaiko.World.Trial;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The players of a remote round and those who watch it at the cabinet come to the same backdrop where the chart
    /// names none: by the seed the server gives the round (Room.stage_seed), whatever each has added to the game.
    /// </summary>
    public sealed class SharedStageTests
    {
        const string Tja = "TITLE:Shared\nBPM:150\nCOURSE:Oni\nLEVEL:8\n#START\n1111,\n#END\n";
        static readonly string[] Parts = { "header", "scene", "clear", "dancers", "footer", "crowd", "renda" };
        string root;

        /// <summary>A published catalog of these tests' own, six sets a part, all of them here.</summary>
        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "OurTaikoSharedStage", Guid.NewGuid().ToString("N"));
            string Sets(string part) => "\"" + part + "\": { " + string.Join(", ", Enumerable.Range(0, 6).Select(i => "\"" + part[0] + i + "\": {}")) + " }";
            Write(Path.Combine(root, "fetched", StageLibrary.CatalogFile), "{ \"version\": 1, \"presets\": { \"NAMED\": { \"header\": \"h5\", \"footer\": \"-\" } }, \"sets\": { "
                + string.Join(", ", Parts.Select(Sets)) + " } }");
            foreach (string part in Parts)
                for (int i = 0; i < 6; i++) Write(Bundle(part, i), "");
            Relaunch();
        }

        [TearDown]
        public void TearDown()
        {
            StageLibrary.Forget();
            StageDownloads.Forget();
            Directory.Delete(root, true);
        }

        void Relaunch()
        {
            StageLibrary.UseFolder(Path.Combine(root, "own"), Path.Combine(root, "fetched"));
            StageDownloads.Forget();
        }

        /// <summary>Only that a set is here is asked of these files.</summary>
        string Bundle(string part, int set) => Path.Combine(root, "fetched", part, part[0].ToString() + set + (part == "dancers" ? "_0" : "") + ".bundle");

        static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        /// <summary>The player has sets of their own that are drawn at random, in front of nobody else.</summary>
        void AddOwnSets()
        {
            Write(Path.Combine(root, "own", StageLibrary.CatalogFile), "{ \"version\": 1, \"presets\": { \"MINE\": { \"header\": \"mine\" } }, \"sets\": { "
                + string.Join(", ", Parts.Select(part => "\"" + part + "\": { \"mine\": {}, \"more\": {} }")) + " } }");
            foreach (string part in Parts)
                foreach (string set in new[] { "mine", "more" }) Write(Path.Combine(root, "own", part, set + (part == "dancers" ? "_0" : "") + ".otanim"), "");
            Relaunch();
        }

        static Room RoundOf(uint seed, int players)
        {
            var room = new Room { MatchId = "0123456789abcdef0123456789abcdef", Phase = Phase.Playing, StageSeed = seed };
            for (int seat = 0; seat < players; seat++)
                room.Members.Add(new Member { Seat = seat == 0 ? Remote.Proto.Seat._1P : Remote.Proto.Seat._2P, UserId = "u" + seat, Setup = new Setup { Course = "Oni", Side = "single", Speed = 10 } });
            return room;
        }

        /// <summary>As SongLoadingScene prepares the round for the player of a seat.</summary>
        static StageChoice AtTheDrum(uint seed, int players, int seat, string preset = null)
        {
            var request = PlayRequest.RemoteRound(null, RemoteSession.MatchOf(RoundOf(seed, players), seat));
            var choosing = StageDownloads.ResolveAsync(request.ScenePresets(preset), players == 1 ? StageMode.Single : StageMode.Double, players, request.StageDraw);
            Assert.That(choosing.IsCompletedSuccessfully, Is.True, "Nothing is to be downloaded.");
            return choosing.Result;
        }

        static StageChoice Watched(uint seed, int players, string preset = "")
        {
            var room = RoundOf(seed, players);
            var charts = new TaikoChart[2];
            for (int i = 0; i < players; i++) charts[i] = TjaParser.Parse(Tja, "Oni");
            var play = new WatchTrialFeed(room, charts, charts.Select(chart => chart == null ? null : new RemoteTrialOptions()).ToArray(), 0).Play;
            var match = WatchMatch.Of(play, (_, _) => TjaParser.Parse(Tja, "Oni"), out string refusal);
            Assert.That(refusal, Is.Null);
            var choosing = CabinetScreen.ChooseBackdropAsync(play, match, preset, CancellationToken.None);
            Assert.That(choosing.IsCompletedSuccessfully, Is.True, "Nothing is to be downloaded.");
            return choosing.Result;
        }

        static string Said(StageChoice c) => string.Join(" ", c.Preset ?? "-", c.Header, c.Renda, c.Scene, c.Clear, c.Troupe, c.Footer, c.Crowd).TrimEnd();

        static readonly uint[] Seeds = { 1, 2, 3, 70, 2147483648, 3000000000, uint.MaxValue };

        [TestCase(1)]
        [TestCase(2)]
        public void ThePlayersAndTheWatchersOfARoundSeeTheSameBackdrop(int players)
        {
            var seen = new HashSet<string>();
            foreach (uint seed in Seeds)
            {
                string watched = Said(Watched(seed, players));
                for (int seat = 0; seat < players; seat++) Assert.That(Said(AtTheDrum(seed, players, seat)), Is.EqualTo(watched), "seed " + seed + ", seat " + seat);
                Assert.That(Said(AtTheDrum(seed, players, 0, "NAMED")), Is.EqualTo(Said(Watched(seed, players, "NAMED"))).And.StartsWith("NAMED h5"), "What the preset leaves open is drawn alike too.");
                seen.Add(watched);
            }
            Assert.That(seen.Count, Is.GreaterThan(Seeds.Length / 2), "Another round, another backdrop.");
        }

        /// <summary>
        /// Games of different versions are in the same hall: what a seed comes to is not to change. A change here (the
        /// order the parts are drawn in, how the seed is used) parts the players' backdrop from the watchers' until all have it.
        /// </summary>
        [TestCase(1u, "- h1 r0 s2 c4 d3 f2 c2")]
        [TestCase(20261225u, "- h3 r2 s4 c4 d2 f3 c2")]
        // -1 to System.Random, which takes a seed without its sign.
        [TestCase(uint.MaxValue, "- h1 r0 s2 c4 d3 f2 c2")]
        public void ASeedComesToTheSameInEveryVersion(uint seed, string backdrop)
        {
            Assert.That(Said(AtTheDrum(seed, 1, 0)), Is.EqualTo(backdrop));
            Assert.That(Said(AtTheDrum(seed, 2, 0)), Is.EqualTo(string.Join(" ", backdrop.Split(' ').Take(3))), "Two have the first of its parts.");
        }

        [Test]
        public void SetsOfThePlayersOwnDoNotShiftTheDraw()
        {
            var plain = Seeds.Select(seed => Said(Watched(seed, 1))).ToArray();
            AddOwnSets();
            Assert.That(Seeds.Select(seed => Said(AtTheDrum(seed, 1, 0))), Is.EqualTo(plain));
            Assert.That(AtTheDrum(1, 1, 0, "MINE").Header, Is.EqualTo("mine"), "A preset of theirs the chart names is theirs.");
            // Drawn for this player alone, they are in the pool.
            var own = Enumerable.Range(0, 50).Select(seed => StageLibrary.PoolOf(StageDraw.Own(seed)).Choose("", StageMode.Single, StageDraw.Own(seed).Random()).Header);
            Assert.That(own, Has.Some.EqualTo("mine"));
        }

        [Test]
        public void WithoutASeedEachDrawsTheirOwn()
        {
            Assert.That(PlayRequest.RemoteRound(null, RemoteSession.MatchOf(RoundOf(0, 1), 0)).StageDraw.IsShared, Is.False);
            Assert.That(new PlayRequest(null).StageDraw.IsShared, Is.False);
            Assert.That(Said(Watched(0, 1)), Is.EqualTo(Said(Watched(0, 1))), "A play that is come back to looks as it did.");
        }

        /// <summary>The published file of a set did not come: everybody it did not come to has the same out of what is here.</summary>
        [Test]
        public void WhatDidNotComeIsMadeUpForAlike()
        {
            foreach (string part in Parts)
                for (int i = 0; i < 4; i++) File.Delete(Bundle(part, i));
            foreach (uint seed in Seeds)
            {
                string here = Said(StageLibrary.ChooseHere(new[] { "" }, StageMode.Single, StageDraw.Of(seed)));
                Assert.That((Said(AtTheDrum(seed, 1, 0)), Said(Watched(seed, 1))), Is.EqualTo((here, here)));
                Assert.That(here, Does.Not.Match("[a-z][0-3]"));
                Assert.That(StageLibrary.ChooseHere(new[] { "NAMED" }, StageMode.Single, StageDraw.Of(seed)).Preset, Is.EqualTo("NAMED"), "Its files are here.");
            }
            File.Delete(Bundle("header", 5));
            Assert.That(StageLibrary.ChooseHere(new[] { "NAMED" }, StageMode.Single, StageDraw.Of(1)).Preset, Is.Null);
        }
    }
}

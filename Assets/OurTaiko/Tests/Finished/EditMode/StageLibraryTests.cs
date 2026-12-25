using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The Stage folder a player puts their own backdrops and catalog in: theirs are drawn in place
    /// of the game's, and what of theirs cannot be read leaves the game's as it was.
    /// </summary>
    public sealed class StageLibraryTests
    {
        const string Art = "Assets/OurTaiko/Resources/Stage/";
        string folder;

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "OurTaikoStage", Guid.NewGuid().ToString("N"));
            StageLibrary.UseFolder(folder);
        }

        [TearDown]
        public void TearDown()
        {
            StageLibrary.Forget();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }

        void Put(string relative, string from)
        {
            string to = Path.Combine(folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(Art + from, to, true);
        }

        void Write(string text)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, StageLibrary.CatalogFile), text);
        }

        static string[] Clips(Chara.OtanimAsset asset) => asset.File.Clips.Select(c => c.Name).ToArray();

        [Test]
        public void APlayersFileIsDrawnInPlaceOfTheGames()
        {
            var games = StageLibrary.Load(StageCatalog.HeaderFolder, "common_0");
            Assert.That(games, Is.SameAs(Resources.Load<Chara.OtanimAsset>("Stage/header/common_0")));

            // The dojo's header under the common header's name.
            Put("header/common_0.otanim", "header/dojo.otanim");
            var theirs = StageLibrary.Load(StageCatalog.HeaderFolder, "common_0");
            Assert.That(theirs, Is.Not.SameAs(games));
            Assert.That(Clips(theirs), Is.EqualTo(Clips(Resources.Load<Chara.OtanimAsset>("Stage/header/dojo"))));
            Assert.That((theirs.texture != null, theirs.texture.width > 2), Is.EqualTo((true, true)));
            Assert.That(StageLibrary.Load(StageCatalog.HeaderFolder, "common_0"), Is.SameAs(theirs), "Read once.");
            Assert.That(StageLibrary.Load(StageCatalog.HeaderFolder, "dojo"), Is.SameAs(Resources.Load<Chara.OtanimAsset>("Stage/header/dojo")), "Only the name they gave.");

            // A file that is not an otanim is said in the log, and the game's is drawn.
            File.WriteAllText(Path.Combine(folder, "header", "common_0.otanim"), "not an otanim");
            Assert.That(StageLibrary.Load(StageCatalog.HeaderFolder, "common_0"), Is.SameAs(games));
            File.Delete(Path.Combine(folder, "header", "common_0.otanim"));
            Assert.That(StageLibrary.Load(StageCatalog.HeaderFolder, "common_0"), Is.SameAs(games));
        }

        /// <summary>Two cabinets' screens in the world mode's hall.</summary>
        [Test]
        public void PlaysShownSideBySideEachKeepTheirFiles()
        {
            foreach (string name in new[] { "both", "first", "second" }) Put("header/" + name + ".otanim", "header/dojo.otanim");
            static (string, string)[] Headers(params string[] names) => names.Select(name => (StageCatalog.HeaderFolder, name)).ToArray();
            static Chara.OtanimAsset Header(string name) => StageLibrary.Load(StageCatalog.HeaderFolder, name);
            object first = new object(), second = new object();
            StageLibrary.Keep(Headers("both", "first"), first);
            var (shared, own) = (Header("both"), Header("first"));
            StageLibrary.Keep(Headers("both", "second"), second);
            var others = Header("second");
            Assert.That((shared != null, own != null, others != null), Is.EqualTo((true, true, true)), "The second play takes nothing from the first.");

            StageLibrary.Release(first);
            Assert.That((shared != null, own == null, others != null), Is.EqualTo((true, true, true)), "Only what the first alone was drawn from goes with it.");
            StageLibrary.Release(second);
            Assert.That(StageLibrary.LoadedOutsideFiles, Is.Zero);
        }

        [Test]
        public void APlayersCatalogAddsToTheGamesAndReplacesWhatItNames()
        {
            int presets = StageLibrary.Catalog.packs.Length, headers = StageLibrary.Catalog.headers.Length;
            Assert.That(StageLibrary.Catalog.Pack("MYSTAGE"), Is.Null);
            Write(@"{
              ""version"": 1,
              ""presets"": {
                ""MYSTAGE"": { ""header"": ""mine"", ""scene"": ""common_0"", ""clear"": ""-"", ""dancers"": ""-"" },
                ""dan"": { ""header"": ""mine"" }
              },
              ""sets"": { ""header"": { ""mine"": { ""random"": false }, ""loose"": {} } }
            }");
            var catalog = StageLibrary.Catalog;
            Assert.That((catalog.packs.Length, catalog.headers.Length), Is.EqualTo((presets + 1, headers + 2)));
            Assert.That(catalog.Pack("DAN").scene, Is.EqualTo(""), "Their DAN takes the game's place as they wrote it.");
            var choice = catalog.Choose(new[] { "mystage" }, StageMode.Single, new System.Random(1), StageLibrary.Has);
            Assert.That((choice.Preset, choice.Header, choice.Scene, choice.Clear, choice.Troupe), Is.EqualTo(("MYSTAGE", "mine", "common_0", StagePack.None, (string)null)));

            // A set is drawn at random only once its file is there.
            Assert.That((StageLibrary.Has(StageCatalog.HeaderFolder, "loose"), StageLibrary.Has(StageCatalog.HeaderFolder, "common_0")), Is.EqualTo((false, true)));
            var random = new System.Random(5);
            Assert.That(Enumerable.Range(0, 200).Select(_ => catalog.Choose(new string[0], StageMode.Single, random, StageLibrary.Has).Header), Has.None.EqualTo("loose"));
            Put("header/loose.otanim", "header/dojo.otanim");
            Assert.That(StageLibrary.Has(StageCatalog.HeaderFolder, "loose"), Is.True);
            Assert.That(Enumerable.Range(0, 200).Select(_ => catalog.Choose(new string[0], StageMode.Single, random, StageLibrary.Has).Header), Has.Some.EqualTo("loose"));
            Assert.That(Clips(StageLibrary.Load(StageCatalog.HeaderFolder, "loose")), Is.EqualTo(Clips(Resources.Load<Chara.OtanimAsset>("Stage/header/dojo"))));

            // A catalog that cannot be read is said in the log; the game's own is all there is.
            File.SetLastWriteTimeUtc(Path.Combine(folder, StageLibrary.CatalogFile), DateTime.UtcNow.AddSeconds(-30));
            Write("{ \"version\": 1, \"presets\": [] }");
            catalog = StageLibrary.Catalog;
            Assert.That((catalog.packs.Length, catalog.Pack("MYSTAGE"), catalog.Pack("DAN").scene), Is.EqualTo((presets, (StagePack)null, "dojo")));
        }
    }
}

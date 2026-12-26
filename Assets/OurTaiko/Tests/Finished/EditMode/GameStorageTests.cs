using System;
using System.IO;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>What clearing the cache deletes, and what it must never touch.</summary>
    public sealed class GameStorageTests
    {
        string root;

        [SetUp]
        public void SetUp() => root = Path.Combine(Path.GetTempPath(), "ourtaiko-storage-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown() { if (Directory.Exists(root)) Directory.Delete(root, true); }

        string Write(int size, params string[] path)
        {
            string file = Path.Combine(root, Path.Combine(path));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(file, new byte[size]);
            return file;
        }

        [Test]
        public void ClearingDeletesTheDownloadsAndNothingElse()
        {
            string cache = Path.Combine(root, "cache");
            static string Hash(char digit) => new string(digit, 64);
            string Cached(char digit, int size)
            {
                string file = ObjectCache.PathOf(cache, Hash(digit));
                ObjectCache.Store(file, new byte[size]);
                return file;
            }
            string tja = Cached('1', 1), audio = Cached('2', 20), cover = Cached('3', 300), costume = Cached('4', 4000), plate = Cached('5', 50000);
            File.WriteAllText(Path.Combine(cache, Chara.DonDownloads.StateFile), "{\"user\":{\"files\":[{\"sha256\":\"" + Hash('4') + "\"}]}}");
            File.WriteAllText(Path.Combine(cache, NameplateDownloads.StateFile), "{\"set\":{\"files\":{\"band/a\":\"" + Hash('5') + "\"}}}");
            string arriving = Write(7, "cache", "objects", "66", Hash('6') + ".0000.part"), abandoned = Write(8, "cache", "objects", "77", Hash('7') + ".0000.part");
            File.SetLastWriteTimeUtc(abandoned, DateTime.UtcNow.AddDays(-1));
            string bundle = Write(100, "fetched", "header", "far.bundle"), catalog = Write(10, "fetched", StageLibrary.CatalogFile);
            string song = Write(500, "Songs", "a", "song.ogg"), skin = Write(60, "Skins", "mine", "note.png"), log = Write(5, "scores.log");
            var charts = new OfflineChartStore(Path.Combine(root, "scores.sqlite3"));
            charts.Save(new CachedChart { Server = "s", ChartId = "c", TjaHash = Hash('1'), TjaSize = 1, AudioHash = Hash('2'), AudioSize = 20 });
            var storage = new GameStorage(cache, charts, Path.Combine(root, "fetched"),
                // One songs folder inside another, and one that is not there.
                new[] { Path.Combine(root, "Songs"), Path.Combine(root, "Songs", "a"), Path.Combine(root, "gone") }, new[] { Path.Combine(root, "Skins"), log });

            var usage = storage.Measure();
            Assert.That((usage[StorageKind.OnlineSongs], usage[StorageKind.Stages], usage[StorageKind.Downloads], usage[StorageKind.LocalSongs], usage[StorageKind.Other]),
                Is.EqualTo((21L, 110L, 54315L, 500L, 65L)));
            Assert.That(usage.Clearable, Is.EqualTo(21 + 300 + 8 + 100));

            Assert.That(storage.Clear(), Is.EqualTo((usage.Clearable, 0)));
            foreach (string gone in new[] { tja, audio, cover, abandoned, bundle }) Assert.That(File.Exists(gone), Is.False, gone);
            foreach (string kept in new[] { costume, plate, arriving, catalog, song, skin, log }) Assert.That(File.Exists(kept), Is.True, kept);
            Assert.That(storage.Measure().Clearable, Is.Zero);
            Assert.That(charts.Scan(cache), Is.Empty, "A cleared chart is no longer offered offline.");
        }
    }
}

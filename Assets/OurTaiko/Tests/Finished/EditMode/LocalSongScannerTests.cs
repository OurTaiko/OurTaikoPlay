using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class LocalSongScannerTests
    {
        string root;

        [SetUp]
        public void CreateRoot()
        {
            root = Path.Combine(Application.temporaryCachePath, "scanner-songs");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void DeleteRoot() => Directory.Delete(root, true);

        static string Chart(string title, string course = "Oni", string wave = null) =>
            $"TITLE:{title}\n" + (wave != null ? $"WAVE:{wave}\n" : "") + $"COURSE:{course}\nLEVEL:5\n#START\n1,\n#END\n";

        void Write(string relative, string text, Encoding encoding = null)
        {
            string path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, (encoding ?? new UTF8Encoding(false)).GetBytes(text));
        }

        [Test]
        public void ChartsWithoutACourseOrWithMissingFilesAreLogged()
        {
            Write("empty.tja", "TITLE:Empty\nWAVE:empty.ogg\n");
            Write("Pack/box.def", "#TITLE:Pack\n");
            Write("Pack/missing.tja", "TITLE:Missing\nWAVE:missing.ogg\nBGMOVIE:missing.mp4\nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END\n");
            Write("Pack/found.tja", Chart("Found", wave: "found.ogg"));
            Write("Pack/found.ogg", "");

            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Songs\] Skipping song .*empty\.tja: it has no course"));
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Songs\] Song .*missing\.tja: its WAVE missing\.ogg is missing\.$"));
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Songs\] Song .*missing\.tja: its BGMOVIE missing\.mp4 is missing\.$"));
            var catalog = LocalSongScanner.Scan(root);
            LogAssert.NoUnexpectedReceived();

            Assert.That(catalog.ChartCount, Is.EqualTo(2), "The missing files do not hide the song.");
            Assert.That(catalog.FolderCount, Is.EqualTo(1));
            Assert.That(catalog.Folders[0].Charts.Single(c => c.Info.Title == "Missing").AudioPath, Is.Null);
        }

        /// <summary>LYRICS names files beside the chart: those there are kept in order, a missing one is logged.</summary>
        [Test]
        public void LyricFilesBesideTheChartAreFound()
        {
            Write("Song/song.tja", "TITLE:Song\nLYRICS:a.lrc, gone.ass ,sub/b.srt\nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END\n");
            Write("Song/a.lrc", "[00:01.00]a");
            Write("Song/sub/b.srt", "");
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Songs\] Song .*song\.tja: its LYRICS file gone\.ass is missing\.$"));
            var chart = LocalSongScanner.Scan(root).Songs.Single();
            LogAssert.NoUnexpectedReceived();
            Assert.That(chart.LyricPaths.Select(Path.GetFullPath), Is.EqualTo(new[] { "Song/a.lrc", "Song/sub/b.srt" }.Select(f => Path.GetFullPath(Path.Combine(root, f)))));
            Write("plain.tja", Chart("Plain"));
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Songs\] Song .*song\.tja: its LYRICS file gone\.ass is missing\.$"));
            Assert.That(LocalSongScanner.Scan(root).Songs.Single(c => c.Info.Title == "Plain").LyricPaths, Is.Empty);
        }

        /// <summary>PREIMAGE names the song's jacket beside the chart; one that is not there is only logged.</summary>
        [Test]
        public void APreimageBesideTheChartIsTheSongsJacket()
        {
            Write("Song/art.tja", "TITLE:Art\nPREIMAGE:img/jacket.png\nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END\n");
            Write("Song/img/jacket.png", "");
            Write("Song/gone.tja", "TITLE:Gone\nPREIMAGE:gone.png\nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END\n");
            Write("Song/plain.tja", Chart("Plain"));
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Songs\] Song .*gone\.tja: its PREIMAGE gone\.png is missing\.$"));
            var songs = LocalSongScanner.Scan(root).Songs;
            LogAssert.NoUnexpectedReceived();
            Assert.That(Path.GetFullPath(songs.Single(c => c.Info.Title == "Art").JacketPath), Is.EqualTo(Path.GetFullPath(Path.Combine(root, "Song/img/jacket.png"))));
            Assert.That(songs.Single(c => c.Info.Title == "Gone").JacketPath, Is.Null);
            Assert.That(songs.Single(c => c.Info.Title == "Plain").JacketPath, Is.Null);
        }

        /// <summary>BGIMAGE names the picture behind the play beside the chart; one that is not there is only logged.</summary>
        [Test]
        public void ABgimageBesideTheChartIsTheBackgroundPicture()
        {
            Write("Song/art.tja", "TITLE:Art\nBGIMAGE: img/back.png \nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END\n");
            Write("Song/img/back.png", "");
            Write("Song/gone.tja", "TITLE:Gone\nBGIMAGE:gone.png\nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END\n");
            Write("Song/plain.tja", Chart("Plain"));
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Songs\] Song .*gone\.tja: its BGIMAGE gone\.png is missing\.$"));
            var songs = LocalSongScanner.Scan(root).Songs;
            LogAssert.NoUnexpectedReceived();
            Assert.That(Path.GetFullPath(songs.Single(c => c.Info.Title == "Art").BackgroundImagePath), Is.EqualTo(Path.GetFullPath(Path.Combine(root, "Song/img/back.png"))));
            Assert.That(songs.Single(c => c.Info.Title == "Gone").BackgroundImagePath, Is.Null);
            Assert.That(songs.Single(c => c.Info.Title == "Plain").BackgroundImagePath, Is.Null);
        }

        [Test]
        public void RootChartsSortByPathAndPlainFoldersListInline()
        {
            Write("b.tja", Chart("B"));
            Write("A.TJA", Chart("A"));
            Write("Pack/Song/c.tja", Chart("C"));
            Write("notes.txt", Chart("Ignored"));
            var catalog = LocalSongScanner.Scan(root);
            Assert.That(catalog.Songs.Select(s => s.Key), Is.EqualTo(new[] { "A", "b", "Pack/Song/c" }));
            Assert.That(catalog.Folders, Is.Empty);
        }

        /// <summary>
        /// OpenTaiko: a box.def directory is a folder read the same way as the root, so folders nest;
        /// a directory without one lists its charts and folders where the directory itself is.
        /// </summary>
        [Test]
        public void BoxDefFoldersNestAndPlainFoldersStayTransparent()
        {
            Write("Anime/box.def", "#TITLE:Anime Songs\n#TITLEJA:アニメ\n#GENRE:アニメ\n");
            Write("Anime/z.tja", Chart("Alpha"));
            Write("Anime/Deep/a.tja", Chart("Zulu"));
            Write("Anime/Sub/box.def", "#TITLE:Sub\n");
            Write("Anime/Sub/s.tja", Chart("S"));
            Write("Anime/Sub/More/box.def", "#GENRE:GAME\n");
            Write("Anime/Sub/More/m.tja", Chart("M"));
            Write("Anime/Plain/Boxed/box.def", "#TITLE:Boxed\n");
            Write("Anime/Plain/Boxed/b.tja", Chart("B"));
            Write("Outer/Inner/box.def", "#TITLE:Inner\n");
            Write("Outer/Inner/i.tja", Chart("I"));
            Write("Outer/x.tja", Chart("X"));
            Write("Empty/box.def", "#TITLE:Empty\n");
            Write("Empty/Nested/box.def", "#TITLE:Nested\n");
            var catalog = LocalSongScanner.Scan(root);
            Assert.That(catalog.Songs.Select(s => s.Key), Is.EqualTo(new[] { "Outer/x" }));
            Assert.That(catalog.Folders.Select(f => (f.Key, f.Title, f.Genre)),
                Is.EqualTo(new[] { ("local/Anime", "Anime Songs", "アニメ"), ("local/Outer/Inner", "Inner", "") }),
                "Folders without a chart beneath them are left out.");
            var anime = catalog.Folders[0];
            Assert.That(anime.Charts.Select(c => c.Key), Is.EqualTo(new[] { "Anime/Deep/a", "Anime/z" }));
            Assert.That(anime.Folders.Select(f => (f.Key, f.Title)),
                Is.EqualTo(new[] { ("local/Anime/Plain/Boxed", "Boxed"), ("local/Anime/Sub", "Sub") }));
            var sub = anime.Folders[1];
            Assert.That(sub.Charts.Single().Key, Is.EqualTo("Anime/Sub/s"));
            Assert.That(sub.Folders.Select(f => (f.Key, f.Title, f.Genre)), Is.EqualTo(new[] { ("local/Anime/Sub/More", "More", "GAME") }));
            Assert.That(sub.Folders[0].Charts.Single().Key, Is.EqualTo("Anime/Sub/More/m"));
            Assert.That(LocalSongScanner.Scan(root, "ja").Folders[0].Title, Is.EqualTo("アニメ"));
        }

        [Test]
        public void BoxDefReadsLocalizedTitlesAndGenreLikeOpenTaiko()
        {
            Write("A/box.def", "  #TITLEZH: 动画\n#TITLE: Re:Zero \n#COLLECTION:VOCALOID\n#GENRE:ANIME\n#GENRE:GAME\n; comment\n");
            Write("A/a.tja", Chart("A"));
            Write("B/box.def", "#COLLECTION:VOCALOID\n#TITLE:\n");
            Write("B/b.tja", Chart("B"));
            var catalog = LocalSongScanner.Scan(root);
            Assert.That(catalog.Folders.Select(f => (f.Title, f.Genre)), Is.EqualTo(new[] { ("Re:Zero", "GAME"), ("B", "VOCALOID") }));
            Assert.That(LocalSongScanner.Scan(root, "zh").Folders[0].Title, Is.EqualTo("动画"), "#TITLE<LANG> wins wherever it is.");
            Assert.That(LocalSongScanner.Scan(root, "ja").Folders[0].Title, Is.EqualTo("Re:Zero"));
        }

        /// <summary>
        /// A box.def's #SCENEPRESET is its folder's; which songs it is for is song select's to say,
        /// by the folders a song is opened from.
        /// </summary>
        [Test]
        public void ABoxDefNamesItsFoldersBackdrop()
        {
            Write("Outer/box.def", "#TITLE:Outer\n#SCENEPRESET: TOHO \n");
            Write("Outer/o.tja", Chart("O"));
            Write("Outer/Quiet/box.def", "#TITLE:Quiet\n");
            Write("Outer/Quiet/q.tja", Chart("Q"));
            Write("Outer/Quiet/Inner/box.def", "#SCENEPRESET:MIKU\n#SCENEPRESET:GUMI\n");
            Write("Outer/Quiet/Inner/i.tja", Chart("I"));
            var outer = LocalSongScanner.Scan(root).Folders[0];
            var quiet = outer.Folders[0];
            Assert.That(new[] { outer, quiet, quiet.Folders[0] }.Select(f => f.ScenePreset), Is.EqualTo(new[] { "TOHO", "", "GUMI" }), "The last #SCENEPRESET of a box.def is the one.");
        }

        [Test]
        public void SkipsChartsWithoutAPlayableCourseAndResolvesWave()
        {
            Write("Song/song.tja", Chart("Song", wave: "song.ogg"));
            File.WriteAllBytes(Path.Combine(root, "Song", "song.ogg"), new byte[] { 1 });
            Write("missing.tja", Chart("Missing", wave: "none.ogg"));
            Write("unknown.tja", Chart("Unknown", course: "Tower"));
            Write("empty.tja", "");
            var catalog = LocalSongScanner.Scan(root);
            Assert.That(catalog.Songs.Select(s => s.Key), Is.EqualTo(new[] { "missing", "Song/song" }));
            Assert.That(catalog.Songs[1].AudioPath, Is.EqualTo(Path.Combine(Path.GetFullPath(root), "Song", "song.ogg")));
            Assert.That(catalog.Songs[0].AudioPath, Is.Null);
        }

        /// <summary>
        /// Path.Combine rejects a character the platform does not allow in paths ('|' on Windows,
        /// only NUL on macOS and Linux); it once failed the whole scan, leaving no local songs. The
        /// character is the platform's own, so the chart is unusable wherever the test runs.
        /// </summary>
        [Test]
        public void AChartWithAnUnusableWavePathIsSkippedAlone()
        {
            char invalid = Path.GetInvalidPathChars().First(c => c != '\n' && c != '\r');
            Write("bad.tja", Chart("Bad", wave: "a" + invalid + "b.ogg"));
            Write("good.tja", Chart("Good"));
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Songs\] Skipping song .*bad\.tja: "));
            Assert.That(LocalSongScanner.Scan(root).Songs.Select(s => s.Key), Is.EqualTo(new[] { "good" }));
        }

        [Test]
        public void ReadsBomEncodingsAndShiftJis()
        {
            // 竹 is 92 7C in Shift-JIS: misread as UTF-8 it leaves a '|' in the WAVE path.
            string text = Chart("太鼓の達人", wave: "竹.ogg");
            Assert.That(LocalSongScanner.ReadText(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray()), Is.EqualTo(text));
            Assert.That(LocalSongScanner.ReadText(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray()), Is.EqualTo(text));
            Assert.That(LocalSongScanner.ReadText(Encoding.UTF8.GetBytes(text)), Is.EqualTo(text));
            Encoding shiftJis;
            try { shiftJis = Encoding.GetEncoding(932); }
            catch (System.Exception) { Assert.Ignore("This runtime has no Shift-JIS encoding."); return; }
            Assert.That(LocalSongScanner.ReadText(shiftJis.GetBytes(text)), Is.EqualTo(text));
        }

        [Test]
        public void ScoreHashUsesOriginalBytesAndSurvivesRenamingButNotContentOrEncodingChanges()
        {
            const string text = "TITLE:Hash Test\nBPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1,\n#END\n";
            Write("original.tja", text);
            const string expected = "8cbb7fa324a28a36715ec28c3a8a87d00f81e32a1670eca054b7cb44882b079f";
            Assert.That(LocalSongScanner.Scan(root).Songs.Single().Sha256, Is.EqualTo(expected));
            Directory.CreateDirectory(Path.Combine(root, "Moved"));
            File.Move(Path.Combine(root, "original.tja"), Path.Combine(root, "Moved/renamed.tja"));
            Write("copy.tja", text);
            Assert.That(LocalSongScanner.Scan(root).Songs.Select(s => s.Sha256), Is.All.EqualTo(expected));
            Write("copy.tja", text.Replace("1,", "2,"));
            Assert.That(LocalSongScanner.Scan(root).Songs.Select(s => s.Sha256), Is.Unique);
            File.WriteAllBytes(Path.Combine(root, "copy.tja"), new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray());
            var catalog = LocalSongScanner.Scan(root);
            Assert.That(catalog.Songs.Select(s => s.Text).Distinct().Count(), Is.EqualTo(1));
            Assert.That(catalog.Songs.Select(s => s.Sha256), Is.Unique, "BOM is part of the file even when decoded text is identical.");
            Write("copy.tja", text.Replace("\n", "\r\n"));
            Assert.That(LocalSongScanner.Scan(root).Songs.Select(s => s.Sha256), Is.Unique);
        }

        [Test]
        public void MissingRootIsEmpty()
        {
            var catalog = LocalSongScanner.Scan(Path.Combine(root, "nowhere"));
            Assert.That(catalog.Songs, Is.Empty);
            Assert.That(catalog.Folders, Is.Empty);
        }
    }
}

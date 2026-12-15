using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using ItemKind = OurTaiko.SongSelectManager.ItemKind;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// OpenTaiko's song list: the Local source folder holds the box.def folders, a folder inside another
    /// opens inline inside it, only the innermost open folder shows もどる boards, もどる and Back close
    /// the folder the focus is in, and a folder reopens where it was left.
    /// </summary>
    public sealed class NestedFolderFlowTests
    {
        string root;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("NestedFolderTearDown"));
            yield return SceneManager.UnloadSceneAsync(previous);
            TestData.UseServers();
            TestSongs.Install();
            if (root != null) Directory.Delete(root, true);
        }

        void Write(string relative, string text)
        {
            string path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        static string Chart(string title, string genre = "") =>
            $"TITLE:{title}\nGENRE:{genre}\nBPM:120\nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END\n";

        /// <summary>
        /// A local song's jacket is the PREIMAGE picture beside its chart, scaled down to the kept
        /// size and shown opposite the player; a song that names none shows none.
        /// </summary>
        [UnityTest]
        public IEnumerator ALocalSongsPreimageIsItsJacket()
        {
            TestData.UseServers();
            root = Path.Combine(Application.temporaryCachePath, "jacket-songs-" + Guid.NewGuid().ToString("N"));
            Write("art.tja", "TITLE:Art\nPREIMAGE:img/jacket.png\nBPM:120\nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END\n");
            Write("plain.tja", Chart("Plain"));
            var picture = new Texture2D(1200, 600, TextureFormat.RGBA32, false);
            picture.SetPixels32(Enumerable.Repeat(new Color32(40, 120, 230, 255), 1200 * 600).ToArray());
            Directory.CreateDirectory(Path.Combine(root, "img"));
            File.WriteAllBytes(Path.Combine(root, "img", "jacket.png"), picture.EncodeToPNG());
            Object.Destroy(picture);
            SongJackets.Forget();
            LocalSongLibrary.EnsureInstance().UseRoot(root);
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
                yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, seconds: 10);
                var scene = Object.FindAnyObjectByType<SongSelectScene>();
                var manager = scene.Manager;
                int Board(string song) => manager.Items.ToList().FindIndex(i => i.Song != null && i.Song.name == song);

                manager.OpenFolderAt(0);
                manager.Navigate(Board("art") - manager.Focused);
                Assert.That(manager.FocusedSong.jacketPath, Is.EqualTo(Path.Combine(root, "img/jacket.png")));
                yield return Waits.Until(() => scene.Jacket.Alpha >= 1, seconds: 10);
                var shown = scene.Jacket.Shown;
                Assert.That(shown.rect.size, Is.EqualTo(new Vector2(SongJackets.Side, SongJackets.Side / 2)));
                Assert.That(shown.texture.isReadable, Is.False);
                TestCapture.Capture("SongSelectJacketLocal.png");

                manager.Navigate(Board("plain") - manager.Focused);
                yield return Waits.Until(() => scene.Jacket.Shown == null, "The jacket did not come down.", 10);
                // At rest on the song without one, there is still none.
                yield return Waits.Until(() => scene.IsSettled, "The song wheel did not come to rest.", 10);
                Assert.That(scene.Jacket.Shown, Is.Null);
            }
            finally { SongJackets.Forget(); }
        }

        /// <summary>
        /// The score table counts the bests of the folder the player is in and of the folders inside
        /// it, whatever board the focus is on, on the courses the Default Statistics page chose (Oni with Ura
        /// unless told otherwise); at the root that is every song.
        /// </summary>
        [UnityTest]
        public IEnumerator AFoldersBestsAreCountedOnTheScoreTable()
        {
            TestData.UseServers();
            root = Path.Combine(Application.temporaryCachePath, "table-songs-" + Guid.NewGuid().ToString("N"));
            Write("Played/box.def", "#TITLE:Played\n");
            Write("Played/both.tja", "TITLE:Both\nBPM:120\nCOURSE:Oni\nLEVEL:8\n#START\n1,\n#END\nCOURSE:Edit\nLEVEL:9\n#START\n1,\n#END\nCOURSE:Easy\nLEVEL:2\n#START\n1,\n#END\n");
            Write("Played/clear.tja", Chart("Clear"));
            Write("Played/new.tja", Chart("New"));
            Write("Other/box.def", "#TITLE:Other\n");
            Write("Other/o.tja", Chart("Elsewhere"));
            LocalSongLibrary.EnsureInstance().UseRoot(root);
            var scores = ScoreStore.Shared;
            var settings = SettingManager.EnsureInstance().Settings.statistics;
            var courses = settings.scoreTableCourses;
            var scope = settings.scoreTableScope;
            ScoreStore.Shared = new ScoreStore(Path.Combine(Application.temporaryCachePath, "table-" + Guid.NewGuid() + ".sqlite3"));
            settings.scoreTableCourses = ScoreTallyCourses.OniAndUra;
            settings.scoreTableScope = ScoreTallyScope.Folder;
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
                yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, seconds: 10);
                var scene = Object.FindAnyObjectByType<SongSelectScene>();
                var manager = scene.Manager;
                var table = scene.ScoreTable;
                // Drawn over the course panel, whose course mark lies under the board.
                Assert.That(table.Root.parent, Is.SameAs(scene.coursePanel.parent));
                Assert.That(table.Root.GetSiblingIndex(), Is.GreaterThan(scene.coursePanel.GetSiblingIndex()));
                int FolderBoard(string title) => manager.Items.ToList().FindIndex(i => i.Kind == ItemKind.Folder && manager.Folders[i.Folder].Title == title);
                SongDefinition Find(string title) => manager.Folders.SelectMany(f => f.Songs).First(song => song.ReadDisplayInfo().Title == title);
                void Save(string song, Difficulty difficulty, int score, int ok, int bad, bool clear)
                    => ScoreStore.Shared.Save(new PlayResult { ChartKey = Find(song).ScoreKey, Difficulty = difficulty, Score = score, Good = 1, Ok = ok, Bad = bad, IsClear = clear });
                string[] Numbers() => Enumerable.Range(0, ScoreTableView.Numbers).Select(table.Text).ToArray();

                // Both: every note good on Oni at the kiwami line, a full combo on Ura under every
                // line, a clear on Easy. Clear: a clear on Oni. Elsewhere: in another folder.
                Save("Both", Difficulty.Oni, 2000000, 0, 0, true);
                Save("Both", Difficulty.Ura, 1, 1, 0, true);
                Save("Both", Difficulty.Easy, 1, 0, 1, true);
                Save("Clear", Difficulty.Oni, 1, 0, 1, true);
                Save("Elsewhere", Difficulty.Oni, 2000000, 0, 0, true);

                // Kiwami; gold, pink, purple Miyabi; white, bronze, silver Sui; clear, full combo, donderful.
                var everySong = new[] { "2", "0", "0", "0", "0", "0", "0", "1", "1", "2" };
                var inPlayed = new[] { "1", "0", "0", "0", "0", "0", "0", "1", "1", "1" };

                // At the root, with no folder open: every song there is.
                Assert.That(manager.OpenFolder, Is.Null);
                yield return Waits.Until(() => table.Alpha >= 1 && table.Text(9) == "2", seconds: 10);
                Assert.That(table.Courses, Is.EqualTo(ScoreTallyCourses.OniAndUra));
                Assert.That(Numbers(), Is.EqualTo(everySong));

                // In Local, the folders inside it count too; the board the focus is on changes nothing.
                manager.OpenFolderAt(0);
                manager.Navigate(FolderBoard("Played") - manager.Focused);
                Assert.That(manager.CurrentFolder.Key, Is.EqualTo(SongSelectManager.LocalKey));
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Waits.Until(() => table.Alpha >= 1, seconds: 10);
                Assert.That(Numbers(), Is.EqualTo(everySong));

                // In Played: its own songs only.
                manager.OpenFolderAt(manager.Focused);
                Assert.That(manager.CurrentFolder.Title, Is.EqualTo("Played"));
                yield return Waits.Until(() => table.Alpha >= 1 && table.Text(9) == "1", seconds: 10);
                Assert.That(Numbers(), Is.EqualTo(inPlayed));
                TestCapture.Capture("SongSelectScoreTable.png");
                var oniAndUra = table.Board;
                manager.Navigate(1);
                yield return new WaitForSecondsRealtime(0.5f);
                Assert.That(table.Alpha, Is.EqualTo(1));
                Assert.That(Numbers(), Is.EqualTo(inPlayed));

                // A new best is counted: New gets its clear.
                Save("New", Difficulty.Oni, 1, 0, 1, true);
                yield return Waits.Until(() => table.Alpha >= 1 && table.Text(7) == "2", seconds: 10);

                // Set to count every song, the board is the root's whatever folder is open, here
                // still Played; set back, it is the folder's again.
                settings.scoreTableScope = ScoreTallyScope.All;
                yield return Waits.Until(() => table.Alpha >= 1 && table.Text(9) == "2", seconds: 10);
                Assert.That(manager.CurrentFolder.Title, Is.EqualTo("Played"));
                Assert.That(Numbers(), Is.EqualTo(new[] { "2", "0", "0", "0", "0", "0", "0", "2", "1", "2" }));
                settings.scoreTableScope = ScoreTallyScope.Folder;
                yield return Waits.Until(() => table.Alpha >= 1 && table.Text(9) == "1", seconds: 10);
                Assert.That(Numbers(), Is.EqualTo(new[] { "1", "0", "0", "0", "0", "0", "0", "2", "1", "1" }));

                // Another choice counts its own course on its own board.
                settings.scoreTableCourses = ScoreTallyCourses.Easy;
                yield return Waits.Until(() => table.Alpha >= 1 && table.Courses == ScoreTallyCourses.Easy, seconds: 10);
                Assert.That(Numbers(), Is.EqualTo(new[] { "0", "0", "0", "0", "0", "0", "0", "1", "0", "0" }));
                Assert.That(table.Board, Is.Not.EqualTo(oniAndUra));
                TestCapture.Capture("SongSelectScoreTableEasy.png");

                // Back at the root every song counts again (on Easy: Both's clear).
                for (int frame = 0; frame < 600 && manager.OpenFolder != null; frame++)
                {
                    manager.Back();
                    yield return null;
                }
                Assert.That(manager.OpenFolder, Is.Null);
                Assert.That(manager.CurrentFolder.Folders, Has.Some.Matches<SongFolder>(f => f.Key == SongSelectManager.LocalKey));
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Waits.Until(() => table.Alpha >= 1, seconds: 10);
                Assert.That(Numbers(), Is.EqualTo(new[] { "0", "0", "0", "0", "0", "0", "0", "1", "0", "0" }));
            }
            finally
            {
                ScoreStore.Shared = scores;
                settings.scoreTableCourses = courses;
                settings.scoreTableScope = scope;
            }
        }

        /// <summary>
        /// While a search that asks for a level shows, the table is the level board: the charts
        /// of that level in the results, on the search's difficulty or else on the settings'
        /// courses, by crown out of all of them. Clearing the search brings the table back.
        /// </summary>
        [UnityTest]
        public IEnumerator ASearchForALevelShowsTheLevelBoard()
        {
            TestData.UseServers();
            root = Path.Combine(Application.temporaryCachePath, "level-songs-" + Guid.NewGuid().ToString("N"));
            Write("Played/box.def", "#TITLE:Played\n");
            Write("Played/both.tja", "TITLE:Both\nBPM:120\nCOURSE:Oni\nLEVEL:8\n#START\n1,\n#END\nCOURSE:Edit\nLEVEL:5\n#START\n1,\n#END\nCOURSE:Easy\nLEVEL:2\n#START\n1,\n#END\n");
            Write("Played/clear.tja", Chart("Clear"));
            Write("Played/perfect.tja", Chart("Perfect"));
            Write("Played/new.tja", Chart("New"));
            LocalSongLibrary.EnsureInstance().UseRoot(root);
            var scores = ScoreStore.Shared;
            var settings = SettingManager.EnsureInstance().Settings.statistics;
            var courses = settings.scoreTableCourses;
            ScoreStore.Shared = new ScoreStore(Path.Combine(Application.temporaryCachePath, "level-" + Guid.NewGuid() + ".sqlite3"));
            settings.scoreTableCourses = ScoreTallyCourses.OniAndUra;
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
                yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, seconds: 10);
                var scene = Object.FindAnyObjectByType<SongSelectScene>();
                var manager = scene.Manager;
                var table = scene.ScoreTable;
                SongDefinition Find(string title) => manager.Folders.SelectMany(f => f.Songs).First(song => song.ReadDisplayInfo().Title == title);
                void Save(string song, Difficulty difficulty, int ok, int bad)
                    => ScoreStore.Shared.Save(new PlayResult { ChartKey = Find(song).ScoreKey, Difficulty = difficulty, Score = 1, Good = 1, Ok = ok, Bad = bad, IsClear = true });
                string[] Rows() => Enumerable.Range(0, ScoreTableView.LevelRows).Select(table.LevelText).ToArray();
                // Level 5: the Oni of Clear (cleared), Perfect (every note good) and New (never
                // played), and Both's Ura (a full combo). Both's Oni is an 8.
                Save("Clear", Difficulty.Oni, 0, 1);
                Save("Perfect", Difficulty.Oni, 0, 0);
                Save("Both", Difficulty.Ura, 1, 0);
                Save("Both", Difficulty.Oni, 0, 0);
                yield return Waits.Until(() => table.Alpha >= 1, seconds: 10);
                Assert.That(table.Level, Is.Zero);
                var rankBoard = table.Board;

                // On the search's difficulty.
                manager.Search(new SongSearchQuery(difficulty: Difficulty.Oni, level: 5));
                yield return Waits.Until(() => table.Alpha >= 1 && table.Level == 5, seconds: 10);
                Assert.That(table.Courses, Is.EqualTo(ScoreTallyCourses.Oni));
                Assert.That(table.LevelNumber, Is.EqualTo("5"));
                Assert.That(Rows(), Is.EqualTo(new[] { "1/3", "0/3", "1/3" }), "Clear, full combo, donderful out of the three Oni 5s.");
                Assert.That(table.Board, Is.Not.EqualTo(rankBoard), "Oni's board, not Oni and Ura's.");
                Assert.That(table.Root.Find("Level").gameObject.activeSelf, Is.True);
                Assert.That(table.Root.Find("Table").gameObject.activeSelf, Is.False);
                TestCapture.Capture("SongSelectLevelBoard.png");

                // Without one, on the settings' courses: Both's Ura counts too.
                manager.Search(new SongSearchQuery(level: 5));
                yield return Waits.Until(() => table.Alpha >= 1 && table.Courses == ScoreTallyCourses.OniAndUra, seconds: 10);
                Assert.That(table.Level, Is.EqualTo(5));
                Assert.That(Rows(), Is.EqualTo(new[] { "1/4", "1/4", "1/4" }));
                TestCapture.Capture("SongSelectLevelBoardOniAndUra.png");

                // A new best is counted.
                Save("New", Difficulty.Oni, 0, 1);
                yield return Waits.Until(() => table.Alpha >= 1 && table.LevelText(0) == "2/4", seconds: 10);

                // A search without a level, and no search, show the table.
                manager.Search(new SongSearchQuery(difficulty: Difficulty.Oni));
                yield return Waits.Until(() => table.Alpha >= 1 && table.Level == 0, seconds: 10);
                Assert.That(table.Courses, Is.EqualTo(ScoreTallyCourses.OniAndUra));
                Assert.That(table.Root.Find("Table").gameObject.activeSelf, Is.True);
                Assert.That(table.Root.Find("Level").gameObject.activeSelf, Is.False);
                manager.Search(new SongSearchQuery(level: 5));
                yield return Waits.Until(() => table.Alpha >= 1 && table.Level == 5, seconds: 10);
                manager.ClearSearch();
                yield return Waits.Until(() => table.Alpha >= 1 && table.Level == 0, seconds: 10);
                Assert.That(table.Board, Is.EqualTo(rankBoard));
                Assert.That(table.Text(7), Is.EqualTo("2"), "Clear and New.");
            }
            finally
            {
                ScoreStore.Shared = scores;
                settings.scoreTableCourses = courses;
            }
        }

        /// <summary>
        /// ランダム: a folder that holds songs and no folders has it after each of its もどる once it is
        /// open, when there is more than one song. It draws one of them: the wheel goes to that song
        /// and its courses open.
        /// </summary>
        [UnityTest]
        public IEnumerator AnInnermostFolderDrawsOneOfItsSongs()
        {
            TestData.UseServers();
            root = Path.Combine(Application.temporaryCachePath, "random-songs-" + Guid.NewGuid().ToString("N"));
            Write("Flat/box.def", "#TITLE:Flat\n#GENRE:GAME\n");
            for (int i = 1; i <= 3; i++) Write($"Flat/f{i}.tja", Chart("Flat " + i));
            Write("Many/box.def", "#TITLE:Many\n");
            for (int i = 1; i <= 9; i++) Write($"Many/m{i}.tja", Chart("Many " + i));
            Write("Solo/box.def", "#TITLE:Solo\n");
            Write("Solo/s.tja", Chart("Solo song"));
            LocalSongLibrary.EnsureInstance().UseRoot(root);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return Waits.Until(() => !SceneSwitcher.Instance.IsInputBlocked, seconds: 10);
            var scene = Object.FindAnyObjectByType<SongSelectScene>();
            var manager = scene.Manager;
            int FolderBoard(string title) => manager.Items.ToList().FindIndex(i => i.Kind == ItemKind.Folder && manager.Folders[i.Folder].Title == title);

            // Local holds folders: no ランダム of its own.
            manager.OpenFolderAt(0);
            yield return null;
            Assert.That(manager.Items.Select(i => i.Kind), Has.No.Member(ItemKind.Random));

            // One song is nothing to draw from.
            manager.OpenFolderAt(FolderBoard("Solo"));
            yield return null;
            Assert.That(manager.OpenFolder, Is.EqualTo("local/Solo"));
            Assert.That(manager.Items.Select(i => i.Kind), Has.No.Member(ItemKind.Random));

            // Flat: もどる, ランダム, its three songs.
            manager.OpenFolderAt(FolderBoard("Flat"));
            yield return null;
            int back = manager.Focused;
            Assert.That(manager.FocusedKind, Is.EqualTo(ItemKind.Back));
            Assert.That(manager.Items.Skip(back).Take(5).Select(i => i.Kind), Is.EqualTo(new[] { ItemKind.Back, ItemKind.Random, ItemKind.Song, ItemKind.Song, ItemKind.Song }));
            Assert.That(manager.Items[back + 1].Genre, Is.EqualTo(3), "It wears its folder's genre.");
            manager.Navigate(1);
            Assert.That(manager.FocusedKind, Is.EqualTo(ItemKind.Random));
            Assert.That(manager.FocusedSong, Is.Null);
            yield return new WaitForSecondsRealtime(1f);
            TestCapture.Capture("SongSelectRandom.png");

            // The draw: the third of three. The wheel goes there, then the song's courses open.
            var asked = new List<int>();
            manager.Draw = count => { asked.Add(count); return 2; };
            manager.Confirm();
            Assert.That(asked, Is.EqualTo(new[] { 3 }));
            Assert.That(manager.IsDrawing, Is.True);
            Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.Browsing));
            Assert.That(manager.FocusedSong.ReadDisplayInfo().Title, Is.EqualTo("Flat 3"));
            manager.Confirm();
            Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.Browsing), "Nothing is taken while the wheel is on its way.");
            yield return Waits.Until(() => manager.Phase == SongSelectManager.State.CourseSelect, seconds: 5);
            Assert.That(manager.IsDrawing, Is.False);
            Assert.That(manager.FocusedSong.ReadDisplayInfo().Title, Is.EqualTo("Flat 3"));

            // Back at the wheel, the board is still there; closed, the folder takes it along.
            yield return Waits.Until(() => manager.AcceptsInput(), seconds: 5);
            manager.SelectCourse(Difficulty.Back);
            yield return Waits.Until(() => manager.Phase == SongSelectManager.State.Browsing && manager.AcceptsInput(), seconds: 5);
            Assert.That(manager.Items.Count(i => i.Kind == ItemKind.Random), Is.EqualTo(1));
            manager.CloseFolder();
            yield return null;
            Assert.That(manager.Items.Select(i => i.Kind), Has.No.Member(ItemKind.Random));

            // Many, nine songs: ランダム comes again with each もどる, the pair before every seven songs.
            manager.OpenFolderAt(FolderBoard("Many"));
            yield return null;
            back = manager.Focused;
            Assert.That(manager.Items.Skip(back).Take(13).Select(i => i.Kind), Is.EqualTo(new[]
            {
                ItemKind.Back, ItemKind.Random, ItemKind.Song, ItemKind.Song, ItemKind.Song, ItemKind.Song, ItemKind.Song, ItemKind.Song, ItemKind.Song,
                ItemKind.Back, ItemKind.Random, ItemKind.Song, ItemKind.Song,
            }));
            Assert.That(manager.Items.Count(i => i.Kind == ItemKind.Random), Is.EqualTo(2));
            // The second one draws from the whole folder: the first song, behind it on the wheel.
            yield return Waits.Until(() => manager.AcceptsInput(), seconds: 5);
            manager.Navigate(10);
            Assert.That(manager.FocusedKind, Is.EqualTo(ItemKind.Random));
            var second = manager.Items[manager.Focused];
            asked.Clear();
            manager.Draw = count => { asked.Add(count); return 0; };
            manager.Confirm();
            Assert.That(asked, Is.EqualTo(new[] { 9 }));
            Assert.That(manager.FocusedSong.ReadDisplayInfo().Title, Is.EqualTo("Many 1"));
            yield return Waits.Until(() => manager.Phase == SongSelectManager.State.CourseSelect, seconds: 5);
            Assert.That(manager.FocusedSong.ReadDisplayInfo().Title, Is.EqualTo("Many 1"));
            Assert.That(manager.Items[back + 10], Is.SameAs(second), "The boards keep their items.");
        }

        [UnityTest]
        public IEnumerator SubFoldersOpenInsideTheirFolderAndCloseFromTheInside()
        {
            TestData.UseServers();
            root = Path.Combine(Application.temporaryCachePath, "nested-songs-" + Guid.NewGuid().ToString("N"));
            Write("root.tja", Chart("Root song"));
            Write("Pack/box.def", "#TITLE:Pack\n#GENRE:GAME\n");
            for (int i = 1; i <= 8; i++) Write($"Pack/p{i}.tja", Chart("Pack " + i));
            Write("Pack/Sub/box.def", "#TITLE:Sub\n");
            Write("Pack/Sub/s.tja", Chart("Sub song", "ANIME"));
            LocalSongLibrary.EnsureInstance().UseRoot(root);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            var manager = Object.FindAnyObjectByType<SongSelectScene>().Manager;

            // Only the Local folder is on the wheel at first; it holds the root song and Pack.
            Assert.That(manager.Folders.Select(f => f.Title), Is.EqualTo(new[] { SongSelectManager.LocalTitle, "Pack", "Sub" }));
            Assert.That(manager.Folders[0].SongCount, Is.EqualTo(10));
            Assert.That(manager.Folders[1].SongCount, Is.EqualTo(9), "A folder counts the songs in its sub-folders.");
            Assert.That(manager.Items.Select(i => i.Kind), Is.EqualTo(new[] { ItemKind.Folder, ItemKind.Search, ItemKind.Back }));

            // Local: もどる, its own search, then Pack before the root song.
            manager.OpenFolderAt(0);
            yield return null;
            Assert.That(manager.OpenFolder, Is.EqualTo(SongSelectManager.LocalKey));
            Assert.That(manager.Items.Select(i => i.Kind), Is.EqualTo(new[] { ItemKind.Back, ItemKind.Search, ItemKind.Folder, ItemKind.Song }),
                "Local's own search stands in for the root one: one search on the wheel (#68).");
            Assert.That(manager.Items[1].Folder, Is.EqualTo(0), "The search inside Local searches Local only.");

            // Pack: もどる, the sub-folder before the songs, and もどる again before the seventh board after
            // it. Local's own もどる leaves the wheel while Pack is open inside it.
            var localBack = manager.Items[0];
            manager.OpenFolderAt(2);
            yield return null;
            Assert.That(manager.OpenFolder, Is.EqualTo("local/Pack"));
            Assert.That(manager.Focused, Is.EqualTo(1));
            Assert.That(manager.Items.Select(i => i.Kind).Take(12), Is.EqualTo(new[]
            {
                ItemKind.Search, ItemKind.Back, ItemKind.Folder, ItemKind.Song, ItemKind.Song, ItemKind.Song, ItemKind.Song,
                ItemKind.Song, ItemKind.Song, ItemKind.Back, ItemKind.Song, ItemKind.Song,
            }));
            Assert.That(manager.Items.Where(i => i.Kind == ItemKind.Back).Select(i => i.Folder), Is.EqualTo(new[] { 1, 1 }), "Only Pack, the innermost, has もどる.");
            Assert.That(manager.SongAt(12).ReadDisplayInfo().Title, Is.EqualTo("Root song"));
            Assert.That(manager.Items.Count, Is.EqualTo(13), "The root song is last; no root search while Local is open.");
            Assert.That(manager.Items.Count(i => i.Kind == ItemKind.Search), Is.EqualTo(1));
            Assert.That(manager.Items.Any(i => i.Kind == ItemKind.Back && i.Folder < 0), Is.False);
            Assert.That(manager.Items[3].Genre, Is.EqualTo(3), "Pack's songs wear its GAME genre.");
            Assert.That(manager.Items, Has.No.Member(localBack));

            // Sub opens inline inside Pack; its song keeps its own genre, Sub having none. Pack's もどる
            // boards leave the wheel in turn, so a single もどる shows however deep the folders nest.
            var packBack = manager.Items[1];
            manager.OpenFolderAt(2);
            yield return null;
            Assert.That(manager.OpenFolder, Is.EqualTo("local/Pack/Sub"));
            Assert.That(manager.Focused, Is.EqualTo(1));
            Assert.That(manager.Items.Select(i => i.Kind).Take(4), Is.EqualTo(new[] { ItemKind.Search, ItemKind.Back, ItemKind.Song, ItemKind.Song }));
            Assert.That(manager.Items.Count(i => i.Kind == ItemKind.Back), Is.EqualTo(1));
            Assert.That(manager.Items[1].Folder, Is.EqualTo(2), "The one もどる is Sub's.");
            Assert.That(manager.Items, Has.No.Member(packBack));
            var subSong = manager.SongAt(2);
            Assert.That(subSong.ReadDisplayInfo().Title, Is.EqualTo("Sub song"));
            Assert.That(manager.Items[2].Genre, Is.EqualTo(2));
            Assert.That(manager.SongAt(3).ReadDisplayInfo().Title, Is.EqualTo("Pack 1"));
            Assert.That(manager.Items.Count, Is.EqualTo(12), "Local's search, Sub's もどる and song, Pack's 8 songs and the root song.");

            // Closing from Sub's song closes Sub only and focuses its board; Pack's もどる boards return
            // (new items: the view gets them as Added). Reopening returns to the song.
            manager.Navigate(1);
            var changes = new List<SongSelectManager.FolderChange>();
            manager.FolderChanged += changes.Add;
            manager.CloseFolder();
            yield return null;
            Assert.That(manager.OpenFolder, Is.EqualTo("local/Pack"));
            Assert.That(manager.KindAt(2), Is.EqualTo(ItemKind.Folder));
            Assert.That(manager.Focused, Is.EqualTo(2));
            Assert.That(manager.Items.Where(i => i.Kind == ItemKind.Back).Select(i => i.Folder), Is.EqualTo(new[] { 1, 1 }));
            Assert.That(changes.Count, Is.EqualTo(1));
            Assert.That(changes[0].Removed.Select(i => i.Kind), Is.EqualTo(new[] { ItemKind.Back, ItemKind.Song }), "Sub's もどる and song leave.");
            Assert.That(changes[0].Added.Select(i => i.Kind), Is.EqualTo(new[] { ItemKind.Back, ItemKind.Folder, ItemKind.Back }), "Pack's two もどる and Sub's board come back.");
            Assert.That(changes[0].Anchor.Kind, Is.EqualTo(ItemKind.Back));
            Assert.That(changes[0].Added, Has.No.Member(manager.Items[0]).And.No.Member(manager.SongAt(3)), "Boards that stay keep their items.");
            manager.FolderChanged -= changes.Add;
            manager.OpenFolderAt(2);
            yield return null;
            Assert.That(manager.FocusedSong, Is.SameAs(subSong));

            // From a board in Local itself, もどる closes Local with every folder open inside it.
            manager.Navigate(-2);
            Assert.That(manager.FocusedKind, Is.EqualTo(ItemKind.Search));
            manager.CloseFolder();
            yield return null;
            Assert.That(manager.OpenFolder, Is.Null);
            Assert.That(manager.Items.Select(i => i.Kind), Is.EqualTo(new[] { ItemKind.Folder, ItemKind.Search, ItemKind.Back }));
            Assert.That(manager.Focused, Is.EqualTo(0));

            // Coming back from a song reopens the folders around it, on the song, with Sub's もどる alone.
            manager.OpenFolderAt(0);
            manager.OpenFolderAt(2);
            manager.OpenFolderAt(2);
            SceneSwitcher.EnsureInstance().Select(new PlayRequest(subSong));
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            manager = Object.FindAnyObjectByType<SongSelectScene>().Manager;
            Assert.That(manager.OpenFolder, Is.EqualTo("local/Pack/Sub"));
            Assert.That(manager.Items.Select(i => i.Kind).Take(3), Is.EqualTo(new[] { ItemKind.Search, ItemKind.Back, ItemKind.Song }));
            Assert.That(manager.Items.Count(i => i.Kind == ItemKind.Back), Is.EqualTo(1));
            Assert.That(manager.FocusedSong, Is.SameAs(subSong));
        }
    }
}

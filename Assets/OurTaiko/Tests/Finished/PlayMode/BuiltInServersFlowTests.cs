using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The game connects to its two built-in servers only: no servers.json, and no login screen
    /// between Entry and song select.
    /// </summary>
    public sealed class BuiltInServersFlowTests
    {
        string folder;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("BuiltInServersTearDown"));
            yield return SceneManager.UnloadSceneAsync(previous);
            TestData.UseServers();
            TestSongs.Install();
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        /// <summary>
        /// 演奏ゲーム leaves Entry straight for song select; on the way every folder closes and the
        /// songs folder is read again, so a song added since the last visit is listed.
        /// </summary>
        [UnityTest]
        public IEnumerator EntryGoesStraightToSongSelectAndListsSongsAddedSince()
        {
            Assert.That(Application.CanStreamedLevelBeLoaded("ServerLogin"), Is.False, "The login scene is not in the build.");
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            folder = Path.Combine(Application.temporaryCachePath, "built-in-songs-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            static string Chart(string title) => $"TITLE:{title}\nBPM:120\nCOURSE:Oni\nLEVEL:5\n#START\n1,\n#END\n";
            File.WriteAllText(Path.Combine(folder, "before.tja"), Chart("Before"));
            LocalSongLibrary.EnsureInstance().UseRoot(folder);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
            var manager = Object.FindAnyObjectByType<SongSelectScene>().Manager;
            Assert.That(manager.Folders[0].SongCount, Is.EqualTo(1));
            manager.OpenFolderAt(0);
            Assert.That(manager.OpenFolderKey, Is.EqualTo(SongSelectManager.LocalKey));

            Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            File.WriteAllText(Path.Combine(folder, "after.tja"), Chart("After"));
            var entry = Object.FindAnyObjectByType<EntryScene>();
            Assert.That(entry.view.boards[0].scene, Is.EqualTo(SceneSwitcher.SongSelectScene));
            Assert.That(entry.view.boards.Select(board => board.scene), Has.None.EqualTo("ServerLogin"));
            yield return Waits.Until(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked);
            entry.Don();
            yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now));
            Assert.That(entry.Flow.SelectedMode, Is.Zero);
            entry.Don();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene && !SceneSwitcher.Instance.IsInputBlocked);
            Assert.That(SceneSwitcher.LastScene, Is.EqualTo(SceneSwitcher.EntryScene), "No scene between Entry and song select.");
            manager = Object.FindAnyObjectByType<SongSelectScene>().Manager;
            Assert.That(manager.OpenFolder, Is.Null, "Every folder is closed again.");
            Assert.That(manager.Folders[0].SongCount, Is.EqualTo(2), "The songs folder was read again.");
        }
    }
}

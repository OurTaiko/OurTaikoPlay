using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>The songs folder is read again on the way from Entry to song select.</summary>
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

        /// <summary>演奏ゲーム reads the songs folder again, so a song added since the last visit is listed.</summary>
        [UnityTest]
        public IEnumerator SongSelectListsSongsAddedSinceTheLastVisit()
        {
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

            Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            File.WriteAllText(Path.Combine(folder, "after.tja"), Chart("After"));
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return Waits.Until(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked);
            entry.Don();
            yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now));
            entry.Don();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene && !SceneSwitcher.Instance.IsInputBlocked);
            manager = Object.FindAnyObjectByType<SongSelectScene>().Manager;
            Assert.That(manager.Folders[0].SongCount, Is.EqualTo(2), "The songs folder was read again.");
        }
    }
}

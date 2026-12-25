using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using System.Collections.Generic;
using UnityEngine.TestTools;
using K = OurTaiko.SongSelectManager.ItemKind;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    public sealed class SongSearchFlowTests
    {
        OnlineFixture first, second;
        string root;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("SearchTearDown"));
            yield return SceneManager.UnloadSceneAsync(previous);
            first?.Dispose(); second?.Dispose(); TestData.UseServers();
            TestSongs.Install();
            if (root != null) Directory.Delete(root, true);
            root = null;
        }

        [UnityTest]
        public IEnumerator SearchesLocalFoldersAndAllServersThenRestoresBrowsing()
        {
            first = new OnlineFixture(); second = new OnlineFixture();
            first.Charts.Add(new OnlineFixture.Chart { Title = "Keyword online A" });
            second.Charts.Add(new OnlineFixture.Chart { Title = "Keyword online B" });
            TestData.UseServers(first, second);
            yield return TestData.Connect();
            var online = OnlineManager.Instance;
            string IdOf(OnlineFixture fixture) => online.Client.Endpoints.First(e => e.Config.baseUrl.TrimEnd('/') == fixture.BaseUrl.TrimEnd('/')).Id;
            string firstId = IdOf(first), secondId = IdOf(second);
            root = Path.Combine(Application.temporaryCachePath, "search-songs-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "Folder"));
            File.WriteAllText(Path.Combine(root, "Folder", "box.def"), "#TITLE:Folder\n#GENRE:GAME\n");
            File.WriteAllText(Path.Combine(root, "Folder", "song.tja"), "TITLE:Keyword local\nBPM:120\nCOURSE:Oni\nLEVEL:8\n#START\n1000,\n#END");
            LocalSongLibrary.EnsureInstance().UseRoot(root);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene); yield return null;
            var scene = Object.FindAnyObjectByType<SongSelectScene>(); var manager = scene.Manager; var view = scene.view.search;
            Assert.That(view, Is.Not.Null); int initial = manager.BoardCount;
            var searchEntry = manager.Items.Single(i => i.Kind == SongSelectManager.ItemKind.Search);
            manager.SelectItem(searchEntry); yield return new WaitForSeconds(.85f);
            Assert.That(manager.FocusedItem, Is.SameAs(searchEntry));
            TestCapture.Capture("SongSearchFolderEntry.png");
            manager.SelectItem(searchEntry); yield return null;
            Assert.That(manager.SearchDialogOpen, Is.True);
            Assert.That(view.FocusedRow, Is.EqualTo(1));
            Assert.That(view.keyword.isFocused, Is.False);
            view.keyword.text = "Keyword";
            view.Submit();
            Assert.That(view.IsOpen, Is.False, "The songs are in memory: a search is answered at once.");
            Assert.That(manager.SearchCount, Is.EqualTo(3));
            Assert.That(first.Requests.Concat(second.Requests).Any(r => r.Contains("/search")), Is.False, "No server is asked.");
            // One closed folder per source, Local first.
            Assert.That(manager.Items.Select(i => i.Kind), Is.EqualTo(new[]
                { K.Folder, K.Folder, K.Folder, K.Search, K.Back }));
            Assert.That(manager.Folders.Select(f => f.Songs.Length), Is.EqualTo(new[] { 1, 1, 1 }));
            Assert.That(manager.Folders[0].Title, Does.StartWith(SongSelectManager.LocalTitle));
            Assert.That(manager.Folders[0].Songs[0].onlineChart, Is.Null);
            Assert.That(manager.Folders.Skip(1).Select(f => f.Server), Is.EqualTo(new[] { firstId, secondId }));
            Assert.That(manager.Folders.SelectMany(f => f.Songs).Where(s => s.onlineChart != null).All(online.IsOnline), Is.True);
            yield return new WaitForSeconds(.5f);
            TestCapture.Capture("SongSearchResults.png");
            manager.OpenFolderAt(1); manager.Navigate(1); yield return null;
            var selected = manager.FocusedSong;
            Assert.That(selected.onlineChart.Server, Is.EqualTo(firstId));
            manager.Confirm(); Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.CourseSelect));
            // A scene reload represents returning from play and keeps the result selection.
            SceneSwitcher.Instance.Select(new PlayRequest(selected));
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene); yield return null;
            scene = Object.FindAnyObjectByType<SongSelectScene>(); manager = scene.Manager; view = scene.view.search;
            Assert.That(manager.SearchActive, Is.True); Assert.That(manager.FocusedSong, Is.SameAs(selected));
            searchEntry = manager.Items.Single(i => i.Kind == SongSelectManager.ItemKind.Search);
            manager.SelectItem(searchEntry); manager.SelectItem(searchEntry); yield return null;
            Assert.That(view.IsOpen, Is.True, "Results also contain the search folder for editing the query.");
            view.Close(); yield return null;
            // The result folder's もどる closes it; only the root もどる ends the search.
            var back = manager.Items.Single(i => i.Kind == K.Back);
            manager.SelectItem(back); manager.SelectItem(back); yield return null;
            Assert.That(manager.SearchActive, Is.True); Assert.That(manager.OpenFolder, Is.Null);
            back = manager.Items.Single(i => i.Kind == K.Back && i.Folder < 0);
            manager.SelectItem(back); manager.SelectItem(back); yield return null;
            Assert.That(manager.FocusedKind, Is.EqualTo(K.Search));
            Assert.That(manager.SearchActive, Is.False); Assert.That(manager.BoardCount, Is.EqualTo(initial));
            Assert.That(manager.SearchDialogOpen, Is.False);

            // A source folder's own search covers that source alone and ends back on it.
            Assert.That(manager.Folders.Where(f => manager.Items.Any(i => i.Kind == K.Folder && manager.Folders[i.Folder] == f)).Select(f => f.Key),
                Is.EqualTo(new[] { SongSelectManager.LocalKey, SongSelectManager.ServerKey(firstId), SongSelectManager.ServerKey(secondId) }));
            manager.OpenFolderAt(manager.Items.ToList().FindIndex(i => i.Kind == K.Folder && manager.Folders[i.Folder].Server == firstId));
            var scoped = manager.Items.Single(i => i.Kind == K.Search);
            Assert.That(scoped.Folder, Is.GreaterThanOrEqualTo(0), "An open source folder's search is the only one on the wheel.");
            Assert.That(manager.SearchDescription(scoped), Does.StartWith(manager.Folders[scoped.Folder].Title));
            manager.SelectItem(scoped); manager.SelectItem(scoped); yield return null;
            Assert.That(view.IsOpen, Is.True); view.Close(); yield return null;
            manager.Search(new SongSearchQuery("Keyword"));
            Assert.That(manager.SearchCount, Is.EqualTo(1));
            Assert.That(manager.Folders.Single().Server, Is.EqualTo(firstId));
            Assert.That(manager.FocusedSong.onlineChart.Server, Is.EqualTo(firstId), "A single source opens at once.");
            manager.ClearSearch();
            Assert.That(manager.OpenFolder, Is.EqualTo(SongSelectManager.ServerKey(firstId)));
            Assert.That(manager.FocusedItem, Is.Not.SameAs(scoped));
            Assert.That(manager.FocusedKind == K.Search && manager.FocusedItem.Folder >= 0, Is.True);
            manager.CloseFolder();
            manager.Search(new SongSearchQuery("nothing matches"));
            Assert.That(manager.SearchCount, Is.Zero); Assert.That(manager.BoardCount, Is.EqualTo(2));
            manager.Navigate(1); manager.Confirm(); Assert.That(manager.SearchActive, Is.False);
            File.AppendAllText(Path.Combine(root, "Folder", "song.tja"), "\nCOURSE:Edit\nLEVEL:8\n#START\n1000,\n#END\n");
            LocalSongLibrary.Instance.Refresh();
            manager.Search(new SongSearchQuery("Keyword", Difficulty.Ura, 8));
            Assert.That(manager.SearchCount, Is.EqualTo(1));
            manager.Confirm();
            Assert.That(manager.Cursor.Selected, Is.EqualTo(Difficulty.Ura), "A Ura search must open the Ura side of the Oni card.");
        }

        [UnityTest]
        public IEnumerator DismissingTheTouchKeyboardKeepsTextAndDoesNotReactivateIt()
        {
            TestData.UseServers(); TestSongs.Install();
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene); yield return null;
            var scene = Object.FindAnyObjectByType<SongSelectScene>(); var view = scene.view.search;
            view.Open(); yield return null;
            ClickKeyword(view); yield return null;
            Assert.That(view.FocusedRow, Is.Zero); Assert.That(view.EditingKeyword, Is.False);
            foreach (var status in new[] { TouchScreenKeyboard.Status.Canceled, TouchScreenKeyboard.Status.LostFocus, TouchScreenKeyboard.Status.Done })
            {
                ClickKeyword(view); yield return null; yield return null;
                Assert.That(view.EditingKeyword, Is.True, "Explicitly tapping Keyword should start a new input session.");
                view.keyword.text = "保留关键词";
                view.keyword.onTouchScreenKeyboardStatusChanged.Invoke(TouchScreenKeyboard.Status.Visible);
                Assert.That(view.EditingKeyword, Is.True);
                // Emulate the native status event; desktop Editor cannot open a mobile keyboard.
                view.keyword.onTouchScreenKeyboardStatusChanged.Invoke(status);
                view.Close(); view.Submit();
                Assert.That(view.IsOpen, Is.True, "The dismissal gesture must not also operate the menu.");
                yield return null; yield return null;
                Assert.That(view.EditingKeyword, Is.False, status.ToString());
                Assert.That(view.keyword.isFocused, Is.False, "Subsequent ticks must not reopen the keyboard.");
                Assert.That(view.keyword.enabled, Is.False);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null);
                Assert.That(view.keyword.text, Is.EqualTo("保留关键词"));
                Assert.That(view.apply.interactable && view.close.interactable, Is.True);
                Assert.That(scene.Manager.SearchActive, Is.False);
            }
            view.Submit();
            float end = Time.realtimeSinceStartup + 15;
            while (view.IsOpen && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(view.IsOpen, Is.False);
            Assert.That(scene.Manager.SearchQuery.Keyword, Is.EqualTo("保留关键词"));
        }

        static void ClickKeyword(SongSearchView view)
        {
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)view.keyword.transform;
            var data = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center))
            };
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(data, hits);
            Assert.That(hits.Count, Is.GreaterThan(0)); data.pointerPressRaycast = hits[0];
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.pointerClickHandler);
        }
    }
}

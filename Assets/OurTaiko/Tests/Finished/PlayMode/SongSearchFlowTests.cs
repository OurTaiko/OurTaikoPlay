using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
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
            // Uncategorized songs are absent from bootstrap's categories but still searchable/playable.
            second.Charts.Add(new OnlineFixture.Chart { Title = "Keyword online B", Categories = Array.Empty<string>() });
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
            Assert.That(view.transform.Find("OpenSearch"), Is.Null, "The standalone entry button has been removed.");
            var searchEntry = manager.Items.Single(i => i.Kind == SongSelectManager.ItemKind.Search);
            manager.SelectItem(searchEntry); yield return new WaitForSeconds(.85f);
            Assert.That(manager.FocusedItem, Is.SameAs(searchEntry));
            TestCapture.Capture("SongSearchFolderEntry.png");
            manager.SelectItem(searchEntry); yield return null;
            Assert.That(manager.SearchDialogOpen, Is.True);
            Assert.That(view.FocusedRow, Is.EqualTo(1));
            Assert.That(view.keyword.isFocused, Is.False);
            Assert.That(view.panel.transform.Find("ClearSearch"), Is.Null);
            var bounds = view.plate.rectTransform;
            foreach (var control in new Component[] { view.keyword, view.labels[0], view.labels[1], view.labels[2], view.apply, view.close, view.hint })
            {
                var corners = new Vector3[4]; ((RectTransform)control.transform).GetWorldCorners(corners);
                foreach (var corner in corners)
                    Assert.That(bounds.rect.Contains(bounds.InverseTransformPoint(corner)), Is.True, control.name + " must fit inside the panel.");
            }
            Assert.That(view.keyword.transform.position.y, Is.GreaterThan(view.values[0].transform.position.y));
            Assert.That(view.apply.transform.position.x, Is.LessThan(view.close.transform.position.x));
            var oldFocus = manager.Focused; manager.Right(); Assert.That(manager.Focused, Is.EqualTo(oldFocus));
            Canvas.ForceUpdateCanvases();
            foreach (var control in new Component[] { view.keyword, view.next[0], view.apply, view.close })
            {
                var rect = (RectTransform)control.transform;
                var point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
                Assert.That(hits.Count, Is.GreaterThan(0));
                Assert.That(hits[0].gameObject.transform.IsChildOf(control.transform), Is.True, control.name + " must receive pointer input.");
            }
            TestCapture.Capture("SongSearchPlaceholder.png");
            view.keyword.text = "Keyword";
            TestCapture.Capture("SongSearchDialog.png");
            var settings = SettingManager.EnsureInstance();
            string language = settings.Settings.general.language;
            try
            {
                foreach (string locale in new[] { "en", "ja", "zh" })
                {
                    settings.Settings.general.language = locale; view.Tick();
                    TestCapture.Capture("SongSearchLayout-" + locale + ".png", 1280, 720, _ =>
                    {
                        foreach (var text in view.labels.Concat(view.values).Concat(new[] { view.title, view.hint }))
                            Assert.That(text.isTextOverflowing, Is.False, locale + ": " + text.name);
                    });
                }
                TestCapture.Capture("SongSearchLayout-wide.png", 2340, 1080);
                TestCapture.Capture("SongSearchLayout-tablet.png", 1440, 1080);
            }
            finally { settings.Settings.general.language = language; view.Tick(); }
            view.Submit();
            float end = Time.realtimeSinceStartup + 15;
            while (view.IsOpen && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(view.IsOpen, Is.False); Assert.That(manager.SearchCount, Is.EqualTo(3));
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
                Is.EqualTo(new[] { SongSelectManager.LocalKey, SongSelectManager.ServerKey(firstId) }),
                "Local, then each server with a song in a category: the second has only an uncategorized one, so its categories are empty and it has no folder.");
            manager.OpenFolderAt(manager.Items.ToList().FindIndex(i => i.Kind == K.Folder && manager.Folders[i.Folder].Server == firstId));
            var scoped = manager.Items.Single(i => i.Kind == K.Search);
            Assert.That(scoped.Folder, Is.GreaterThanOrEqualTo(0), "An open source folder's search is the only one on the wheel.");
            Assert.That(manager.SearchDescription(scoped), Does.StartWith(manager.Folders[scoped.Folder].Title));
            manager.SelectItem(scoped); manager.SelectItem(scoped); yield return null;
            Assert.That(view.IsOpen, Is.True); view.Close(); yield return null;
            yield return Await(manager.SearchAsync(new SongSearchQuery("Keyword"), CancellationToken.None));
            Assert.That(manager.SearchCount, Is.EqualTo(1));
            Assert.That(manager.Folders.Single().Server, Is.EqualTo(firstId));
            Assert.That(manager.FocusedSong.onlineChart.Server, Is.EqualTo(firstId), "A single source opens at once.");
            manager.ClearSearch();
            Assert.That(manager.OpenFolder, Is.EqualTo(SongSelectManager.ServerKey(firstId)));
            Assert.That(manager.FocusedItem, Is.Not.SameAs(scoped));
            Assert.That(manager.FocusedKind == K.Search && manager.FocusedItem.Folder >= 0, Is.True);
            manager.CloseFolder();
            yield return Await(manager.SearchAsync(new SongSearchQuery("nothing matches"), CancellationToken.None));
            Assert.That(manager.SearchCount, Is.Zero); Assert.That(manager.BoardCount, Is.EqualTo(2));
            manager.Navigate(1); manager.Confirm(); Assert.That(manager.SearchActive, Is.False);
            File.AppendAllText(Path.Combine(root, "Folder", "song.tja"), "\nCOURSE:Edit\nLEVEL:8\n#START\n1000,\n#END\n");
            LocalSongLibrary.Instance.Refresh();
            yield return Await(manager.SearchAsync(new SongSearchQuery("Keyword", Difficulty.Ura, 8), CancellationToken.None));
            Assert.That(manager.SearchCount, Is.EqualTo(1));
            manager.Confirm();
            Assert.That(manager.Cursor.Selected, Is.EqualTo(Difficulty.Ura), "A Ura search must open the Ura side of the Oni card.");
        }
        // Issue #216: 未クリア優先 puts the songs not cleared yet first, and the dialog names it.
        [UnityTest]
        public IEnumerator UnclearedFirstPutsTheSongsNotClearedYetFirst()
        {
            TestData.UseServers();
            root = Path.Combine(Application.temporaryCachePath, "search-uncleared-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            foreach (string title in new[] { "Keyword A", "Keyword B" })
                File.WriteAllText(Path.Combine(root, title + ".tja"), "TITLE:" + title + "\nBPM:120\nCOURSE:Oni\nLEVEL:8\n#START\n1000,\n#END\n");
            LocalSongLibrary.EnsureInstance().UseRoot(root);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene); yield return null;
            var switcher = SceneSwitcher.Instance;
            switcher.PracticeMode = false; switcher.SetSeats(Side.P1);
            yield return Waits.Until(() => !switcher.IsInputBlocked);
            var scene = Object.FindAnyObjectByType<SongSelectScene>();
            var manager = scene.Manager;
            manager.OpenFolderAt(manager.Items.ToList().FindIndex(i => i.Kind == K.Folder && manager.Folders[i.Folder].Key == SongSelectManager.LocalKey));

            string[] Found() => manager.Folders.SelectMany(f => f.Songs).Select(s => s.ReadDisplayInfo().Title).ToArray();
            yield return Await(manager.SearchAsync(new SongSearchQuery("Keyword"), CancellationToken.None));
            Assert.That(Found(), Is.EqualTo(new[] { "Keyword A", "Keyword B" }));
            // A is cleared with a miss: no full combo.
            var a = manager.Folders.SelectMany(f => f.Songs).First();
            ScoreStore.Shared.Save(new PlayResult { ChartKey = a.ScoreKey, Difficulty = Difficulty.Oni, Score = 1000, Good = 1, Bad = 1, IsClear = true });
            Assert.That(SongScores.Get(a, Difficulty.Oni).crown, Is.EqualTo(Crown.Clear));

            yield return Await(manager.SearchAsync(new SongSearchQuery("Keyword", order: SongSearchOrder.UnCleared), CancellationToken.None));
            Assert.That(Found(), Is.EqualTo(new[] { "Keyword B", "Keyword A" }));
            yield return Await(manager.SearchAsync(new SongSearchQuery("Keyword", order: SongSearchOrder.UnFullCombo), CancellationToken.None));
            Assert.That(Found(), Is.EqualTo(new[] { "Keyword A", "Keyword B" }), "Neither has a full combo: the order they came in.");

            // The dialog names each order when it refills from the applied query.
            var search = scene.view.search;
            foreach (var (order, key) in new[] { (SongSearchOrder.UnCleared, "search.order.notClear"), (SongSearchOrder.UnPerfect, "search.order.notAp") })
            {
                yield return Await(manager.SearchAsync(new SongSearchQuery("Keyword", order: order), CancellationToken.None));
                search.Open(); yield return null;
                Assert.That(search.values[2].text, Is.EqualTo(L10n.Get("Menu", key)));
                search.Close(); yield return null;
            }
        }

        [UnityTest]
        public IEnumerator SwitchingPlayModesPreservesSearchFiltersResultsAndSelection()
        {
            TestData.UseServers();
            root = Path.Combine(Application.temporaryCachePath, "search-mode-switch-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            File.Copy(Path.Combine(Application.dataPath, "OurTaiko/Audio/entry/bgm.ogg"), Path.Combine(root, "audio.ogg"));
            foreach (string title in new[] { "Keyword A", "Keyword B", "Other song" })
                File.WriteAllText(Path.Combine(root, title + ".tja"),
                    "TITLE:" + title + "\nBPM:120\nWAVE:audio.ogg\nCOURSE:Oni\nLEVEL:8\n#START\n"
                    + string.Concat(Enumerable.Repeat("1000,\n", 16)) + "#END\n");
            LocalSongLibrary.EnsureInstance().UseRoot(root);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene); yield return null;
            var switcher = SceneSwitcher.Instance;
            switcher.PracticeMode = false; switcher.SetSeats(Side.P1);
            yield return Waits.Until(() => !switcher.IsInputBlocked);
            var scene = Object.FindAnyObjectByType<SongSelectScene>();
            var manager = scene.Manager;
            manager.OpenFolderAt(manager.Items.ToList().FindIndex(i => i.Kind == K.Folder && manager.Folders[i.Folder].Key == SongSelectManager.LocalKey));
            var entry = manager.Items.Single(i => i.Kind == K.Search && i.Folder >= 0);
            manager.SelectItem(entry); manager.SelectItem(entry); yield return null;
            Assert.That(scene.view.search.IsOpen, Is.True);
            scene.view.search.Close(); yield return null;
            var query = new SongSearchQuery("Keyword", Difficulty.Oni, 8, SongSearchOrder.UnPerfect);
            yield return Await(manager.SearchAsync(query, CancellationToken.None));
            Assert.That(manager.SearchCount, Is.EqualTo(2));
            var results = manager.Folders.SelectMany(f => f.Songs).ToArray();
            var selected = results[1];
            scene.view.search.Open(); yield return null;
            var filterLabels = scene.view.search.values.Select(v => v.text).ToArray();
            scene.view.search.Close(); yield return null;

            foreach (bool practice in new[] { true, false })
            {
                manager.SelectItem(manager.Items.Single(i => i.Song == selected));
                switcher.Play(new PlayRequest(selected, "Oni", false));
                yield return Waits.Until(() => !switcher.IsInputBlocked && Object.FindAnyObjectByType<PlayScene>()?.Session != null);
                var play = Object.FindAnyObjectByType<PlayScene>();
                Assert.That(play.IsPractice, Is.EqualTo(!practice));
                play.TogglePause(); yield return new WaitForSecondsRealtime(.55f);
                Assert.That(play.pausePanel.activeSelf, Is.True);
                Assert.That(play.pauseMenu.modeSwitch.interactable, Is.True);
                var previous = play;
                play.pauseMenu.modeSwitch.onClick.Invoke();
                yield return Waits.Until(() => !switcher.IsInputBlocked && previous == null
                    && Object.FindAnyObjectByType<PlayScene>()?.Session != null);
                play = Object.FindAnyObjectByType<PlayScene>();
                Assert.That(play.IsPractice, Is.EqualTo(practice));
                Assert.That(manager.SearchActive, Is.True, "Changing play scenes must not clear search.");
                Assert.That(manager.SearchQuery, Is.SameAs(query));
                play.TogglePause(); yield return new WaitForSecondsRealtime(.55f);
                play.Back();
                yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene && !switcher.IsInputBlocked);
                scene = Object.FindAnyObjectByType<SongSelectScene>();
                Assert.That(scene.Manager, Is.SameAs(manager));
                Assert.That(manager.SearchActive, Is.True);
                Assert.That(manager.SearchQuery, Is.SameAs(query));
                Assert.That(manager.SearchScope, Is.EqualTo(SongSelectManager.LocalKey));
                Assert.That(manager.SearchCount, Is.EqualTo(2));
                Assert.That(manager.Folders.SelectMany(f => f.Songs), Is.EqualTo(results));
                Assert.That(manager.FocusedSong, Is.SameAs(selected));
                Assert.That(switcher.PracticeMode, Is.EqualTo(practice));
                scene.view.search.Open(); yield return null;
                Assert.That(scene.view.search.IsOpen, Is.True);
                Assert.That(scene.view.search.keyword.text, Is.EqualTo(query.Keyword));
                Assert.That(scene.view.search.values.Select(v => v.text), Is.EqualTo(filterLabels),
                    "Difficulty, stars and sort order must refill from the applied query.");
                scene.view.search.Close(); yield return null;
            }
        }

        [UnityTest]
        public IEnumerator EditingCancelsAnOldRequestAndKeyboardFocusDoesNotMoveTheWheel()
        {
            first = new OnlineFixture();
            first.Charts.Add(new OnlineFixture.Chart { Title = "Fresh song" });
            TestData.UseServers(first);
            yield return TestData.Connect();
            var online = OnlineManager.Instance;
            var originalBackground = InputSystem.settings.backgroundBehavior;
            var originalEditor = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var keyboard = InputSystem.AddDevice<Keyboard>("SearchKeyboard"); keyboard.MakeCurrent();
            using var pending = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            SongSelectManager observedManager = null;
            var sounds = new List<SongSelectManager.Sound>();
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene); yield return null;
                var scene = Object.FindAnyObjectByType<SongSelectScene>(); var view = scene.view.search; var manager = scene.Manager;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab)); yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
                Assert.That(view.IsOpen, Is.False, "Tab no longer opens search from the wheel.");
                var entry = manager.Items.Single(i => i.Kind == SongSelectManager.ItemKind.Search);
                manager.SelectItem(entry);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter)); yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
                Assert.That(view.IsOpen, Is.True); Assert.That(view.keyword.isFocused, Is.False);
                Assert.That(view.FocusedRow, Is.EqualTo(1), "Opening search skips Keyword and selects Difficulty.");
                observedManager = manager; manager.SoundRequested += sounds.Add;
                yield return Press(keyboard, Key.D);
                yield return Press(keyboard, Key.K);
                Assert.That(sounds, Is.EqualTo(new[] { SongSelectManager.Sound.Ka, SongSelectManager.Sound.Ka }));
                sounds.Clear();
                for (int i = 0; i < 3; i++) yield return Press(keyboard, Key.F);
                Assert.That(sounds, Is.EqualTo(new[] { SongSelectManager.Sound.Don, SongSelectManager.Sound.Don, SongSelectManager.Sound.Don }));
                Assert.That(view.FocusedRow, Is.EqualTo(4)); Assert.That(view.EditingKeyword, Is.False);
                yield return Press(keyboard, Key.Tab);
                Assert.That(view.FocusedRow, Is.EqualTo(5), "Back immediately follows Search; there is no Clear row.");
                yield return Press(keyboard, Key.Tab);
                Assert.That(view.FocusedRow, Is.Zero, "The six menu rows wrap back to Keyword.");
                Assert.That(view.EditingKeyword, Is.False);
                Assert.That(view.keyword.isFocused, Is.False, "Moving onto Keyword must not start typing.");
                foreach (var key in new[] { Key.D, Key.K, Key.F, Key.J })
                {
                    yield return Press(keyboard, key);
                    Assert.That(view.EditingKeyword, Is.False, key + " must not activate Keyword.");
                    Assert.That(view.keyword.isFocused, Is.False);
                    yield return Press(keyboard, key == Key.D ? Key.DownArrow : Key.UpArrow);
                    Assert.That(view.FocusedRow, Is.Zero);
                    Assert.That(view.EditingKeyword, Is.False, "Arrow navigation only selects Keyword.");
                }
                sounds.Clear();
                yield return Press(keyboard, Key.Enter);
                Assert.That(sounds, Is.EqualTo(new[] { SongSelectManager.Sound.Ka }), "Entering text mode plays one Ka."); sounds.Clear();
                Assert.That(view.EditingKeyword, Is.True); Assert.That(view.keyword.isFocused, Is.True);
                int focus = manager.Focused;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F, Key.D, Key.J, Key.K)); yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
                Assert.That(manager.Focused, Is.EqualTo(focus)); Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.Browsing));
                foreach (var key in new[] { Key.Tab, Key.UpArrow, Key.DownArrow, Key.Escape }) yield return Press(keyboard, key);
                view.next[0].onClick.Invoke(); view.apply.onClick.Invoke(); view.close.onClick.Invoke();
                Assert.That(view.IsOpen, Is.True); Assert.That(view.EditingKeyword, Is.True);
                Assert.That(view.FocusedRow, Is.Zero); Assert.That(view.keyword.isFocused, Is.True);
                Assert.That(manager.SearchActive, Is.False);
                view.keyword.text = "Typed keyword";
                yield return Press(keyboard, Key.Enter);
                Assert.That(view.EditingKeyword, Is.False); Assert.That(view.keyword.isFocused, Is.False);
                Assert.That(view.IsOpen, Is.True); Assert.That(view.FocusedRow, Is.Zero);
                Assert.That(view.keyword.text, Is.EqualTo("Typed keyword")); Assert.That(manager.SearchActive, Is.False, "Enter finishes typing without searching.");
                Assert.That(sounds, Is.Empty, "Typing drum keys and confirming text must not play menu sounds.");
                first.CustomRequest = context =>
                {
                    if (context.Request.Url.AbsolutePath == "/api/v2/game/search" && context.Request.QueryString["q"] == "Old")
                    { pending.Set(); release.Wait(5000); }
                    return false;
                };
                view.keyword.text = "Old"; view.Submit();
                float end = Time.realtimeSinceStartup + 10;
                while (!pending.IsSet && Time.realtimeSinceStartup < end) yield return null;
                Assert.That(pending.IsSet, Is.True);
                view.keyword.text = "Fresh"; view.Submit();
                end = Time.realtimeSinceStartup + 10;
                while (view.IsOpen && Time.realtimeSinceStartup < end) yield return null;
                Assert.That(view.IsOpen, Is.False); Assert.That(manager.SearchCount, Is.EqualTo(1));
                release.Set(); yield return null; yield return null;
                Assert.That(manager.SearchQuery.Keyword, Is.EqualTo("Fresh")); Assert.That(manager.SearchCount, Is.EqualTo(1));
                Assert.That(sounds, Is.EqualTo(new[] { SongSelectManager.Sound.Don, SongSelectManager.Sound.Don }), "Each submitted search plays once; completion must not play another Don.");
                sounds.Clear(); view.Open(); yield return null;
                view.next[0].onClick.Invoke();
                Assert.That(sounds, Is.EqualTo(new[] { SongSelectManager.Sound.Ka })); sounds.Clear();
                view.close.onClick.Invoke(); yield return null;
                Assert.That(sounds, Is.EqualTo(new[] { SongSelectManager.Sound.Don }));
            }
            finally
            {
                release.Set(); InputSystem.RemoveDevice(keyboard);
                if (observedManager != null) observedManager.SoundRequested -= sounds.Add;
                InputSystem.settings.backgroundBehavior = originalBackground;
                InputSystem.settings.editorInputBehaviorInPlayMode = originalEditor;
            }
        }

        [UnityTest]
        public IEnumerator KeywordNeedsASecondPointerClickAndDoneKeepsTheDialogOpen()
        {
            TestData.UseServers(); TestSongs.Install();
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene); yield return null;
            var scene = Object.FindAnyObjectByType<SongSelectScene>(); var view = scene.view.search;
            view.Open(); yield return null;
            Assert.That(view.FocusedRow, Is.EqualTo(1));
            ClickKeyword(view); yield return null;
            Assert.That(view.FocusedRow, Is.Zero); Assert.That(view.EditingKeyword, Is.False);
            Assert.That(view.keyword.isFocused, Is.False, "The first touch only selects Keyword.");
            ClickKeyword(view); yield return null;
            Assert.That(view.EditingKeyword, Is.True); Assert.That(view.keyword.isFocused, Is.True);
            view.keyword.text = "Keep this";
            // Touch keyboards dispatch TMP submit when their Done key is pressed.
            view.keyword.onSubmit.Invoke(view.keyword.text); yield return null;
            Assert.That(view.EditingKeyword, Is.False); Assert.That(view.IsOpen, Is.True);
            Assert.That(scene.Manager.SearchActive, Is.False); Assert.That(view.keyword.text, Is.EqualTo("Keep this"));
            ClickKeyword(view); yield return null;
            Assert.That(view.EditingKeyword, Is.True, "A selected Keyword row can be touched to edit again.");
            // Deselecting the field is not confirmation; keep input mode until Done.
            EventSystem.current.SetSelectedGameObject(null); yield return null; yield return null;
            Assert.That(view.EditingKeyword, Is.True); Assert.That(view.keyword.isFocused, Is.True);
            view.keyword.onSubmit.Invoke(view.keyword.text); yield return null;
            view.Close(); yield return null;
            view.Open(); yield return null;
            Assert.That(view.FocusedRow, Is.EqualTo(1)); Assert.That(view.EditingKeyword, Is.False);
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

        // No on-screen keyboard appears to dismiss while a hardware keyboard is connected (iOS), and a
        // drum on keyboard keys has no Enter: a press outside the field is the way out of typing.
        [UnityTest]
        public IEnumerator PressingOutsideKeywordEndsTypingWithoutOperatingTheMenu()
        {
            TestData.UseServers(); TestSongs.Install();
            var originalBackground = InputSystem.settings.backgroundBehavior;
            var originalEditor = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse = InputSystem.AddDevice<Mouse>("SearchMouse"); mouse.MakeCurrent();
            var originalSource = InputManager.KeyboardSource; var source = new ConnectedKeyboard();
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene); yield return null;
                var scene = Object.FindAnyObjectByType<SongSelectScene>(); var view = scene.view.search;
                InputManager.KeyboardSource = source;
                view.Open(); yield return null;
                ClickKeyword(view); yield return null;
                ClickKeyword(view); yield return null;
                Assert.That(view.EditingKeyword, Is.True);
                Assert.That(view.hint.text, Is.EqualTo(L10n.Get("Menu", "search.hint.hardwareTyping")));
                // Unplugged while typing: the on-screen keyboard is back, and so is its hint.
                source.Active = false; yield return null;
                Assert.That(view.EditingKeyword, Is.True);
                Assert.That(view.hint.text, Is.EqualTo(L10n.Get("Menu", Application.isMobilePlatform ? "search.hint.touchTyping" : "search.hint.keysTyping")));
                InputManager.KeyboardSource = originalSource;
                view.keyword.text = "Keep this";
                Canvas.ForceUpdateCanvases();
                var rect = (RectTransform)view.keyword.transform;
                Vector2 inside = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)), outside = new Vector2(2, 2);
                Assert.That(RectTransformUtility.RectangleContainsScreenPoint(rect, outside, null), Is.False);

                InputSystem.QueueStateEvent(mouse, new MouseState { position = inside }); yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = inside }.WithButton(MouseButton.Left)); yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = inside }); yield return null; yield return null;
                Assert.That(view.EditingKeyword, Is.True, "A press on the field itself keeps typing.");

                InputSystem.QueueStateEvent(mouse, new MouseState { position = outside }); yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = outside }.WithButton(MouseButton.Left)); yield return null;
                Assert.That(view.EditingKeyword, Is.False, "A press outside the field ends typing.");
                Assert.That(view.keyword.enabled, Is.False); Assert.That(view.keyword.text, Is.EqualTo("Keep this"));
                view.Close(); view.Submit();
                Assert.That(view.IsOpen, Is.True, "The press that ends typing must not also operate the menu.");
                yield return null;
                view.Close();
                Assert.That(view.IsOpen, Is.True, "Nor while it is still held.");
                InputSystem.QueueStateEvent(mouse, new MouseState { position = outside }); yield return null;
                view.Close(); view.Submit();
                Assert.That(view.IsOpen, Is.True, "Nor when it is let go.");
                Assert.That(scene.Manager.SearchActive, Is.False);
                yield return null; yield return null;
                Assert.That(view.EditingKeyword, Is.False); Assert.That(view.keyword.isFocused, Is.False);
                Assert.That(view.apply.interactable && view.close.interactable, Is.True);
                view.Close(); yield return null;
                Assert.That(view.IsOpen, Is.False);
            }
            finally
            {
                InputManager.KeyboardSource = originalSource;
                InputSystem.RemoveDevice(mouse);
                InputSystem.settings.backgroundBehavior = originalBackground;
                InputSystem.settings.editorInputBehaviorInPlayMode = originalEditor;
            }
        }

        sealed class ConnectedKeyboard : IKeyboardSource
        {
            public bool Active { get; set; } = true;
            public double Now => 0;
            public void Drain(List<KeyChange> into) { }
        }

        static IEnumerator Press(Keyboard keyboard, Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key)); yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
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

        static IEnumerator Await(System.Threading.Tasks.Task task)
        {
            float end = Time.realtimeSinceStartup + 15;
            while (!task.IsCompleted && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(task.IsCompleted, Is.True, "Request timed out.");
            if (task.IsFaulted) throw task.Exception;
            Assert.That(task.IsCanceled, Is.False);
        }
    }
}

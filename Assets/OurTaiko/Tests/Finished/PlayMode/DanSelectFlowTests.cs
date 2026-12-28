using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class DanSelectFlowTests
    {
        static string DanFolder => Path.Combine(TestSongs.Root, DanCourseLoader.LocalFolder);

        [SetUp]
        public void WriteCourses()
        {
            Directory.CreateDirectory(DanFolder);
            string pulse;
            using (var sha = SHA256.Create())
                pulse = System.BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(TestSongs.ChartPath(TestSongs.TestPulse)))).Replace("-", "").ToLowerInvariant();
            File.WriteAllText(Path.Combine(DanFolder, "1 first.otdan.json"),
                "{\"format\":1,\"id\":\"local:test-1\",\"title\":\"十段\",\"color\":3,\"songs\":["
                + "{\"chart\":{\"sha256\":\"" + pulse + "\",\"course\":\"Oni\"}},"
                + "{\"chart\":{\"course\":\"Hard\"},\"title\":\"Input Calibration\",\"hidden\":true},"
                + "{\"chart\":{\"course\":\"Oni\"},\"title\":\"Branch Training\"}],"
                + "\"exams\":[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[100]},"
                + "{\"type\":\"ok\",\"range\":\"less\",\"value\":[[30,15],null,[20,10]]},"
                + "{\"type\":\"bad\",\"range\":\"less\",\"value\":[9,5]},"
                + "{\"type\":\"combo\",\"range\":\"more\",\"value\":[300]}]}");
            File.WriteAllText(Path.Combine(DanFolder, "2 missing.otdan.json"),
                "{\"format\":1,\"id\":\"local:test-2\",\"title\":\"名人\",\"color\":5,\"songs\":[{\"chart\":{\"course\":\"Oni\"},\"title\":\"Nowhere\"}],"
                + "\"exams\":[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[100]}]}");
            File.WriteAllText(Path.Combine(DanFolder, "3 broken.otdan.json"), "{");
        }

        OnlineFixture fixture;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;

        [TearDown]
        public void Cleanup()
        {
            if (keyboard != null)
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.backgroundBehavior = originalBackground;
                InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
                keyboard = null;
            }
            if (fixture != null) { fixture.Dispose(); fixture = null; TestData.UseServers(); }
            if (Directory.Exists(DanFolder)) Directory.Delete(DanFolder, true);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
        }

        [UnityTest]
        public IEnumerator EntrysBoardOpensTheCourseSelectAndItsConfirmation()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            Assert.That(entry.Modes[1].Scene, Is.EqualTo(SceneSwitcher.DanSelectScene));
            yield return WaitUntil(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked, 5, "Entry never took the join.");
            entry.Don();
            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 3, "Entry's mode list never came up.");
            yield return new WaitForSecondsRealtime(1f);
            entry.Ka(1);
            yield return new WaitForSecondsRealtime(0.8f);
            entry.Don();
            yield return WaitUntil(() => SceneManager.GetActiveScene().name == SceneSwitcher.DanSelectScene, 5, "Entry's 段位道場 never loaded the course select.");
            yield return WaitForScene(SceneSwitcher.DanSelectScene);

            var scene = Object.FindAnyObjectByType<DanSelectScene>();
            var view = scene.view;
            yield return WaitUntil(() => scene.IntroDone, 15, "The intro never ended.");
            // No site here: the local courses are the only pack, and 「更多」 ends the ribbon.
            Assert.That(scene.Shelf.Current.IsLocal, Is.True);
            Assert.That(scene.Courses.Count, Is.EqualTo(4));
            Assert.That(scene.Courses[3].IsMore, Is.True);
            Assert.That(scene.Courses[0].IsPlayable, Is.True, scene.Courses[0].Error);
            Assert.That(scene.Courses[1].Error, Is.EqualTo(L10n.Format("Dan", "resolve.songNotFound", "Nowhere")));
            Assert.That(scene.Courses[2].IsPlayable, Is.False);
            yield return new WaitForSecondsRealtime(0.6f);

            // The first course: its songs and exams on the board.
            Assert.That(view.songs[0].title.text, Is.EqualTo("TEST PULSE"));
            Assert.That(view.songs[1].title.text, Is.EqualTo("？？？"), "Hidden songs keep their title back.");
            Assert.That(view.songs[2].title.text, Is.EqualTo("Branch Training"));
            Assert.That(view.examRows.Select(r => r.root.gameObject.activeSelf), Is.EqualTo(new[] { true, true, true }));
            Assert.That(view.examRows[0].captions.Select(c => c.text), Is.EqualTo(new[] { L10n.Format("Dan", "exam.less", 30), "―", L10n.Format("Dan", "exam.less", 20) }));

            // Right ka: the course whose song is missing is greyed and does not open.
            scene.Ka(1);
            Assert.That(scene.Flow.Selected, Is.EqualTo(1));
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.That(view.error.gameObject.activeSelf, Is.True);
            Assert.That(view.error.text, Is.EqualTo(L10n.Format("Dan", "resolve.songNotFound", "Nowhere")));
            scene.Don();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));

            // Back to the first course, then the confirmation.
            scene.Ka(-1);
            yield return new WaitForSecondsRealtime(0.3f);
            scene.Don();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Confirm));
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.That(view.confirm.gameObject.activeSelf, Is.True);
            scene.Ka(-1);
            Assert.That(scene.Flow.Cursor, Is.EqualTo(DanSelectFlow.Choice.Yes));
            yield return null;

            // オプション opens the 演奏オプション panel; confirming every row slides it out again.
            scene.Ka(-1);
            scene.Don();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Options));
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(view.options.gameObject.activeSelf, Is.True);
            // As on song select, the player's Don stands where the panel comes up: above the
            // nameplate, under the confirmation and the panel, whose motions it plays.
            var don = Object.FindAnyObjectByType<Chara.DonView>();
            Assert.That(view.options.transform.parent.Cast<Transform>().Select(t => t.name).Where(new[] { "Nameplate", don.name, "Confirm", "Options" }.Contains),
                Is.EqualTo(new[] { "Nameplate", don.name, "Confirm", "Options" }));
            TestCapture.Capture("DanSelectOptions.png");
            for (int i = 0; i < OptionMenu.Rows.Length; i++) scene.Options.Confirm();
            yield return WaitUntil(() => don.Chara.Requested == Chara.DonAnim.SelectPanelDown, 1, "The Don never played the panel's closing.");
            yield return WaitUntil(() => scene.Flow.State == DanSelectFlow.Phase.Confirm, 2, () => $"The options panel never slid out (state {scene.Flow.State}).");
            Assert.That(view.options.gameObject.activeSelf, Is.False);

            // いいえ (a back) closes the confirmation; back again leaves for Entry.
            scene.Back();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));
            yield return null;
            Assert.That(view.confirm.gameObject.activeSelf, Is.False);

            // What the panel changed for a course left unplayed is gone when one is picked again.
            PlayOptions.Shared.speed = 30; PlayOptions.Shared.auto = true;
            scene.Don();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Confirm));
            Assert.That((PlayOptions.Shared.speed, PlayOptions.Shared.auto), Is.EqualTo((PlayOptions.DefaultSpeed, false)));
            // A tap on the back button is the back key for a player without one (a touch screen,
            // issue #240): it closes the confirmation, and from the ribbon leaves for Entry.
            scene.BackButton.hit.Clicked();
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));
            scene.BackButton.hit.Clicked();
            Assert.That(scene.HasLeft, Is.True);
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

        /// <summary>
        /// With the drum alone: the newest formal pack to begin with, 「更多」 one ka to the left, and on
        /// its plate another pack, the local courses and a course by its code; then back from a play on
        /// the course left.
        /// </summary>
        [UnityTest]
        public IEnumerator MoreOpensThePlateWhereAPackOrACodeIsChosen()
        {
            UseSite(Pack("Fan Pack", false, Course("fan", "FAN001", 8), Course("shared", "SHARED", 11)),
                Pack("Formal 2026", true, Course("kyu", "KYU001", 6), Course("shared", "SHARED", 11)));
            fixture.UnlistedDans = new JArray(Course("hidden", "ABC123", 24));

            // The screen is up before the site has answered: the local courses, until the packs come.
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.DanSelectScene);
            yield return null;
            var scene = Object.FindAnyObjectByType<DanSelectScene>();
            yield return WaitUntil(() => scene.IntroDone && !SceneSwitcher.Instance.IsInputBlocked, 15, "The doors never opened.");
            Assert.That(scene.Shelf.Current.IsLocal, Is.True);
            yield return TestData.Connect();
            yield return WaitUntil(() => !scene.Shelf.Current.IsLocal, 5, "The site's packs never came.");
            Assert.That(scene.Shelf.Current.Id, Is.EqualTo("Formal 2026"), "The formal one, though a fan pack is listed before it.");
            Assert.That(scene.Courses.Select(c => c.Course.Id), Is.EqualTo(new[] { "kyu", "shared", DanPackShelf.MoreId }));
            Assert.That(scene.Courses[0].Error, Is.Null);
            Assert.That(scene.PackLabel.name.text, Is.EqualTo("Formal 2026"));

            // One ka to the left of the first is the last: 「更多」.
            yield return Hit(Key.D);
            Assert.That(scene.Courses[scene.Flow.Selected].IsMore, Is.True);
            yield return null;
            Assert.That(scene.view.error.text, Is.EqualTo(L10n.Get("Dan", "select.moreHint")));
            Assert.That(scene.view.exams.gameObject.activeSelf, Is.False);
            TestCapture.Capture("DanSelectMore.png");

            // The don that opens the plate does not also take what is on it.
            var board = scene.Board;
            yield return Hit(Key.F);
            Assert.That(board.Current, Is.EqualTo(DanPackBoard.Page.Packs));
            Assert.That(scene.IsSettled, Is.False);
            Assert.That(board.Packs.Select(p => p.Id), Is.EqualTo(new[] { "Fan Pack", "Formal 2026", DanPack.LocalId }));
            Assert.That(board.Focus, Is.EqualTo(1), "On the pack that is open.");
            yield return new WaitForSecondsRealtime(0.2f);
            TestCapture.Capture("DanPackBoard.png");

            // Another pack; the don that chose it does not open its first course.
            yield return Hit(Key.D);
            yield return Hit(Key.J);
            Assert.That(board.IsOpen, Is.False);
            Assert.That(scene.Shelf.Current.Id, Is.EqualTo("Fan Pack"));
            Assert.That((scene.Flow.State, scene.Flow.Selected), Is.EqualTo((DanSelectFlow.Phase.Browsing, 0)));

            // The local courses are the last of the packs; Esc closes the plate and nothing else.
            yield return Hit(Key.D);
            yield return Hit(Key.F);
            yield return Hit(Key.Escape);
            Assert.That(board.IsOpen, Is.False);
            Assert.That(scene.HasLeft, Is.False, "The Esc that closed the plate leaves the screen up.");
            yield return Hit(Key.F);
            yield return Hit(Key.K);
            yield return Hit(Key.K);
            yield return Hit(Key.F);
            Assert.That(scene.Shelf.Current.IsLocal, Is.True);

            // A course by its code, from the formal pack: a tap on the pack's name opens the plate as well.
            Tap(scene.PackLabel.root);
            yield return null;
            yield return Hit(Key.D);
            yield return Hit(Key.F);
            Assert.That(scene.Shelf.Current.Id, Is.EqualTo("Formal 2026"));
            yield return Hit(Key.D);
            yield return Hit(Key.F);
            yield return Hit(Key.K);
            yield return Hit(Key.K);
            Assert.That(board.Focus, Is.EqualTo(board.FirstButton));
            yield return Hit(Key.F);
            Assert.That(board.Current, Is.EqualTo(DanPackBoard.Page.Code));
            yield return WaitUntil(() => board.field.isFocused, 2, "The code's field never took the caret.");
            board.field.text = "zzz999";
            Assert.That(board.field.text, Is.EqualTo("ZZZ999"));
            // Typed letters are the drum's keys too: they do nothing here.
            yield return Hit(Key.D);
            Assert.That((board.Current, board.Focus), Is.EqualTo((DanPackBoard.Page.Code, 0)));
            board.field.onSubmit.Invoke(board.field.text);
            yield return WaitUntil(() => board.message.text == L10n.Format("Dan", "code.notFound", "ZZZ999"), 5, () => "The code's answer: " + board.message.text);
            TestCapture.Capture("DanPackBoardCode.png");
            yield return WaitUntil(() => board.field.isFocused, 2, "The field did not take typing again.");
            board.field.text = "abc123";
            board.field.onSubmit.Invoke(board.field.text);
            yield return WaitUntil(() => !board.IsOpen, 5, () => "The code's answer: " + board.message.text);
            Assert.That(scene.Courses.Select(c => c.Course.Id), Is.EqualTo(new[] { "kyu", "shared", "hidden", DanPackShelf.MoreId }));
            Assert.That(scene.Flow.Selected, Is.EqualTo(2));

            // The rows made after the code page, which had put the list away, are measured like the first.
            scene.OpenBoard();
            yield return null; // the rows before them are gone
            var formal = (RectTransform)board.root.GetComponentsInChildren<Transform>().First(t => t.name == "Formal");
            var word = formal.GetComponentInChildren<TMPro.TMP_Text>();
            Assert.That(formal.sizeDelta.x, Is.GreaterThan(word.GetPreferredValues(word.text).x));
            board.Close(false);
            yield return null;

            // It starts with the pack's highest rank, not its own, and the screen comes back to it.
            yield return Hit(Key.F);
            Assert.That(scene.Flow.State, Is.EqualTo(DanSelectFlow.Phase.Confirm));
            yield return new WaitForSecondsRealtime(0.6f);
            scene.Ka(-1);
            scene.Don();
            var switcher = SceneSwitcher.Instance;
            Assert.That((switcher.SelectedDan.Course.Id, switcher.SelectedDanPack, switcher.DanIndexMax), Is.EqualTo(("hidden", "Formal 2026", 11)));
            yield return WaitUntil(() => SceneSwitcher.CurrentScene == SceneSwitcher.DanPlayScene && !switcher.IsInputBlocked, 30, "The course never started.");
            switcher.SwitchScene(SceneSwitcher.DanSelectScene);
            yield return WaitForScene(SceneSwitcher.DanSelectScene);
            scene = Object.FindAnyObjectByType<DanSelectScene>();
            Assert.That(scene.Shelf.Current.Id, Is.EqualTo("Formal 2026"));
            Assert.That(scene.Courses[scene.Flow.Selected].Course.Id, Is.EqualTo("hidden"));
        }

        /// <summary>
        /// The packs could not be had with the song lists: the screen asks again as it opens, says so
        /// when that fails too, and each time the pack list is opened tries once more.
        /// </summary>
        [UnityTest]
        public IEnumerator PacksThatCouldNotBeReadAreAskedForAgain()
        {
            const string route = "/api/v2/game/dans";
            int Asked() => fixture.Requests.Count(r => r == "GET " + route);
            UseSite(Pack("Formal 2026", true, Course("kyu", "KYU001", 6)));
            fixture.Fail[route] = 500;
            var client = OnlineManager.Instance.Client;
            yield return TestData.Connect();
            yield return WaitUntil(() => client.DanPacksNow == OnlineClient.DanPacksState.Failed, 5, "The first request.");
            Assert.That(Asked(), Is.EqualTo(1));

            yield return SceneManager.LoadSceneAsync(SceneSwitcher.DanSelectScene);
            yield return null;
            var scene = Object.FindAnyObjectByType<DanSelectScene>();
            yield return WaitUntil(() => scene.IntroDone && !SceneSwitcher.Instance.IsInputBlocked && client.DanPacksNow == OnlineClient.DanPacksState.Failed, 15, "The doors never opened.");
            Assert.That(Asked(), Is.EqualTo(2), "Once as the screen opens, not over and over.");
            Assert.That(scene.Shelf.Current.IsLocal, Is.True);
            yield return Hit(Key.D);
            yield return null;
            Assert.That(scene.Courses[scene.Flow.Selected].IsMore, Is.True);
            Assert.That(scene.view.error.text, Is.EqualTo(L10n.Get("Dan", "select.failed")));

            fixture.Fail.TryRemove(route, out _);
            yield return Hit(Key.F);
            Assert.That(scene.Board.IsOpen, Is.True);
            yield return WaitUntil(() => scene.Board.Packs.Count == 2, 5, "The packs never joined the list that is open.");
            Assert.That(Asked(), Is.EqualTo(3));
            Assert.That(scene.Board.Note, Is.Empty);
            Assert.That(scene.Board.Focus, Is.EqualTo(1), "Still on the local courses, now after the site's pack.");
            yield return Hit(Key.D);
            yield return Hit(Key.F);
            Assert.That(scene.Shelf.Current.Id, Is.EqualTo("Formal 2026"));
        }

        static JObject Course(string id, string code, int rank) => new JObject
        {
            ["format"] = 1, ["id"] = id, ["title"] = new JObject { ["ja"] = id }, ["color"] = 2, ["code"] = code, ["exams"] = new JArray(),
            ["songs"] = new JArray(new JObject { ["chart"] = new JObject { ["source"] = "official", ["id"] = SongId, ["course"] = "Oni", ["side"] = "single" }, ["title"] = "Site Song", ["available"] = true }),
            ["rewards"] = new JObject { ["dan"] = rank },
        };

        static JObject Pack(string id, bool formal, params JObject[] dans) => new JObject
            { ["id"] = id, ["title"] = new JObject { ["en"] = id }, ["description"] = new JObject(), ["formal"] = formal, ["dans"] = new JArray(dans) };

        const string SongId = "0123456789abcdef0123456789abcdef";

        /// <summary>The fixture as the site, not yet connected, with one song and these packs; and a keyboard to play on.</summary>
        void UseSite(params JObject[] packs)
        {
            fixture = new OnlineFixture { SiteSources = new[] { "fanmade", "official" }, DanPacks = new JArray(packs) };
            fixture.Charts.Add(new OnlineFixture.Chart
            {
                Id = SongId, Title = "Site Song", Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja("Oni", 1, 240)),
                Audio = File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/don.ogg"), Difficulties = new List<(string, int, string)> { ("Oni", 8, "") },
            });
            TestData.UseServers();
            OnlineManager.Instance.UseUnsavedSite(TestData.OnlineCache, fixture.BaseUrl,
                ("Fanmade", "https://fanmade.example", "fanmade"), ("Database", "https://database.example", "official"));
            var input = InputSystem.settings;
            originalBackground = input.backgroundBehavior;
            originalEditorBehavior = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("DanKeyboard");
            keyboard.MakeCurrent();
        }

        /// <summary>A key pressed for a few frames, then let go.</summary>
        IEnumerator Hit(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        /// <summary>A pointer's tap in the middle of a rect, through whatever lies over it.</summary>
        static void Tap(RectTransform rect)
        {
            Canvas.ForceUpdateCanvases();
            var data = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)),
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            Assert.That(hits.Count, Is.GreaterThan(0));
            Assert.That(hits[0].gameObject.transform.IsChildOf(rect), Is.True, rect.name + " is under " + hits[0].gameObject.name);
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.pointerClickHandler);
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds, string message = "Timed out waiting on the course select.") =>
            Waits.Until(condition, message, seconds);

        /// <summary>The message is read when the wait times out, so it can tell the state it ended in.</summary>
        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds, System.Func<string> message) =>
            Waits.Until(condition, message, seconds);

        static IEnumerator WaitForScene(string scene)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != scene);
            yield return null;
        }
    }
}

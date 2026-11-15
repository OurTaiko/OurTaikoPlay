using System.IO;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Story;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    // ストーリー from Entry's board: the card that says where the mode comes from, the stories that
    // are due played from their packs, and the list. The site is the fixture; a story's bundle is
    // stood in for by an in-memory fixture pack.
    public sealed class StoryFlowTests
    {
        const string Script = @"{ ""id"": ""first"", ""kind"": ""chat"", ""title"": { ""en"": ""First"", ""ja"": ""はじめ"" },
            ""backdrop"": ""sky"", ""lines"": [
              { ""left"": ""a"", ""right"": ""b"", ""speaker"": ""left"", ""text"": { ""en"": ""One."", ""ja"": ""いち。"", ""zh"": ""一。"" } },
              { ""right"": """", ""speaker"": ""left"", ""text"": { ""en"": ""Two, and a\nsecond row."", ""ja"": ""に。"", ""zh"": ""二。"" } },
              { ""left"": ""c"", ""speaker"": ""right"", ""text"": { ""en"": ""Three."", ""ja"": ""さん。"", ""zh"": ""三。"" } } ] }";

        FanmadeFixture fixture;
        GameSettings saved;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;
        readonly List<string> watched = new List<string>(), loaded = new List<string>();
        readonly List<Object> made = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            fixture = new FanmadeFixture { SiteSources = new[] { "fanmade", "official" } };
            watched.Clear(); loaded.Clear();
            saved = SettingManager.EnsureInstance().Settings.Clone();
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            var input = InputSystem.settings;
            originalBackground = input.backgroundBehavior;
            originalEditorBehavior = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("StoryKeyboard");
            keyboard.MakeCurrent();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            StoryService.Reset();
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            if (!previous.name.StartsWith("InitTestScene") && previous.name != "StoryTearDown")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("StoryTearDown"));
                yield return SceneManager.UnloadSceneAsync(previous);
            }
            foreach (var thing in made) if (thing != null) Object.Destroy(thing);
            made.Clear();
            fixture.Dispose();
            TestData.UseServers();
            SceneSwitcher.EnsureInstance().SetSeats(Side.P1);
            if (saved != null) SettingManager.EnsureInstance().UseUnsaved(saved);
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = originalBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
        }

        // The fixture as the site, and (unless a guest) 1P signed in.
        IEnumerator Connect(bool signIn = true)
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            StoryService.List = StoryService.ListRemoteAsync;
            TestData.UseServers();
            var online = OnlineManager.Instance;
            online.UseUnsavedSite(TestData.OnlineCache, fixture.BaseUrl,
                ("Fanmade", "https://fanmade.example", "fanmade"), ("Database", "https://database.example", "official"));
            online.UseAccounts(new AccountStore(null, "test"), new AccountCenter(fixture.BaseUrl));
            online.UseProfiles(new ProfileCenter(fixture.BaseUrl));
            if (signIn) yield return TestData.Connect("don");
        }

        Sprite Picture(string name, Color color)
        {
            var texture = new Texture2D(8, 8);
            texture.SetPixels(Enumerable.Repeat(color, 64).ToArray());
            texture.Apply();
            var sprite = Sprite.Create(texture, new Rect(0, 0, 8, 8), new Vector2(0.5f, 0.5f));
            sprite.name = name;
            made.Add(texture); made.Add(sprite);
            return sprite;
        }

        StoryPack Pack(string id) => new StoryPack(StoryScript.Parse(Script.Replace("\"first\"", "\"" + id + "\"")),
            new[] { Picture("sky", new Color(0.2f, 0.2f, 0.5f)), Picture("a", Color.red), Picture("b", Color.yellow), Picture("c", Color.green) });

        static StoryEntry Entry(string id, bool seen, bool bundle = true) => new StoryEntry
        {
            Id = id, Seen = seen, Title = new Dictionary<string, string> { ["en"] = "Story " + id, ["ja"] = "おはなし " + id },
            BundleUrl = bundle ? "https://site.example/bundles/" + id : "", BundleHash = bundle ? new string('a', 32) : "", BundleSize = bundle ? 10 : 0,
        };

        // The site says these stories exist; packs are made here; what is reported is kept.
        void Serve(params StoryEntry[] stories)
        {
            StoryService.List = _ => Task.FromResult(new StoryListing
            {
                Stories = stories.ToList(), Due = stories.Where(s => !s.Seen && s.HasBundle).Select(s => s.Id).ToList(),
            });
            StoryService.Load = (entry, _) => { loaded.Add(entry.Id); return Task.FromResult(Pack(entry.Id)); };
            StoryService.MarkSeen = (ids, _) => { watched.AddRange(ids); return Task.CompletedTask; };
        }

        static IEnumerator WaitForScene(string scene, float seconds = 30)
        {
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == scene && !SceneSwitcher.Instance.IsInputBlocked,
                () => "Still in " + SceneManager.GetActiveScene().name, seconds);
        }

        static StoryScene Screen => Object.FindAnyObjectByType<StoryScene>();

        IEnumerator OpenStoryScreen(bool capture = false)
        {
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return new WaitForSecondsRealtime(.3f);
            entry.Don();
            yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now), seconds: 3);
            yield return new WaitForSecondsRealtime(1);
            int board = Array.FindIndex(entry.Modes, mode => mode.Scene == SceneSwitcher.StoryRoomScene);
            Assert.That(board, Is.EqualTo(5), "ストーリー sits between マルチ演奏 and ゲーム設定.");
            Assert.That(entry.Modes[board].Title, Is.EqualTo(L10n.Get("Menu", "entry.story.title")));
            Assert.That(entry.IsSinglePlayerOnly(board), Is.True);
            entry.Ka(board);
            yield return new WaitForSecondsRealtime(.8f);
            if (capture) TestCapture.Capture("EntryStoryBoard.png");
            entry.Don();
            yield return WaitForScene(SceneSwitcher.StoryRoomScene);
        }

        // Past the card: it cannot be passed before it has been up long enough to read.
        static IEnumerator PassCredits(StoryScene screen)
        {
            if (screen.Shown == StoryScene.Phase.Credits)
            {
                yield return new WaitForSecondsRealtime((float)StoryScene.CreditsMinSeconds + .2f);
                screen.Confirm();
            }
            yield return Waits.Until(() => screen.Shown != StoryScene.Phase.Credits && screen.Shown != StoryScene.Phase.Loading, seconds: 5);
        }

        [UnityTest]
        public IEnumerator TheModeOpensOnItsSourceThenPlaysWhatIsDue()
        {
            yield return Connect();
            Serve(Entry("seen_before", seen: true), Entry("first", seen: false), Entry("second", seen: false), Entry("elsewhere", seen: false, bundle: false));
            yield return OpenStoryScreen(capture: true);
            var screen = Screen;

            // The card: where the mode comes from, and its license. It holds for a moment.
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Credits));
            Assert.That(screen.AllText, Does.Contain("Yonokid/YataiDON"));
            Assert.That(screen.AllText, Does.Contain("GNU General Public License v3"));
            Assert.That(StoryScene.Credits(), Is.EqualTo(screen.AllText));
            screen.Confirm();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Credits), "Too soon to have been read.");
            TestCapture.Capture("StoryCredits.png");
            TestCapture.Capture("StoryCreditsTablet.png", 2048, 1536, TestCapture.StageIsCentred(screen.stage));
            yield return PassCredits(screen);

            // The first story due, not the one already watched.
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            Assert.That(loaded, Is.EqualTo(new[] { "first" }));
            var player = screen.Player;
            Assert.That(player.Line, Is.EqualTo(0));
            Assert.That(player.LineText, Is.EqualTo("One."));
            Assert.That((player.Left, player.Right, player.Speaker), Is.EqualTo(("a", "b", "left")));
            // Don shows the line whole, then goes on. A side not named keeps who stood there; ""
            // clears it.
            yield return null;
            if (!player.LineComplete) { screen.Confirm(); Assert.That(player.Line, Is.EqualTo(0)); }
            Assert.That(player.LineComplete, Is.True);
            screen.Confirm();
            Assert.That(player.Line, Is.EqualTo(1));
            Assert.That(player.LineText, Is.EqualTo("Two, and a\nsecond row."));
            Assert.That((player.Left, player.Right), Is.EqualTo(("a", "")));
            Assert.That(player.LineComplete, Is.False, "A new line is typed out.");
            yield return Waits.Until(() => player.LineComplete, seconds: 5);
            screen.Confirm();
            Assert.That((player.Left, player.Right, player.Speaker), Is.EqualTo(("c", "", "right")));
            Assert.That(watched, Is.Empty, "Not watched until its end.");
            screen.Confirm(); screen.Confirm();

            // Its end is reported, and the next due story follows at once.
            Assert.That(watched, Is.EqualTo(new[] { "first" }));
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            Assert.That(loaded, Is.EqualTo(new[] { "first", "second" }));
            Assert.That(screen.Player, Is.Not.SameAs(player));
            for (int i = 0; i < 6 && screen.Shown == StoryScene.Phase.Playing; i++) screen.Confirm();
            Assert.That(watched, Is.EqualTo(new[] { "first", "second" }));

            // Then the list: every story, the watched ones marked, the one without a bundle not
            // offered. The story with no bundle was never loaded.
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            yield return null;
            Assert.That(screen.AllText, Does.Contain("Story first").And.Contain("Story elsewhere").And.Contain(StoryText.Get("unavailable")));
            Assert.That(screen.AllText, Does.Not.Contain(StoryText.Get("new")));
            Assert.That(screen.Controls.Select(c => c.Key), Is.EqualTo(new[] { "story:seen_before", "story:first", "story:second", "battle", "back" }));
            Assert.That(screen.Focused.Key, Is.EqualTo("story:seen_before"));
            TestCapture.Capture("StoryList.png");

            // A story can be watched again from the list.
            screen.Move(1);
            screen.Confirm();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            Assert.That(loaded.Last(), Is.EqualTo("first"));
            // Back leaves the story for the list, and from the list the mode for Entry.
            screen.Back();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            screen.Back();
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

        [UnityTest]
        public IEnumerator AStoryLeftBeforeItsEndStaysDue()
        {
            yield return Connect();
            Serve(Entry("first", seen: false), Entry("second", seen: false));
            yield return OpenStoryScreen();
            var screen = Screen;
            yield return PassCredits(screen);
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            screen.Confirm(); screen.Confirm();
            screen.Back();
            // Neither it nor the one waiting behind it is watched; both are still new in the list.
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            Assert.That(watched, Is.Empty);
            Assert.That(loaded, Is.EqualTo(new[] { "first" }));
            yield return null;
            Assert.That(screen.AllText, Does.Contain(StoryText.Get("new")).And.Not.Contain(StoryText.Get("seen")));
        }

        // The game's own requests: the leading player's session and the platform go to the site,
        // its answer becomes the list, and a watched story is told to it.
        [UnityTest]
        public IEnumerator TheSiteIsAskedAndTold()
        {
            var asked = new List<string>();
            fixture.CustomRequest = context =>
            {
                string path = context.Request.Url.AbsolutePath;
                if (!path.StartsWith("/api/v1/game/story")) return false;
                string body = new StreamReader(context.Request.InputStream, Encoding.UTF8).ReadToEnd();
                lock (asked) asked.Add(context.Request.HttpMethod + " " + context.Request.Url.PathAndQuery + " " + body
                    + ((context.Request.Headers["Authorization"] ?? "").StartsWith("Bearer ") ? " signed" : " anonymous"));
                string answer = context.Request.HttpMethod == "GET"
                    ? @"{""stories"":[{""id"":""first"",""title"":{""en"":""From the site""},""seen"":false,
                        ""bundle"":{""url"":""/api/v1/game/story/bundles/first/osx/0123456789abcdef0123456789abcdef"",""hash"":""0123456789abcdef0123456789abcdef"",""size"":42}}],""due"":[""first""]}"
                    : @"{""seen"":[""first""]}";
                byte[] bytes = Encoding.UTF8.GetBytes(answer);
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = bytes.Length;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.Close();
                return true;
            };
            yield return Connect();
            StoryEntry given = null;
            StoryService.Load = (entry, _) => { given = entry; return Task.FromResult(Pack(entry.Id)); };
            yield return OpenStoryScreen();
            var screen = Screen;
            yield return PassCredits(screen);
            Assert.That(screen.Message, Is.Empty);
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            Assert.That(given.BundleUrl, Is.EqualTo(fixture.BaseUrl + "/api/v1/game/story/bundles/first/osx/0123456789abcdef0123456789abcdef"));
            Assert.That((given.BundleHash, given.BundleSize), Is.EqualTo(("0123456789abcdef0123456789abcdef", 42L)));
            for (int i = 0; i < 8 && screen.Shown == StoryScene.Phase.Playing; i++) screen.Confirm();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            yield return Waits.Until(() => { lock (asked) return asked.Count >= 2; }, seconds: 10);
            lock (asked)
            {
                Assert.That(asked[0], Is.EqualTo("GET /api/v1/game/story?platform=" + StoryService.Platform + "  signed"));
                Assert.That(asked[1], Is.EqualTo("POST /api/v1/game/story/seen {\"ids\":[\"first\"]} signed"));
            }
            yield return null;
            Assert.That(screen.AllText, Does.Contain("From the site").And.Contain(StoryText.Get("seen")));
        }

        [UnityTest]
        public IEnumerator AGuestIsToldToSignIn()
        {
            yield return Connect(signIn: false);
            yield return OpenStoryScreen();
            var screen = Screen;
            yield return PassCredits(screen);
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            Assert.That(screen.Message, Is.EqualTo(StoryText.Get("error.SIGN_IN_REQUIRED")));
            yield return null;
            Assert.That(screen.AllText, Does.Contain(screen.Message));
            Assert.That(screen.Controls.Select(c => c.Key), Is.EqualTo(new[] { "battle", "back" }));
            screen.Press("back");
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

    }
}

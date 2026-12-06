using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Battle;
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
    // are due played from the series' own resources, and the list. Most of it is played by a guest
    // with no site at all, in Pocket's stories (three talks the tests carry) or the game's own
    // series; a signed-in player's progress comes from the fixture site.
    public sealed class StoryFlowTests
    {
        OnlineFixture fixture;
        GameSettings saved;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;
        // The series in the game before the test, and the progress it changed.
        List<BattleSeries> seriesBefore;
        readonly List<KeptProgress> kept = new List<KeptProgress>();
        BattleSeries pocket;
        string choiceKey, choiceBefore;

        [SetUp]
        public void SetUp()
        {
            seriesBefore = BattleSeriesCatalog.All.ToList();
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
            if (pocket != null) BattleSeriesCatalog.Unregister(pocket);
            pocket = null;
            foreach (var series in seriesBefore) BattleSeriesCatalog.Register(series);
            foreach (var progress in kept) progress.Restore();
            kept.Clear();
            if (choiceKey != null)
            {
                if (choiceBefore != null) PlayerPrefs.SetString(choiceKey, choiceBefore);
                else PlayerPrefs.DeleteKey(choiceKey);
            }
            choiceKey = choiceBefore = null;
            PlayerPrefs.Save();
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            if (!previous.name.StartsWith("InitTestScene") && previous.name != "StoryTearDown")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("StoryTearDown"));
                yield return SceneManager.UnloadSceneAsync(previous);
            }
            fixture?.Dispose();
            fixture = null;
            TestData.UseServers();
            SceneSwitcher.EnsureInstance().SetSeats(Side.P1);
            if (saved != null) SettingManager.EnsureInstance().UseUnsaved(saved);
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = originalBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
        }

        // No site at all, and nobody signed in.
        static IEnumerator Offline()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers();
        }

        // The fixture as the site, keeping battle saves, and 1P signed in.
        IEnumerator SignIn()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            fixture = new OnlineFixture { SiteSources = new[] { "fanmade", "official" }, BattleSavesOn = true };
            TestData.UseServers();
            var online = OnlineManager.Instance;
            online.UseUnsavedSite(TestData.OnlineCache, fixture.BaseUrl,
                ("Fanmade", "https://fanmade.example", "fanmade"), ("Database", "https://database.example", "official"));
            online.UseAccounts(new AccountStore(null, "test"), new AccountCenter(fixture.BaseUrl));
            online.UseProfiles(new ProfileCenter(fixture.BaseUrl));
            yield return TestData.Connect("don");
        }

        // 1P's progress in `series`, fresh for the test and put back after it.
        KeptProgress Keep(BattleSeries series)
        {
            var progress = new KeptProgress(series, BattleProgress.KeyFor(Side.P1));
            kept.Add(progress);
            return progress;
        }

        // Pocket is the only series in the game.
        KeptProgress PocketAlone()
        {
            foreach (var series in seriesBefore) BattleSeriesCatalog.Unregister(series);
            pocket = new PocketSeries();
            BattleSeriesCatalog.Register(pocket);
            return Keep(pocket);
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
            yield return Offline();
            var progress = PocketAlone();
            progress.Progress.MarkSeen("seen_before");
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

            // The first story due, not the one already watched, with the pictures the series keeps
            // once for all its stories.
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            var player = screen.Player;
            Assert.That(player.Pack.Script.Id, Is.EqualTo("first"));
            Assert.That(new[] { "sky", "a", "b", "c" }.Select(name => player.Pack.Picture(name)), Is.All.Not.Null);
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
            Assert.That(progress.Progress.HasSeen("first"), Is.False, "Not watched until its end.");
            screen.Confirm(); screen.Confirm();

            // Its end is kept in the player's progress, and the next due story follows at once.
            Assert.That(progress.Progress.HasSeen("first"), Is.True);
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            Assert.That(screen.Player, Is.Not.SameAs(player));
            Assert.That(screen.Player.Pack.Script.Id, Is.EqualTo("second"));
            Assert.That(player.Pack.Picture("sky"), Is.Null, "The story that ended let go of its pictures");
            for (int i = 0; i < 6 && screen.Shown == StoryScene.Phase.Playing; i++) screen.Confirm();
            Assert.That(progress.Progress.HasSeen("second"), Is.True);

            // Then the list: every story, the watched ones marked.
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            yield return null;
            Assert.That(screen.AllText, Does.Contain("Story first").And.Contain("Story seen_before").And.Contain(StoryText.Get("seen")));
            Assert.That(screen.AllText, Does.Not.Contain(StoryText.Get("new")));
            Assert.That(screen.Controls.Select(c => c.Key), Is.EqualTo(new[] { "story:seen_before", "story:first", "story:second", "battle", "back" }));
            Assert.That(screen.Focused.Key, Is.EqualTo("story:seen_before"));
            TestCapture.Capture("StoryList.png");

            // A story can be watched again from the list.
            screen.Move(1);
            screen.Confirm();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            Assert.That(screen.Player.Pack.Script.Id, Is.EqualTo("first"));
            // Back leaves the story for the list, and from the list the mode for Entry.
            screen.Back();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            screen.Back();
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

        [UnityTest]
        public IEnumerator AStoryLeftBeforeItsEndStaysDue()
        {
            yield return Offline();
            var progress = PocketAlone();
            yield return OpenStoryScreen();
            var screen = Screen;
            yield return PassCredits(screen);
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            Assert.That(screen.Player.Pack.Script.Id, Is.EqualTo("seen_before"));
            screen.Confirm(); screen.Confirm();
            screen.Back();
            // Neither it nor the ones waiting behind it is watched; all are still new in the list.
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            Assert.That(PocketSeries.Stories.Where(progress.Progress.HasSeen), Is.Empty);
            yield return null;
            Assert.That(screen.AllText, Does.Contain(StoryText.Get("new")).And.Not.Contain(StoryText.Get("seen")));
        }

        // Pocket has no story players of its own, and its talks play with the game's: the plain ones it
        // carries are typed out by ChatPlayer, and a talk written as a scene plays with the game's chat
        // player, Pocket's pictures for its cast and bubble, and nothing of the game's series (no
        // route, no backdrop: Pocket has neither).
        [UnityTest]
        public IEnumerator PocketsTalksPlayWithTheGamesPlayers()
        {
            yield return Offline();
            PocketAlone();
            Assert.That(pocket.StoryPlayers, Is.Empty);
            var root = new GameObject("Pocket Stories", typeof(RectTransform));
            try
            {
                var parent = (RectTransform)root.transform;
                foreach (string id in PocketSeries.Stories)
                {
                    var plain = new ChatPlayer(parent, StoryPack.Open(pocket, id), "en", null, pocket);
                    Assert.That(plain.Root.Find("Reveal"), Is.Null, id + " is typed out, not a scene");
                    Assert.That((plain.Line, plain.LineText.Length > 0), Is.EqualTo((0, true)));
                    plain.Destroy();
                }

                var script = StoryScript.Parse(@"{ ""id"": ""scene"", ""kind"": ""chat"", ""visual"": ""pytaiko-green"",
                    ""scene"": { ""stage"": 1, ""node"": 1, ""lines"": [
                        { ""right"": ""b"", ""left"": ""a"", ""bubble"": ""plain"", ""text"": { ""en"": ""One."" } },
                        { ""left"": ""c"", ""bubble"": ""plain"", ""text"": { ""en"": ""Two."" } } ] },
                    ""cast"": { ""right"": { ""b"": { ""key"": ""b"", ""hop"": 20 } }, ""left"": { ""a"": { ""key"": ""a"", ""motion"": ""hop"" }, ""c"": { ""key"": ""c"" } },
                        ""bubbles"": { ""plain"": { ""key"": ""sky"", ""x"": 640, ""y"": 272 } } },
                    ""pages"": [ { } ] }");
                var talk = new ChatPlayer(parent, new StoryPack(script, pocket.LoadAll<Sprite>(StoryPack.Art)), "en", null, pocket);
                Assert.That(talk.Root.Find("Reveal"), Is.Not.Null, "The game's chat player");
                IEnumerable<Texture> Drawn() => talk.Root.GetComponentsInChildren<UnityEngine.UI.RawImage>().Where(image => image.enabled).Select(image => image.texture);
                // Without a route the talk opens at once.
                for (int i = 0; i < 3; i++) { talk.Tick(.5); yield return null; }
                Assert.That(talk.LineText, Is.EqualTo("One."));
                Assert.That(Drawn(), Has.Member(talk.Pack.Picture("a").texture).And.Member(talk.Pack.Picture("b").texture).And.Member(talk.Pack.Picture("sky").texture),
                    "Its cast on both sides and its bubble");
                talk.Advance();
                Assert.That(talk.LineText, Is.EqualTo("One."), "The face does not go on before the last line");
                talk.Move(1);
                talk.Tick(1);
                yield return null;
                Assert.That(talk.LineText, Is.EqualTo("Two."), "The rim goes on");
                Assert.That(Drawn(), Has.Member(talk.Pack.Picture("c").texture).And.Member(talk.Pack.Picture("b").texture), "A side the line does not name keeps its pose");
                talk.Advance();
                Assert.That(talk.IsDone, Is.True, "The face ends the last line");
                talk.Destroy();
            }
            finally { Object.Destroy(root); }
        }

        // A guest with no site has the game's own series' stories: those it has reached, played
        // from the series' resources. With one series there is nothing to choose: its stories are
        // listed behind the card, and the list has no way to another series.
        [UnityTest, RequiresEnsoBattle]
        public IEnumerator AGuestOfflineHasTheSeriesStoriesAndOneSeriesIsNeverChosen()
        {
            Assert.That(BattleSeriesCatalog.All, Has.Count.EqualTo(1));
            yield return Offline();
            var series = BattleSeriesCatalog.Current;
            var progress = Keep(series);
            var expected = StoryService.List(progress.Progress);
            Assert.That(expected.Stories, Is.Not.Empty, "A fresh player has reached stories");
            yield return OpenStoryScreen();
            var screen = Screen;
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Credits));
            Assert.That(screen.Listing, Is.Null, "Not taken before the card is passed");
            yield return PassCredits(screen);
            Assert.That(screen.Message, Is.Empty);
            Assert.That(screen.Listing.Stories.Select(s => s.Id), Is.EqualTo(expected.Stories.Select(s => s.Id)));
            Assert.That(screen.Listing.Due, Is.EqualTo(expected.Stories.Select(s => s.Id)), "Nothing watched yet: all due");
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            Assert.That(screen.Player.Pack.Script.Id, Is.EqualTo(expected.Stories[0].Id));
            Assert.That(screen.Player.Pack.Script.Pictures().Select(screen.Player.Pack.Picture), Is.All.Not.Null);
            screen.Back();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            yield return null;
            Assert.That(screen.Controls.Select(c => c.Key), Is.EqualTo(expected.Stories.Take(4).Select(s => "story:" + s.Id).Append("battle").Append("back")));
            Assert.That(screen.AllText, Does.Contain(StoryScript.Pick(expected.Stories[0].Title, L10n.Language)));
            Assert.That(screen.AllText, Does.Contain(series.Name(L10n.Language)), "The way to its battles bears its name");
        }

        // A signed-in player's progress on the site comes in before the list is made: what was
        // watched on another device is not due here. What is watched here goes to the site with
        // the rest of the progress on leaving.
        [UnityTest]
        public IEnumerator WhatWasWatchedOnAnotherDeviceIsNotDue()
        {
            yield return SignIn();
            PocketAlone();
            string save = OnlineFixture.BattleSave("don", pocket.Id);
            fixture.BattleSaves[save] = new JObject
            {
                ["revision"] = 3, ["state"] = new JObject
                {
                    ["stage"] = 1, ["bond"] = 1, ["exp"] = 0, ["bestPower"] = 0, ["bossHp"] = 0, ["stones"] = 0, ["moves"] = 1,
                    ["orbs"] = 0, ["orbRewards"] = 0, ["beaten"] = 0, ["skills"] = new JArray(0, BattleMoves.None, BattleMoves.None),
                    ["seenStories"] = new JArray("first", "seen_before"),
                },
            };
            yield return OpenStoryScreen();
            var screen = Screen;
            yield return PassCredits(screen);
            Assert.That(screen.Listing.Due, Is.EqualTo(new[] { "second" }));
            Assert.That(screen.Player.Pack.Script.Id, Is.EqualTo("second"));
            for (int i = 0; i < 8 && screen.Shown == StoryScene.Phase.Playing; i++) screen.Confirm();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            screen.Back();
            yield return Waits.Until(() => fixture.BattleSaves[save]["state"]["seenStories"].Count() == 3, "The site never heard", seconds: 10);
            Assert.That(fixture.BattleSaves[save]["state"]["seenStories"].Select(id => (string)id), Is.EquivalentTo(PocketSeries.Stories));
            Assert.That(fixture.Requests.Where(r => r.Contains("/game/story")), Is.Empty, "No story service on the site is asked");
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

        // With two, the player picks one after the card; only then are its stories listed, and they
        // are its own: each series has its stories, and what was watched in one is its progress
        // alone. The choice is kept for the next time and can be changed from the list.
        [UnityTest, RequiresEnsoBattle]
        public IEnumerator WithTwoSeriesThePlayerChoosesOneAndEachHasItsOwnStories()
        {
            yield return Offline();
            string player = BattleProgress.KeyFor(Side.P1);
            choiceKey = BattleSeriesCatalog.ChoiceKey(player);
            choiceBefore = PlayerPrefs.HasKey(choiceKey) ? PlayerPrefs.GetString(choiceKey) : null;
            PlayerPrefs.DeleteKey(choiceKey);
            var first = BattleSeriesCatalog.Current;
            pocket = new PocketSeries();
            BattleSeriesCatalog.Register(pocket);
            Assert.That(BattleSeriesCatalog.All, Is.EqualTo(new[] { first, pocket }));
            var firstProgress = Keep(first);
            var pocketProgress = Keep(pocket);
            pocketProgress.Set("bond", 3);
            var firstStories = StoryService.List(firstProgress.Progress).Stories.Select(s => s.Id).ToList();
            Assert.That(firstStories, Is.Not.Empty);
            Assert.That(firstStories.Intersect(PocketSeries.Stories), Is.Empty, "Each series has stories of its own");

            yield return OpenStoryScreen();
            var screen = Screen;
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Credits));
            yield return PassCredits(screen);
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Series));
            Assert.That(screen.Listing, Is.Null, "Nothing is listed before a series is chosen");
            yield return null;
            Assert.That(screen.Controls.Select(c => c.Key), Is.EqualTo(new[] { "series:" + first.Id, "series:pocket", "back" }));
            Assert.That(screen.Focused.Key, Is.EqualTo("series:" + first.Id), "None chosen yet: the first");
            Assert.That(screen.AllText, Does.Contain(first.Name(L10n.Language)).And.Contain(pocket.Name(L10n.Language))
                .And.Contain(StoryText.Get("series.heading")));
            TestCapture.Capture("StorySeries.png");

            screen.Move(1);
            Assert.That(screen.Focused.Key, Is.EqualTo("series:pocket"));
            screen.Confirm();
            yield return Waits.Until(() => screen.Shown != StoryScene.Phase.Loading, seconds: 5);
            Assert.That(BattleSeriesCatalog.CurrentFor(player), Is.SameAs(pocket));
            Assert.That(screen.Listing.Stories.Select(s => s.Id), Is.EqualTo(PocketSeries.Stories), "Its own stories, once chosen");
            var progress = BattleProgress.For(Side.P1);
            Assert.That((progress.Series, progress.Bond), Is.EqualTo((pocket, 3)), "Its own progress");
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            Assert.That(screen.Player.Pack.Script.Id, Is.EqualTo("seen_before"));
            for (int i = 0; i < 6 && screen.Player.Pack.Script.Id == "seen_before"; i++) screen.Confirm();
            Assert.That(pocketProgress.Progress.HasSeen("seen_before"), Is.True);
            Assert.That(firstProgress.Progress.HasSeen("seen_before"), Is.False, "Watched in Pocket alone");
            screen.Back();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            yield return null;
            Assert.That(screen.Controls.Select(c => c.Key), Is.EqualTo(PocketSeries.Stories.Select(id => "story:" + id).Concat(new[] { "battle", "series", "back" })));
            Assert.That(screen.AllText, Does.Contain(pocket.Name(L10n.Language)), "The way to the chosen series' battles");

            // From the list, back to the choice, on the series chosen.
            screen.Press("series");
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Series));
            yield return null;
            Assert.That(screen.Focused.Key, Is.EqualTo("series:pocket"));
            screen.Back();
            yield return WaitForScene(SceneSwitcher.EntryScene);

            // The next time the choice opens on it too.
            yield return OpenStoryScreen();
            screen = Screen;
            yield return PassCredits(screen);
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Series));
            yield return null;
            Assert.That(screen.Focused.Key, Is.EqualTo("series:pocket"), "Kept from last time");
            screen.Move(-1);
            screen.Confirm();
            yield return Waits.Until(() => screen.Shown != StoryScene.Phase.Loading, seconds: 5);
            Assert.That(BattleSeriesCatalog.CurrentFor(player), Is.SameAs(first));
            Assert.That(screen.Listing.Stories.Select(s => s.Id), Is.EqualTo(firstStories), "Its own stories, none of Pocket's");
            Assert.That(screen.Player.Pack.Script.Id, Is.EqualTo(firstStories[0]));

            // Back from its battles' song select the series is the one played: no choice again.
            screen.Back();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            TestSongs.Install();
            try
            {
                yield return null;
                screen.Press("battle");
                var switcher = SceneSwitcher.Instance;
                yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgSelectScene && !switcher.IsInputBlocked, seconds: 15);
                switcher.SwitchScene(SceneSwitcher.StoryRoomScene);
                yield return WaitForScene(SceneSwitcher.StoryRoomScene);
                screen = Screen;
                yield return Waits.Until(() => screen.Shown != StoryScene.Phase.Loading, seconds: 5);
                Assert.That(screen.Shown, Is.Not.EqualTo(StoryScene.Phase.Series));
                Assert.That(screen.Listing.Stories.Select(s => s.Id), Is.EqualTo(firstStories));
            }
            finally { TestSongs.Uninstall(); }
        }
    }
}

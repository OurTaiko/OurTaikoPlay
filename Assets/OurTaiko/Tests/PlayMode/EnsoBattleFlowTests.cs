using System.Collections;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Story;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    public sealed class EnsoBattleFlowTests
    {
        [Test]
        public void SupportLevelThinsDenseRunsAndKeepsOriginalLevel()
        {
            const string source = "TITLE:Support\nBPM:120\nCOURSE:Oni\nLEVEL:10\n#START\n1212121212121212,\n#END";
            var original = TjaParser.Parse(source);
            var supported = TjaParser.Parse(source);
            OurTaiko.Battle.RpgSupportChart.Apply(original, 0);
            OurTaiko.Battle.RpgSupportChart.Apply(supported, 10);
            Assert.That(original.Notes.Count, Is.EqualTo(16));
            Assert.That(supported.Notes.Count, Is.LessThan(original.Notes.Count));
            Assert.That(supported.Notes.Take(4).All(note => note.Kind == NoteKind.Don), Is.True);
            Assert.That(supported.Duration, Is.EqualTo(original.Duration));
            Assert.That(supported.NoteLists.SelectMany(list => list).Count(entry => !entry.IsBar && !entry.IsTail),
                Is.EqualTo(supported.Notes.Count));
        }

        [UnityTest, RequiresEnsoBattle]
        public IEnumerator SongSelectLoadsBattleAndFinishesWithItsOwnBoard()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Enso Battle Fixture\nBPM:240\nCOURSE:Easy\nLEVEL:1\n#START\n1134,\n5008,\n#END");
            song.music = null;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            // Every story watched: back from the result, the battles go on with none to play first.
            var kept = new KeptProgress(OurTaiko.Battle.BattleSeriesCatalog.Current, OurTaiko.Battle.BattleProgress.KeyFor(Side.P1));
            kept.WatchAllBut();
            TestSongs.Install();
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.StoryRoomScene);
                var switcher = SceneSwitcher.EnsureInstance();
                yield return null;
                switcher.PickBattleSong();
                yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgSelectScene && !switcher.IsInputBlocked, seconds: 15);
                Assert.That(switcher.SongSelectExit, Is.EqualTo(SceneSwitcher.StoryRoomScene));
                var select = Object.FindAnyObjectByType<SongSelectScene>();
                var selectViewport = PlayfieldMask.FindViewport(select.gameObject.scene);
                Assert.That(selectViewport.Find("RPG Song Wheel"), Is.Not.Null);
                Assert.That(select.wheel.GetComponent<CanvasGroup>().alpha, Is.Zero);
                yield return new WaitForSecondsRealtime(.5f);
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    TestCapture.Capture("RpgCourseSelect.png");
                var manager = select.Manager;
                var category = manager.FocusedItem;
                var folder = manager.Folders[category.Folder];
                string originalTitle = folder.Title;
                folder.Title = "Recently Acclaimed";
                manager.Scroll(1);
                yield return new WaitForSecondsRealtime(.5f);
                var verticalTitle = selectViewport.Find("RPG Song Wheel").GetComponentsInChildren<TMPro.TextMeshProUGUI>()
                    .First(label => label.enabled && label.text.Contains("R\ne\nc\ne\nn\nt\nl\ny"));
                Assert.That(verticalTitle.fontSize, Is.EqualTo(40), "Long names retain the base font size.");
                Assert.That(verticalTitle.rectTransform.localScale.x, Is.EqualTo(1), "Vertical fitting must preserve glyph width.");
                Assert.That(verticalTitle.rectTransform.localScale.y, Is.LessThan(1), "Overflowing names squeeze only vertically.");
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                    TestCapture.Capture("RpgLongCategory.png");
                folder.Title = originalTitle;
                manager.SelectItem(category);
                int animationFrame = 0;
                foreach (float wait in new[] { .08f, .12f, .15f, .2f })
                {
                    yield return new WaitForSecondsRealtime(wait);
                    if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                        TestCapture.Capture("RpgBoxOpen" + animationFrame++ + ".png");
                }
                manager.Confirm();
                Assert.That(manager.OpenFolder, Is.EqualTo(SongSelectManager.LocalKey));
                var firstSong = manager.Items.First(item => item.Song != null);
                if (manager.FocusedItem != firstSong) manager.SelectItem(firstSong);
                Assert.That(manager.FocusedSong, Is.Not.Null);
                yield return new WaitForSecondsRealtime(.5f);
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                    TestCapture.Capture("RpgSongBrowse.png");
                manager.Confirm();
                yield return Waits.Until(() => manager.AcceptsInput()
                    && manager.Phase == SongSelectManager.State.CourseSelect, seconds: 4);
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    TestCapture.Capture("RpgDifficultySelect.png");
                // TEST PULSE has Oni and Ura: the switch on the box's corner turns the Oni tower (issue #179).
                var uraSwitch = selectViewport.Find("RPG Ura Switch/Ura Switch").GetComponent<PointerRelay>();
                Assert.That(manager.HasUraSwitch && uraSwitch.gameObject.activeSelf, Is.True);
                var before = manager.Cursor.Selected;
                uraSwitch.Clicked();
                Assert.That((manager.Cursor.Selected, manager.Cursor.IsUra), Is.EqualTo((Difficulty.Ura, true)));
                yield return new WaitForSecondsRealtime(.2f);
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                    TestCapture.Capture("RpgUraSwitch.png");
                uraSwitch.Clicked();
                Assert.That(manager.Cursor.IsUra, Is.False);
                // Back where the flow below expects the cursor (selecting a course it is on would confirm it).
                for (int guard = 0; guard < 8 && manager.Cursor.Selected != before; guard++) manager.Cursor.Left();
                Assert.That(manager.Cursor.Selected, Is.EqualTo(before));
                manager.SelectCourse(Difficulty.Oni);
                yield return new WaitForSecondsRealtime(.6f);
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                    TestCapture.Capture("RpgSupportLevels.png");
                Assert.That(select.coursePanel.GetComponent<CanvasGroup>().alpha, Is.Zero, "The regular difficulty panel must stay hidden in RPG.");
                // A battle is played for progress: the options grey オート, and the player's own setting does not carry in.
                bool auto = PlayOptions.Shared.auto;
                PlayOptions.Shared.auto = true;
                try
                {
                    manager.SelectCourse(Difficulty.Modifier);
                    yield return null;
                    Assert.That(manager.IsOptionPanelOpen, Is.True);
                    Assert.That(manager.OptionMenu.IsGreyed(OptionRow.Auto), Is.True);
                    Assert.That(manager.AutoPlay, Is.False);
                    yield return new WaitForSecondsRealtime(.5f);
                    if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                        TestCapture.Capture("RpgOptions.png");
                    manager.CloseOptions();
                    yield return Waits.Until(() => !manager.IsOptionPanelOpen, seconds: 3);
                }
                finally { PlayOptions.Shared.auto = auto; }
                manager.SelectCourse(Difficulty.Neiro);
                yield return null;
                Assert.That(selectViewport.Find("RPG Special Moves").gameObject.activeSelf, Is.True);
                yield return new WaitForSecondsRealtime(.4f);
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    TestCapture.Capture("RpgSpecialMoves.png");
                switcher.Play(PlayRequest.EnsoBattle(song, "Easy", true, 0));
                yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgPlayScene && !switcher.IsInputBlocked, seconds: 15);
                var battle = Object.FindAnyObjectByType<PlayScene>();
                yield return Waits.Until(() => { if (battle.IsPaused) battle.TogglePause(); return battle.Battle != null && battle.Battle.Round.Damage > 0; }, seconds: 12);
                Assert.That(battle.IsBattle, Is.True);
                Assert.That(battle.firstLane.soulGauge.gameObject.activeSelf, Is.False);
                var rpgViewport = PlayfieldMask.FindViewport(battle.gameObject.scene);
                Assert.That(rpgViewport.Find("Battle Backdrop").GetComponentInChildren<RawImage>().texture.name, Does.StartWith("stage_"));
                var foreground = battle.resultPanel.GetComponentInParent<Canvas>();
                var hud = foreground.transform.Find("Battle HUD");
                var flights = foreground.transform.Find("RPG Note Flights");
                var lane = battle.firstLane.noteLayer.parent.parent;
                var laneBackground = (RectTransform)lane.Find("LaneBackground");
                Assert.That(foreground.overrideSorting, Is.True);
                Assert.That(foreground.sortingOrder, Is.GreaterThan(laneBackground.GetComponentInParent<Canvas>().sortingOrder));
                Assert.That(foreground.sortingOrder, Is.GreaterThan(battle.firstLane.mojiLayer.GetComponent<SortingGroup>().sortingOrder));
                Assert.That(foreground.sortingOrder, Is.GreaterThan(battle.firstLane.drumrollCounter.GetComponentInParent<Canvas>().sortingOrder));
                Assert.That(foreground.sortingOrder, Is.LessThan(battle.pausePanel.GetComponent<Canvas>().sortingOrder));
                Assert.That(hud.GetSiblingIndex(), Is.LessThan(flights.GetSiblingIndex()));
                Assert.That(flights.GetSiblingIndex(), Is.LessThan(battle.resultPanel.transform.GetSiblingIndex()));
                RawImage Shown(Transform root, string key) => root.GetComponentsInChildren<RawImage>()
                    .FirstOrDefault(image => image.enabled && image.texture != null && image.texture.name.StartsWith(key, System.StringComparison.Ordinal));
                yield return Waits.Until(() => Shown(hud, "hit_") != null && Shown(flights, "notes_atlas") != null,
                    "RPG strike and flight do not replace the regular hit visuals.", seconds: 2);
                var flight = Shown(flights, "notes_atlas").rectTransform;
                Assert.That(laneBackground.rect.Contains(laneBackground.InverseTransformPoint(flight.TransformPoint(flight.rect.center))),
                    Is.True, "Capture the flight while it still overlaps the track.");
                Assert.That(battle.firstLane.hitFace.IsPlaying, Is.False);
                Assert.That(battle.firstLane.hitRing.IsPlaying, Is.False);
                Assert.That(battle.firstLane.noteArcs.ActiveCount, Is.Zero);
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    TestCapture.Capture("RpgHitEffects.png");
                yield return Waits.Until(() => Shown(flights, "firework") != null, "Big-note flight should emit sparks.", seconds: 2);
                yield return Waits.Until(() => Shown(hud, "roll_burst") != null, "Drumroll damage should use its own burst.", seconds: 2);
                yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgResultScene
                    && !switcher.IsInputBlocked, seconds: 25);
                var result = Object.FindAnyObjectByType<RpgResultScene>();
                Assert.That(result.Damage, Is.GreaterThan(0));
                Assert.That(Object.FindAnyObjectByType<ResultScene>(), Is.Null);
                yield return null;
                if (!result.Ready) result.Confirm();
                Assert.That(result.Ready, Is.True);
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    TestCapture.Capture("EnsoBattleResult.png");
                result.Confirm();
                yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgSelectScene && !switcher.IsInputBlocked, seconds: 18);
            }
            finally
            {
                kept.Restore();
                TestSongs.Uninstall();
                Object.Destroy(song.chart);
                Object.Destroy(song);
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

        [UnityTest, RequiresEnsoBattle]
        public IEnumerator ImportedChatRendersItsOwnRouteAndDialogue()
        {
            var series = OurTaiko.Battle.BattleSeriesCatalog.Current;
            var pack = StoryPack.Open(series, "chat_1_1");
            Assert.That(pack.Picture("route_marker"), Is.Not.Null);
            Assert.That(pack.Sound("bgm"), Is.Not.Null);
            pack.Unload();
            // Whatever the tests before left seated or selected does not come along.
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers();
            var kept = StoryRevealFlowTests.OnlyDue("chat_1_1");
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.StoryRoomScene);
                var screen = Object.FindAnyObjectByType<StoryScene>();
                yield return new WaitForSecondsRealtime(1.3f);
                screen.Confirm();
                yield return Waits.Until(() => screen.Player?.LineComplete == true, seconds: 8);
                Assert.That(screen.Player.Pack.Script.Id, Is.EqualTo("chat_1_1"));
                // The talk's own player: the route and the window on one layer, the right-hand cast clipped, Don and the bubble over it.
                Assert.That(screen.Player.Root.Find("Reveal"), Is.Not.Null);
                Assert.That(screen.Player.Root.Find("Cast Clip/Cast"), Is.Not.Null);
                Assert.That(screen.Player.Root.Find("Talk").GetComponentsInChildren<UnityEngine.UI.RawImage>()
                    .Any(image => image.enabled && image.texture != null && image.texture.name == "bubble_don"), Is.True);
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    TestCapture.Capture("EnsoBattleChat.png");
                screen.Back();
                Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            }
            finally { kept.Restore(); }
        }
    }
}

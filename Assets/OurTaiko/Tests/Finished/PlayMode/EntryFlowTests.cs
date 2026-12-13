using System.Collections;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Battle;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class EntryFlowTests
    {
        [UnityTest]
        public IEnumerator CreditJoinModeSelectAndSongSelect()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            Assert.That(entry, Is.Not.Null);
            Assert.That(entry.bgm.IsAudioPlaying(), Is.True);

            // Credit screen: both rows fade in and blink; no timer; no nameplate yet.
            yield return new WaitForSecondsRealtime(0.4f);
            Assert.That(entry.Flow.State, Is.EqualTo(EntryFlow.Phase.SelectSide));
            Assert.That(entry.Credit.Alpha, Is.EqualTo(1).Within(1e-3));
            Assert.That(entry.Board.Root.gameObject.activeSelf, Is.False);
            Assert.That(entry.stage.Find("Timer"), Is.Null, "Entry shows no timer.");
            Assert.That(entry.Nameplate.GetComponent<CanvasGroup>().alpha, Is.Zero);
            Assert.That(entry.Coins.BubbleAlpha, Is.Zero, "No 2P invite while the credit rows are up.");
            Assert.That(entry.stage.Find("CoinOverlay/FreePlay"), Is.Null, "Entry has no credit line.");
            Assert.That(entry.Guide.Image.color.a, Is.EqualTo(1));
            TestCapture.Capture("EntryCredit.png");
            yield return null;

            // 1P joins: the joined row flashes, the nameplate fades in, the rows fade out.
            var sfx = entry.sfx.GetComponent<AudioBus>();
            int effectsBefore = sfx.EffectPlays;
            entry.Don();
            Assert.That(entry.Flow.State, Is.EqualTo(EntryFlow.Phase.SelectMode));
            Assert.That(sfx.EffectPlays - effectsBefore, Is.EqualTo(1), "One hit to join plays one don and no other drum-like effect.");
            Assert.That(entry.voice.clip, Is.SameAs(entry.entryStart));
            yield return WaitUntil(() => entry.Nameplate.GetComponent<CanvasGroup>().alpha >= 1, 3, "The nameplate never faded in.");
            Assert.That(entry.Credit.FlashAlpha + entry.Credit.Alpha, Is.GreaterThan(0));
            Assert.That(entry.Nameplate.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1));
            entry.Don();
            Assert.That(entry.Flow.IsSelected, Is.False, "The board takes no decide before it is up.");
            yield return WaitUntil(() => !entry.Credit.IsVisible, 3);
            Assert.That(entry.Flow.IsModeReady(entry.Now), Is.False, "The rows clear before the board opens.");
            yield return WaitUntil(() => entry.Coins.BubbleAlpha > 0, 2);

            // The board opens on mode_board `in`; select_mode is announced once the join voice ends.
            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 3);
            Assert.That(entry.Board.Root.gameObject.activeSelf, Is.True);
            yield return new WaitForSecondsRealtime(1f);
            Assert.That(entry.Board.Openness, Is.EqualTo(1).Within(1e-3));
            Assert.That(entry.Board.Fade, Is.EqualTo(1).Within(1e-3));
            TestCapture.Capture("EntryModeSelect.png");
            yield return null;

            // A left ka at the top of the list changes nothing; a face hit plays `choose`, fades the
            // board and opens CourseSelect.Enso.
            entry.Ka(-1);
            Assert.That(entry.Flow.SelectedMode, Is.Zero);
            Assert.That(entry.Flow.IsSelected, Is.False);
            entry.Don();
            Assert.That(entry.Flow.IsSelected, Is.True);
            // Seen on whichever frames draw them before the screen has gone, not on one frame at a set time.
            bool flashed = false, faded = false;
            float deadline = Time.realtimeSinceStartup + 20;
            do
            {
                yield return null;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                if (entry == null) continue;
                flashed |= entry.Board.ChooseFlash > 0;
                faded |= entry.Board.Fade < 1;
            }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.SongSelectScene);
            Assert.That(flashed, Is.True, "The chosen board flashes.");
            Assert.That(faded, Is.True, "The board fades out.");
            // Song select follows Entry directly.
            Assert.That(SceneSwitcher.LastScene, Is.EqualTo(SceneSwitcher.EntryScene));
        }

        /// <summary>
        /// Without a battle series (its content not installed) the game has no battle mode: Entry has
        /// no ストーリー board, and the boards after it close up as if it had never been there. Each
        /// board in turn opens at the same place in the centre with the next one in the slot below,
        /// ゲーム設定 is last and opens the settings, and the story room cannot be switched to.
        /// </summary>
        [UnityTest]
        public IEnumerator WithNoBattleSeriesTheStoryBoardIsLeftOut()
        {
            var before = BattleSeriesCatalog.All.ToList();
            foreach (var series in before) BattleSeriesCatalog.Unregister(series);
            try
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
                yield return null;
                var entry = Object.FindAnyObjectByType<EntryScene>();
                Assert.That(entry.Modes.Select(m => m.Title), Is.EqualTo(new[] { "enso", "dan", "practice", "ghost", "multi", "settings" }
                    .Select(m => L10n.Get("Menu", "entry." + m + ".title"))));
                var story = entry.view.boards.Single(board => board.scene == SceneSwitcher.StoryRoomScene);
                Assert.That(entry.Board.Boards.Select(board => board.View), Has.None.SameAs(story));
                var refused = SceneSwitcher.Instance.SwitchSceneAsync(SceneSwitcher.StoryRoomScene);
                Assert.That(refused.IsFaulted, Is.True, "No way into the story room");
                Assert.That(refused.Exception.InnerException, Is.TypeOf<System.InvalidOperationException>());
                Assert.That(SceneSwitcher.Instance.IsSwitching, Is.False);

                yield return WaitUntil(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked, 5, "Entry never took the join.");
                entry.Don();
                yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 3, "Entry's mode list never came up.");
                yield return new WaitForSecondsRealtime(1f);
                // 演奏ゲーム open at the centre, 段位道場 closed one slot below (kanban_3: +50, +305).
                var boards = entry.Board.Boards;
                Assert.That(boards[1].Openness, Is.EqualTo(0).Within(1e-3));
                Assert.That(boards[1].Root.gameObject.activeSelf, Is.True);
                Vector2? openAt = null;
                float? openY = null;
                for (int selected = 0; selected < entry.Modes.Length; selected++)
                {
                    if (selected > 0) entry.Ka(1);
                    if (selected == 1)
                    {
                        // Right ka slides the list up; the 段位道場 board opens after the slide. Every
                        // frame of the slide is looked at, however many the machine draws: the board
                        // starts from its slot below (it does not jump), only comes nearer, and stays
                        // shut until it has arrived.
                        yield return null;
                        float y = boards[1].Position.y;
                        Assert.That(y, Is.EqualTo(305f).Within(0.01f), "The slide starts from the slot below: the board does not jump.");
                        float slideDeadline = Time.realtimeSinceStartup + 5;
                        while (boards[1].Position != Vector2.zero)
                        {
                            Assert.That(boards[1].Position.y, Is.GreaterThan(0).And.LessThanOrEqualTo(y), "Mid-slide.");
                            Assert.That(boards[1].Openness, Is.EqualTo(0).Within(1e-3), "Opens only after the slide.");
                            y = boards[1].Position.y;
                            yield return null;
                            Assert.That(Time.realtimeSinceStartup, Is.LessThan(slideDeadline), "The slide never ended.");
                        }
                        yield return WaitUntil(() => boards[1].Openness >= 0.999f && boards[0].Openness <= 0.001f, 5, "段位道場 never opened, or 演奏ゲーム never shut.");
                        Assert.That(boards[1].Position, Is.EqualTo(Vector2.zero));
                        Assert.That(boards[0].Position, Is.EqualTo(new Vector2(-50, -305)));
                        Assert.That(boards[0].Openness, Is.EqualTo(0).Within(1e-3));
                    }
                    else yield return new WaitForSecondsRealtime(0.7f);
                    Assert.That(entry.Flow.SelectedMode, Is.EqualTo(selected));
                    var open = entry.Board.Boards[selected];
                    Assert.That(open.Openness, Is.EqualTo(1).Within(1e-3), open.Mode.Title);
                    openAt ??= open.Root.anchoredPosition;
                    Assert.That(Vector2.Distance(open.Root.anchoredPosition, openAt.Value), Is.LessThan(0.5f), "Each opens where the first did: " + open.Mode.Title);
                    // As on the arcade, the list never shifts as a group: the open board keeps the
                    // centre slot at either end, and every board stays shown in its slot.
                    Canvas.ForceUpdateCanvases();
                    float stageY = StageY(entry, open.Hit.rectTransform);
                    openY ??= stageY;
                    Assert.That(stageY, Is.EqualTo(openY.Value).Within(.5f), "The open board keeps its place.");
                    Assert.That(stageY, Is.EqualTo(entry.stage.rect.height / 2).Within(60), "The open board sits at the stage's middle.");
                    MenuBoardLayoutTests.AssertTopHit(open.Hit.gameObject, open.Hit.rectTransform);
                    foreach (var board in entry.Board.Boards)
                    {
                        Assert.That(board.Root.gameObject.activeInHierarchy, Is.True);
                        Assert.That(board.Fade, Is.GreaterThan(.99));
                    }
                    if (selected + 1 < entry.Modes.Length)
                        Assert.That(entry.Board.Boards[selected + 1].Position, Is.EqualTo(new Vector2(50, 305)), "The next board one slot below");
                    Assert.That(story.root.gameObject.activeSelf, Is.False, "ストーリー is never shown");
                }
                Assert.That(entry.Modes[entry.Flow.SelectedMode].Scene, Is.EqualTo(SceneSwitcher.SettingScene));
                entry.Ka(1);
                Assert.That(entry.Flow.SelectedMode, Is.EqualTo(entry.Modes.Length - 1), "Nothing past ゲーム設定");
                TestCapture.Capture("EntryWithoutStory.png");

                // The saved ゲーム設定 board's tap picks it in its new place.
                entry.view.boards.Single(board => board.scene == SceneSwitcher.SettingScene).hitRelay.Clicked();
                Assert.That(SettingsOverlay.IsOpen, Is.True);
            }
            finally
            {
                if (SettingsOverlay.IsOpen) SettingsOverlay.Instance.Close();
                foreach (var series in before) BattleSeriesCatalog.Register(series);
            }
        }

        /// <summary>A rect's centre, in design pixels from the stage's top.</summary>
        static float StageY(EntryScene entry, RectTransform rect)
        {
            var point = entry.stage.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
            return entry.stage.rect.yMax - point.y;
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds, string message = "Timed out waiting on Entry.") =>
            Waits.Until(condition, message, seconds);
    }
}

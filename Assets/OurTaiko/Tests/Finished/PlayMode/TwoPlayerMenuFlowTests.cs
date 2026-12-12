using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Issue #5: 2P joins with its own don on Entry or CourseSelect.Enso, shows its nameplate, and picks its
    /// own course and options before both seats play.
    /// </summary>
    public sealed class TwoPlayerMenuFlowTests
    {
        PlayOptions originalFirst, originalSecond;
        /// <summary>Each tear-down's empty scene has a name of its own: the last one may still be loaded.</summary>
        static int tornDown;

        [SetUp]
        public void SetUp()
        {
            originalFirst = PlayOptions.Shared; originalSecond = PlayOptions.Second;
            PlayOptions.Shared = new PlayOptions(); PlayOptions.Second = new PlayOptions();
        }

        /// <summary>
        /// Leaves nothing running under the next test: a test may end on its way into a play, which
        /// would go on loading and playing. A switch under way is let finish first (the song loading
        /// scene starts another one, into the play), so that no scene arrives after the unload.
        /// </summary>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            PlayOptions.Shared = originalFirst; PlayOptions.Second = originalSecond;
            var switcher = SceneSwitcher.Instance;
            if (switcher != null)
            {
                yield return Waits.Until(() => switcher == null
                    || !switcher.IsSwitching && SceneManager.GetActiveScene().name != SceneSwitcher.SongLoadingScene,
                    "The scene switch the test left under way did not end.");
                if (switcher != null)
                {
                    switcher.SetSeats(Side.P1);
                    Object.Destroy(switcher.gameObject);
                }
            }
            yield return TestScenes.Alone("TwoPlayerMenuTearDown" + tornDown++);
        }

        [UnityTest]
        public IEnumerator SecondPlayerJoinsOnEntry()
        {
            TestData.RequireBakedNameplates();
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            Assert.That(SceneSwitcher.Instance.Seated.Count, Is.EqualTo(1));
            Assert.That(entry.view.nameplateGroup2P.alpha, Is.Zero);

            // The credit screen takes no join in its first 120 ms. 2P's don joins 2P alone; 1P's
            // don then joins 1P beside it.
            yield return WaitUntil(() => entry.Flow.CanJoin(entry.Now), 2);
            entry.Join2P();
            Assert.That(entry.Lone2P, Is.True);
            Assert.That(entry.Joined2P, Is.True);
            Assert.That(entry.voice.clip, Is.SameAs(entry.entryStart2P));
            yield return Waits.Until(() => entry.view.nameplateGroup2P.alpha >= 1, "2P's plate did not fade in on Entry.");
            Assert.That(entry.view.nameplateGroup2P.alpha, Is.EqualTo(1));
            Assert.That(entry.view.nameplate2P.Info.name, Is.EqualTo("2P"));
            Assert.That(System.Array.Exists(entry.view.nameplate2P.GetComponentsInChildren<OurTaiko.Chara.OtanimView>(), v => v.clip == "2p"));

            entry.Don();
            Assert.That(entry.TwoJoined, Is.True);
            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 4);
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(entry.Coins.BubbleAlpha, Is.Zero, "No 2P invite once 2P is in.");
            TestCapture.Capture("EntryTwoPlayers.png");
            entry.Don();
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.SongSelectScene);
            Assert.That(SceneSwitcher.Instance.Seated.Count, Is.EqualTo(2));
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.view.nameplateGroup2P.alpha, Is.EqualTo(1), "2P's plate is up when it joined on Entry.");
        }

        [UnityTest]
        public IEnumerator PracticeStaysClosedToTwoPlayersLikeDan()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            // The side screen takes no don in its first 120 ms.
            yield return WaitUntil(() => entry.Flow.CanJoin(entry.Now), 2);
            entry.Join2P();
            entry.Don();
            Assert.That(entry.TwoJoined, Is.True);
            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 4);
            yield return null;
            int practice = System.Array.FindIndex(entry.view.boards, b => b.practice);
            Assert.That(entry.IsSinglePlayerOnly(practice), Is.True);
            Assert.That(entry.view.boards[practice].title.color.r, Is.LessThan(0.5f), "練習モード is greyed once 2P is in, like 段位道場.");
            Assert.That(entry.view.boards[0].title.color.r, Is.EqualTo(1), "演奏ゲーム stays open to two players.");
            int ghost = System.Array.FindIndex(entry.Modes, m => m.Scene == SceneSwitcher.GhostSelectScene);
            Assert.That(entry.IsSinglePlayerOnly(ghost), Is.True);
            Assert.That(entry.view.boards[ghost].title.color.r, Is.LessThan(0.5f), "ゴーストバトル is one player against a recording.");
            int dan = System.Array.FindIndex(entry.Modes, m => m.Scene == SceneSwitcher.DanSelectScene);
            Assert.That(entry.IsSinglePlayerOnly(dan), Is.True);
            Assert.That(entry.view.boards[dan].title.color.r, Is.LessThan(0.5f), "段位道場 is greyed once 2P is in.");
            for (int i = 0; i < entry.view.boards.Length && entry.Flow.SelectedMode != practice; i++) entry.Ka(1);
            Assert.That(entry.Flow.SelectedMode, Is.EqualTo(practice));
            entry.Don();
            yield return null;
            Assert.That(entry.Flow.IsSelected, Is.False, "A greyed board cannot be picked.");
            Assert.That(entry.HasLeft, Is.False);
            Assert.That(SceneSwitcher.Instance.PracticeMode, Is.False);
        }

        [UnityTest]
        public IEnumerator SecondPlayerJoinsOnSongSelectAndPicksItsOwnCourse()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            var switcher = SceneSwitcher.Instance;
            switcher.LastDifficulty[0] = switcher.LastDifficulty[1] = -1;
            switcher.SwitchScene(SceneSwitcher.SongSelectScene);
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (switcher.IsInputBlocked || SceneManager.GetActiveScene().name != SceneSwitcher.SongSelectScene);
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            var manager = select.Manager;
            Assert.That(SceneSwitcher.Instance.Seated.Count, Is.EqualTo(1));
            Assert.That(select.view.nameplateGroup2P.alpha, Is.Zero);

            manager.JoinSecond();
            Assert.That(SceneSwitcher.Instance.Seated.Count, Is.EqualTo(2));
            Assert.That(select.voice.clip, Is.SameAs(select.secondJoined));
            yield return Waits.Until(() => select.view.nameplateGroup2P.alpha >= 1, "2P's plate did not fade in on the song select.");
            Assert.That(select.view.nameplateGroup2P.alpha, Is.EqualTo(1));

            manager.OpenFolderAt(0); manager.Navigate(3);
            Assert.That(manager.FocusedSong.name, Is.EqualTo(TestSongs.TestPulse));
            manager.Confirm(1);
            Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.CourseSelect), "2P's don picks the song too.");
            Assert.That(manager.CursorOf(1), Is.Not.Null);
            yield return WaitUntil(() => select.CourseFade >= 1, 3);

            // 1P walks to Easy, 2P to Hard; each moves only its own cursor.
            manager.Right(); manager.Right();
            Assert.That(manager.Cursor.Selected, Is.EqualTo(Difficulty.Easy));
            Assert.That(manager.CursorOf(1).Selected, Is.EqualTo(Difficulty.Back));
            for (int i = 0; i < 4; i++) manager.Right(1);
            Assert.That(manager.CursorOf(1).Selected, Is.EqualTo(Difficulty.Hard));
            Assert.That(manager.Cursor.Selected, Is.EqualTo(Difficulty.Easy));

            // 2P opens its own options on the right; オート is 2P's alone.
            for (int i = 0; i < 3; i++) manager.Left(1);
            Assert.That(manager.CursorOf(1).Selected, Is.EqualTo(Difficulty.Modifier));
            yield return null;
            // On a button 2P shows the small button glow, as 1P does, not the course frame.
            Assert.That(select.view.glow2P.enabled && !select.view.frame2P.enabled, Is.True,
                $"glow2P {select.view.glow2P.enabled} active {select.view.glow2P.gameObject.activeInHierarchy} frame2P {select.view.frame2P.enabled} glow {select.view.glow.enabled}");
            Assert.That(Centre(select.view.glow2P).x, Is.EqualTo(Centre(select.view.option).x).Within(0.01f), "The glow sits on オプション.");
            TestCapture.Capture("SongSelectTwoPlayerButtonGlow.png");
            manager.Confirm(1);
            Assert.That(manager.IsOptionPanelOpenFor(1) && !manager.IsOptionPanelOpen, Is.True);
            Assert.That(select.voice.clip, Is.SameAs(select.voiceOptions2P));
            manager.Right(1);
            Assert.That(PlayOptions.Second.auto && !PlayOptions.Shared.auto, Is.True);
            yield return new WaitForSecondsRealtime(0.4f);
            TestCapture.Capture("SongSelectTwoPlayerOptions.png");
            for (int i = 0; i < OptionMenu.Rows.Length; i++) manager.Confirm(1);
            yield return WaitUntil(() => !manager.IsOptionPanelOpenFor(1), 2);
            for (int i = 0; i < 3; i++) manager.Right(1);
            Assert.That(manager.CursorOf(1).Selected, Is.EqualTo(Difficulty.Hard));
            yield return null;
            TestCapture.Capture("SongSelectTwoPlayerCourses.png");

            // 1P decides first and waits; the song starts once 2P has decided too.
            manager.Confirm();
            Assert.That(manager.IsReady(0) && !manager.IsReady(1), Is.True);
            Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.CourseSelect));
            manager.Right();
            Assert.That(manager.Cursor.Selected, Is.EqualTo(Difficulty.Easy), "A decided seat no longer moves.");
            manager.Confirm(1);
            Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.Decided));
            deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (switcher.Request?.Song == null || SceneManager.GetActiveScene().name == SceneSwitcher.SongSelectScene);
            Assert.That(SongInfo.DifficultyOf(switcher.Request.Seats[0].Course), Is.EqualTo(Difficulty.Easy));
            Assert.That(SongInfo.DifficultyOf(switcher.Request.Seats[1].Course), Is.EqualTo(Difficulty.Hard));
            Assert.That(switcher.Request.Seats[1].AutoPlay, Is.True);
            Assert.That(switcher.Request.Seats[0].AutoPlay, Is.False);
            Assert.That(switcher.SelectedPlayScene, Is.EqualTo(SceneSwitcher.DoublePlayScene));
        }

        static Vector3 Centre(UnityEngine.UI.Graphic graphic)
        {
            var corners = new Vector3[4];
            graphic.rectTransform.GetWorldCorners(corners);
            return (corners[0] + corners[2]) / 2;
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds) =>
            Waits.Until(condition, "Timed out waiting for the screen to take the next press.", seconds);
    }
}

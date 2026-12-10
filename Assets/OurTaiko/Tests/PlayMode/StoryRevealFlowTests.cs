using System.Collections;
using NUnit.Framework;
using OurTaiko.Battle;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The game's own series' stories, played from its resources by its own players: a stage's and a
    /// boss's reveal to the point where the drum's face ends them, and the talks and explanations
    /// the rim walks through. Each is the one story due for a guest who has reached them all and
    /// watched every other.
    /// </summary>
    [RequiresEnsoBattle]
    public sealed class StoryRevealFlowTests
    {
        KeptProgress kept;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            kept?.Restore();
            kept = null;
            StoryScene.TouchOverride = null;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
        }

        /// <summary>The story screen, playing `id`.</summary>
        IEnumerator Open(string id)
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers();
            kept = OnlyDue(id);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.StoryRoomScene);
            var screen = Object.FindAnyObjectByType<StoryScene>();
            yield return new WaitForSecondsRealtime(1.3f);
            screen.Confirm();
            yield return Waits.Until(() => screen.Player != null, seconds: 8);
            Assert.That(screen.Player.Pack.Script.Id, Is.EqualTo(id));
        }

        /// <summary>
        /// A guest's progress in the series at its end (the EX stage cleared: every story is open),
        /// with every story but `id` watched.
        /// </summary>
        static KeptProgress OnlyDue(string id)
        {
            var kept = new KeptProgress(BattleSeriesCatalog.Current, BattleProgress.KeyFor(Side.P1));
            kept.Set("stage", 11); kept.Set("bond", 65); kept.Set("beaten", 1 << 11); kept.Set("orbRewards", 2);
            kept.WatchAllBut(id);
            return kept;
        }

        static readonly string[] Reveals = { "stage_3", "boss_2", "reward_6" };

        [UnityTest]
        public IEnumerator ARevealPlaysThroughAndEndsOnTheFace([ValueSource(nameof(Reveals))] string id)
        {
            yield return Open(id);
            var screen = Object.FindAnyObjectByType<StoryScene>();
            Assert.That(screen.Player.Pack.Script.Scene, Is.Not.Null, "The reveal carries its scene");
            Assert.That(screen.Player.Root.Find("Reveal"), Is.Not.Null, "Its own player, not pages of layers");
            Assert.That(screen.Player.LineComplete, Is.False);
            bool graphics = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            // The headline over the speed lines, the entrance, and the settled title.
            yield return new WaitForSecondsRealtime(1f);
            if (graphics) TestCapture.Capture("StoryReveal_" + id + "_1.png");
            yield return new WaitForSecondsRealtime(1.6f);
            if (graphics) TestCapture.Capture("StoryReveal_" + id + "_2.png");
            yield return Waits.Until(() => screen.Player.LineComplete, "The reveal never settles", seconds: 6);
            yield return new WaitForSecondsRealtime(.8f);
            if (graphics) TestCapture.Capture("StoryReveal_" + id + "_3.png");
            screen.Confirm();
            yield return Waits.Until(() => screen.Shown == StoryScene.Phase.List, seconds: 5);
            Assert.That(kept.Progress.HasSeen(id), Is.True);
        }

        /// <summary>Stories the rim walks through (lines or pages) before the face ends them.</summary>
        static readonly string[] Walked = { "chat_1_1", "prologue" };

        [UnityTest]
        public IEnumerator ATalkOrAnExplanationIsWalkedThroughWithTheRimAndEndedWithTheFace([ValueSource(nameof(Walked))] string id)
        {
            yield return Open(id);
            var screen = Object.FindAnyObjectByType<StoryScene>();
            Assert.That(screen.Player.Root.Find("Reveal"), Is.Not.Null, "Its own player, not pages of layers");
            bool graphics = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            string kind = screen.Player.Pack.Script.Kind;
            string before = null;
            int steps = 0;
            // The rim goes on wherever it does anything; the face ends the story where it may. A story
            // that opens on its own (the prologue's telling) is given time to.
            for (float waited = 0; screen.Shown == StoryScene.Phase.Playing && waited < 90; waited += .7f)
            {
                yield return new WaitForSecondsRealtime(.7f);
                if (screen.Shown != StoryScene.Phase.Playing) break;
                string text = screen.Player.LineText;
                // An explanation's words do not change from page to page: every step is a picture.
                if (graphics && steps < 7 && (text != before || kind == "intro")) TestCapture.Capture("Story_" + id + "_" + ++steps + ".png");
                before = text;
                screen.Move(1);
                if (screen.Shown == StoryScene.Phase.Playing) screen.Confirm();
            }
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List), "The story never ends");
        }

        /// <summary>A touch screen without a keyboard has no rim: a tap is the one way on.</summary>
        static readonly string[] Tapped = { "chat_1_1" };

        [UnityTest]
        public IEnumerator ByTouchATapGoesOnToTheEndOfAnyStory([ValueSource(nameof(Tapped))] string id)
        {
            StoryScene.TouchOverride = true;
            yield return Open(id);
            var screen = Object.FindAnyObjectByType<StoryScene>();
            Assert.That(OurTaiko.Story.StoryReveal.DrumHints, Is.False, "The scenes' drum hints give way to the screen's own");
            var skip = screen.Player.Root.parent.Find("Skip");
            Assert.That(skip.gameObject.activeInHierarchy, Is.True);
            Assert.That(skip.GetSiblingIndex(), Is.GreaterThan(screen.Player.Root.GetSiblingIndex()), "Over the story");
            bool graphics = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            bool captured = false;
            for (float waited = 0; screen.Shown == StoryScene.Phase.Playing && waited < 90; waited += .7f)
            {
                yield return new WaitForSecondsRealtime(.7f);
                if (screen.Shown != StoryScene.Phase.Playing) break;
                if (graphics && !captured && waited > 6) { captured = true; TestCapture.Capture("StoryTouch_" + id + ".png"); }
                screen.TapStory(.5f);
            }
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List), "Taps alone never end the story");
            Assert.That(kept.Progress.HasSeen(id), Is.True);
        }

        [UnityTest]
        public IEnumerator ByTouchPagesTurnBackAndSkipLeavesTheStoryUnwatched()
        {
            StoryScene.TouchOverride = true;
            yield return Open("stones");
            var screen = Object.FindAnyObjectByType<StoryScene>();
            Assert.That(screen.Player.Paged, Is.True);
            // Past the opening, onto the second page.
            yield return Waits.Until(() => { screen.TapStory(.5f); return screen.Player.HasPrevious; }, "The pages never turn", seconds: 30);
            // A swipe to the right, or a tap on the left edge, turns back to the first.
            yield return Waits.Until(() => { screen.Swipe(-1); return !screen.Player.HasPrevious; }, "No way back a page", seconds: 10);
            yield return Waits.Until(() => { screen.Swipe(1); return screen.Player.HasPrevious; }, "A swipe does not turn the page", seconds: 10);
            yield return Waits.Until(() => { screen.TapStory(.1f); return !screen.Player.HasPrevious; }, "The left edge does not turn back", seconds: 10);
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.Playing));
            // The Skip button is Back: the story stays due.
            var skip = screen.Player.Root.parent.Find("Skip").GetComponent<PointerRelay>();
            skip.Clicked();
            Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List));
            Assert.That(kept.Progress.HasSeen("stones"), Is.False);
        }
    }
}

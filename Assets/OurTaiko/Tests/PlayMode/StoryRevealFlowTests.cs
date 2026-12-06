using System.Collections;
using NUnit.Framework;
using OurTaiko.Battle;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    // The game's own series' stories, played from its resources by its own players: a stage's and a
    // boss's reveal to the point where the drum's face ends them, and the talks and explanations
    // the rim walks through. Each is the one story due for a guest who has reached them all and
    // watched every other.
    [RequiresEnsoBattle]
    public sealed class StoryRevealFlowTests
    {
        KeptProgress kept;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            kept?.Restore();
            kept = null;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
        }

        // The story screen, playing `id`.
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

        // A guest's progress in the series at its end (the EX stage cleared: every story is open),
        // with every story but `id` watched.
        internal static KeptProgress OnlyDue(string id)
        {
            var kept = new KeptProgress(BattleSeriesCatalog.Current, BattleProgress.KeyFor(Side.P1));
            kept.Set("stage", 11); kept.Set("bond", 65); kept.Set("beaten", 1 << 11); kept.Set("orbRewards", 2);
            kept.WatchAllBut(id);
            return kept;
        }

        static readonly string[] Reveals = { "stage_3", "stage_9", "boss_2", "boss_4", "boss_10", "boss_11", "reward_6", "bond_max" };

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

        // Stories the rim walks through (lines or pages) before the face ends them.
        static readonly string[] Walked = { "chat_1_1", "chat_5_1a", "epilogue", "prologue", "stones", "event" };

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
    }
}

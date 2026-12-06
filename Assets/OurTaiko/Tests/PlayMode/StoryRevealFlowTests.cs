using System.Collections;
using System.IO;
using NUnit.Framework;
using OurTaiko.Story;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    // A stage's and a boss's reveal play from their built bundles with their own players, to the point
    // where the drum's face ends them.
    public sealed class StoryRevealFlowTests
    {
        static readonly string[] Reveals = { "stage_3", "stage_9", "boss_2", "boss_4", "boss_10", "boss_11", "reward_6", "bond_max" };

        [UnityTest]
        public IEnumerator ARevealPlaysThroughAndEndsOnTheFace([ValueSource(nameof(Reveals))] string id)
        {
            string bundlePath = "Build/StoryBundles/enso_battle/osx/story_" + id;
            if (!File.Exists(bundlePath)) Assert.Ignore("Build the macOS story bundles first.");
            var bundle = AssetBundle.LoadFromFile(bundlePath);
            Assert.That(bundle, Is.Not.Null);
            var task = StoryService.FromBundleAsync(bundle);
            yield return Waits.Until(() => task.IsCompleted, seconds: 15);
            Assert.That(task.IsCompletedSuccessfully, Is.True, task.Exception?.ToString());
            var pack = task.Result;
            Assert.That(pack.Script.Scene, Is.Not.Null, "The reveal carries its scene");
            StoryService.List = _ => System.Threading.Tasks.Task.FromResult(new StoryListing
            {
                Stories = { new StoryEntry { Id = id, BundleUrl = "fixture" } }, Due = { id },
            });
            StoryService.Load = (_, _) => System.Threading.Tasks.Task.FromResult(pack);
            StoryService.MarkSeen = (_, _) => System.Threading.Tasks.Task.CompletedTask;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.StoryRoomScene);
                var screen = Object.FindAnyObjectByType<StoryScene>();
                yield return new WaitForSecondsRealtime(1.3f);
                screen.Confirm();
                yield return Waits.Until(() => screen.Player != null, seconds: 8);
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
            }
            finally
            {
                StoryService.Reset();
                pack.Unload();
            }
        }

        // Stories the rim walks through (lines or pages) before the face ends them.
        static readonly string[] Walked = { "chat_1_1", "chat_5_1a", "epilogue", "prologue", "stones", "event" };

        [UnityTest]
        public IEnumerator ATalkOrAnExplanationIsWalkedThroughWithTheRimAndEndedWithTheFace([ValueSource(nameof(Walked))] string id)
        {
            string bundlePath = "Build/StoryBundles/enso_battle/osx/story_" + id;
            if (!File.Exists(bundlePath)) Assert.Ignore("Build the macOS story bundles first.");
            var bundle = AssetBundle.LoadFromFile(bundlePath);
            var task = StoryService.FromBundleAsync(bundle);
            yield return Waits.Until(() => task.IsCompleted, seconds: 15);
            Assert.That(task.IsCompletedSuccessfully, Is.True, task.Exception?.ToString());
            var pack = task.Result;
            StoryService.List = _ => System.Threading.Tasks.Task.FromResult(new StoryListing
            {
                Stories = { new StoryEntry { Id = id, BundleUrl = "fixture" } }, Due = { id },
            });
            StoryService.Load = (_, _) => System.Threading.Tasks.Task.FromResult(pack);
            StoryService.MarkSeen = (_, _) => System.Threading.Tasks.Task.CompletedTask;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.StoryRoomScene);
                var screen = Object.FindAnyObjectByType<StoryScene>();
                yield return new WaitForSecondsRealtime(1.3f);
                screen.Confirm();
                yield return Waits.Until(() => screen.Player != null, seconds: 8);
                Assert.That(screen.Player.Root.Find("Reveal"), Is.Not.Null, "Its own player, not pages of layers");
                bool graphics = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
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
                    if (graphics && steps < 7 && (text != before || pack.Script.Kind == "intro")) TestCapture.Capture("Story_" + id + "_" + ++steps + ".png");
                    before = text;
                    screen.Move(1);
                    if (screen.Shown == StoryScene.Phase.Playing) screen.Confirm();
                }
                Assert.That(screen.Shown, Is.EqualTo(StoryScene.Phase.List), "The story never ends");
            }
            finally
            {
                StoryService.Reset();
                pack.Unload();
            }
        }
    }
}

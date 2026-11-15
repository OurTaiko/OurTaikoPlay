using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Multi;
using OurTaiko.Online;
using OurTaiko.Story;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    // ストーリー against an OurTaikoNet running on this machine: the one test in which the game's
    // own requests reach the real routes and a story's bundle is downloaded as a player's is
    // (UnityWebRequestAssetBundle, Unity's bundle cache). It is skipped unless the environment
    // names the server and a game session:
    //
    //   OURTAIKO_STORY_URL    e.g. http://127.0.0.1:8090 (OurTaikoNet's README, "Local development")
    //   OURTAIKO_STORY_TOKEN  the development game session: SHA-256 hex of "ourtaiko-dev-game:" + DEV_USER_ID
    //
    // The server must carry a bundle of the prologue for this platform, and the player must
    // not have watched it yet (a fresh database).
    public sealed class StoryLiveServerTests
    {
        [UnityTest]
        public IEnumerator ThePrologueFromALocalServer()
        {
            string url = Environment.GetEnvironmentVariable("OURTAIKO_STORY_URL");
            string token = Environment.GetEnvironmentVariable("OURTAIKO_STORY_TOKEN");
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token)) Assert.Ignore("No local server is named (OURTAIKO_STORY_URL, OURTAIKO_STORY_TOKEN).");
            if (SceneSwitcher.Instance != null) UnityEngine.Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers();
            OnlineManager.Instance.UseUnsavedSite(TestData.OnlineCache, url.Trim(),
                ("Fanmade", "https://fanmade.example", "fanmade"), ("Database", "https://database.example", "official"));
            // The site's song lists, as at startup: the game knows a site once it has loaded from it.
            yield return TestData.Connect();
            StoryService.Reset();
            MultiSession.GameSession = (renew, _) => Task.FromResult(token.Trim());
            // Not from an earlier run's cache: the download is what is tested.
            Caching.ClearCache();
            StoryPack pack = null;
            try
            {
                var list = StoryService.ListRemoteAsync(CancellationToken.None);
                yield return Waits.Until(() => list.IsCompleted, seconds: 30);
                Assert.That(list.IsCompletedSuccessfully, Is.True, list.Exception?.GetBaseException().ToString());
                var story = list.Result.Stories.FirstOrDefault(s => s.Id == "prologue");
                Assert.That(story, Is.Not.Null, "The server lists the prologue.");
                Assert.That(story.HasBundle, Is.True, "The server carries its bundle for " + StoryService.Platform + ".");
                Assert.That(story.BundleUrl, Does.StartWith(url.Trim() + "/api/v1/game/story/bundles/prologue/" + StoryService.Platform + "/"));
                Assert.That(story.Seen, Is.False, "Use a database in which the player has watched nothing.");
                Assert.That(list.Result.Due, Does.Contain("prologue"));

                var load = StoryService.Load(story, CancellationToken.None);
                yield return Waits.Until(() => load.IsCompleted, seconds: 60);
                Assert.That(load.IsCompletedSuccessfully, Is.True, load.Exception?.GetBaseException().ToString());
                pack = load.Result;
                Assert.That(pack.Script.Id, Is.EqualTo("prologue"));
                foreach (string picture in pack.Script.Pictures()) Assert.That(pack.Picture(picture), Is.Not.Null, picture);
                Assert.That(Caching.IsVersionCached(story.BundleUrl, Hash128.Parse(story.BundleHash)), Is.True, "Kept for the next time.");

                var mark = StoryService.MarkSeen(new[] { "prologue" }, CancellationToken.None);
                yield return Waits.Until(() => mark.IsCompleted, seconds: 30);
                Assert.That(mark.IsCompletedSuccessfully, Is.True, mark.Exception?.GetBaseException().ToString());
                var again = StoryService.ListRemoteAsync(CancellationToken.None);
                yield return Waits.Until(() => again.IsCompleted, seconds: 30);
                Assert.That(again.Result.Stories.First(s => s.Id == "prologue").Seen, Is.True);
                Assert.That(again.Result.Due, Does.Not.Contain("prologue"));
            }
            finally
            {
                pack?.Unload();
                MultiSession.GameSession = MultiSession.SiteSessionAsync;
                StoryService.Reset();
                TestData.UseServers();
            }
        }
    }
}

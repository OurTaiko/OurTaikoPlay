using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OurTaiko.Multi;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.Networking;

namespace OurTaiko.Story
{
    public sealed class StoryEntry
    {
        public string Id = "";
        public Dictionary<string, string> Title = new Dictionary<string, string>();
        public bool Seen;
        // Empty when the site has no bundle of the story for this platform.
        public string BundleUrl = "", BundleHash = "";
        public long BundleSize;
        internal string LocalBundle = "";
        public bool HasBundle => LocalBundle.Length > 0 || BundleUrl.Length > 0;
    }

    public sealed class StoryListing
    {
        public List<StoryEntry> Stories = new List<StoryEntry>();
        // The stories to play now, in order.
        public List<string> Due = new List<string>();
    }

    public sealed class StoryException : Exception
    {
        public readonly string Code;
        public StoryException(string code, Exception inner = null) : base(code, inner) { Code = code; }
    }

    // The story mode's dealings with the site (OurTaikoNet, internal/story): which stories there
    // are and which are due, that one was watched, and a story's bundle. The three are fields so
    // a test can stand in for the site.
    public static class StoryService
    {
        public static Func<CancellationToken, Task<StoryListing>> List = ListAvailableAsync;
        public static Func<IReadOnlyList<string>, CancellationToken, Task> MarkSeen = MarkSeenOnSiteAsync;
        public static Func<StoryEntry, CancellationToken, Task<StoryPack>> Load = LoadBundleAsync;

        public static void Reset()
        {
            List = ListAvailableAsync; MarkSeen = MarkSeenOnSiteAsync; Load = LoadBundleAsync;
        }

        // The platform as the site names its bundles; empty for one no bundles are built for.
        public static string Platform => Application.platform switch
        {
            RuntimePlatform.OSXEditor or RuntimePlatform.OSXPlayer => "osx",
            RuntimePlatform.WindowsEditor or RuntimePlatform.WindowsPlayer => "windows",
            RuntimePlatform.Android => "android",
            RuntimePlatform.IPhonePlayer => "ios",
            _ => "",
        };

        static OnlineEndpoint Site()
        {
            var client = OnlineManager.Instance != null ? OnlineManager.Instance.Client : null;
            return client?.Endpoints.FirstOrDefault(e => e.Config.site.Length > 0) ?? throw new StoryException("UNAVAILABLE");
        }

        // A request as the leading player; a session the site no longer takes is renewed once.
        static async Task<string> AskAsync(string path, string body, CancellationToken cancel)
        {
            for (int attempt = 0; ; attempt++)
            {
                // Asked for first: a game that is not signed in is told so, whatever else is missing.
                string session;
                try { session = await MultiSession.GameSession(attempt > 0, cancel); }
                catch (MultiException error) { throw new StoryException(error.Code == "SIGN_IN_REQUIRED" ? "SIGN_IN_REQUIRED" : "AUTH_REQUIRED", error); }
                try { return await Site().SiteRequestAsync(path, cancel, session, body); }
                catch (HttpStatusException error) when (error.Status == 401 && attempt == 0) { }
                catch (OperationCanceledException) { throw; }
                catch (OnlineException error) { throw new StoryException(error.Message, error); }
            }
        }

        static async Task<StoryListing> ListAvailableAsync(CancellationToken cancel)
        {
            // A signed-in player's progress on another device comes first: it decides what is due.
            var lead = SceneSwitcher.EnsureInstance().Lead;
            await OurTaiko.Online.BattleSaves.Sync(lead, OurTaiko.Battle.BattleProgress.For(lead).Series, cancel);
            var local = LocalStoryPacks.Find(Platform);
            if (local.Stories.Count > 0) return local;
            // The site's list does not name a series yet: what the series being played does not
            // open is dropped from it (ApplyProgress).
            var remote = await ListRemoteAsync(cancel);
            LocalStoryPacks.ApplyProgress(remote);
            return remote;
        }

        public static async Task<StoryListing> ListRemoteAsync(CancellationToken cancel)
        {
            if (Platform.Length == 0) throw new StoryException("PLATFORM_UNSUPPORTED");
            string answer = await AskAsync("/api/v1/game/story?platform=" + Platform, "", cancel);
            return ParseListing(answer, Site().Config.site);
        }

        // The site's answer to GET /api/v1/game/story; bundle addresses are paths on `origin`.
        public static StoryListing ParseListing(string json, string origin)
        {
            var root = JObject.Parse(json);
            var listing = new StoryListing();
            foreach (var item in root["stories"] as JArray ?? new JArray())
            {
                var entry = new StoryEntry { Id = (string)item["id"] ?? "", Seen = (bool?)item["seen"] ?? false };
                if (item["title"] is JObject title)
                    foreach (var pair in title) entry.Title[pair.Key] = (string)pair.Value ?? "";
                if (item["bundle"] is JObject bundle)
                {
                    string path = (string)bundle["url"] ?? "";
                    entry.BundleUrl = path.Length > 0 ? origin + path : "";
                    entry.BundleHash = (string)bundle["hash"] ?? "";
                    entry.BundleSize = (long?)bundle["size"] ?? 0;
                }
                if (entry.Id.Length > 0) listing.Stories.Add(entry);
            }
            foreach (var id in root["due"] as JArray ?? new JArray()) listing.Due.Add((string)id);
            return listing;
        }

        static Task MarkSeenOnSiteAsync(IReadOnlyList<string> ids, CancellationToken cancel)
            => AskAsync("/api/v1/game/story/seen", new JObject { ["ids"] = new JArray(ids.ToArray()) }.ToString(Newtonsoft.Json.Formatting.None), cancel);

        // Downloads the bundle, or takes it from Unity's bundle cache: the address and hash change
        // with the content, so a story is downloaded once per version.
        static async Task<StoryPack> LoadBundleAsync(StoryEntry entry, CancellationToken cancel)
        {
            if (entry.LocalBundle.Length > 0) return await LocalStoryPacks.Load(entry, cancel);
            if (!entry.HasBundle) throw new StoryException("BUNDLE_MISSING");
            using var request = UnityWebRequestAssetBundle.GetAssetBundle(entry.BundleUrl, Hash128.Parse(entry.BundleHash), 0);
            request.timeout = 120;
            using (cancel.Register(request.Abort)) await request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                cancel.ThrowIfCancellationRequested();
                throw new StoryException("DOWNLOAD_FAILED");
            }
            var bundle = DownloadHandlerAssetBundle.GetContent(request);
            if (bundle == null) throw new StoryException("BUNDLE_INVALID");
            try
            {
                cancel.ThrowIfCancellationRequested();
                var pack = await FromBundleAsync(bundle);
                cancel.ThrowIfCancellationRequested();
                if (!string.Equals(pack.Script.Id, entry.Id, StringComparison.Ordinal)) throw new StoryException("BUNDLE_INVALID");
                return pack;
            }
            catch { bundle.Unload(true); throw; }
        }

        public static string BundleName(string id) => "story_" + id;

        public static async Task<StoryPack> FromBundleAsync(AssetBundle bundle)
        {
            var text = bundle.LoadAssetAsync<TextAsset>(StoryPack.ScriptAsset);
            await text;
            if (!(text.asset is TextAsset script)) throw new StoryException("BUNDLE_INVALID");
            StoryScript parsed;
            try { parsed = StoryScript.Parse(script.text); }
            catch (FormatException error) { throw new StoryException("BUNDLE_INVALID", error); }
            var sprites = bundle.LoadAllAssetsAsync<Sprite>();
            await sprites;
            var sounds = bundle.LoadAllAssetsAsync<TextAsset>();
            await sounds;
            return new StoryPack(parsed, sprites.allAssets.OfType<Sprite>(), bundle, sounds.allAssets.OfType<TextAsset>());
        }
    }
}

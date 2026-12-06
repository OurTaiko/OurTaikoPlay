using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;
using UnityEngine;

namespace OurTaiko.Story
{
    // Story packs on this device, a folder per series: StoryPacks/<series>/catalog.json and
    // StoryPacks/<series>/<id>/<platform>.bundle (Editor/StoryBundles writes them). A series'
    // folder has the same layout as OurTaikoNet's story pack directory. A package can be copied in
    // or removed independently; the next refresh discovers what exists. Only the folder of the
    // series being played is read, so another series' stories never show in its list.
    internal static class LocalStoryPacks
    {
        const string DirectoryName = "StoryPacks";
        static BattleProgress Progress() => BattleProgress.For(SceneSwitcher.EnsureInstance().Lead);

        static IEnumerable<string> Roots(BattleSeries series)
        {
            yield return Path.Combine(Application.persistentDataPath, DirectoryName, series.Id);
#if UNITY_EDITOR
            yield return Path.GetFullPath(Path.Combine(Application.dataPath, "../Build", DirectoryName, series.Id));
#endif
        }

        public static StoryListing Find(string platform)
        {
            var listing = new StoryListing();
            if (platform.Length == 0) return listing;
            var progress = Progress();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string root in Roots(progress.Series))
            {
                string catalog = Path.Combine(root, "catalog.json");
                if (!File.Exists(catalog)) continue;
                try
                {
                    var stories = StoryService.ParseListing(File.ReadAllText(catalog), "").Stories;
                    foreach (var story in stories)
                    {
                        if (!Regex.IsMatch(story.Id, @"\A[a-z0-9][a-z0-9_-]*\z")) continue;
                        string bundle = Path.Combine(root, story.Id, platform + ".bundle");
                        if (!File.Exists(bundle) || !seenIds.Add(story.Id)) continue;
                        story.LocalBundle = bundle;
                        story.Seen = progress.HasSeen(story.Id);
                        listing.Stories.Add(story);
                    }
                }
                catch (Exception error) { Log.Warn("Story", "Could not read the local catalog: " + error.Message); }
            }
            Arrange(listing, progress);
            return listing;
        }

        // Keeps the stories the series has opened at `progress`, in its order, and makes the unseen due.
        internal static void Arrange(StoryListing listing, BattleProgress progress)
        {
            var series = progress.Series;
            listing.Stories.RemoveAll(story => !series.StoryUnlocked(story.Id, progress));
            listing.Stories.Sort((a, b) =>
            {
                int comparison = series.StoryOrder(a.Id).CompareTo(series.StoryOrder(b.Id));
                return comparison != 0 ? comparison : StringComparer.Ordinal.Compare(a.Id, b.Id);
            });
            foreach (var story in listing.Stories.Where(story => !story.Seen))
                listing.Due.Add(story.Id);
        }

        internal static void ApplyProgress(StoryListing listing)
        {
            var progress = Progress();
            listing.Stories.RemoveAll(story => !progress.Series.StoryUnlocked(story.Id, progress));
            var playable = new HashSet<string>(listing.Stories
                .Where(story => story.HasBundle && !story.Seen)
                .Select(story => story.Id), StringComparer.Ordinal);
            listing.Due.RemoveAll(id => !playable.Contains(id));
        }

        public static void MarkSeen(string id)
        {
            Progress().MarkSeen(id);
        }

        public static async Task<StoryPack> Load(StoryEntry entry, CancellationToken cancel)
        {
            var request = AssetBundle.LoadFromFileAsync(entry.LocalBundle);
            await request;
            var bundle = request.assetBundle;
            if (bundle == null) throw new StoryException("BUNDLE_INVALID");
            try
            {
                cancel.ThrowIfCancellationRequested();
                var pack = await StoryService.FromBundleAsync(bundle);
                cancel.ThrowIfCancellationRequested();
                if (!string.Equals(pack.Script.Id, entry.Id, StringComparison.Ordinal)) throw new StoryException("BUNDLE_INVALID");
                return pack;
            }
            catch { bundle.Unload(true); throw; }
        }
    }
}

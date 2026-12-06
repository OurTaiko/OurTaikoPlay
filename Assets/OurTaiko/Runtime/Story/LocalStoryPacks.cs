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
    // The catalog and the bundle tree have the same layout as OurTaikoNet's story pack directory.
    // A package can be copied in or removed independently; the next refresh discovers what exists.
    internal static class LocalStoryPacks
    {
        const string DirectoryName = "StoryPacks";
        static string PlayerKey => SceneSwitcher.EnsureInstance().Lead.ToString();
        static string SeenKey(string id) => "EnsoBattle.v1." + PlayerKey + ".story." + id;

        static IEnumerable<string> Roots()
        {
            yield return Path.Combine(Application.persistentDataPath, DirectoryName);
#if UNITY_EDITOR
            yield return Path.GetFullPath(Path.Combine(Application.dataPath, "../Build", DirectoryName));
#endif
        }

        public static StoryListing Find(string platform)
        {
            var listing = new StoryListing();
            if (platform.Length == 0) return listing;
            var progress = new BattleProgress(PlayerKey);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string root in Roots())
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
                        if (!Unlocked(story.Id, progress)) continue;
                        story.LocalBundle = bundle;
                        story.Seen = PlayerPrefs.GetInt(SeenKey(story.Id)) != 0;
                        listing.Stories.Add(story);
                    }
                }
                catch (Exception error) { Log.Warn("Story", "Could not read the local catalog: " + error.Message); }
            }
            listing.Stories.Sort((a, b) =>
            {
                int comparison = Order(a.Id).CompareTo(Order(b.Id));
                return comparison != 0 ? comparison : StringComparer.Ordinal.Compare(a.Id, b.Id);
            });
            foreach (var story in listing.Stories.Where(story => !story.Seen))
                listing.Due.Add(story.Id);
            return listing;
        }

        internal static void ApplyProgress(StoryListing listing)
        {
            var progress = new BattleProgress(PlayerKey);
            listing.Stories.RemoveAll(story => !Unlocked(story.Id, progress));
            var playable = new HashSet<string>(listing.Stories
                .Where(story => story.HasBundle && !story.Seen)
                .Select(story => story.Id), StringComparer.Ordinal);
            listing.Due.RemoveAll(id => !playable.Contains(id));
        }

        static bool Unlocked(string id, BattleProgress progress)
        {
            if (id == "epilogue") return progress.Beaten(BattleProgress.LastStage);
            if (id == "bond_max") return progress.Bond >= 65 && progress.Cleared;
            if (id == "boss_rules") return progress.Stage >= 2;
            if (id is "battle_power" or "stones") return progress.Bond >= 3;
            // マオウ's event is explained once chests and their stones have been, while it runs.
            if (id == "event") return progress.Bond >= 3 && (progress.OrbCost > 0 || progress.OrbsDone);
            string[] parts = id.Split('_');
            if (parts.Length < 2 || !int.TryParse(parts[1], out int stage)) return true;
            if (parts[0] == "reward") return progress.Beaten(stage);
            if (parts[0] is "stage" or "boss") return progress.Stage >= stage;
            if (parts[0] != "chat") return true;
            if (progress.Stage > stage) return true;
            if (progress.Stage < stage || parts.Length < 3 || !int.TryParse(parts[2].TrimEnd('a', 'b'), out int node)) return false;
            int startingBond = stage switch { 1 => 1, 3 => 14, 5 => 29, 7 => 41, 9 => 53, _ => 1 };
            return progress.Bond >= startingBond + (node - 1) * 2 + (parts[2].EndsWith("b", StringComparison.Ordinal) ? 1 : 0);
        }

        static int Order(string id)
        {
            string[] parts = id.Split('_');
            if (id == "prologue") return 0;
            if (id == "boss_rules") return 200;
            if (id == "battle_power") return 114;
            if (id == "stones") return 115;
            if (id == "event") return 116;
            if (id == "epilogue") return 1099;
            if (id == "bond_max") return 1199;
            if (parts.Length < 2 || !int.TryParse(parts[1], out int stage)) return 2000;
            if (parts[0] == "reward") return stage * 100 + 99;
            if (parts[0] != "chat" || parts.Length < 3 || !int.TryParse(parts[2].TrimEnd('a', 'b'), out int node)) return stage * 100 + 1;
            return stage * 100 + node * 10 + (parts[2].EndsWith("b", StringComparison.Ordinal) ? 1 : 0);
        }

        public static void MarkSeen(string id)
        {
            PlayerPrefs.SetInt(SeenKey(id), 1);
            PlayerPrefs.Save();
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

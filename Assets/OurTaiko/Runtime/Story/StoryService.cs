using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Battle;
using UnityEngine;

namespace OurTaiko.Story
{
    /// <summary>One story in a listing: its id, its title by language, and whether the player has watched it.</summary>
    public sealed class StoryEntry
    {
        public string Id = "";
        public Dictionary<string, string> Title = new Dictionary<string, string>();
        public bool Seen;
    }

    /// <summary>The stories a player has reached, in the series' order, and which of them are due.</summary>
    public sealed class StoryListing
    {
        public List<StoryEntry> Stories = new List<StoryEntry>();
        /// <summary>The stories to play now, in order.</summary>
        public List<string> Due = new List<string>();
    }

    /// <summary>
    /// Which of a series' stories (its own resources, StoryPack) a player has reached, in the
    /// series' order, and which of those are due: the ones not yet watched. What was watched is
    /// kept in the player's progress in the series (BattleProgress), on the device and, for a
    /// signed-in player, on the site with the rest of it (BattleSaves). A guest has the same stories,
    /// and needs no connection to watch them.
    /// </summary>
    public static class StoryService
    {
        /// <summary>
        /// The stories of the series the leading player plays. A signed-in player's progress on
        /// another device comes first: it decides what is due.
        /// </summary>
        public static async Task<StoryListing> ListAsync(CancellationToken cancel)
        {
            var lead = SceneSwitcher.EnsureInstance().Lead;
            await OurTaiko.Online.BattleSaves.Sync(lead, BattleProgress.For(lead).Series, cancel);
            return List(BattleProgress.For(lead));
        }

        /// <summary>The stories of `progress`'s series that it has reached.</summary>
        public static StoryListing List(BattleProgress progress)
        {
            var listing = new StoryListing();
            listing.Stories.AddRange(Catalog(progress.Series).Select(story => new StoryEntry
            {
                Id = story.Id, Title = story.Title, Seen = progress.HasSeen(story.Id),
            }));
            Arrange(listing, progress);
            return listing;
        }

        /// <summary>Every story the series has, by its scripts: an id (the script's name) and its titles.</summary>
        public static List<(string Id, Dictionary<string, string> Title)> Catalog(BattleSeries series)
        {
            var stories = new List<(string, Dictionary<string, string>)>();
            foreach (var script in series.LoadAll<TextAsset>(StoryPack.Scripts).OrderBy(script => script.name, StringComparer.Ordinal))
            {
                try { stories.Add((script.name, StoryScript.TitleOf(script.text))); }
                catch (FormatException error) { Log.Warn("Story", series.Id + "/" + script.name + ": " + error.Message); }
                finally { Resources.UnloadAsset(script); }
            }
            return stories;
        }

        /// <summary>Keeps the stories the series has opened at `progress`, in its order, and makes the unseen due.</summary>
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
    }
}

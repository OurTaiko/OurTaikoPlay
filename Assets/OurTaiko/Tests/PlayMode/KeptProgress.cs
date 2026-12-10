using System.Collections.Generic;
using System.Linq;
using OurTaiko.Battle;
using OurTaiko.Story;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A player's progress in a series, put back after a test as it was before: the test starts
    /// from a fresh one and may set it, and watch stories in it.
    /// </summary>
    sealed class KeptProgress
    {
        static readonly string[] Numbers =
            { "stage", "bond", "exp", "power", "hp", "stones", "moves", "beaten", "orbs", "orbRewards", "skill.0", "skill.1", "skill.2" };
        const string Seen = "seen";

        public readonly BattleSeries Series;
        public readonly string Player;
        readonly string prefix;
        readonly Dictionary<string, int> numbers = new();
        readonly string seen;

        public KeptProgress(BattleSeries series, string player)
        {
            Series = series; Player = player;
            prefix = BattleProgress.Prefix(series, player);
            foreach (string key in Numbers.Where(key => PlayerPrefs.HasKey(prefix + key))) numbers[key] = PlayerPrefs.GetInt(prefix + key);
            seen = PlayerPrefs.HasKey(prefix + Seen) ? PlayerPrefs.GetString(prefix + Seen) : null;
            Forget();
        }

        public BattleProgress Progress => new BattleProgress(Player, Series);

        public void Set(string key, int value)
        {
            PlayerPrefs.SetInt(prefix + key, value);
            PlayerPrefs.Save();
        }

        /// <summary>Every story of the series is watched but `due`.</summary>
        public void WatchAllBut(params string[] due)
        {
            var progress = Progress;
            foreach (var (id, _) in StoryService.Catalog(Series).Where(story => !due.Contains(story.Id))) progress.MarkSeen(id);
        }

        void Forget()
        {
            foreach (string key in Numbers.Append(Seen)) PlayerPrefs.DeleteKey(prefix + key);
        }

        public void Restore()
        {
            Forget();
            foreach (var pair in numbers) PlayerPrefs.SetInt(prefix + pair.Key, pair.Value);
            if (seen != null) PlayerPrefs.SetString(prefix + Seen, seen);
            PlayerPrefs.Save();
        }
    }
}

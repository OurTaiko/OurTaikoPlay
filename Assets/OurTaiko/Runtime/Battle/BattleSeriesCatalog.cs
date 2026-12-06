using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OurTaiko.Battle
{
    // The series built into the game. Each registers itself on start (and in the Editor), so the
    // engine needs no reference to any of them. Which one is played is each player's choice
    // (Story.Room asks when there is more than one), kept on this device.
    public static class BattleSeriesCatalog
    {
        // Not cleared on entering Play mode: with domain reload off, the series register again
        // and take their own places. Kept in the order of their ids: the order assemblies register
        // in is not fixed, and the list (and its first, the default) must not change between runs.
        static readonly List<BattleSeries> all = new();

        public static IReadOnlyList<BattleSeries> All => all;

        public static void Register(BattleSeries series)
        {
            if (series == null) throw new ArgumentNullException(nameof(series));
            if (!ValidId(series.Id))
                throw new ArgumentException($"Series id \"{series.Id}\" is not 1 to 32 of a-z, 0-9 and _, which its saves are kept under");
            if (series.MoveCount > BattleMoves.Random)
                throw new ArgumentException($"Series {series.Id} has {series.MoveCount} moves; slots hold at most {BattleMoves.Random}");
            int at = all.FindIndex(known => known.Id == series.Id);
            if (at >= 0) { all[at] = series; return; }
            at = all.FindIndex(known => StringComparer.Ordinal.Compare(known.Id, series.Id) > 0);
            all.Insert(at < 0 ? all.Count : at, series);
        }

        // Takes a series out of the game again, for tests that register one of their own. A
        // player's choice of it stays kept and reads as the default while it is gone.
        public static bool Unregister(BattleSeries series) => series != null && all.Remove(series);

        public static bool ValidId(string id) =>
            id is { Length: >= 1 and <= 32 } && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

        public static BattleSeries Get(string id) => all.Find(series => series.Id == id);

        // Where `player`'s choice is kept on this device. Beside the saves (BattleProgress.Prefix)
        // but under a root of its own, as it belongs to no series.
        public static string ChoiceKey(string player) => "Battle.Series.v1." + player;

        // The series `player` plays: the one they chose, or the first while they have chosen none
        // or theirs is no longer in the game.
        public static BattleSeries CurrentFor(string player)
        {
            if (all.Count == 0) throw new InvalidOperationException("No battle series is registered");
            return Get(PlayerPrefs.GetString(ChoiceKey(player), "")) ?? all[0];
        }

        public static void Choose(string player, BattleSeries series)
        {
            if (series == null || Get(series.Id) != series) throw new ArgumentException("Only a registered series can be chosen", nameof(series));
            PlayerPrefs.SetString(ChoiceKey(player), series.Id);
            PlayerPrefs.Save();
        }

        // The series of the player leading the way (1P outside a scene).
        public static BattleSeries Current =>
            CurrentFor(BattleProgress.KeyFor(SceneSwitcher.Instance != null ? SceneSwitcher.Instance.Lead : Side.P1));
    }
}

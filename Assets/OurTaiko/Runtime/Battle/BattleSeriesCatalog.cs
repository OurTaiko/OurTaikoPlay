using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OurTaiko.Battle
{
    /// <summary>
    /// The series built into the game. Each registers itself on start (and in the Editor), so the
    /// engine needs no reference to any of them. Which one is played is each player's choice
    /// (Story.Room asks when there is more than one), kept on this device.
    ///
    /// The game may have none: a series whose content is kept apart (BattleSeriesContent) is not in
    /// a build without that content. Then Any is false, Current and CurrentFor are null, and there is
    /// no battle mode: Entry has no ストーリー board and its scenes are never entered
    /// (SceneSwitcher.Offers). Only those scenes read the current series; what exists only within a
    /// series (BattleProgress, BattleRound) refuses to be made without one.
    /// </summary>
    public static class BattleSeriesCatalog
    {
        /// <summary>
        /// The series in the game.
        /// Not cleared on entering Play mode: with domain reload off, the series register again
        /// and take their own places. Kept in the order of their ids: the order assemblies register
        /// in is not fixed, and the list (and its first, the default) must not change between runs.
        /// </summary>
        static readonly List<BattleSeries> all = new();

        public static IReadOnlyList<BattleSeries> All => all;
        /// <summary>Whether the game has a battle series, and so the battle mode, at all.</summary>
        public static bool Any => all.Count > 0;

        /// <summary>
        /// Takes `series` into the game, in the place of one of the same id. Throws for an id its
        /// saves cannot be kept under, or more moves than slots can hold.
        /// </summary>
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

        /// <summary>
        /// The series that registered with their content, the version each was written for, and what
        /// the last look at that content found.
        /// </summary>
        static readonly List<(BattleSeries Series, int Version, BattleSeriesContent.State State)> withContent = new();

        /// <summary>
        /// Registers `series` if its content is installed and is the `version` its code was written
        /// for (BattleSeriesContent); returns whether it did. Missing content is normal (a build
        /// without it) and says so in one line; content of another version is a mistake, logged as an
        /// error, and the series stays out of the game.
        /// </summary>
        public static bool RegisterWithContent(BattleSeries series, int version)
        {
            if (series == null) throw new ArgumentNullException(nameof(series));
            int at = withContent.FindIndex(known => known.Series.Id == series.Id);
            var state = BattleSeriesContent.Check(series, version, out string problem);
            if (at < 0) withContent.Add((series, version, state));
            else withContent[at] = (series, version, state);
            if (state != BattleSeriesContent.State.Installed)
            {
                Unregister(Get(series.Id));
                if (state == BattleSeriesContent.State.Missing) Log.Info("Battle", problem);
                else Log.Error("Battle", problem);
                return false;
            }
            bool known = Get(series.Id) != null;
            Register(series);
            if (!known) Log.Info("Battle", $"Battle series {series.Id} registered, content version {version}");
            return true;
        }

        /// <summary>
        /// Looks again at the content of the series that registered with it, and takes each in or out
        /// where that changed: the Editor calls this after a domain reload's import and whenever a
        /// manifest is imported or deleted (content checked out or removed while it is open). A series
        /// whose content did not change is left as it is, registered or not.
        /// </summary>
        public static void CheckContent()
        {
            foreach (var (series, version, state) in withContent.ToArray())
                if (BattleSeriesContent.Check(series, version, out _) != state) RegisterWithContent(series, version);
        }

        /// <summary>
        /// Takes a series out of the game again, for tests that register one of their own. A
        /// player's choice of it stays kept and reads as the default while it is gone.
        /// </summary>
        public static bool Unregister(BattleSeries series) => series != null && all.Remove(series);

        public static bool ValidId(string id) =>
            id is { Length: >= 1 and <= 32 } && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

        public static BattleSeries Get(string id) => all.Find(series => series.Id == id);

        /// <summary>
        /// Where `player`'s choice is kept on this device. Beside the saves (BattleProgress.Prefix)
        /// but under a root of its own, as it belongs to no series.
        /// </summary>
        public static string ChoiceKey(string player) => "Battle.Series.v1." + player;

        /// <summary>
        /// The series `player` plays: the one they chose, or the first while they have chosen none
        /// or theirs is no longer in the game; null when the game has none.
        /// </summary>
        public static BattleSeries CurrentFor(string player) =>
            all.Count == 0 ? null : Get(PlayerPrefs.GetString(ChoiceKey(player), "")) ?? all[0];

        public static void Choose(string player, BattleSeries series)
        {
            if (series == null || Get(series.Id) != series) throw new ArgumentException("Only a registered series can be chosen", nameof(series));
            PlayerPrefs.SetString(ChoiceKey(player), series.Id);
            PlayerPrefs.Save();
        }

        /// <summary>The series of the player leading the way (1P outside a scene); null when the game has none.</summary>
        public static BattleSeries Current =>
            CurrentFor(BattleProgress.KeyFor(SceneSwitcher.Instance != null ? SceneSwitcher.Instance.Lead : Side.P1));
    }
}

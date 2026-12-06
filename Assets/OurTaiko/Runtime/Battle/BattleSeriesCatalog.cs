using System;
using System.Collections.Generic;

namespace OurTaiko.Battle
{
    // The series built into the game. Each registers itself on start (and in the Editor), so the
    // engine needs no reference to any of them.
    public static class BattleSeriesCatalog
    {
        // Not cleared on entering Play mode: with domain reload off, the series register again
        // and take their own places.
        static readonly List<BattleSeries> all = new();

        public static void Register(BattleSeries series)
        {
            if (series == null) throw new ArgumentNullException(nameof(series));
            if (series.MoveCount > BattleMoves.Random)
                throw new ArgumentException($"Series {series.Id} has {series.MoveCount} moves; slots hold at most {BattleMoves.Random}");
            int at = all.FindIndex(known => known.Id == series.Id);
            if (at < 0) all.Add(series);
            else all[at] = series;
        }

        public static BattleSeries Get(string id) => all.Find(series => series.Id == id);

        // The series being played. There is one until the game can choose between them.
        public static BattleSeries Current =>
            all.Count > 0 ? all[0] : throw new InvalidOperationException("No battle series is registered");
    }
}

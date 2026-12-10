using System;
using System.Collections.Generic;

namespace OurTaiko.Battle
{
    /// <summary>
    /// The three slots a player sets the series' special moves in. Adapted from YataiDON's
    /// battle_match.h, GPL-3.0.
    /// </summary>
    public static class BattleMoves
    {
        /// <summary>
        /// Besides a move (0..BattleSeries.MoveCount-1) a slot may hold Random (one of the unlocked
        /// moves) or None. These two are saved and sent to the site (OurTaikoNet internal/battle
        /// takes 0..11), so they stay put whatever a series has.
        /// </summary>
        public const int Random = 10, None = 11, SlotCount = 3;

        /// <summary>
        /// What a slot can be set to, in the picker's order: the unlocked moves, Random, None.
        /// </summary>
        /// <param name="eventMove">The event's move was given.</param>
        public static List<int> SlotItems(BattleSeries series, int moves, bool eventMove)
        {
            var unlocks = series.UnlockOrder;
            var items = new List<int>();
            for (int i = 0; i < Math.Clamp(moves, 1, unlocks.Count); i++) items.Add(unlocks[i]);
            if (eventMove && series.EventMove >= 0)
            {
                int at = items.FindIndex(move => move > series.EventMove);
                items.Insert(at < 0 ? items.Count : at, series.EventMove);
            }
            items.Add(Random);
            items.Add(None);
            return items;
        }

        /// <summary>
        /// The move the next special fires: the set slots take turns; -1 with none set. A Random slot
        /// draws from the unlocked moves.
        /// </summary>
        public static int SlotMove(BattleSeries series, IReadOnlyList<int> slots, int moves, bool eventMove, int fired, System.Random random)
        {
            var set = new List<int>();
            foreach (int slot in slots) if (slot != None) set.Add(slot);
            if (set.Count == 0) return -1;
            int move = set[fired % set.Count];
            if (move != Random) return move;
            var items = SlotItems(series, moves, eventMove);
            return items[random.Next(items.Count - 2)];
        }
    }
}

using System;
using System.Collections.Generic;

namespace OurTaiko.Battle
{
    // The special moves and the three slots a player sets them in. Adapted from YataiDON's
    // battle_match.h, GPL-3.0.
    public static class BattleMoves
    {
        // Moves are 0..Count-1; a slot may also hold Random (one of the unlocked moves) or None.
        public const int Count = 10, Random = 10, None = 11, SlotCount = 3;
        public const int SpiritSaber = 0;
        // ハッチャケファイヤー is not in the unlock order: an event gives it.
        public const int Hacchake = 4;
        static readonly int[] Unlocks = { 0, 1, 2, 3, 5, 6, 7, 8, 9 };
        public static int MostUnlocked => Unlocks.Length;

        // What a slot can be set to, in the picker's order: the unlocked moves, Random, None.
        public static List<int> SlotItems(int moves, bool hacchake)
        {
            var items = new List<int>();
            for (int i = 0; i < Math.Clamp(moves, 1, Unlocks.Length); i++) items.Add(Unlocks[i]);
            if (hacchake)
            {
                int at = items.FindIndex(move => move > Hacchake);
                items.Insert(at < 0 ? items.Count : at, Hacchake);
            }
            items.Add(Random);
            items.Add(None);
            return items;
        }

        // The move the next special fires: the set slots take turns; -1 with none set. A Random slot
        // draws from the unlocked moves.
        public static int SlotMove(IReadOnlyList<int> slots, int moves, bool hacchake, int fired, System.Random random)
        {
            var set = new List<int>();
            foreach (int slot in slots) if (slot != None) set.Add(slot);
            if (set.Count == 0) return -1;
            int move = set[fired % set.Count];
            if (move != Random) return move;
            var items = SlotItems(moves, hacchake);
            return items[random.Next(items.Count - 2)];
        }
    }
}

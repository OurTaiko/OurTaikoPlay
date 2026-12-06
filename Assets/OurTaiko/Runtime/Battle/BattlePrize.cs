using System;

namespace OurTaiko.Battle
{
    // What beating a boss for the first time gives, shown in a window on the result board
    // (battle_result.lua's prize): a song, a costume or a title, by name.
    public sealed class BattlePrize
    {
        public const string Song = "song", Costume = "costume", Title = "title";
        public readonly string Kind, Name;

        public BattlePrize(string kind, string name)
        {
            if (kind != Song && kind != Costume && kind != Title) throw new ArgumentException("A song, a costume or a title", nameof(kind));
            Kind = kind;
            Name = name ?? "";
        }
    }

    public static class BattlePrizes
    {
        // The prize a completed song earned, null for none. A field, so a test can stand in.
        public static Func<BattleProgress, BattleProgress, BattleRound, BattlePrize> Of = FirstDefeat;
        public static void Reset() => Of = FirstDefeat;

        static BattlePrize FirstDefeat(BattleProgress before, BattleProgress after, BattleRound round)
        {
            if (!round.IsBoss || before.Beaten(round.Stage) || !after.Beaten(round.Stage)) return null;
            return ForBoss(round.Stage);
        }

        // TODO: YataiDON's server gives these (its /battle answer names "reward": kind and name on a
        // boss's first defeat). This game has no prizes to give yet: once OurTaikoNet does, the
        // battle's save there should answer with the prize and this should return it.
        static BattlePrize ForBoss(int stage) => null;
    }
}

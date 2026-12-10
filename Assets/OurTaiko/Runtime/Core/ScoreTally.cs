using System;
using System.Collections.Generic;

namespace OurTaiko
{
    /// <summary>
    /// The courses song select's score table counts, in the order of its six boards (ScoreTableView)
    /// after Oni and Ura together, the default.
    /// </summary>
    public enum ScoreTallyCourses { OniAndUra, Easy, Normal, Hard, Oni, Ura }

    /// <summary>
    /// How many charts have each score rank and each crown as their best: the numbers on song
    /// select's score table. A chart counts once under its best's rank and once under its crown;
    /// one with neither adds nothing.
    /// </summary>
    public sealed class ScoreTally
    {
        readonly int[] ranks = new int[(int)ScoreRank.Kiwami + 1];
        readonly int[] crowns = new int[(int)Crown.DonderfulCombo + 1];

        /// <summary>The charts whose best has this rank; 0 for None, which is not counted.</summary>
        public int this[ScoreRank rank] => rank == ScoreRank.None ? 0 : ranks[(int)rank];
        /// <summary>The charts whose best has exactly this crown; 0 for None, which is not counted.</summary>
        public int this[Crown crown] => crown == Crown.None ? 0 : crowns[(int)crown];

        /// <summary>Counts one chart's best.</summary>
        public void Add(ScoreRank rank, Crown crown)
        {
            ranks[(int)rank]++;
            crowns[(int)crown]++;
        }

        static readonly Difficulty[][] Counted =
        {
            new[] { Difficulty.Oni, Difficulty.Ura },
            new[] { Difficulty.Easy }, new[] { Difficulty.Normal }, new[] { Difficulty.Hard },
            new[] { Difficulty.Oni }, new[] { Difficulty.Ura },
        };

        /// <summary>The difficulties a choice counts; a value this game does not know counts Oni and Ura.</summary>
        public static IReadOnlyList<Difficulty> Difficulties(ScoreTallyCourses courses)
            => Counted[Enum.IsDefined(typeof(ScoreTallyCourses), courses) ? (int)courses : 0];
    }
}

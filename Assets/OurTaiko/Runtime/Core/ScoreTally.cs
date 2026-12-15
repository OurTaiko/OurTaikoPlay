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
    /// What song select's score table counts: the folder the player is in with the folders inside
    /// it, the default, or every song whatever folder is open.
    /// </summary>
    public enum ScoreTallyScope { Folder, All }

    /// <summary>
    /// How many charts have each score rank and each crown as their best: the numbers on song
    /// select's score table. A chart counts once under its best's rank and once under its crown;
    /// one with neither only adds to Total.
    /// </summary>
    public sealed class ScoreTally
    {
        readonly int[] ranks = new int[(int)ScoreRank.Kiwami + 1];
        readonly int[] crowns = new int[(int)Crown.DonderfulCombo + 1];

        /// <summary>The charts whose best has this rank; 0 for None, which is not counted.</summary>
        public int this[ScoreRank rank] => rank == ScoreRank.None ? 0 : ranks[(int)rank];
        /// <summary>The charts whose best has exactly this crown; 0 for None, which is not counted.</summary>
        public int this[Crown crown] => crown == Crown.None ? 0 : crowns[(int)crown];

        /// <summary>The charts counted, those with no crown among them.</summary>
        public int Total { get; private set; }

        /// <summary>Counts one chart by its best; a chart never played has no rank and no crown.</summary>
        public void Add(ScoreRank rank = ScoreRank.None, Crown crown = Crown.None)
        {
            ranks[(int)rank]++;
            crowns[(int)crown]++;
            Total++;
        }

        /// <summary>The choice that counts one difficulty alone.</summary>
        public static ScoreTallyCourses CoursesOf(Difficulty difficulty) => difficulty switch
        {
            Difficulty.Easy => ScoreTallyCourses.Easy, Difficulty.Normal => ScoreTallyCourses.Normal, Difficulty.Hard => ScoreTallyCourses.Hard,
            Difficulty.Ura => ScoreTallyCourses.Ura, _ => ScoreTallyCourses.Oni,
        };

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

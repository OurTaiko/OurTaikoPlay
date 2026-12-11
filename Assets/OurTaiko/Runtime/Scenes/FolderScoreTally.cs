using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace OurTaiko
{
    /// <summary>
    /// Counts a folder's bests for song select's score table: every song in the folder and the
    /// folders inside it, on the courses the player chose. A local best's rank needs its chart's
    /// kiwami line, which is parsed the first time it is asked for, so a large folder is counted a
    /// few songs a frame (Step) rather than at once.
    /// Asked for a level, it counts every chart of that level on those courses, played or not, so
    /// Tally.Total is how many there are; without one it looks only at the charts with a best.
    /// </summary>
    public sealed class FolderScoreTally
    {
        /// <summary>A song's best on a course: false when it has none.</summary>
        public delegate bool BestOf(SongDefinition song, Difficulty difficulty, out ScoreRank rank, out Crown crown);

        /// <summary>A song's courses and their levels.</summary>
        public delegate IEnumerable<(Difficulty Difficulty, int Level)> ChartsOf(SongDefinition song);

        public SongFolder Folder { get; }
        public ScoreTallyCourses Courses { get; }
        /// <summary>The level whose charts are counted, 0 for every level.</summary>
        public int Level { get; }
        /// <summary>The counts so far; complete once Done.</summary>
        public ScoreTally Tally { get; } = new ScoreTally();
        public bool Done { get; private set; }

        readonly IReadOnlyList<Difficulty> difficulties;
        readonly IEnumerator<SongDefinition> songs;
        readonly BestOf best;
        readonly ChartsOf charts;
        readonly Stopwatch watch = new Stopwatch();

        /// <param name="best">Where the bests come from; the score stores (Recorded) by default.</param>
        /// <param name="charts">Where a song's courses come from when a level is asked for; its chart (Written) by default.</param>
        public FolderScoreTally(SongFolder folder, ScoreTallyCourses courses, BestOf best = null, int level = 0, ChartsOf charts = null)
        {
            Folder = folder;
            Courses = courses;
            Level = level;
            this.best = best ?? Recorded;
            this.charts = charts ?? Written;
            difficulties = ScoreTally.Difficulties(courses);
            // A song filed under two of the folders inside counts once.
            songs = folder.AllSongs().Distinct().GetEnumerator();
        }

        /// <summary>Counts songs for about budgetMs, at least one.</summary>
        /// <returns>Whether the folder is counted.</returns>
        public bool Step(double budgetMs)
        {
            if (Done) return true;
            watch.Restart();
            do
            {
                if (!songs.MoveNext()) { songs.Dispose(); return Done = true; }
                if (Level == 0)
                {
                    foreach (var difficulty in difficulties)
                        if (best(songs.Current, difficulty, out var rank, out var crown)) Tally.Add(rank, crown);
                    continue;
                }
                // A course written for each side is still one chart.
                foreach (var difficulty in charts(songs.Current).Where(c => c.Level == Level).Select(c => c.Difficulty).Distinct())
                {
                    if (!difficulties.Contains(difficulty)) continue;
                    if (best(songs.Current, difficulty, out var rank, out var crown)) Tally.Add(rank, crown);
                    else Tally.Add();
                }
            } while (watch.Elapsed.TotalMilliseconds < budgetMs);
            return false;
        }

        /// <summary>The best SongScores has for the leading player: the local database's, or the account's on a server's song.</summary>
        public static bool Recorded(SongDefinition song, Difficulty difficulty, out ScoreRank rank, out Crown crown)
        {
            var record = SongScores.Get(song, difficulty);
            rank = record != null ? SongScores.Rank(song, difficulty, record) : ScoreRank.None;
            crown = record?.crown ?? Crown.None;
            return record != null;
        }

        /// <summary>The courses a song's chart has, as song select lists them.</summary>
        public static IEnumerable<(Difficulty, int)> Written(SongDefinition song)
            => song.ReadDisplayInfo().Courses().Select(course => (course.Difficulty, course.Level));
    }
}

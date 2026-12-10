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
    /// </summary>
    public sealed class FolderScoreTally
    {
        /// <summary>A song's best on a course: false when it has none.</summary>
        public delegate bool BestOf(SongDefinition song, Difficulty difficulty, out ScoreRank rank, out Crown crown);

        public SongFolder Folder { get; }
        public ScoreTallyCourses Courses { get; }
        /// <summary>The counts so far; complete once Done.</summary>
        public ScoreTally Tally { get; } = new ScoreTally();
        public bool Done { get; private set; }

        readonly IReadOnlyList<Difficulty> difficulties;
        readonly IEnumerator<SongDefinition> songs;
        readonly BestOf best;
        readonly Stopwatch watch = new Stopwatch();

        /// <param name="best">Where the bests come from; the score stores (Recorded) by default.</param>
        public FolderScoreTally(SongFolder folder, ScoreTallyCourses courses, BestOf best = null)
        {
            Folder = folder;
            Courses = courses;
            this.best = best ?? Recorded;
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
                foreach (var difficulty in difficulties)
                    if (best(songs.Current, difficulty, out var rank, out var crown)) Tally.Add(rank, crown);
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
    }
}

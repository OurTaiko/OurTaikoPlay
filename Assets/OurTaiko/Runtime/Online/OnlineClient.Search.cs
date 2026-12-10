using System.Linq;

namespace OurTaiko.Online
{
    public sealed partial class OnlineClient
    {
        /// <summary>
        /// Whether a search's order puts the chart first: it still lacks what the order looks for.
        /// Any qualifying play counts, even when a higher-scoring non-FC is the displayed best. The plays
        /// are those of the account of the side that searched (query.Seat).
        /// </summary>
        public bool SearchNeedsClear(OnlineChart chart, SongSearchQuery query)
        {
            if (query.Order == SongSearchOrder.Default) return false;
            lock (sync)
            {
                var e = endpoints.Find(x => x.Id == chart.Server);
                if (e == null || !HasAccount(e, query.Seat)) return false;
                return chart.ToSongInfo(null).Courses().Where(query.Matches).Any(course =>
                {
                    // Plays of replaced files count only while the block has no play of the current ones.
                    string block = chart.Difficulties[(int)course.Difficulty].Name;
                    var plays = e.Seats[query.Seat].Scores.Where(s => s.Song == chart.Id && s.Difficulty == block).ToList();
                    if (plays.Any(s => s.IsLatest)) plays.RemoveAll(s => !s.IsLatest);
                    // A clear is the server's own verdict (ClearStatus, as the crowns read it); the other two are counted.
                    if (query.Order == SongSearchOrder.UnCleared) return !plays.Any(s => s.ClearStatus >= (long)Crown.Clear);
                    return !plays.Any(s => s.Bad == 0 && s.Mines == 0 && (s.Good > 0 || s.Ok > 0) && (query.Order == SongSearchOrder.UnFullCombo || s.Ok == 0));
                });
            }
        }
    }
}

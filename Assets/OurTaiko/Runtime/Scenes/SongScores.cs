using System;

namespace OurTaiko
{
    /// <summary>
    /// A song's best record and score rank: the local database's, or for a server's song the account's.
    /// Server bests are session data loaded at login, never a fallback to the local database.
    /// </summary>
    public static class SongScores
    {
        /// <summary>Whether the song's scores are a server's: its name is an online score key, or the online manager has it.</summary>
        public static bool IsOnline(SongDefinition song) => song != null &&
            // The catalog first: song select asks for every board on screen each frame, and reading
            // a ScriptableObject's name makes a new string every time.
            ((Online.OnlineManager.Instance != null && Online.OnlineManager.Instance.IsOnline(song)) || ScoreStore.IsOnlineKey(song.name));

        /// <summary>
        /// The best record on a song's course, null when there is none.
        /// An online song's best is the account's of `seat`: by default the side a lone player sits on
        /// (InputManager.Lead; 1P's with two players). Local songs keep one record for every seat.
        /// </summary>
        public static ScoreStore.Record Get(SongDefinition song, Difficulty difficulty, int seat = -1)
        {
            if (song == null || difficulty < Difficulty.Easy || difficulty > Difficulty.Ura) return null;
            if (!IsOnline(song)) return ScoreStore.Shared.Get(song.ScoreKey, difficulty);
            var manager = Online.OnlineManager.Instance;
            var best = manager?.Client.Best(manager.ChartOf(song), (int)difficulty, seat < 0 ? InputManager.Lead.Index() : seat);
            if (best == null) return null;
            // The server's ClearStatus is authoritative: 0 none, 1 silver, 2 gold, 3 rainbow.
            // Missing (old server/history) or unknown values never imply a crown from judgments.
            var crown = best.ClearStatus >= 0 && best.ClearStatus <= 3 ? (Crown)best.ClearStatus : Crown.None;
            return new ScoreStore.Record { key = ScoreStore.Key(song.name, difficulty), score = Clamp(best.Score),
                good = Clamp(best.Good), ok = Clamp(best.Ok), bad = Clamp(best.Bad), maxCombo = Clamp(best.MaxCombo),
                rolls = Clamp(best.Drumroll), crown = crown,
                adLibGood = Clamp(best.AdLibGood), adLibOk = Clamp(best.AdLibOk), mines = Clamp(best.Mines),
                serverRank = best.ScoreRank };
        }

        static int Clamp(long value) => (int)Math.Clamp(value, 0, int.MaxValue);

        /// <summary>The score rank of the best on a song's course.</summary>
        public static ScoreRank Rank(SongDefinition song, Difficulty difficulty) => Rank(song, difficulty, Get(song, difficulty));

        /// <summary>The score rank of `record`, the best Get gave for a song's course (null: none).</summary>
        public static ScoreRank Rank(SongDefinition song, Difficulty difficulty, ScoreStore.Record record)
        {
            // An online best's rank is the one OurTaikoNet gave it (none when it gave none).
            if (IsOnline(song)) return record?.serverRank ?? ScoreRank.None;
            int score = record?.score ?? 0;
            // No score has no rank, whatever the chart: no need to read it.
            if (score <= 0) return ScoreRank.None;
            return ScoreRankUtil.FromScore(score, song.RankThreshold(difficulty));
        }
    }
}

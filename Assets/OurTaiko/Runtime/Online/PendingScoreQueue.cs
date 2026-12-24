using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// Which two scores are one two-player play: both carry the play's random id, each its seat (1 is
    /// 1P, 2 is 2P). A server that takes it (OnlineEndpoint.TakesScoreMatches, or
    /// TakesRemoteScoreMatches for a remote play's) then shows them together.
    /// </summary>
    public sealed class ScoreMatch
    {
        /// <summary>32 lower-case hex digits.</summary>
        public readonly string Id;
        public readonly int Seat;
        /// <summary>
        /// Played by two at a machine each: the id and the seat are the remote service's, and each game sends
        /// its own player's score only. Else both sat at this machine.
        /// </summary>
        public readonly bool Remote;
        public ScoreMatch(string id, int seat, bool remote = false) { Id = id; Seat = seat; Remote = remote; }

        /// <summary>A new play's, for 1P's score and 2P's.</summary>
        public static (ScoreMatch First, ScoreMatch Second) New()
        {
            string id = Guid.NewGuid().ToString("N");
            return (new ScoreMatch(id, 1), new ScoreMatch(id, 2));
        }

        /// <summary>The "match" of POST /game/scores.</summary>
        public JObject ToJson()
        {
            var match = new JObject { ["id"] = Id, ["seat"] = Seat };
            // Left out of a play at one machine: a server from before remote plays drops a match with a field it does not know.
            if (Remote) match["remote"] = true;
            return match;
        }
    }

    /// <summary>
    /// An outbox, never a source of historical best scores. Endpoint includes server AND account.
    /// Its rows are PendingScoreUpload (the file's format, beside GameDatabase).
    /// </summary>
    public sealed class PendingScoreQueue
    {
        readonly GameDatabase database;
        readonly object sync = new();
        public PendingScoreQueue(string path) : this(new GameDatabase(path)) { }
        public PendingScoreQueue(GameDatabase database) => this.database = database;
        public void Enqueue(string endpoint, string key, string body, string chartHash = null, string audioHash = null, string song = null, ScoreMatch match = null)
        {
            lock (sync) { using var db = database.Open(); db.Insert(new PendingScoreUpload { Endpoint = endpoint, Key = key, Body = body, ChartHash = chartHash, AudioHash = audioHash, Song = song, Created = DateTime.UtcNow.Ticks, MatchId = match?.Id, MatchSeat = match?.Seat ?? 0, MatchRemote = match?.Remote ?? false }); }
        }
        public PendingScoreUpload[] Pending(string endpoint)
        {
            lock (sync) { using var db = database.Open(); return db.Table<PendingScoreUpload>().Where(x => x.Endpoint == endpoint && !x.Rejected).OrderBy(x => x.Created).ToArray(); }
        }
        public int RejectedCount(string endpoint)
        {
            lock (sync) { using var db = database.Open(); return db.Table<PendingScoreUpload>().Count(x => x.Endpoint == endpoint && x.Rejected); }
        }
        public void Remove(string key) { lock (sync) { using var db = database.Open(); db.Delete<PendingScoreUpload>(key); } }
        /// <summary>
        /// Marks a row rejected: it stays in the file, counted by RejectedCount, and is no longer
        /// in Pending.
        /// </summary>
        public void Reject(string key)
        {
            lock (sync) { using var db = database.Open(); db.Execute("UPDATE PendingScoreUploads SET Rejected = 1 WHERE Key = ?", key); }
        }
    }

    /// <summary>
    /// 段位 attempts waiting for their server (POST /api/v2/game/dan-results), in the same file as
    /// the scores. Endpoint is the account's queue key (OnlineEndpoint.AccountIdOf). Its rows are
    /// PendingDanAttempt.
    /// </summary>
    public sealed class PendingDanQueue
    {
        readonly GameDatabase database;
        readonly object sync = new();
        public PendingDanQueue(string path) : this(new GameDatabase(path)) { }
        public PendingDanQueue(GameDatabase database) => this.database = database;
        public void Enqueue(string endpoint, string key, string body)
        {
            lock (sync) { using var db = database.Open(); db.Insert(new PendingDanAttempt { Endpoint = endpoint, Key = key, Body = body, Created = DateTime.UtcNow.Ticks }); }
        }
        public PendingDanAttempt[] Pending(string endpoint)
        {
            lock (sync) { using var db = database.Open(); return db.Table<PendingDanAttempt>().Where(x => x.Endpoint == endpoint && !x.Rejected).OrderBy(x => x.Created).ToArray(); }
        }
        public void Remove(string key) { lock (sync) { using var db = database.Open(); db.Delete<PendingDanAttempt>(key); } }
        /// <summary>Marks a row rejected: it stays in the file and is no longer in Pending.</summary>
        public void Reject(string key)
        {
            lock (sync) { using var db = database.Open(); db.Execute("UPDATE PendingDanAttempts SET Rejected = 1 WHERE Key = ?", key); }
        }
    }
}

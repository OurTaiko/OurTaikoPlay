using System;
using System.IO;
using OurTaiko.Online;
using SQLite;

namespace OurTaiko
{
    /// <summary>
    /// The player's scores.sqlite3: one SQLite file with the local best scores and 段位 attempts and,
    /// for OurTaiko.Online, the pending uploads, the charts cached for offline play, the server songs'
    /// audio levels and the accounts' game settings as last read. This owns the file's path, how a connection is opened and the schema with every
    /// table's row model (ScoreStore.Record, DanRecordStore.Attempt and, in OnlineTables.cs, Online's);
    /// each store keeps its queries in its own layer. Table and column names are the format of
    /// shipped versions and never change.
    ///
    /// Connections stay short-lived, one per operation (S: the uploads and the offline scan use the
    /// stores from worker threads); SQLite's file lock and the busy timeout order the writers.
    ///
    /// The schema's version is PRAGMA user_version. Opening runs the steps from the file's version up
    /// to Version in one transaction, so another connection sees the file before or after them, never
    /// in between. A file from a newer game (a higher version) is left as it is: sqlite-net ignores
    /// columns it does not know.
    /// </summary>
    public sealed class GameDatabase
    {
        public const string FileName = "scores.sqlite3";
        public const int Version = 8;
        public static string DefaultPath => Path.Combine(GamePaths.Root, FileName);

        public string FilePath { get; }

        public GameDatabase(string path)
        {
            FilePath = path;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            Migrate();
        }

        /// <summary>A new connection to the file, for one operation; busy for up to 5 s before a writer gives up.</summary>
        public SQLiteConnection Open() => new SQLiteConnection(FilePath) { BusyTimeout = TimeSpan.FromSeconds(5) };

        /// <summary>
        /// Steps[v] takes a file from version v to v + 1. A shipped step never changes; a schema change
        /// appends one for every table it touches, Online's included, since their rows are declared here.
        /// </summary>
        static readonly Action<SQLiteConnection>[] Steps = { CreateTables, CreateTables, AddLyrics, AddAccountSettings, AddBackgroundImage, AddScoreMatch, AddRemoteMatch, AddMeasuredOffset };

        /// <summary>
        /// 0 → 1: what each store's constructor did before the file had a version. CreateTable makes a
        /// missing table and adds the columns an older game did not have (their rows read 0 or null),
        /// so every file an earlier version wrote comes out the same. It works from today's models: a
        /// later step that renames or drops a column must first pin that table's version-1 SQL here.
        ///
        /// 1 → 2: the same again, for the files that were at 1 without it. The game of early October 2026
        /// (cdf32a83 to 7c03b27c) wrote user_version 1 itself, when it had read the scores.json before
        /// it, so its files were taken for migrated and the first step never ran for them. What a later
        /// game had made while each store still made its own table was there; AudioLevels was not,
        /// unless the game was played between #114 and #142, and every song then logged "no such table:
        /// AudioLevels". On a file the first step did run for, this changes nothing.
        /// </summary>
        static void CreateTables(SQLiteConnection db)
        {
            db.CreateTable<ScoreStore.Record>();
            db.CreateTable<DanRecordStore.Attempt>();
            db.CreateTable<PendingScoreUpload>();
            db.CreateTable<PendingDanAttempt>();
            db.CreateTable<CachedChart>();
            db.CreateTable<AudioLevelRecord>();
        }

        /// <summary>
        /// 2 → 3: the offline store keeps an online chart's lyric file (CachedChart.Lyrics*). CreateTable
        /// adds the three columns; the charts cached before read null there and play without lyrics
        /// offline until they are prepared online again.
        /// </summary>
        static void AddLyrics(SQLiteConnection db) => db.CreateTable<CachedChart>();

        /// <summary>
        /// 3 → 4: a table of what the site last said of each account's own game settings
        /// (CachedAccountSettings), so that a player's settings are theirs offline too.
        /// </summary>
        static void AddAccountSettings(SQLiteConnection db) => db.CreateTable<CachedAccountSettings>();

        /// <summary>
        /// 4 → 5: the offline store keeps an online chart's background picture (CachedChart.BgImage*).
        /// CreateTable adds the two columns; the charts cached before read null there and play on the
        /// stage offline until they are prepared online again.
        /// </summary>
        static void AddBackgroundImage(SQLiteConnection db) => db.CreateTable<CachedChart>();

        /// <summary>
        /// 5 → 6: a queued score keeps the two-player play it belongs to (PendingScoreUpload.Match*).
        /// CreateTable adds the two columns; the scores queued before read null and 0 there and go up
        /// as they were queued.
        /// </summary>
        static void AddScoreMatch(SQLiteConnection db) => db.CreateTable<PendingScoreUpload>();

        /// <summary>
        /// 6 → 7: a queued score keeps whether its two-player play was a remote one
        /// (PendingScoreUpload.MatchRemote). CreateTable adds the column; the scores queued before read
        /// false there, as they were: plays at one machine.
        /// </summary>
        static void AddRemoteMatch(SQLiteConnection db) => db.CreateTable<PendingScoreUpload>();

        /// <summary>
        /// 7 → 8: the offline store keeps the correction of the chart's OFFSET its server measured
        /// (CachedChart.MeasuredOffsetMs). CreateTable adds the column; the charts cached before read 0
        /// there and keep their own OFFSET offline until they are prepared online again.
        /// </summary>
        static void AddMeasuredOffset(SQLiteConnection db) => db.CreateTable<CachedChart>();

        public static int VersionOf(SQLiteConnection db) => db.ExecuteScalar<int>("PRAGMA user_version");

        /// <summary>Runs the steps an older file lacks and sets its version, in one transaction.</summary>
        void Migrate()
        {
            using var db = Open();
            if (VersionOf(db) >= Version) return;
            // IMMEDIATE takes the write lock before reading the version, so two games or threads opening
            // an old file one after the other run the steps once. A failed step leaves the transaction
            // open, and closing the connection rolls it back.
            db.Execute("BEGIN IMMEDIATE");
            int from = VersionOf(db);
            for (int version = from; version < Version; version++) Steps[version](db);
            if (from < Version) db.Execute("PRAGMA user_version = " + Version);
            db.Execute("COMMIT");
        }
    }
}

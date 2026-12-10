using System;
using System.Collections.Generic;
using SQLite;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The best score of each local chart and course (table BestScores), read into memory once.
    /// Only local charts belong here. Connections are short-lived; the song wheel reads the cache.
    /// </summary>
    public sealed class ScoreStore
    {
        [UnityEngine.Scripting.Preserve, Table("BestScores")]
        public sealed class Record
        {
            [PrimaryKey] public string key { get; set; }
            [Column("score")] public int score { get; set; }
            [Column("good")] public int good { get; set; }
            [Column("ok")] public int ok { get; set; }
            [Column("bad")] public int bad { get; set; }
            [Column("maxCombo")] public int maxCombo { get; set; }
            [Column("rolls")] public int rolls { get; set; }
            [Column("crown")] public Crown crown { get; set; }
            /// <summary>
            /// The best play's Ad-Libs and mines, this and the two below. Added later: GameDatabase's first
            /// step (sqlite-net's CreateTable) adds the columns to an older file, rows reading 0.
            /// </summary>
            [Column("adLibGood")] public int adLibGood { get; set; }
            [Column("adLibOk")] public int adLibOk { get; set; }
            [Column("mines")] public int mines { get; set; }
            /// <summary>An online best's rank as its server gave it (OnlineScore.ScoreRank); not stored.</summary>
            [Ignore] public ScoreRank? serverRank { get; set; }
        }

        static ScoreStore shared;
        readonly GameDatabase database;
        readonly Dictionary<string, Record> records = new Dictionary<string, Record>();
        /// <summary>Goes up with every save.</summary>
        public int Revision { get; private set; }
        public static ScoreStore Shared
        {
            get => shared ??= new ScoreStore(GameDatabase.DefaultPath);
            set => shared = value;
        }

        public ScoreStore(string path) : this(new GameDatabase(path)) { }

        public ScoreStore(GameDatabase database)
        {
            this.database = database;
            using var db = database.Open();
            foreach (var record in db.Table<Record>()) records[record.key] = record;
        }

        /// <summary>A server song's key (OnlineManager.SongKey): its bests are the server's, never stored here.</summary>
        public static bool IsOnlineKey(string key) => key != null && key.StartsWith("fanmade/", StringComparison.Ordinal);
        public static string Key(string chartKey, Difficulty difficulty) => chartKey + "/" + SongInfo.CourseName(difficulty);
        /// <summary>A local chart's best on a difficulty; null without one, and for a server song.</summary>
        public Record Get(string chartKey, Difficulty difficulty)
            => !IsOnlineKey(chartKey) && records.TryGetValue(Key(chartKey, difficulty), out var record) ? record : null;

        /// <summary>
        /// Keeps a recordable result of a local chart: the counts of the higher score, the better crown
        /// of the two. Sets result.PreviousBest to the score that stood before.
        /// </summary>
        public void Save(PlayResult result)
        {
            if (!result.IsRecordable || IsOnlineKey(result.ChartKey)) return;
            string key = Key(result.ChartKey, result.Difficulty);
            records.TryGetValue(key, out var best);
            result.PreviousBest = best?.score ?? 0;
            bool higher = best == null || result.Score > best.score;
            var next = new Record
            {
                key = key, score = higher ? result.Score : best.score, good = higher ? result.Good : best.good,
                ok = higher ? result.Ok : best.ok, bad = higher ? result.Bad : best.bad,
                maxCombo = higher ? result.MaxCombo : best.maxCombo, rolls = higher ? result.Rolls : best.rolls,
                adLibGood = higher ? result.AdLibGood : best.adLibGood, adLibOk = higher ? result.AdLibOk : best.adLibOk,
                mines = higher ? result.Mines : best.mines,
                crown = (Crown)Math.Max((int)(best?.crown ?? Crown.None), (int)result.StoredCrown),
            };
            using (var db = database.Open()) db.InsertOrReplace(next);
            records[key] = next;
            Revision++;
        }
    }
}

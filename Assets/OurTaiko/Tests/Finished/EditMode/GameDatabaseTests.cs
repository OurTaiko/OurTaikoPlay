using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using SQLite;

namespace OurTaiko.Tests
{
    public sealed class GameDatabaseTests
    {
        /// <summary>
        /// scores.sqlite3 as the game wrote it before the file had a version: each store's constructor
        /// ran sqlite-net's CreateTable for its own table (sqlite_master as that code made it).
        /// </summary>
        static readonly string[] Unversioned =
        {
            "CREATE TABLE \"AudioLevels\" (\n\"Hash\" varchar primary key not null ,\n\"Meter\" integer ,\n\"Peak\" float ,\n\"Loudness\" float ,\n\"Measured\" integer )",
            "CREATE TABLE \"BestScores\" (\n\"key\" varchar primary key not null ,\n\"score\" integer ,\n\"good\" integer ,\n\"ok\" integer ,\n\"bad\" integer ,\n\"maxCombo\" integer ,\n\"rolls\" integer ,\n\"crown\" integer ,\n\"adLibGood\" integer ,\n\"adLibOk\" integer ,\n\"mines\" integer )",
            "CREATE TABLE \"CachedCharts\" (\n\"Key\" varchar primary key not null ,\n\"Server\" varchar ,\n\"ServerUrl\" varchar ,\n\"ServerName\" varchar ,\n\"ServerGenre\" integer ,\n\"ChartId\" varchar ,\n\"ChartJson\" varchar ,\n\"Categories\" varchar ,\n\"TjaHash\" varchar ,\n\"TjaSize\" integer ,\n\"AudioHash\" varchar ,\n\"AudioSize\" integer ,\n\"AudioType\" varchar ,\n\"MovieHash\" varchar ,\n\"MovieSize\" integer ,\n\"PreviewHash\" varchar ,\n\"PreviewSize\" integer ,\n\"Cached\" integer )",
            "CREATE INDEX \"CachedCharts_Server\" on \"CachedCharts\"(\"Server\")",
            "CREATE TABLE \"DanAttempts\" (\n\"id\" integer primary key autoincrement not null ,\n\"courseKey\" varchar ,\n\"title\" varchar ,\n\"verdict\" integer ,\n\"score\" integer ,\n\"maxCombo\" integer ,\n\"gaugePoints\" float ,\n\"arrival\" integer ,\n\"playedAt\" integer ,\n\"songStats\" varchar ,\n\"gaugePercent\" integer )",
            "CREATE INDEX \"DanAttempts_courseKey\" on \"DanAttempts\"(\"courseKey\")",
            "CREATE TABLE \"PendingDanAttempts\" (\n\"Key\" varchar primary key not null ,\n\"Endpoint\" varchar ,\n\"Body\" varchar ,\n\"Rejected\" integer ,\n\"Created\" integer )",
            "CREATE INDEX \"PendingDanAttempts_Endpoint\" on \"PendingDanAttempts\"(\"Endpoint\")",
            "CREATE TABLE \"PendingScoreUploads\" (\n\"Key\" varchar primary key not null ,\n\"Endpoint\" varchar ,\n\"Body\" varchar ,\n\"Rejected\" integer ,\n\"ChartHash\" varchar ,\n\"AudioHash\" varchar ,\n\"Song\" varchar ,\n\"Created\" integer )",
            "CREATE INDEX \"PendingScoreUploads_Endpoint\" on \"PendingScoreUploads\"(\"Endpoint\")",
        };

        /// <summary>
        /// The tables of a version-4 file: the unversioned ones, since version 3 the offline store's
        /// lyric columns, last (where adding them to an older file puts them too), and since version 4
        /// the accounts' game settings (first by name).
        /// </summary>
        static readonly string[] VersionFour = new[] { "CREATE TABLE \"AccountSettings\" (\n\"UserId\" varchar primary key not null ,\n\"Settings\" varchar ,\n\"Fetched\" integer )" }
            .Concat(Unversioned.Select(sql => sql.StartsWith("CREATE TABLE \"CachedCharts\"", StringComparison.Ordinal)
                ? sql.Replace("\"Cached\" integer )", "\"Cached\" integer ,\n\"LyricsHash\" varchar ,\n\"LyricsSize\" integer ,\n\"LyricsFormat\" varchar )") : sql)).ToArray();

        /// <summary>The tables of a version-5 file: version 4's, and the offline store's background picture columns, last.</summary>
        static readonly string[] VersionFive = VersionFour.Select(sql => sql.StartsWith("CREATE TABLE \"CachedCharts\"", StringComparison.Ordinal)
            ? sql.Replace("\"LyricsFormat\" varchar )", "\"LyricsFormat\" varchar ,\n\"BgImageHash\" varchar ,\n\"BgImageSize\" integer )") : sql).ToArray();

        /// <summary>The tables of a version-6 file: version 5's, and a queued score's two-player play, last.</summary>
        static readonly string[] VersionSix = VersionFive.Select(sql => sql.StartsWith("CREATE TABLE \"PendingScoreUploads\"", StringComparison.Ordinal)
            ? sql.Replace("\"Created\" integer )", "\"Created\" integer ,\n\"MatchId\" varchar ,\n\"MatchSeat\" integer )") : sql).ToArray();

        /// <summary>The tables of a version-7 file: version 6's, and whether that play was a remote one, last.</summary>
        static readonly string[] VersionSeven = VersionSix.Select(sql => sql.StartsWith("CREATE TABLE \"PendingScoreUploads\"", StringComparison.Ordinal)
            ? sql.Replace("\"MatchSeat\" integer )", "\"MatchSeat\" integer ,\n\"MatchRemote\" integer )") : sql).ToArray();

        /// <summary>The tables a new file is made with: version 7's, and since version 8 the offline store's measured offset, last.</summary>
        static readonly string[] Current = VersionSeven.Select(sql => sql.StartsWith("CREATE TABLE \"CachedCharts\"", StringComparison.Ordinal)
            ? sql.Replace("\"BgImageSize\" integer )", "\"BgImageSize\" integer ,\n\"MeasuredOffsetMs\" float )") : sql).ToArray();

        static readonly string AudioHash = new string('a', 64);

        string root, path;
        [SetUp] public void SetUp() { root = Path.Combine(Path.GetTempPath(), "ourtaiko-database-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); path = Path.Combine(root, "scores.sqlite3"); }
        [TearDown] public void TearDown() { Directory.Delete(root, true); }

        [Test] public void UnversionedFileKeepsItsRowsAndEndsAtTheCurrentVersion()
        {
            using (var db = new SQLiteConnection(path))
            {
                foreach (string sql in Unversioned) db.Execute(sql);
                db.Execute("INSERT INTO BestScores (key, score, good, ok, bad, maxCombo, rolls, crown, adLibGood, adLibOk, mines) VALUES ('Local/Oni', 123456, 400, 20, 3, 410, 15, 2, 0, 0, 0)");
                db.Execute("INSERT INTO DanAttempts (courseKey, title, verdict, score, maxCombo, gaugePoints, arrival, playedAt, songStats, gaugePercent) VALUES ('course', '十段', 1, 900000, 800, 9500.5, 3, 1700000000, NULL, 0)");
                db.Execute("INSERT INTO PendingScoreUploads (Key, Endpoint, Body, Rejected, ChartHash, AudioHash, Song, Created) VALUES ('upload', 'server/account', '{\"score\":456789}', 0, NULL, NULL, NULL, 1)");
                db.Execute("INSERT INTO PendingDanAttempts (Key, Endpoint, Body, Rejected, Created) VALUES ('dan', 'server/account', '{\"verdict\":1}', 0, 2)");
                db.Execute("INSERT INTO CachedCharts (Key, Server, ChartId, ChartJson, TjaHash, TjaSize, AudioHash, AudioSize, Cached) VALUES ('server/chart', 'server', 'chart', '{}', 'tja', 10, 'audio', 20, 3)");
                db.Execute("INSERT INTO AudioLevels (Hash, Meter, Peak, Loudness, Measured) VALUES (?, ?, 0.5, -14.25, 4)", AudioHash, AudioLevel.MeterVersion);
                Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(0));
            }
            string before = Contents(path, "CachedCharts", "PendingScoreUploads");

            var database = new GameDatabase(path);
            using (var db = database.Open()) Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(GameDatabase.Version));
            Assert.That(Contents(path, "CachedCharts", "PendingScoreUploads", "AccountSettings"), Is.EqualTo(before), "The schema and every row stay as they were.");
            Assert.That(Columns(path, "AccountSettings"), Is.Not.Empty.And.EqualTo(Columns(NewFile(), "AccountSettings")), "The accounts' game settings are a table of their own.");
            using (var db = database.Open()) Assert.That(db.ExecuteScalar<int>("SELECT count(*) FROM AccountSettings"), Is.Zero);
            Assert.That(Columns(path, "CachedCharts"), Is.EqualTo(Columns(NewFile(), "CachedCharts")), "The offline store gains the lyric columns.");
            Assert.That(Columns(path, "PendingScoreUploads"), Is.EqualTo(Columns(NewFile(), "PendingScoreUploads")), "The queued scores gain the two-player play's columns.");
            Assert.That(new ScoreStore(database).Get("Local", Difficulty.Oni).score, Is.EqualTo(123456));
            Assert.That(new DanRecordStore(database).Get("course")?.Score, Is.EqualTo(900000));
            Assert.That(new PendingScoreQueue(database).Pending("server/account").Single().Body, Is.EqualTo("{\"score\":456789}"));
            Assert.That(new PendingDanQueue(database).Pending("server/account").Single().Body, Is.EqualTo("{\"verdict\":1}"));
            var cached = new OfflineChartStore(database).Get("server", "chart");
            Assert.That((cached.TjaSize, cached.LyricsHash, cached.LyricsFormat), Is.EqualTo((10L, (string)null, (string)null)));
            Assert.That(new AudioLevelStore(database).TryGet(AudioHash, out var level), Is.True);
            Assert.That(level.Loudness, Is.EqualTo(-14.25));

            byte[] migrated = File.ReadAllBytes(path);
            new GameDatabase(path);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(migrated), "Opening a current file again writes nothing.");
        }

        /// <summary>
        /// The game of early October 2026 (commits cdf32a83 to 7c03b27c) wrote user_version 1 itself, once
        /// it had read the scores.json of the game before it. Such a file said "version 1" before the
        /// tables had versions: the first step never ran for it, and a table no later game happened to
        /// make while each store still made its own (AudioLevels, unless the game was played between
        /// #114 and #142) was missing for good: "no such table: AudioLevels" at every song.
        /// </summary>
        [Test] public void AFileTheOctoberGameMarkedVersionOneGetsItsMissingTables()
        {
            using (var db = new SQLiteConnection(path))
            {
                db.Execute(Unversioned[1]);
                db.Execute("INSERT INTO BestScores (key, score, good, ok, bad, maxCombo, rolls, crown, adLibGood, adLibOk, mines) VALUES ('Local/Oni', 123456, 400, 20, 3, 410, 15, 2, 0, 0, 0)");
                db.Execute("PRAGMA user_version = 1");
            }

            var database = new GameDatabase(path);
            using (var db = database.Open())
            {
                Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(GameDatabase.Version));
                Assert.That(db.QueryScalars<string>("SELECT sql FROM sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite_%' ORDER BY name"),
                    Is.EqualTo(Current), "Every table is there, as a new file has them.");
            }
            Assert.That(new ScoreStore(database).Get("Local", Difficulty.Oni).score, Is.EqualTo(123456), "Its rows stay.");
            var levels = new AudioLevelStore(database);
            levels.Save(AudioHash, new AudioLevel(0.5f, -14.25));
            Assert.That(levels.TryGet(AudioHash, out var level), Is.True);
            Assert.That(level.Loudness, Is.EqualTo(-14.25));
        }

        [Test] public void NewFileHasTheCurrentTablesAtTheCurrentVersion()
        {
            var database = new GameDatabase(NewFile());
            using var db = database.Open();
            Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(GameDatabase.Version));
            Assert.That(db.QueryScalars<string>("SELECT sql FROM sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite_%' ORDER BY name"),
                Is.EqualTo(Current), "Table and column names are the format of shipped versions.");
        }

        /// <summary>Version 4: a file of version 3 keeps its rows and gains the accounts' game settings, empty.</summary>
        [Test] public void AVersionThreeFileGetsTheAccountSettings()
        {
            using (var db = new SQLiteConnection(path))
            {
                foreach (string sql in VersionFour.Where(sql => !sql.Contains("\"AccountSettings\""))) db.Execute(sql);
                db.Execute("INSERT INTO BestScores (key, score, good, ok, bad, maxCombo, rolls, crown, adLibGood, adLibOk, mines) VALUES ('Local/Oni', 123456, 400, 20, 3, 410, 15, 2, 0, 0, 0)");
                db.Execute("PRAGMA user_version = 3");
            }
            var database = new GameDatabase(path);
            using (var db = database.Open())
            {
                Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(GameDatabase.Version));
                Assert.That(db.QueryScalars<string>("SELECT name FROM sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite_%' ORDER BY name"),
                    Is.EqualTo(Names(NewFile())), "A new file's tables.");
            }
            // An added column is written in another form than CREATE TABLE writes it, so the columns are compared.
            foreach (string table in new[] { "AccountSettings", "CachedCharts" })
                Assert.That(Columns(path, table), Is.EqualTo(Columns(NewFile(), table)), table);
            Assert.That(new ScoreStore(database).Get("Local", Difficulty.Oni).score, Is.EqualTo(123456), "Its rows stay.");
            var store = new OnlineSettingsStore(database);
            string user = new string('a', 32);
            Assert.That(store.Get(user), Is.Null);
            store.Save(user, "{}");
            Assert.That(store.Get(user), Is.EqualTo("{}"));
        }

        /// <summary>Version 5: a file of version 4 keeps its cached charts, which gain the background picture columns empty.</summary>
        [Test] public void AVersionFourFileGetsTheBackgroundImageColumns()
        {
            using (var db = new SQLiteConnection(path))
            {
                foreach (string sql in VersionFour) db.Execute(sql);
                db.Execute("INSERT INTO CachedCharts (Key, Server, ChartId, ChartJson, TjaHash, TjaSize, AudioHash, AudioSize, MovieHash, MovieSize, LyricsHash, LyricsSize, LyricsFormat, Cached) VALUES ('server/chart', 'server', 'chart', '{}', 'tja', 10, 'audio', 20, 'movie', 30, 'lyrics', 40, '.lrc', 3)");
                db.Execute("PRAGMA user_version = 4");
            }
            var database = new GameDatabase(path);
            using (var db = database.Open())
            {
                Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(GameDatabase.Version));
                Assert.That(db.QueryScalars<string>("SELECT name FROM sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite_%' ORDER BY name"),
                    Is.EqualTo(Names(NewFile())), "A new file's tables.");
            }
            // An added column is written in another form than CREATE TABLE writes it, so the columns are compared.
            foreach (string table in new[] { "AccountSettings", "CachedCharts" })
                Assert.That(Columns(path, table), Is.EqualTo(Columns(NewFile(), table)), table);
            var store = new OfflineChartStore(database);
            var cached = store.Get("server", "chart");
            Assert.That((cached.LyricsFormat, cached.BgImageHash, cached.BgImageSize), Is.EqualTo((".lrc", (string)null, 0L)));
            cached.BgImageHash = "bgimage"; cached.BgImageSize = 50;
            store.Save(cached);
            Assert.That((store.Get("server", "chart").BgImageHash, store.Get("server", "chart").BgImageSize), Is.EqualTo(("bgimage", 50L)));
        }

        /// <summary>Version 6: a score queued by a version-5 game goes up as it was queued; the ones after it may name their two-player play.</summary>
        [Test] public void AVersionFiveFileGetsTheScoreMatchColumns()
        {
            using (var db = new SQLiteConnection(path))
            {
                foreach (string sql in VersionFive) db.Execute(sql);
                db.Execute("INSERT INTO PendingScoreUploads (Key, Endpoint, Body, Rejected, ChartHash, AudioHash, Song, Created) VALUES ('upload', 'server/account', '{\"good\":1}', 0, 'chart', 'audio', 'song', 1)");
                db.Execute("PRAGMA user_version = 5");
            }
            var database = new GameDatabase(path);
            using (var db = database.Open()) Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(GameDatabase.Version));
            Assert.That(Columns(path, "PendingScoreUploads"), Is.EqualTo(Columns(NewFile(), "PendingScoreUploads")));
            var queue = new PendingScoreQueue(database);
            var old = queue.Pending("server/account").Single();
            Assert.That((old.Body, old.ChartHash, old.AudioHash, old.Song, old.MatchId, old.MatchSeat), Is.EqualTo(("{\"good\":1}", "chart", "audio", "song", (string)null, 0)));
            var match = ScoreMatch.New().Second;
            queue.Enqueue("server/account", "matched", "{}", match: match);
            var matched = queue.Pending("server/account").Single(row => row.Key == "matched");
            Assert.That((matched.MatchId, matched.MatchSeat), Is.EqualTo((match.Id, 2)));
        }

        /// <summary>Version 7: the two-player plays a version-6 game queued were at one machine; the ones after it may be remote.</summary>
        [Test] public void AVersionSixFileGetsTheRemoteColumn()
        {
            using (var db = new SQLiteConnection(path))
            {
                foreach (string sql in VersionSix) db.Execute(sql);
                db.Execute("INSERT INTO PendingScoreUploads (Key, Endpoint, Body, Rejected, Created, MatchId, MatchSeat) VALUES ('upload', 'server/account', '{\"good\":1}', 0, 1, 'play', 2)");
                db.Execute("PRAGMA user_version = 6");
            }
            var database = new GameDatabase(path);
            using (var db = database.Open()) Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(GameDatabase.Version));
            Assert.That(Columns(path, "PendingScoreUploads"), Is.EqualTo(Columns(NewFile(), "PendingScoreUploads")));
            var queue = new PendingScoreQueue(database);
            var old = queue.Pending("server/account").Single();
            Assert.That((old.Body, old.MatchId, old.MatchSeat, old.MatchRemote), Is.EqualTo(("{\"good\":1}", "play", 2, false)));
            queue.Enqueue("server/account", "remote", "{}", match: new ScoreMatch("other", 1, remote: true));
            var remote = queue.Pending("server/account").Single(row => row.Key == "remote");
            Assert.That((remote.MatchId, remote.MatchSeat, remote.MatchRemote), Is.EqualTo(("other", 1, true)));
        }

        /// <summary>Version 8: a chart a version-7 game cached keeps its own OFFSET offline; one prepared since has its server's correction.</summary>
        [Test] public void AVersionSevenFileGetsTheMeasuredOffset()
        {
            using (var db = new SQLiteConnection(path))
            {
                foreach (string sql in VersionSeven) db.Execute(sql);
                db.Execute("INSERT INTO CachedCharts (Key, Server, ChartId, ChartJson, TjaHash, TjaSize, AudioHash, AudioSize, BgImageHash, BgImageSize, Cached) VALUES ('server/chart', 'server', 'chart', '{}', 'tja', 10, 'audio', 20, 'bgimage', 30, 3)");
                db.Execute("PRAGMA user_version = 7");
            }
            var database = new GameDatabase(path);
            using (var db = database.Open()) Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(GameDatabase.Version));
            Assert.That(Columns(path, "CachedCharts"), Is.EqualTo(Columns(NewFile(), "CachedCharts")));
            var store = new OfflineChartStore(database);
            var cached = store.Get("server", "chart");
            Assert.That((cached.BgImageHash, cached.MeasuredOffsetMs), Is.EqualTo(("bgimage", 0f)));
            cached.MeasuredOffsetMs = -5.6f;
            store.Save(cached);
            Assert.That(store.Get("server", "chart").MeasuredOffsetMs, Is.EqualTo(-5.6f));
        }

        /// <summary>Version 3: a file of version 2 keeps its cached charts, which gain the lyric columns empty.</summary>
        [Test] public void AVersionTwoFileGetsTheLyricColumns()
        {
            using (var db = new SQLiteConnection(path))
            {
                foreach (string sql in Unversioned) db.Execute(sql);
                db.Execute("INSERT INTO CachedCharts (Key, Server, ChartId, ChartJson, TjaHash, TjaSize, AudioHash, AudioSize, MovieHash, MovieSize, Cached) VALUES ('server/chart', 'server', 'chart', '{}', 'tja', 10, 'audio', 20, 'movie', 30, 3)");
                db.Execute("PRAGMA user_version = 2");
            }
            var database = new GameDatabase(path);
            using (var db = database.Open()) Assert.That(GameDatabase.VersionOf(db), Is.EqualTo(GameDatabase.Version));
            Assert.That(Columns(path, "CachedCharts"), Is.EqualTo(Columns(NewFile(), "CachedCharts")));
            var store = new OfflineChartStore(database);
            var cached = store.Get("server", "chart");
            Assert.That((cached.MovieHash, cached.MovieSize, cached.LyricsHash, cached.LyricsSize), Is.EqualTo(("movie", 30L, (string)null, 0L)));
            cached.LyricsHash = "lyrics"; cached.LyricsSize = 40; cached.LyricsFormat = ".lrc";
            store.Save(cached);
            Assert.That(store.Get("server", "chart").LyricsFormat, Is.EqualTo(".lrc"));
        }

        /// <summary>A file the current game makes, for comparing a migrated one with.</summary>
        string NewFile()
        {
            string file = Path.Combine(root, "new", "scores.sqlite3");
            new GameDatabase(file);
            return file;
        }

        static string[] Names(string path)
        {
            using var db = new SQLiteConnection(path);
            return db.QueryScalars<string>("SELECT name FROM sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite_%' ORDER BY name").ToArray();
        }

        static string[] Columns(string path, string table)
        {
            using var db = new SQLiteConnection(path);
            return db.GetTableInfo(table).Select(c => c.Name).ToArray();
        }

        /// <summary>
        /// Every table's and index's SQL, then every table's rows; without the tables of `skip` (those a
        /// step changes or adds).
        /// </summary>
        static string Contents(string path, params string[] skip)
        {
            using var db = new SQLiteConnection(path);
            string skipped = string.Join(", ", skip.Select(table => "'" + table + "'"));
            var lines = new List<string>(db.QueryScalars<string>("SELECT type || ' ' || name || ' ' || coalesce(sql, '') FROM sqlite_master WHERE tbl_name NOT IN (" + skipped + ") ORDER BY name"));
            foreach (string table in db.QueryScalars<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT IN (" + skipped + ") ORDER BY name"))
            {
                string columns = string.Join(" || ',' || ", db.GetTableInfo(table).Select(c => "quote(\"" + c.Name + "\")"));
                lines.AddRange(db.QueryScalars<string>("SELECT '" + table + ": ' || " + columns + " FROM \"" + table + "\" ORDER BY rowid"));
            }
            return string.Join("\n", lines);
        }
    }
}

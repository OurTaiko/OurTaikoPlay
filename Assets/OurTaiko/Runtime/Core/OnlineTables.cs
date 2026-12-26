using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SQLite;

namespace OurTaiko.Online
{
    // OurTaiko.Online's tables in scores.sqlite3. Their rows are part of the file's format, which
    // GameDatabase owns, so they are declared here beside it; the queries stay with their stores in
    // OurTaiko.Online (PendingScoreQueue, PendingDanQueue, OfflineChartStore, AudioLevelStore).

    /// <summary>A score waiting for its server (PendingScoreQueue).</summary>
    [UnityEngine.Scripting.Preserve, Table("PendingScoreUploads")]
    public sealed class PendingScoreUpload
    {
        [PrimaryKey] public string Key { get; set; }
        [Indexed] public string Endpoint { get; set; }
        [Column("Body")] public string Body { get; set; }
        [Column("Rejected")] public bool Rejected { get; set; }
        /// <summary>
        /// The played block's content hash (rows queued before 2026-10-23 have the TJA file hash
        /// in the old TjaHash column instead and are rejected).
        /// </summary>
        public string ChartHash { get; set; }
        public string AudioHash { get; set; }
        /// <summary>The played song; null in rows queued before bodies named only the block.</summary>
        public string Song { get; set; }
        [Column("Created")] public long Created { get; set; }
        /// <summary>
        /// The two-player play it is one of the two scores of (ScoreMatch): the id both rows share and
        /// this one's seat, 1 or 2; null and 0 for any other score (version 6 of the file; last, where
        /// adding them to an older file puts them). Not in Body, which is fixed before it is known
        /// whether the server takes them (OnlineEndpoint.TakesScoreMatches).
        /// </summary>
        public string MatchId { get; set; }
        public int MatchSeat { get; set; }
        /// <summary>
        /// That play was a remote one (ScoreMatch.Remote; version 7 of the file). Such a score only goes to a
        /// server that takes them (OnlineEndpoint.TakesRemoteScoreMatches), and waits here until it does.
        /// </summary>
        public bool MatchRemote { get; set; }
    }

    /// <summary>A 段位 attempt waiting for its server (PendingDanQueue).</summary>
    [UnityEngine.Scripting.Preserve, Table("PendingDanAttempts")]
    public sealed class PendingDanAttempt
    {
        [PrimaryKey] public string Key { get; set; }
        [Indexed] public string Endpoint { get; set; }
        public string Body { get; set; }
        public bool Rejected { get; set; }
        public long Created { get; set; }
    }

    /// <summary>A chart cached for offline play (OfflineChartStore).</summary>
    [UnityEngine.Scripting.Preserve, Table("CachedCharts")]
    public sealed class CachedChart
    {
        /// <summary>Server + "/" + ChartId.</summary>
        [PrimaryKey] public string Key { get; set; }
        /// <summary>The endpoint the chart came through (OnlineEndpoint.Id), its API root and its name then.</summary>
        [Indexed] public string Server { get; set; }
        public string ServerUrl { get; set; }
        public string ServerName { get; set; }
        /// <summary>
        /// The server's own folder board then (OnlineEndpoint.GenreFrame); 0 in entries cached
        /// before servers named one.
        /// </summary>
        public int ServerGenre { get; set; }
        public string ChartId { get; set; }
        /// <summary>GET /api/v2/charts/{id} as received; OnlineChart.From reads it back.</summary>
        public string ChartJson { get; set; }
        /// <summary>
        /// [{"id","title","genre","titleTranslations"}] in catalog order: the categories the chart
        /// was listed under. Entries cached before categories had translations have none.
        /// </summary>
        public string Categories { get; set; }
        public string TjaHash { get; set; }
        public long TjaSize { get; set; }
        public string AudioHash { get; set; }
        public long AudioSize { get; set; }
        /// <summary>The manifest's audio content type (audio/ogg or audio/mpeg): the playable copy's WAVE name.</summary>
        public string AudioType { get; set; }
        /// <summary>
        /// The background movie's object when the manifest named one; null otherwise. It plays offline
        /// only if it was cached while online.
        /// </summary>
        public string MovieHash { get; set; }
        public long MovieSize { get; set; }
        /// <summary>The preview excerpt earlier versions downloaded; no longer used, but a column of their files.</summary>
        public string PreviewHash { get; set; }
        public long PreviewSize { get; set; }
        public long Cached { get; set; }
        /// <summary>
        /// The lyric file's object and the extension of its format, as the movie's are kept (version 3
        /// of the file; last, where adding them to an older file puts them).
        /// </summary>
        public string LyricsHash { get; set; }
        public long LyricsSize { get; set; }
        public string LyricsFormat { get; set; }
        /// <summary>
        /// The background picture's (BGIMAGE) object, as the movie's is kept (version 5 of the file;
        /// last, where adding them to an older file puts them).
        /// </summary>
        public string BgImageHash { get; set; }
        public long BgImageSize { get; set; }
        /// <summary>
        /// OnlineChart.MeasuredOffsetMs, as the server gave it (version 8 of the file; last, where adding
        /// it to an older file puts it). The audio's level is in AudioLevels.
        /// </summary>
        public float MeasuredOffsetMs { get; set; }

        /// <summary>The chart as the server described it when it was cached; throws OnlineException on a damaged row.</summary>
        public OnlineChart ToChart()
        {
            var chart = OnlineChart.From(Json.Parse(ChartJson ?? ""), Server);
            chart.AudioName = AudioType == "audio/ogg" ? "audio.ogg" : "audio.mp3";
            chart.MeasuredOffsetMs = MeasuredOffsetMs;
            var categories = CategoryList();
            if (categories.Count > 0) { chart.Category = categories[0].Name.Default; chart.Genre = categories[0].Genre; }
            return chart;
        }

        /// <summary>The categories the chart was listed under; empty for one found by search only, or a damaged row.</summary>
        public IReadOnlyList<(string Id, OnlineTitle Name, string Genre)> CategoryList()
        {
            var list = new List<(string, OnlineTitle, string)>();
            JArray values;
            try { values = string.IsNullOrEmpty(Categories) ? null : JArray.Parse(Categories); }
            catch (Newtonsoft.Json.JsonException) { return list; }
            if (values == null) return list;
            foreach (var value in values)
            {
                if (!(value is JObject category) || category["id"]?.Type != JTokenType.String) continue;
                string title = category["title"]?.Type == JTokenType.String ? (string)category["title"] : "";
                string genre = category["genre"]?.Type == JTokenType.String ? (string)category["genre"] : "";
                list.Add(((string)category["id"], new OnlineTitle(title, category["titleTranslations"]), genre));
            }
            return list;
        }
    }

    /// <summary>The level of a server song's full audio (AudioLevelStore).</summary>
    [UnityEngine.Scripting.Preserve, Table("AudioLevels")]
    public sealed class AudioLevelRecord
    {
        [PrimaryKey] public string Hash { get; set; }
        public int Meter { get; set; }
        public float Peak { get; set; }
        /// <summary>Integrated LUFS; null when unmeasurable (silent or under 400 ms).</summary>
        public double? Loudness { get; set; }
        public long Measured { get; set; }
    }

    /// <summary>What the site last said of an account's own game settings (OnlineSettingsStore).</summary>
    [UnityEngine.Scripting.Preserve, Table("AccountSettings")]
    public sealed class CachedAccountSettings
    {
        /// <summary>The account center's user id.</summary>
        [PrimaryKey] public string UserId { get; set; }
        /// <summary>The "settings" object of GET /api/v2/game/settings as received; PlayerGameSettings.Read reads it back.</summary>
        public string Settings { get; set; }
        public long Fetched { get; set; }
    }
}

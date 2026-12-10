using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// One recorded play on a server's public replay list (GET /api/v2/replays): the play's block
    /// and score, the song, and who played it.
    /// </summary>
    public sealed class OnlineReplay
    {
        /// <summary>The endpoint's Id, as OnlineChart.Server.</summary>
        public string Server = "", ServerName = "";
        public string ScoreId = "", UserId = "", SongId = "", Course = "Oni", Side = "single";
        public string Title = "", Subtitle = "", Nickname = "";
        public long DifficultyId, Score;
        public int Level, Good, Ok, Bad, MaxCombo, ClearStatus;
        public bool IsLatest;
        public DateTime SubmittedAt;

        /// <summary>
        /// A row of the server's list as the game keeps it;
        /// null for a row this version cannot play (an unknown course or side, an unusable id): the
        /// list skips it.
        /// </summary>
        public static OnlineReplay From(JToken v, OnlineEndpoint endpoint)
        {
            var r = new OnlineReplay
            {
                Server = endpoint.Id, ServerName = endpoint.Config.DisplayName,
                ScoreId = Json.Str(v, "id"), UserId = Json.Str(v, "userId"), SongId = Json.Str(v, "songId"),
                Course = Json.Str(v, "course"), Side = Json.Str(v, "side"),
                Title = Json.Str(v, "title"), Subtitle = Json.Str(v, "subtitle"), Nickname = Json.Str(v, "nickname"),
                DifficultyId = Json.Number(v, "difficultyId"), Score = Json.Number(v, "score"),
                Level = (int)Json.Number(v, "level"), Good = (int)Json.Number(v, "good"), Ok = (int)Json.Number(v, "ok"),
                Bad = (int)Json.Number(v, "bad"), MaxCombo = (int)Json.Number(v, "max_combo"), ClearStatus = (int)Json.Number(v, "ClearStatus"),
                IsLatest = v?["isLatest"]?.Type == JTokenType.Boolean && (bool)v["isLatest"],
            };
            if (v?["submittedAt"] is JValue at && at.Value is DateTime time) r.SubmittedAt = time.ToUniversalTime();
            else if (DateTime.TryParse(Json.Str(v, "submittedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)) r.SubmittedAt = parsed;
            if (!SafeId(r.ScoreId) || !Json.ChartId(r.SongId) || SongInfo.DifficultyOf(r.Course) == null
                || (r.Side != "single" && r.Side != "p1" && r.Side != "p2")) return null;
            return r;
        }

        /// <summary>A score id goes into a request path: letters, digits, '-' and '_' only.</summary>
        static bool SafeId(string s) => s.Length > 0 && s.Length <= 64 && s.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '_'));
    }

    /// <summary>One server's page of the replay list, or why it could not be read (Error).</summary>
    public sealed class OnlineReplayPage
    {
        public OnlineEndpoint Endpoint;
        public readonly List<OnlineReplay> Items = new List<OnlineReplay>();
        public int Page, Total, PageSize;
        public string Error;
        public bool HasMore => Error == null && Page * PageSize < Total;
    }

    public sealed partial class OnlineClient
    {
        /// <summary>
        /// A page of every connected server's replay list, each on its own: one failure never discards
        /// the other servers' rows.
        /// </summary>
        /// <param name="sort">recent or score.</param>
        /// <param name="categoryId">A catalog category's id: narrows to that category's songs.</param>
        public Task<OnlineReplayPage[]> ReplaysAsync(int page, string sort = "recent", CancellationToken cancel = default, string server = null, string categoryId = null)
            => Task.WhenAll(Endpoints.Where(e => e.IsConnected && (server == null || e.Id == server)).Select(e => ReplayPageAsync(e, page, sort, categoryId, cancel)));

        async Task<OnlineReplayPage> ReplayPageAsync(OnlineEndpoint endpoint, int page, string sort, string categoryId, CancellationToken cancel)
        {
            var result = new OnlineReplayPage { Endpoint = endpoint, Page = page };
            await endpoint.Transport.WaitAsync(cancel);
            try
            {
                string path = "/api/v2/replays?page=" + page + "&sort=" + Uri.EscapeDataString(sort);
                if (!string.IsNullOrEmpty(categoryId)) path += "&categoryId=" + Uri.EscapeDataString(categoryId);
                var reply = Json.Parse(await endpoint.RequestAsync(path, cancel: cancel));
                if (!(reply["items"] is JArray items)) throw new OnlineException("API_REPLAY_INVALID");
                result.Total = (int)Json.Number(reply, "total");
                result.PageSize = Math.Max(1, (int)Json.Number(reply, "pageSize"));
                int skipped = 0;
                foreach (var value in items)
                {
                    var replay = OnlineReplay.From(value, endpoint);
                    if (replay != null) result.Items.Add(replay); else skipped++;
                }
                if (skipped > 0) Log.Warn("Online", endpoint.Config.DisplayName + ": skipped " + skipped + " replay rows this version cannot read.");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (HttpStatusException error) when (error.Status == 404) { result.Error = L10n.Get("Online", "replays.noList"); result.Items.Clear(); }
            catch (Exception error) { result.Error = error.Message; result.Items.Clear(); }
            finally { endpoint.Transport.Release(); }
            return result;
        }

        /// <summary>
        /// The listed play's recording (GET /api/v2/scores/{id}/replay). Refused when it was played on
        /// files the song has replaced since, or on another song.
        /// </summary>
        public async Task<PlayRecord> ReplayRecordAsync(OnlineReplay replay, CancellationToken cancel = default)
        {
            var endpoint = ConnectedEndpoint(replay.Server) ?? throw new OnlineException("SERVER_NOT_CONNECTED");
            JObject reply;
            await endpoint.Transport.WaitAsync(cancel);
            try { reply = Json.Parse(await endpoint.RequestAsync("/api/v2/scores/" + replay.ScoreId + "/replay", cancel: cancel)); }
            catch (HttpStatusException error) when (error.Status == 404) { throw new OnlineException("REPLAY_NOT_FOUND"); }
            finally { endpoint.Transport.Release(); }
            var score = reply["score"];
            if (Json.Str(score, "id") != replay.ScoreId || Json.Str(score, "songId") != replay.SongId
                || Json.Str(score, "course") != replay.Course || Json.Str(score, "side") != replay.Side) throw new OnlineException("API_REPLAY_INVALID");
            if (score?["isLatest"]?.Type != JTokenType.Boolean || !(bool)score["isLatest"]) throw new OnlineException("REPLAY_OUTDATED");
            return PlayRecord.FromJson(reply["replay"]) ?? throw new OnlineException("REPLAY_UNREADABLE");
        }

        /// <summary>
        /// The listed play's song: from the server's song list, else described by the server (a
        /// published song outside every category). null when the song has no playable block left.
        /// </summary>
        public async Task<OnlineChart> ReplayChartAsync(OnlineReplay replay, CancellationToken cancel = default)
        {
            var known = Chart(replay.Server, replay.SongId);
            if (known != null) return known;
            var endpoint = ConnectedEndpoint(replay.Server) ?? throw new OnlineException("SERVER_NOT_CONNECTED");
            await endpoint.Transport.WaitAsync(cancel);
            try
            {
                var chart = OnlineChart.From(Json.Parse(await endpoint.RequestAsync("/api/v2/charts/" + replay.SongId + "?by=id", cancel: cancel)), endpoint.Id);
                return chart.IsPlayable ? chart : null;
            }
            catch (HttpStatusException error) when (error.Status == 404) { return null; }
            finally { endpoint.Transport.Release(); }
        }
    }
}

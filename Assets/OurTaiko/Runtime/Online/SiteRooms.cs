using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// What the site's room servers (マルチ演奏's, remote two-player play's, world mode's) have in common on the
    /// game's side: the site's sources and the song a room names, whose session signs in, and where
    /// the site says the server is. Each keeps its own exception, made by `fail` from a code and what
    /// caused it. Main thread only.
    /// </summary>
    public static class SiteRooms
    {
        /// <summary>The built-in servers that are sources of the site: the site's sign-in is theirs.</summary>
        static List<OnlineEndpoint> Endpoints()
        {
            var client = OnlineManager.Instance != null ? OnlineManager.Instance.Client : null;
            return client == null ? new List<OnlineEndpoint>() : client.Endpoints.Where(e => e.Config.site.Length > 0).ToList();
        }

        /// <summary>The site's source a server is ("fanmade", "official"), and the server of a source.</summary>
        public static string SourceOf(string server)
            => Endpoints().FirstOrDefault(e => e.Id == server)?.Config.SourceId ?? "";
        public static OnlineEndpoint EndpointOf(string source)
            => string.IsNullOrEmpty(source) ? null : Endpoints().FirstOrDefault(e => e.Config.SourceId == source);

        /// <summary>Whether the leading player is signed in to the site (rooms need an account).</summary>
        public static bool IsSignedIn
        {
            get
            {
                int seat = SceneSwitcher.EnsureInstance().Lead.Index();
                return Endpoints().Any(e => e.Seats[seat].IsAuthenticated);
            }
        }

        /// <summary>
        /// The game session of the leading player's account on the site. SIGN_IN_REQUIRED without
        /// an account; AUTH_REQUIRED when a new session cannot be had.
        /// </summary>
        /// <param name="renew">Trades the saved session for a new one first.</param>
        public static async Task<string> SessionAsync(bool renew, Func<string, Exception, Exception> fail, CancellationToken cancel)
        {
            int index = SceneSwitcher.EnsureInstance().Lead.Index();
            var seat = Endpoints().Select(e => e.Seats[index]).FirstOrDefault(s => s.IsAuthenticated);
            if (seat == null) throw fail("SIGN_IN_REQUIRED", null);
            if (!renew) return seat.Token;
            // One session is good for every source of the site: they share it (GameSession).
            var session = seat.Session;
            if (session == null || !session.CanRenew) throw fail("AUTH_REQUIRED", null);
            try { return await session.RenewAsync(null, cancel); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { throw fail("AUTH_REQUIRED", error); }
        }

        /// <summary>
        /// Where the site says a room server is, and the version of its protocol to speak: the newest
        /// both know. NOT_AVAILABLE when the site has none, UPDATE_REQUIRED when the oldest version it
        /// accepts is newer than this game's, SERVER_UNREACHABLE when the site does not answer.
        /// </summary>
        /// <param name="path">The site's route that names it ("/api/v2/game/multiplay").</param>
        /// <param name="protocol">The newest version this game speaks.</param>
        public static async Task<(string Url, int Protocol)> FindAsync(string path, int protocol, Func<string, Exception, Exception> fail, CancellationToken cancel)
        {
            var (url, spoken, _) = await AskAsync(path, protocol, fail, cancel);
            return (url, spoken);
        }

        /// <summary>FindAsync with the whole of the site's answer, for a server it says more of.</summary>
        public static async Task<(string Url, int Protocol, JObject Reply)> AskAsync(string path, int protocol, Func<string, Exception, Exception> fail, CancellationToken cancel)
        {
            var endpoint = Endpoints().FirstOrDefault() ?? throw fail("NOT_AVAILABLE", null);
            JObject reply;
            try { reply = Json.Parse(await endpoint.SiteRequestAsync(path, cancel)); }
            catch (HttpStatusException error) when (error.Status == 404) { throw fail("NOT_AVAILABLE", error); }
            catch (OperationCanceledException) { throw; }
            catch (OnlineException error) { throw fail("SERVER_UNREACHABLE", error); }
            string url = reply["url"]?.Type == JTokenType.String ? ((string)reply["url"]).Trim().TrimEnd('/') : "";
            if (url.Length == 0) throw fail("NOT_AVAILABLE", null);
            // protocol is the oldest version a game may speak, maxProtocol the newest the server
            // does (a server that names only the one speaks that one).
            int oldest = reply["protocol"]?.Type == JTokenType.Integer ? (int)reply["protocol"] : 1;
            if (oldest > protocol) throw fail("UPDATE_REQUIRED", null);
            int newest = reply["maxProtocol"]?.Type == JTokenType.Integer ? (int)reply["maxProtocol"] : oldest;
            return (url, Math.Max(1, Math.Min(protocol, newest)), reply);
        }

        /// <summary>
        /// A request to the site as the leading player. SIGN_IN_REQUIRED without an account,
        /// AUTH_REQUIRED when the sign-in is no longer good, the site's own code when it says no,
        /// SERVER_UNREACHABLE when it does not answer.
        /// </summary>
        /// <param name="method">null is GET, or POST with a body.</param>
        public static async Task<JObject> RequestAsync(string path, string body, HttpMethod method, Func<string, Exception, Exception> fail, CancellationToken cancel)
        {
            int seat = SceneSwitcher.EnsureInstance().Lead.Index();
            var endpoint = Endpoints().FirstOrDefault(e => e.Seats[seat].IsAuthenticated) ?? throw fail("SIGN_IN_REQUIRED", null);
            try { return Json.Parse(await endpoint.AuthorizedSiteAsync(path, seat, cancel, body, method)); }
            catch (OperationCanceledException) { throw; }
            catch (HttpStatusException error) when (error.Status == 401) { throw fail("AUTH_REQUIRED", error); }
            catch (HttpStatusException error) when (!string.IsNullOrEmpty(error.ErrorCode)) { throw fail(error.ErrorCode, error); }
            catch (OnlineException error) { throw fail("SERVER_UNREACHABLE", error); }
        }

        /// <summary>
        /// A room's song as one of the game's online songs. The room sends the chart as its source
        /// describes it, so a song outside the lists the game loaded is known too. SOURCE_UNKNOWN or
        /// CHART_NOT_FOUND when it cannot be had.
        /// </summary>
        /// <param name="chartJson">What the room sent; empty: the chart is looked up in the loaded lists.</param>
        public static SongDefinition SongOf(string source, string chartId, string chartJson, Func<string, Exception, Exception> fail)
        {
            var endpoint = EndpointOf(source) ?? throw fail("SOURCE_UNKNOWN", null);
            var online = OnlineManager.EnsureInstance();
            var chart = chartJson.Length > 0 ? OnlineChart.From(Json.Parse(chartJson), endpoint.Id) : online.Client?.Chart(endpoint.Id, chartId);
            if (chart == null || chart.Id != chartId || !chart.IsPlayable) throw fail("CHART_NOT_FOUND", null);
            return online.SearchSong(chart) ?? throw fail("CHART_NOT_FOUND", null);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// A game session traded for a seat's account at the OurTaiko account center: the bearer token,
    /// which lives only in memory, and the trade that replaces it when a server refuses it. The
    /// servers that are sources of one site share one, so a trade by any of them serves them all.
    /// </summary>
    public sealed class GameSession
    {
        readonly Func<CancellationToken, Task<string>> trade;
        readonly SemaphoreSlim renewing = new SemaphoreSlim(1, 1);
        volatile string token;

        public string Token => token;
        /// <summary>False for a session nothing can replace: a refusal is then the caller's to handle.</summary>
        public bool CanRenew => trade != null;

        public GameSession(string token, Func<CancellationToken, Task<string>> trade)
        {
            if (!Json.HexId(token ?? "", 64)) throw new OnlineException("API_TOKEN_INVALID");
            this.token = token;
            this.trade = trade;
        }

        /// <summary>
        /// Trades for a new session and returns it.
        /// </summary>
        /// <param name="refused">
        /// The token a server turned down:
        /// requests refused at the same time trade once, the later ones take what the first got.
        /// null trades regardless.
        /// </param>
        public async Task<string> RenewAsync(string refused, CancellationToken cancel)
        {
            if (trade == null) throw new OnlineException("API_TOKEN_INVALID");
            await renewing.WaitAsync(cancel);
            try
            {
                if (refused != null && token != refused) return token;
                string renewed = await trade(cancel);
                if (!Json.HexId(renewed ?? "", 64)) throw new OnlineException("API_TOKEN_INVALID");
                return token = renewed;
            }
            finally { renewing.Release(); }
        }

        /// <summary>
        /// Sends a request with the session. One the server refuses (HTTP 401) is sent once more
        /// with a session traded anew.
        /// </summary>
        public async Task<T> SendAsync<T>(Func<string, Task<T>> send, CancellationToken cancel)
        {
            string used = token;
            try { return await send(used); }
            catch (HttpStatusException error) when (error.Status == 401 && CanRenew)
            {
                return await send(await RenewAsync(used, cancel));
            }
        }
    }

    /// <summary>
    /// A player signed in to one server: 1P (seat 0) or 2P (seat 1), with the game session its
    /// requests are sent with.
    /// </summary>
    public sealed class OnlineSeat
    {
        internal GameSession Session;
        internal string Token => Session?.Token ?? "";
        public bool IsAuthenticated { get; internal set; }
        public string Nickname { get; internal set; } = "";
        /// <summary>The account center's user id.</summary>
        public string UserId { get; internal set; } = "";
        /// <summary>Account scores from GET /game/scores, kept only while signed in.</summary>
        internal readonly List<OnlineScore> Scores = new List<OnlineScore>();
        internal readonly Dictionary<string, OnlineScore> Best = new Dictionary<string, OnlineScore>();
        public int ScoreCount => Scores.Count;

        /// <summary>Makes the score the best of its song and block when it beats the one kept.</summary>
        internal void IndexScore(OnlineScore score)
        {
            var key = OnlineEndpoint.ScoreKey(score.Song, score.Difficulty);
            // A score of the song's current files comes before any score of replaced ones.
            if (!Best.TryGetValue(key, out var best) || (score.IsLatest && !best.IsLatest)
                || (score.IsLatest == best.IsLatest && score.Score > best.Score)) Best[key] = score;
        }

        internal void SignOut()
        {
            Session = null; IsAuthenticated = false; Nickname = ""; UserId = "";
            Scores.Clear(); Best.Clear();
        }
    }

    /// <summary>
    /// One server (fanmade.cpp Endpoint + request/authorized), on the game's one HttpClient
    /// (OurTaikoHttpClient: redirects refused, TLS verified, no proxy, the environment's included),
    /// with a seat per player.
    /// </summary>
    public sealed partial class OnlineEndpoint
    {
        public const long DefaultLimit = 64L * 1024 * 1024;
        public const int SeatCount = 2;
        public readonly ServerConfig Config;
        /// <summary>
        /// sha256(base_url + "\n"): what the server's charts and offline cache are kept under. Of the
        /// address the server is known by, not of where its API is (ServerConfig.BuiltIn).
        /// </summary>
        public readonly string Id;
        /// <summary>What 1P's pending scores are queued under (AccountIdOf(0)).</summary>
        public string AccountId => AccountIdOf(0);
        public bool IsConnected { get; internal set; }
        /// <summary>Whether 1P's seat is signed in.</summary>
        public bool IsAuthenticated => Seats[0].IsAuthenticated;
        public int ChartCount { get; internal set; } = -1;
        /// <summary>
        /// The bar_genre frame (0-12) the catalog names for this server's own song-select folder
        /// ("genreFrame"); 0, the default yellow, when it names none.
        /// </summary>
        public int GenreFrame { get; internal set; }
        /// <summary>
        /// Whether the catalog says a score may name its two-player play ("scoreMatchVersion" 1). A
        /// server that does not refuses such a score, so it is sent without. False too once the server
        /// answered 400 to one, until the next catalog.
        /// </summary>
        public bool TakesScoreMatches { get; internal set; }
        /// <summary>
        /// Whether the catalog says such a play may be a remote one ("remoteScoreMatchVersion" 1). A remote
        /// play's score is never sent without saying so: until the server takes it, it waits.
        /// </summary>
        public bool TakesRemoteScoreMatches { get; internal set; }
        /// <summary>
        /// The keys of the queued remote scores the server answered 400 to since its last catalog. Whether it
        /// no longer knows the field or the score itself is wrong cannot be told, so they wait for the next one.
        /// </summary>
        internal readonly HashSet<string> RefusedRemoteScores = new HashSet<string>();
        public readonly OnlineSeat[] Seats = { new OnlineSeat(), new OnlineSeat() };
        /// <summary>
        /// The account center the catalog names ("sso"), and this service's name there; empty when
        /// the catalog names none, and nobody can sign in.
        /// </summary>
        public string SsoIssuer { get; internal set; } = "";
        public string SsoService { get; internal set; } = "";
        /// <summary>Serializes HTTP per endpoint, like the C++ http_mutex.</summary>
        internal readonly SemaphoreSlim Transport = new SemaphoreSlim(1, 1);


        /// <summary>
        /// The key a seat's pending scores are queued under: its account center user on this server
        /// (the server's Id for a seat that is not signed in, which queues nothing).
        /// </summary>
        public string AccountIdOf(int seat)
        {
            string user = Seats[seat].UserId;
            return Sha256Hex(Encoding.UTF8.GetBytes(Config.baseUrl + "\n" + (user.Length > 0 ? "sso:" + user : "")));
        }

        public OnlineEndpoint(ServerConfig config)
        {
            Config = new ServerConfig { name = config.name ?? "", baseUrl = (config.baseUrl ?? "").TrimEnd('/'), api = (config.api ?? "").TrimEnd('/'),
                site = (config.site ?? "").TrimEnd('/') };
            Id = Sha256Hex(Encoding.UTF8.GetBytes(Config.baseUrl + "\n"));
        }

        /// <summary>The bytes' SHA-256 in lowercase hex.</summary>
        public static string Sha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(bytes);
            var hex = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) hex.Append(b.ToString("x2"));
            return hex.ToString();
        }

        /// <summary>
        /// Whether the server's addresses (its base URL, and its API's and site's when given) are
        /// well-formed http or https ones without query, fragment, credentials or spaces.
        /// </summary>
        public bool HasValidUrl()
        {
            return Valid(Config.baseUrl) && (Config.api.Length == 0 || Valid(Config.api)) && (Config.site.Length == 0 || Valid(Config.site));
            static bool Valid(string url) => (url.StartsWith("http://", StringComparison.Ordinal) || url.StartsWith("https://", StringComparison.Ordinal))
                && url.IndexOfAny(new[] { '?', '#', '@', ' ', '\r', '\n' }) < 0 && Uri.IsWellFormedUriString(url, UriKind.Absolute);
        }

        /// <summary>
        /// A seat signed in with a game session traded for its OurTaiko account (user id and
        /// nickname from the account center). Scores kept of another user are dropped.
        /// </summary>
        internal void UseAccount(int seat, GameSession session, string userId, string nickname)
        {
            var s = Seats[seat];
            if (s.UserId != userId) { s.Scores.Clear(); s.Best.Clear(); }
            s.Session = session ?? throw new ArgumentNullException(nameof(session));
            s.UserId = userId ?? ""; s.Nickname = nickname ?? ""; s.IsAuthenticated = true;
        }

        /// <summary>
        /// A request with a seat's token. An expired token is traded for once more and the request
        /// repeated.
        /// </summary>
        /// <param name="method">null is GET, or POST with a body.</param>
        public async Task<string> AuthorizedAsync(string path, string body = "", string key = "", CancellationToken cancel = default, int seat = 0,
            HttpMethod method = null)
        {
            Task<string> Send(string token) => RequestAsync(path, body, key, cancel: cancel, bearer: token, method: method);
            var session = Seats[seat].Session;
            return session == null ? await Send("") : await session.SendAsync(Send, cancel);
        }

        /// <summary>A request to the server's API; the answer as text (UTF-8).</summary>
        /// <param name="bearer">null: 1P's token (anonymous requests are unaffected by it).</param>
        public async Task<string> RequestAsync(string path, string body = "", string key = "", long limit = DefaultLimit,
            CancellationToken cancel = default, Action<long, long> progress = null, string bearer = null, HttpMethod method = null)
        {
            var bytes = await RequestBytesAsync(path, body, key, limit, cancel, progress, bearer, method);
            return new UTF8Encoding(false).GetString(bytes);
        }

        /// <summary>
        /// A request to the site this server is a source of, not to the server.
        /// Anonymous unless a session is given. The answer holds what
        /// every source would answer by itself, so it is given as long as those would take together.
        /// </summary>
        /// <param name="path">The site's own ("/api/v2/game/sources").</param>
        /// <param name="body">A POST with this JSON instead of a GET.</param>
        /// <param name="method">null is GET, or POST with a body.</param>
        public async Task<string> SiteRequestAsync(string path, CancellationToken cancel = default, string bearer = "", string body = "",
            HttpMethod method = null)
            => new UTF8Encoding(false).GetString(await SiteRequestBytesAsync(path, cancel, bearer, body, method));

        /// <summary>SiteRequestAsync's answer as its bytes (UTF-8), for one read as it goes by (CatalogAnswer).</summary>
        public Task<byte[]> SiteRequestBytesAsync(string path, CancellationToken cancel = default, string bearer = "", string body = "",
            HttpMethod method = null)
            => SendAsync(Config.site + path, path, body ?? "", "", DefaultLimit, cancel, null, bearer ?? "", 60, method);

        /// <summary>A request to the site with a seat's session, renewed like AuthorizedAsync's.</summary>
        public async Task<string> AuthorizedSiteAsync(string path, int seat, CancellationToken cancel = default, string body = "",
            HttpMethod method = null)
        {
            Task<string> Send(string token) => SiteRequestAsync(path, cancel, token, body, method);
            var session = Seats[seat].Session;
            return session == null ? await Send("") : await session.SendAsync(Send, cancel);
        }

        /// <summary>
        /// The header of a site's every answer to a signed-in request: how many rewards that player
        /// has not seen (OurTaikoNet's internal/rewards). See PendingRewardsHeard.
        /// </summary>
        public const string PendingRewardsHeader = "X-Pending-Rewards";

        /// <summary>
        /// An answer said how many rewards a seat's player has not seen: the endpoint, the seat and
        /// the number. Raised for every answer that carries PendingRewardsHeader, on whatever thread
        /// the answer came in on; what to do about it is the listener's (RewardInbox).
        /// </summary>
        public static event Action<OnlineEndpoint, int, int> PendingRewardsHeard;

        /// <summary>
        /// Raises PendingRewardsHeard for an answer that carries the header, for the signed-in seat
        /// whose token the request was sent with.
        /// </summary>
        void HearPendingRewards(HttpResponseMessage response, string token)
        {
            if (string.IsNullOrEmpty(token) || PendingRewardsHeard == null) return;
            if (!response.Headers.TryGetValues(PendingRewardsHeader, out var values)) return;
            if (!int.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out int count)) return;
            int seat = Array.FindIndex(Seats, s => s.IsAuthenticated && s.Token == token);
            if (seat < 0) return;
            try { PendingRewardsHeard(this, seat, count); }
            catch (Exception error) { Log.Warn("Rewards", "A listener failed: " + error.Message); }
        }

        /// <summary>A request to the server's API (Config.Address); the answer's bytes.</summary>
        public Task<byte[]> RequestBytesAsync(string path, string body = "", string key = "", long limit = DefaultLimit,
            CancellationToken cancel = default, Action<long, long> progress = null, string bearer = null, HttpMethod method = null)
            => SendAsync(Config.Address(path), path, body, key, limit, cancel, progress, bearer, method: method);

        /// <summary>
        /// One request and its answer's bytes (gzip unpacked), at most `limit` of them and `seconds`
        /// long. `key` goes as the Idempotency-Key. A status outside 2xx is an HttpStatusException;
        /// a cancellation, timeout or network failure an OnlineException with its code (NetworkCode).
        /// </summary>
        async Task<byte[]> SendAsync(string address, string path, string body, string key, long limit,
            CancellationToken cancel, Action<long, long> progress, string bearer, int seconds = 15, HttpMethod method = null)
        {
            string token = bearer ?? Seats[0].Token;
            if (cancel.IsCancellationRequested) throw new OnlineException("DOWNLOAD_CANCELLED");
            // Files come from the distribution root (ResourceBytesAsync); API calls are small.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, timeout.Token);
            using var request = new HttpRequestMessage(method ?? (string.IsNullOrEmpty(body) ? HttpMethod.Get : HttpMethod.Post), SiteLines.Address(address));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            // API replies may come gzipped (an OurTaiko Database catalog is 4 MB, 0.8 MB packed). Only
            // here: resource downloads keep the exact bytes and sizes their manifest names.
            request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
            if (!string.IsNullOrEmpty(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (!string.IsNullOrEmpty(key)) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
            if (!string.IsNullOrEmpty(body)) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            try
            {
                using var response = await OurTaikoHttpClient.Shared.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
                int status = (int)response.StatusCode;
                Log.Debug("Online", $"{request.Method} {Config.DisplayName} {path.Split('?')[0]}: {status}");
                HearPendingRewards(response, token);
                if (status < 200 || status >= 300) throw new HttpStatusException(status);
                long total = response.Content.Headers.ContentLength ?? 0;
                if (total > limit) throw new OnlineException("RESPONSE_SIZE_LIMIT_EXCEEDED");
                bool gzip = response.Content.Headers.ContentEncoding.Contains("gzip");
                // The packed length says nothing of the unpacked one; the limit still bounds it below.
                if (gzip) total = 0;
                using var raw = await response.Content.ReadAsStreamAsync();
                using var stream = gzip ? new GZipStream(raw, CompressionMode.Decompress) : raw;
                var buffer = new byte[81920];
                var output = new MemoryStream(total > 0 ? (int)Math.Min(total, int.MaxValue) : 0);
                progress?.Invoke(0, total);
                while (true)
                {
                    int read = await stream.ReadAsync(buffer, 0, buffer.Length, linked.Token);
                    if (read == 0) break;
                    if (read > limit - output.Length) throw new OnlineException("RESPONSE_SIZE_LIMIT_EXCEEDED");
                    output.Write(buffer, 0, read);
                    progress?.Invoke(output.Length, total);
                }
                return output.ToArray();
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw new OnlineException("DOWNLOAD_CANCELLED"); }
            catch (OperationCanceledException error) { throw new OnlineException("NETWORK_TIMEOUT", error); }
            catch (HttpRequestException error) { throw new OnlineException(NetworkCode(error), error); }
            catch (IOException error) { throw new OnlineException(NetworkCode(error), error); }
        }

        /// <summary>The distinct DNS / connect / TLS codes OurTaikoPlayer shows instead of one network error.</summary>
        static string NetworkCode(Exception error)
        {
            for (var e = error; e != null; e = e.InnerException)
            {
                if (e is AuthenticationException) return "TLS_CERTIFICATE_VERIFY_FAILED";
                if (e is SocketException socket)
                    switch (socket.SocketErrorCode)
                    {
                        case SocketError.HostNotFound: case SocketError.NoData: case SocketError.TryAgain: return "NETWORK_DNS_ERROR";
                        case SocketError.ConnectionRefused: case SocketError.NetworkUnreachable: case SocketError.HostUnreachable: return "NETWORK_CONNECT_ERROR";
                        case SocketError.TimedOut: return "NETWORK_TIMEOUT";
                    }
                if (e is WebException web)
                    switch (web.Status)
                    {
                        case WebExceptionStatus.NameResolutionFailure: return "NETWORK_DNS_ERROR";
                        case WebExceptionStatus.ProxyNameResolutionFailure: return "NETWORK_PROXY_DNS_ERROR";
                        case WebExceptionStatus.ConnectFailure: return "NETWORK_CONNECT_ERROR";
                        case WebExceptionStatus.Timeout: return "NETWORK_TIMEOUT";
                        case WebExceptionStatus.TrustFailure: return "TLS_CERTIFICATE_VERIFY_FAILED";
                        case WebExceptionStatus.SecureChannelFailure: return "TLS_HANDSHAKE_FAILED";
                    }
            }
            return "NETWORK_ERROR";
        }

        /// <summary>1P's account scores.</summary>
        internal List<OnlineScore> Scores => Seats[0].Scores;
        internal Dictionary<string, OnlineScore> Best => Seats[0].Best;
        /// <summary>
        /// The key a seat's best score of a song's block is kept under (Best).
        /// The catalog sent chartSlotVersion 1: blocks have ids, a course covers all its sides.
        /// </summary>
        internal static string ScoreKey(string song, string difficulty) => song + "/" + difficulty;

        internal void IndexScore(OnlineScore score) => Seats[0].IndexScore(score);
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A local stand-in for the site's game API, version 2 (OurTaikoNet /api/v2/; first written
    /// after the Fanmade backend, as tests/fanmade/fixture.py is for OurTaikoPlayer): bootstrap,
    /// category lists, chart details, resource manifests naming files by their path under the
    /// distribution root (served by the fixture itself unless a test replaces Manifest), the root
    /// itself (GET /api/v2/distribution/source) and idempotent score submission. Version 1's routes
    /// are not served: the game must not ask them. It is also the account center its catalog names
    /// (OurTaikoSSO's /api/v1/game/account/* and /api/v1/game/tokens, which stay version 1).
    /// </summary>
    public sealed class OnlineFixture : IDisposable
    {
        /// <summary>A song the fixture serves: what its chart JSON says, its files and its blocks.</summary>
        public sealed class Chart
        {
            public string Id = Hex(32), Title = "Fixture Song", Subtitle = "", Maker = "Tester";
            public string Encoding, AudioName = "song.ogg";
            public byte[] Tja = new byte[0], Audio = new byte[0];
            public string[] Categories = { "game" };
            /// <summary>The site's other names for the song (0 and null: none), as its chart JSON gives them.</summary>
            public long NumberId, NijiiroId;
            public string OfficialId;
            /// <summary>Base course, level and #START player ("" for the single block, "P1" or "P2").</summary>
            public List<(string Course, int Level, string Player)> Difficulties =
                new List<(string, int, string)> { ("Oni", 8, "") };
            static long nextBlock;
            readonly long firstBlock = Interlocked.Add(ref nextBlock, 100);
            /// <summary>The id the API gives a block, as scores name it.</summary>
            public long BlockId(string course, string player = "") => firstBlock + Difficulties.FindIndex(d => d.Course == course && d.Player == player);
            public static string Side(string player) => player == "P1" ? "p1" : player == "P2" ? "p2" : "single";
            public double Bpm = 120, DemoStart, Offset;
            /// <summary>Left out of the JSON while 0.</summary>
            public double DemoEnd, Duration;
            /// <summary>The manifest's audioLevel and measuredOffset; left out when null, as for a song not measured yet.</summary>
            public JObject Level, MeasuredOffset;
            /// <summary>MOVIEOFFSET; left out of the JSON when null, as a server without movies does.</summary>
            public double? MovieOffset;
            /// <summary>Blocks (Oni, or Oni_1p / Oni_2p for a side) reported with "branching": true; the rest are false.</summary>
            public readonly HashSet<string> Branching = new HashSet<string>();

            /// <summary>A block's content hash as a server would report it: "v1:" + 64 hex, changing with the TJA.</summary>
            public string ChartHash(string course, string player)
                => "v1:" + Sha(System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Tja) + "\n" + course + "/" + player));

            public JObject ToJson()
            {
                var value = new JObject
                {
                    ["id"] = IdToken(Id), ["title"] = Title, ["subtitle"] = Subtitle, ["maker"] = Maker,
                    ["categoryIds"] = new JArray(Categories),
                    ["numberId"] = NumberId, ["nijiiroId"] = NijiiroId > 0 ? new JValue(NijiiroId) : JValue.CreateNull(), ["officialId"] = OfficialId,
                    ["audioHash"] = Sha(Audio), ["audioName"] = AudioName,
                    ["titleTranslations"] = new JObject { ["ja"] = Title + " JA" }, ["subtitleTranslations"] = new JObject(),
                    ["bpm"] = Bpm, ["demoStart"] = DemoStart, ["offset"] = Offset,
                    ["difficulties"] = new JArray(Difficulties.Select(d => new JObject
                    {
                        ["id"] = BlockId(d.Course, d.Player), ["course"] = d.Course, ["side"] = Side(d.Player), ["level"] = d.Level, ["maker"] = Maker,
                        ["branching"] = Branching.Contains(d.Course + (d.Player == "P1" ? "_1p" : d.Player == "P2" ? "_2p" : "")),
                        // The server's content hash of the block: here one that follows the TJA bytes.
                        ["chartHash"] = ChartHash(d.Course, d.Player),
                    })),
                };
                if (DemoEnd > 0) value["demoEnd"] = DemoEnd;
                if (Duration > 0) value["duration"] = Duration;
                if (Encoding != null) value["encoding"] = Encoding;
                if (MovieOffset.HasValue) value["movieOffset"] = MovieOffset.Value;
                return value;
            }
        }

        /// <summary>A chart ID of digits only goes out as a JSON number, as OurTaiko Database sends it.</summary>
        public static JToken IdToken(string id) => long.TryParse(id, out long n) ? (JToken)n : id;

        public readonly string BaseUrl;
        public readonly Dictionary<string, string> Users = new Dictionary<string, string> { ["don"] = "katsu" };
        public readonly List<(string Id, string Title, string Genre)> Categories = new List<(string, string, string)>
        {
            ("game", "Game", "GAME"), ("pop", "Pop", "J-POP"),
        };
        public readonly List<Chart> Charts = new List<Chart>();
        /// <summary>Bootstrap capability fields; a test drops one to play an outdated server.</summary>
        public readonly JObject Protocol = new JObject
        {
            ["chartSlotVersion"] = 1, ["resourceDownloadVersion"] = 1,
            ["scoreReplayVersion"] = 1, ["audioPreviewVersion"] = 1,
            ["scoreMatchVersion"] = 1, ["remoteScoreMatchVersion"] = 1,
        };
        /// <summary>
        /// The catalog's "sso": this fixture is the account center and "fixture" the service. False:
        /// a server that names no account center.
        /// </summary>
        public bool AccountCenter = true;
        public const string Service = "fixture";
        /// <summary>
        /// The packs of GET /api/v2/game/dans (a site's: with SiteSources); null answers 404. A course of
        /// theirs is found by its code too, and so are those of UnlistedDans, which are in no pack.
        /// </summary>
        public JArray DanPacks = new JArray();
        public JArray UnlistedDans = new JArray();
        /// <summary>
        /// POST /game/dan-results (and the deprecated /game/dan-attempts), the site's or a source's: the
        /// address each attempt came to, as it was asked. The two below are what was sent (body and user), and OurTaikoProfile's reply the
        /// server passes back (null: Profile unreachable).
        /// </summary>
        public readonly ConcurrentQueue<string> DanAttemptPaths = new ConcurrentQueue<string>();
        /// <summary>The Idempotency-Key of each, as DanAttempts.</summary>
        public readonly ConcurrentQueue<string> DanAttemptKeys = new ConcurrentQueue<string>();
        public readonly ConcurrentQueue<(string User, JObject Body)> DanAttempts = new ConcurrentQueue<(string, JObject)>();
        public JObject DanProfileReply = JObject.Parse("{\"granted\":{\"dan\":null,\"titles\":[]},\"nameplate\":{}}");
        /// <summary>
        /// OurTaikoProfile's public nameplates by user id (GET /api/v2/users/{id}/nameplate); a user
        /// without one has the plain plate.
        /// </summary>
        public readonly ConcurrentDictionary<string, JObject> Nameplates = new ConcurrentDictionary<string, JObject>();
        /// <summary>Account sign-ins issued by /api/v1/game/account/login and still valid.</summary>
        public readonly ConcurrentDictionary<string, string> AccountTokens = new ConcurrentDictionary<string, string>();
        string deviceCode;
        /// <summary>The user the device sign-in is granted to; null: the game is told it is still pending.</summary>
        public string ApprovedDeviceUser;
        /// <summary>How many seconds apart the game is told to ask whether the device was approved.</summary>
        public int DeviceInterval = 1;
        /// <summary>The account center's user id of a fixture user.</summary>
        public static string UserId(string username) => OnlineEndpoint.Sha256Hex(System.Text.Encoding.UTF8.GetBytes(username)).Substring(0, 32);
        /// <summary>A chart's resource manifest; DefaultManifest unless a test replaces it.</summary>
        public Func<Chart, JObject> Manifest;
        /// <summary>Changes the catalog reply before it goes out.</summary>
        public Action<JObject> ChangeBootstrap;
        /// <summary>Sees every request first; true: it has answered, and the fixture does nothing more.</summary>
        public Func<HttpListenerContext, bool> CustomRequest;
        /// <summary>
        /// The sources this fixture is a site of (GET /api/v2/game/sources answers for all of them
        /// at once); null: a server of the kind that is loaded by itself, and has no such route.
        /// </summary>
        public string[] SiteSources;
        /// <summary>
        /// A server that is one source of this fixture as a site: known by `known`, asked under the
        /// source's name.
        /// </summary>
        public ServerConfig Source(string id, string known) => new ServerConfig { name = id, baseUrl = known, api = BaseUrl + "/api/v2/sources/" + id, site = BaseUrl };
        /// <summary>Status codes returned (and consumed) before the next score submissions succeed.</summary>
        public readonly ConcurrentQueue<int> ScoreFailures = new ConcurrentQueue<int>();
        public readonly ConcurrentQueue<JObject> AcceptedScores = new ConcurrentQueue<JObject>();
        /// <summary>Who sent each accepted score, in the same order.</summary>
        public readonly ConcurrentQueue<string> AcceptedUsers = new ConcurrentQueue<string>();
        /// <summary>Every score as it was sent, repeated and refused ones too.</summary>
        public readonly ConcurrentQueue<string> ScoreTexts = new ConcurrentQueue<string>();
        /// <summary>
        /// Each accepted score and the answer to it by its Idempotency-Key. As the servers, a repeat gets
        /// the answer again, with or without its "match"; another score under the key is 409.
        /// </summary>
        readonly ConcurrentDictionary<string, (JObject Sent, JObject Answer)> idempotent = new ConcurrentDictionary<string, (JObject, JObject)>();
        /// <summary>Every request that came, as "METHOD path".</summary>
        public readonly ConcurrentBag<string> Requests = new ConcurrentBag<string>();
        /// <summary>
        /// Whether the fixture has the players' votes on charts (GET and PUT
        /// /api/v2/game/charts/{id}/vote), kept in ChartVotes by "user/chart".
        /// Off, the fixture is a server without the call: it answers 404.
        /// </summary>
        public bool Votes;
        public readonly ConcurrentDictionary<string, int> ChartVotes = new ConcurrentDictionary<string, int>();
        /// <summary>
        /// A player's own playlists, for any signed-in account: "owned" of GET /api/v2/game/me/playlists,
        /// each with its "chartIds", which PUT /api/v2/game/playlists/{id}/items/{chart} adds to. null is
        /// a server without the calls: it answers 404. The folders of song select are AccountPlaylists.
        /// </summary>
        public JArray OwnPlaylists;
        /// <summary>How many charts one of OwnPlaylists may hold.</summary>
        public int MaxPlaylistItems = 500;

        public static JObject OwnPlaylist(string id, string name, params string[] chartIds)
            => new JObject { ["id"] = id, ["name"] = name, ["chartIds"] = new JArray(chartIds) };
        public readonly List<JObject> AccountScores = new List<JObject>();
        /// <summary>
        /// GET /api/v2/replays (newest first, one page) and GET /api/v2/scores/{id}/replay: the listed
        /// plays, and in ReplayRecords their recordings by score id.
        /// </summary>
        public readonly List<JObject> Replays = new List<JObject>();
        public readonly ConcurrentDictionary<string, JToken> ReplayRecords = new ConcurrentDictionary<string, JToken>();

        /// <summary>
        /// A recorded play of `chart`'s block on the replay list; isLatest false is a play of files
        /// replaced since (the list itself never has one, but the recording says so).
        /// </summary>
        public JObject AddReplay(Chart chart, string course, PlayRecord record, string nickname, long score, string player = "", bool isLatest = true)
        {
            var row = new JObject
            {
                ["id"] = Hex(32), ["userId"] = UserId(nickname), ["songId"] = chart.Id, ["difficultyId"] = chart.BlockId(course, player),
                ["course"] = course, ["side"] = Chart.Side(player), ["good"] = 0, ["ok"] = 0, ["bad"] = 0, ["score"] = score,
                ["drumroll"] = 0, ["max_combo"] = 0, ["ClearStatus"] = 0, ["isLatest"] = isLatest,
                ["submittedAt"] = DateTime.UtcNow.AddMinutes(-Replays.Count).ToString("o"), ["adlib"] = new JArray(0, 0), ["mines"] = 0,
                ["hasReplay"] = true, ["title"] = chart.Title, ["titleTranslations"] = new JObject(), ["subtitle"] = chart.Subtitle,
                ["level"] = chart.Difficulties.Find(d => d.Course == course && d.Player == player).Level, ["nickname"] = nickname, ["avatarPath"] = "",
            };
            lock (Replays) Replays.Add(row);
            ReplayRecords[(string)row["id"]] = record.ToJson();
            return row;
        }

        /// <summary>
        /// Each account's own game settings by user name, as GET /api/v2/game/settings answers them
        /// under "settings" (OurTaikoNet internal/gamesettings); an account without any has none set.
        /// </summary>
        public readonly ConcurrentDictionary<string, JObject> GameSettings = new ConcurrentDictionary<string, JObject>();
        /// <summary>GET /game/playlists for any signed-in account.</summary>
        public JArray AccountPlaylists = new JArray();
        /// <summary>How many times a chart's TJA or audio file was fetched from the fixture.</summary>
        public int Downloads;
        /// <summary>Paths answered with this status instead of their normal reply.</summary>
        public readonly ConcurrentDictionary<string, int> Fail = new ConcurrentDictionary<string, int>();

        readonly HttpListener listener = new HttpListener();
        readonly ConcurrentDictionary<string, string> tokens = new ConcurrentDictionary<string, string>();
        readonly Thread thread;
        volatile bool stopped;

        public OnlineFixture()
        {
            int port = FreePort();
            BaseUrl = "http://127.0.0.1:" + port;
            listener.Prefixes.Add(BaseUrl + "/");
            listener.Start();
            thread = new Thread(Serve) { IsBackground = true, Name = "OnlineFixture" };
            thread.Start();
            Manifest = DefaultManifest;
            FilesRoot = CanonicalRoot = BaseUrl + "/";
            // A port may come back in a later test: what the game was told of an earlier fixture
            // there is not this one's.
            Distribution.Forget();
        }

        /// <summary>
        /// GET /api/v2/distribution/source: the root the site names for this player's files and
        /// the canonical one. Both are the fixture itself unless a test names others (a mirror
        /// that fails, say). A null FilesRoot answers 404, as a site that cannot say.
        /// </summary>
        public string FilesRoot, CanonicalRoot;
        /// <summary>The "mirror" flag of that answer.</summary>
        public bool Mirror;

        /// <summary>Paths of the fixture's own files/&lt;chart>/&lt;kind> (under FilesRoot).</summary>
        JObject DefaultManifest(Chart chart)
        {
            JObject Resource(string kind, byte[] bytes, string type) => new JObject
            {
                ["path"] = "files/" + chart.Id + "/" + kind, ["sha256"] = Sha(bytes), ["size"] = bytes.Length, ["contentType"] = type,
            };
            var measured = new JObject();
            if (chart.Level != null) measured["audioLevel"] = chart.Level;
            if (chart.MeasuredOffset != null) measured["measuredOffset"] = chart.MeasuredOffset;
            string audioType = chart.AudioName.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ? "audio/mpeg" : "audio/ogg";
            return new JObject(measured.Properties())
            {
                ["chartId"] = IdToken(chart.Id),
                ["resources"] = new JObject { ["tja"] = Resource("tja", chart.Tja, "application/octet-stream"), ["audio"] = Resource("audio", chart.Audio, audioType) },
            };
        }

        /// <summary>What the game calls this server when it stands in for a built-in one.</summary>
        public string Name = "Fixture";

        public ServerConfig Server() => new ServerConfig { name = Name, baseUrl = BaseUrl };

        AccountCenter center;

        /// <summary>
        /// The server's song list on a OnlineClient of its own and, with a user, that user signed
        /// in to the seat as the game does: once at the account center (this fixture), then a
        /// session of this server traded for the sign-in.
        /// </summary>
        public async Task ConnectAsync(OnlineClient client, OnlineEndpoint e, string user = null, string password = "katsu", int seat = 0)
        {
            await client.LoadCatalogAsync(e);
            if (user == null) return;
            center ??= new AccountCenter(BaseUrl);
            var account = await center.LoginAsync(user, password, "Test");
            string service = e.SsoService;
            string session = await center.TradeAsync(account.Token, service);
            await client.UseAccountAsync(e, seat, session, account.UserId, account.Nickname, c => center.TradeAsync(account.Token, service, c));
        }

        /// <summary>A playable chart: `measures` 4/4 measures of don at the given BPM.</summary>
        public static string SimpleTja(string course = "Oni", int measures = 1, double bpm = 240)
            => $"TITLE:Original Title\nSUBTITLE:--old\nWAVE:old.ogg\nBPM:{bpm}\nOFFSET:0\nCOURSE:{course}\nLEVEL:3\n#START\n"
               + string.Concat(Enumerable.Repeat("1111,\n", measures)) + "#END\n";

        public void Dispose()
        {
            stopped = true;
            try { listener.Stop(); listener.Close(); } catch (ObjectDisposedException) { }
        }

        static int FreePort()
        {
            var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            int port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            return port;
        }

        void Serve()
        {
            while (!stopped)
            {
                HttpListenerContext context;
                try { context = listener.GetContext(); }
                catch (Exception) { return; }
                ThreadPool.QueueUserWorkItem(_ => Handle(context));
            }
        }

        const string DansPath = "/api/v2/game/dans";

        void Handle(HttpListenerContext context)
        {
            var request = context.Request;
            string path = request.Url.AbsolutePath;
            Requests.Add(request.HttpMethod + " " + path);
            // A server that is one song source of a site has its API under the source's name
            // (ServerConfig.api); what it answers is the same.
            const string sources = "/api/v2/sources/";
            if (path.StartsWith(sources, StringComparison.Ordinal))
            {
                int end = path.IndexOf('/', sources.Length);
                if (end > 0) path = "/api/v2" + path.Substring(end);
            }
            try
            {
                if (CustomRequest?.Invoke(context) == true) return;
                if (Fail.TryGetValue(path, out int failure)) { Reply(context, failure, new JObject { ["error"] = "FIXTURE" }); return; }
                string body = new StreamReader(request.InputStream, Encoding.UTF8).ReadToEnd();
                string auth = request.Headers["Authorization"] ?? "";
                if (path.StartsWith("/api/v1/game/account/", StringComparison.Ordinal) || path == "/api/v1/game/tokens")
                { Account(context, path, auth, body); return; }
                // The site's own version 1 is for released games only.
                if (path.StartsWith("/api/v1/", StringComparison.Ordinal)) { Reply(context, 404, new JObject { ["code"] = "VERSION_1" }); return; }
                if (request.HttpMethod == "GET" && path == "/api/v2/distribution/source")
                {
                    if (FilesRoot == null) Reply(context, 404, new JObject());
                    else Reply(context, 200, new JObject { ["mirror"] = Mirror, ["baseUrl"] = FilesRoot, ["canonicalBaseUrl"] = CanonicalRoot });
                    return;
                }
                if (request.HttpMethod == "GET" && path.StartsWith("/api/v2/users/", StringComparison.Ordinal) && path.EndsWith("/nameplate", StringComparison.Ordinal))
                {
                    string id = path.Substring("/api/v2/users/".Length, path.Length - "/api/v2/users/".Length - "/nameplate".Length);
                    Reply(context, 200, Nameplates.TryGetValue(id, out var plate) ? plate
                        : new JObject { ["userId"] = id, ["nickname"] = "", ["title"] = null, ["dan"] = null, ["showDan"] = true });
                    return;
                }
                string user = null;
                if (auth.StartsWith("Bearer ", StringComparison.Ordinal) && !tokens.TryGetValue(auth.Substring(7), out user))
                { Reply(context, 401, new JObject { ["error"] = "SESSION" }); return; }
                if (Rewards(context, path, user, body)) return;
                if (Presence(context, path, user, body)) return;
                if (Battle(context, path, user, body)) return;
                var parts = path.Trim('/').Split('/');
                if (request.HttpMethod == "GET" && path == "/api/v2/game/catalog") { Bootstrap(context); return; }
                if (request.HttpMethod == "GET" && path == "/api/v2/game/sources" && SiteSources != null) { Sources(context, user); return; }
                if (request.HttpMethod == "GET" && parts.Length == 6 && parts[3] == "categories" && parts[5] == "charts")
                {
                    var charts = Charts.Where(c => c.Categories.Contains(parts[4])).Select(c => c.ToJson());
                    Reply(context, 200, new JObject { ["categoryId"] = parts[4], ["charts"] = new JArray(charts) });
                    return;
                }
                if (request.HttpMethod == "GET" && parts.Length == 4 && parts[2] == "charts")
                {
                    var chart = Charts.Find(c => c.Id == parts[3]);
                    if (chart == null) Reply(context, 404, new JObject());
                    else Reply(context, 200, chart.ToJson());
                    return;
                }
                if (request.HttpMethod == "GET" && parts.Length == 5 && parts[2] == "charts")
                {
                    var chart = Charts.Find(c => c.Id == parts[3]);
                    if (chart == null) { Reply(context, 404, new JObject()); return; }
                    if (parts[4] == "resources") { Reply(context, 200, Manifest(chart)); return; }
                }
                if (request.HttpMethod == "GET" && parts.Length == 3 && parts[0] == "files" && (parts[2] == "tja" || parts[2] == "audio"))
                {
                    // Signed links carry no API credentials.
                    if (!string.IsNullOrEmpty(auth)) { Reply(context, 400, new JObject()); return; }
                    var chart = Charts.Find(c => c.Id == parts[1]);
                    if (chart == null) { Reply(context, 404, new JObject()); return; }
                    Interlocked.Increment(ref Downloads);
                    SendFile(context, parts[2] == "tja" ? chart.Tja : chart.Audio);
                    return;
                }
                if (Votes && parts.Length == 6 && parts[2] == "game" && parts[3] == "charts" && parts[5] == "vote"
                    && (request.HttpMethod == "GET" || request.HttpMethod == "PUT"))
                {
                    if (user == null) { Reply(context, 401, new JObject()); return; }
                    if (Charts.Find(c => c.Id == parts[4]) == null) { Reply(context, 404, new JObject()); return; }
                    string vote = user + "/" + parts[4];
                    if (request.HttpMethod == "PUT")
                    {
                        int value = (int)JObject.Parse(body)["value"];
                        if (value == 0) ChartVotes.TryRemove(vote, out _); else ChartVotes[vote] = value;
                    }
                    Reply(context, 200, new JObject { ["myVote"] = ChartVotes.TryGetValue(vote, out int mine) ? mine : 0 });
                    return;
                }
                if (OwnPlaylists != null && request.HttpMethod == "GET" && path == "/api/v2/game/me/playlists")
                {
                    if (user == null) { Reply(context, 401, new JObject()); return; }
                    string asked = request.QueryString["chart"];
                    lock (OwnPlaylists)
                        Reply(context, 200, new JObject
                        {
                            ["owned"] = new JArray(OwnPlaylists.Select(p => new JObject
                            {
                                ["id"] = p["id"], ["name"] = p["name"], ["chartCount"] = p["chartIds"].Count(),
                                ["containsChart"] = p["chartIds"].Any(c => (string)c == asked),
                            })),
                            ["favorites"] = new JArray(), ["maxPlaylists"] = 100, ["maxItems"] = MaxPlaylistItems,
                        });
                    return;
                }
                if (OwnPlaylists != null && request.HttpMethod == "PUT" && parts.Length == 7 && parts[2] == "game" && parts[3] == "playlists" && parts[5] == "items")
                {
                    if (user == null) { Reply(context, 401, new JObject()); return; }
                    lock (OwnPlaylists)
                    {
                        var ids = OwnPlaylists.FirstOrDefault(p => (string)p["id"] == parts[4])?["chartIds"] as JArray;
                        if (ids == null || Charts.Find(c => c.Id == parts[6]) == null) { Reply(context, 404, new JObject()); return; }
                        bool has = ids.Any(c => (string)c == parts[6]);
                        if (!has && ids.Count >= MaxPlaylistItems) { Reply(context, 409, new JObject()); return; }
                        if (!has) ids.Add(parts[6]);
                        Reply(context, has ? 200 : 201, new JObject { ["added"] = !has, ["itemCount"] = ids.Count });
                    }
                    return;
                }
                if (request.HttpMethod == "GET" && path == "/api/v2/game/scores")
                {
                    if (user == null) { Reply(context, 401, new JObject()); return; }
                    lock (AccountScores) Reply(context, 200, new JObject { ["scores"] = new JArray(AccountScores.Where(s => (string)s["user"] == user)) });
                    return;
                }
                if (request.HttpMethod == "GET" && path == "/api/v2/game/settings")
                {
                    if (user == null) { Reply(context, 401, new JObject()); return; }
                    Reply(context, 200, new JObject { ["settings"] = GameSettings.TryGetValue(user, out var own) ? own.DeepClone() : new JObject() });
                    return;
                }
                if (request.HttpMethod == "GET" && path == "/api/v2/game/playlists")
                {
                    if (user == null) { Reply(context, 401, new JObject()); return; }
                    Reply(context, 200, new JObject { ["playlists"] = AccountPlaylists, ["playlistVersion"] = 1 });
                    return;
                }
                if (request.HttpMethod == "GET" && path == "/api/v2/replays")
                {
                    // categoryId: the songs of one catalog category; an unknown one is 400.
                    string category = request.QueryString["categoryId"];
                    if (!string.IsNullOrEmpty(category) && !Categories.Any(c => c.Id == category)) { Reply(context, 400, new JObject { ["code"] = "QUERY_INVALID" }); return; }
                    JArray items;
                    lock (Replays) items = new JArray(Replays.Where(r => (bool)r["isLatest"]
                        && (string.IsNullOrEmpty(category) || Charts.Any(c => c.Id == (string)r["songId"] && c.Categories.Contains(category)))).Select(r => r.DeepClone()));
                    int page = int.TryParse(request.QueryString["page"], out int p) ? p : 1;
                    Reply(context, 200, new JObject
                    {
                        ["items"] = page == 1 ? items : new JArray(), ["total"] = items.Count, ["page"] = page, ["pageSize"] = 20,
                        ["sort"] = request.QueryString["sort"] ?? "recent",
                    });
                    return;
                }
                if (request.HttpMethod == "GET" && parts.Length == 5 && parts[2] == "scores" && parts[4] == "replay")
                {
                    JObject row;
                    lock (Replays) row = Replays.Find(r => (string)r["id"] == parts[3]);
                    if (row == null || !ReplayRecords.TryGetValue(parts[3], out var recording)) { Reply(context, 404, new JObject { ["code"] = "REPLAY_NOT_FOUND" }); return; }
                    var score = (JObject)row.DeepClone();
                    foreach (var key in new[] { "title", "titleTranslations", "subtitle", "level", "nickname", "avatarPath" }) score.Remove(key);
                    Reply(context, 200, new JObject { ["score"] = score, ["nickname"] = row["nickname"], ["avatarPath"] = "", ["replay"] = recording });
                    return;
                }
                if (request.HttpMethod == "POST" && path == "/api/v2/game/scores") { Score(context, user, request.Headers["Idempotency-Key"], body); return; }
                if (request.HttpMethod == "GET" && request.Url.AbsolutePath.StartsWith(DansPath, StringComparison.Ordinal) && SiteSources != null)
                {
                    if (DanPacks == null) { Reply(context, 404, new JObject()); return; }
                    if (path == DansPath) { Reply(context, 200, new JObject { ["danVersion"] = 2, ["packs"] = DanPacks }); return; }
                    var course = DanPacks.SelectMany(p => p["dans"]).Concat(UnlistedDans).FirstOrDefault(d => DansPath + "/" + (string)d["code"] == path);
                    if (course == null) Reply(context, 404, new JObject { ["code"] = "DAN_NOT_FOUND" });
                    else Reply(context, 200, course);
                    return;
                }
                if (request.HttpMethod == "POST" && (path == "/api/v2/game/dan-attempts" || path == "/api/v2/game/dan-results"))
                {
                    DanAttemptPaths.Enqueue(request.Url.AbsolutePath);
                    if (user == null) { Reply(context, 401, new JObject()); return; }
                    if (string.IsNullOrEmpty(request.Headers["Idempotency-Key"])) { Reply(context, 400, new JObject()); return; }
                    var attempt = JObject.Parse(body);
                    DanAttempts.Enqueue((user, attempt));
                    DanAttemptKeys.Enqueue(request.Headers["Idempotency-Key"]);
                    // The scores sent with the attempt, saved: null for one that names no block here.
                    JArray saved = null;
                    if (attempt["scores"] is JArray sent)
                    {
                        saved = new JArray();
                        foreach (var item in sent)
                        {
                            var chart = item is JObject o && o["difficultyId"]?.Type == JTokenType.Integer
                                ? Charts.Find(c => c.Difficulties.Any(d => c.BlockId(d.Course, d.Player) == (long)o["difficultyId"])) : null;
                            if (chart == null) { saved.Add(JValue.CreateNull()); continue; }
                            saved.Add(Saved(chart, chart.Difficulties.Find(d => chart.BlockId(d.Course, d.Player) == (long)item["difficultyId"]), (JObject)item));
                        }
                    }
                    Reply(context, 200, new JObject
                    {
                        ["scores"] = saved,
                        ["attempt"] = new JObject { ["id"] = Hex(32), ["courseId"] = attempt["courseId"], ["verdict"] = attempt["verdict"] },
                        ["profile"] = DanProfileReply ?? (JToken)JValue.CreateNull(),
                        ["profileError"] = DanProfileReply == null ? "OurTaikoProfile unreachable" : null,
                    });
                    return;
                }
                Reply(context, 404, new JObject());
            }
            catch (Exception error) { Reply(context, 500, new JObject { ["error"] = error.Message }); }
        }

        /// <summary>The account center: sign in once, check, sign out, and trade the sign-in for a session here.</summary>
        void Account(HttpListenerContext context, string path, string auth, string body)
        {
            string bearer = auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth.Substring(7) : "";
            AccountTokens.TryGetValue(bearer, out string username);
            JObject User(string name) => new JObject
            {
                ["id"] = UserId(name), ["username"] = name, ["nickname"] = name.ToUpperInvariant(), ["avatarUrl"] = "", ["preferredLanguage"] = "en",
            };
            switch (path)
            {
                case "/api/v1/game/account/device":
                    deviceCode = Hex(64);
                    Reply(context, 200, new JObject { ["deviceCode"] = deviceCode, ["userCode"] = "TESTABCD", ["interval"] = DeviceInterval, ["expiresIn"] = 10 });
                    return;
                case "/api/v1/game/account/device/token":
                    if (deviceCode == null || (string)JObject.Parse(body)["deviceCode"] != deviceCode) { Reply(context, 410, new JObject()); return; }
                    if (ApprovedDeviceUser == null) { Reply(context, 202, new JObject { ["pending"] = true }); return; }
                    deviceCode = null;
                    string grantedToken = Hex(64);
                    AccountTokens[grantedToken] = ApprovedDeviceUser;
                    Reply(context, 200, new JObject { ["token"] = grantedToken, ["user"] = User(ApprovedDeviceUser) });
                    return;
                case "/api/v1/game/account/login":
                {
                    var request = JObject.Parse(body);
                    string name = (string)request["username"], password = (string)request["password"];
                    if (!Users.TryGetValue(name ?? "", out var expected) || expected != password)
                    { Reply(context, 401, new JObject { ["code"] = "LOGIN_INVALID" }); return; }
                    string token = Hex(64);
                    AccountTokens[token] = name;
                    Reply(context, 200, new JObject { ["token"] = token, ["expiresAt"] = "2099-01-01T00:00:00+00:00", ["user"] = User(name) });
                    return;
                }
                case "/api/v1/game/account/logout":
                    AccountTokens.TryRemove(bearer, out _);
                    Reply(context, 200, new JObject { ["ok"] = true });
                    return;
                default:
                {
                    if (username == null) { Reply(context, 401, new JObject { ["code"] = "UNAUTHORIZED" }); return; }
                    if ((string)JObject.Parse(body)["service"] != Service) { Reply(context, 403, new JObject { ["code"] = "SERVICE_FORBIDDEN" }); return; }
                    string token = Hex(64);
                    tokens[token] = username;
                    Reply(context, 200, new JObject { ["user"] = User(username), ["accessToken"] = token, ["expiresIn"] = 3600 });
                    return;
                }
            }
        }

        /// <summary>Every game session ends, as when they expire: the next request is 401.</summary>
        public void ExpireSessions() => tokens.Clear();
        /// <summary>The user a game session was traded for (null: no such session).</summary>
        public string SessionUser(string session) => session != null && tokens.TryGetValue(session, out string user) ? user : null;

        /// <summary>GET /game/catalog: public, the same for every caller.</summary>
        void Bootstrap(HttpListenerContext context) => Reply(context, 200, Catalog());

        JObject Catalog()
        {
            var categories = new JArray(Categories.Select(c => new JObject
            {
                ["id"] = c.Id, ["title"] = c.Title, ["genre"] = c.Genre, ["chartCount"] = Charts.Count(x => x.Categories.Contains(c.Id)),
            }));
            var reply = new JObject
            {
                ["categories"] = categories, ["chartCount"] = Charts.Count,
                ["charts"] = new JArray(Charts.Select(c => c.ToJson())),
            };
            reply.Merge(Protocol);
            if (AccountCenter) reply["sso"] = new JObject { ["issuer"] = BaseUrl, ["service"] = Service };
            ChangeBootstrap?.Invoke(reply);
            return reply;
        }

        /// <summary>
        /// GET /api/v2/game/sources: this fixture as a site whose sources (SiteSources) all hold
        /// what it holds, each part being what the source's own route answers.
        /// </summary>
        void Sources(HttpListenerContext context, string user)
        {
            string named = context.Request.QueryString["parts"];
            var parts = named != null ? named.Split(',') : user != null ? new[] { "catalog", "scores", "playlists" } : new[] { "catalog" };
            if ((parts.Contains("scores") || parts.Contains("playlists")) && user == null) { Reply(context, 401, new JObject()); return; }
            var sources = new JArray();
            foreach (string id in SiteSources)
            {
                var source = new JObject { ["id"] = id, ["name"] = id };
                if (parts.Contains("catalog")) source["catalog"] = Catalog();
                if (parts.Contains("scores")) lock (AccountScores) source["scores"] = new JObject { ["scores"] = new JArray(AccountScores.Where(s => (string)s["user"] == user)) };
                if (parts.Contains("playlists")) source["playlists"] = new JObject { ["playlists"] = AccountPlaylists.DeepClone(), ["playlistVersion"] = 1 };
                sources.Add(source);
            }
            Reply(context, 200, new JObject { ["sources"] = sources });
        }

        /// <summary>A score as the servers answer with it.</summary>
        JObject Saved(Chart chart, (string Course, int Level, string Player) block, JObject body)
        {
            var saved = new JObject
            {
                ["id"] = Hex(32), ["songId"] = IdToken(chart.Id), ["difficultyId"] = body["difficultyId"],
                ["course"] = block.Course, ["side"] = Chart.Side(block.Player), ["isLatest"] = true,
                ["good"] = body["good"], ["ok"] = body["ok"], ["bad"] = body["bad"],
                ["drumroll"] = body["drumroll"], ["max_combo"] = body["max_combo"],
                ["ClearStatus"] = body["ClearStatus"] ?? new JValue(0),
                // As the servers: always present, zero when the play sent none.
                ["adlib"] = body["adlib"] ?? new JArray(0, 0), ["mines"] = body["mines"] ?? new JValue(0),
            };
            ServerScore(chart, block, saved);
            return saved;
        }

        /// <summary>
        /// The servers work a score and its rank out from the counts by the block's 真打 scoring
        /// (OurTaikoNet's scores_shinuchi); the game sends no score. A fixture chart without a TJA
        /// scores as the servers' test blocks do: 良 1000, 可 500, a long-note hit 100, line 1000000.
        /// </summary>
        static void ServerScore(Chart chart, (string Course, int Level, string Player) block, JObject saved)
        {
            int goodPoints = 1000, okPoints = 500, line = 1000000;
            if (chart.Tja.Length > 0)
            {
                var scoring = ShinuchiScoring.Of(TjaParser.Parse(Encoding.UTF8.GetString(chart.Tja), block.Course, Chart.Side(block.Player)));
                goodPoints = scoring.GoodPoints; okPoints = scoring.OkPoints; line = scoring.KiwamiThreshold;
            }
            var adlib = (JArray)saved["adlib"];
            long score = ((long)saved["good"] + (long)adlib[0]) * goodPoints + ((long)saved["ok"] + (long)adlib[1]) * okPoints
                + (long)saved["drumroll"] * ShinuchiScoring.LongHitPoints;
            saved["score"] = score;
            saved["scoreRank"] = (int)ScoreRankUtil.FromScore((int)Math.Min(score, int.MaxValue), line);
        }

        /// <summary>A score without its "match", its numbers digit for digit: what makes a repeat the same score.</summary>
        static JObject Compared(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text)) { FloatParseHandling = FloatParseHandling.Decimal };
            var score = JObject.Load(reader);
            score.Remove("match");
            return score;
        }

        void Score(HttpListenerContext context, string user, string key, string text)
        {
            ScoreTexts.Enqueue(text);
            var body = JObject.Parse(text);
            if (user == null) { Reply(context, 401, new JObject()); return; }
            if (string.IsNullOrEmpty(key)) { Reply(context, 400, new JObject()); return; }
            if (ScoreFailures.TryDequeue(out int status)) { Reply(context, status, new JObject()); return; }
            if (body.ContainsKey("versionId")) { Reply(context, 400, new JObject()); return; }
            // A server that does not name it refuses the field, as any it does not know.
            if (body.ContainsKey("match") && !Protocol.ContainsKey("scoreMatchVersion")) { Reply(context, 400, new JObject()); return; }
            if (body["match"]?["remote"] != null && !Protocol.ContainsKey("remoteScoreMatchVersion")) { Reply(context, 400, new JObject()); return; }
            if (idempotent.TryGetValue(key, out var kept))
            {
                if (JToken.DeepEquals(kept.Sent, Compared(text))) Reply(context, 200, kept.Answer);
                else Reply(context, 409, new JObject { ["code"] = "IDEMPOTENCY_CONFLICT" });
                return;
            }
            if (body["max_combo"]?.Type != JTokenType.Integer) { Reply(context, 400, new JObject()); return; }
            if (body["difficultyId"]?.Type != JTokenType.Integer) { Reply(context, 400, new JObject()); return; }
            var chart = Charts.Find(c => c.Difficulties.Any(d => c.BlockId(d.Course, d.Player) == (long)body["difficultyId"]));
            if (chart == null) { Reply(context, 404, new JObject()); return; }
            var block = chart.Difficulties.Find(d => chart.BlockId(d.Course, d.Player) == (long)body["difficultyId"]);
            var score = Saved(chart, block, body);
            idempotent[key] = (Compared(text), score);
            AcceptedUsers.Enqueue(user);
            AcceptedScores.Enqueue(body);
            Reply(context, 200, score);
        }

        /// <summary>A stored play of the chart's block: a course's single one, or "P1" / "P2".</summary>
        public void AddAccountScore(string user, Chart chart, string course, long score, int clearStatus = 0, string player = "", bool latest = true)
        {
            lock (AccountScores)
                AccountScores.Add(new JObject
                {
                    ["user"] = user, ["id"] = Hex(32), ["songId"] = IdToken(chart.Id), ["difficultyId"] = chart.BlockId(course, player),
                    ["course"] = course, ["side"] = Chart.Side(player), ["isLatest"] = latest,
                    ["good"] = 1, ["ok"] = 0, ["bad"] = 0, ["score"] = score, ["drumroll"] = 0, ["max_combo"] = 1,
                    ["ClearStatus"] = clearStatus,
                });
        }

        /// <summary>
        /// OurTaikoNet's rewards (internal/rewards), when on: what each user (by username) was given
        /// and has not seen. Every reply to a signed-in request then says how many
        /// (X-Pending-Rewards); GET /api/v2/game/rewards gives them, POST /api/v2/game/rewards/seen
        /// {"ids"} marks them. SeenRewards is every id marked, in order.
        /// </summary>
        public bool RewardsOn;
        public readonly ConcurrentQueue<long> SeenRewards = new ConcurrentQueue<long>();
        readonly Dictionary<string, List<JObject>> rewards = new Dictionary<string, List<JObject>>();
        long nextReward;

        public long GiveReward(string user, string kind, JObject data)
        {
            lock (rewards)
            {
                if (!rewards.TryGetValue(user, out var list)) rewards[user] = list = new List<JObject>();
                long id = ++nextReward;
                list.Add(new JObject { ["id"] = id, ["kind"] = kind, ["data"] = data, ["createdAt"] = DateTime.UtcNow.ToString("o") });
                return id;
            }
        }

        public int PendingRewards(string user)
        {
            lock (rewards) return rewards.TryGetValue(user, out var list) ? list.Count : 0;
        }

        /// <summary>
        /// Whether the fixture keeps 演奏バトル saves. BattleSaves is the save each user has in each
        /// series on the site ({"revision", "state"}), as
        /// OurTaikoNet's internal/battle keeps it, under BattleSave(user, series); with BattleSavesOn
        /// the fixture answers its two routes, /api/v2/game/battle/{series}.
        /// </summary>
        public bool BattleSavesOn;
        public readonly ConcurrentDictionary<string, JObject> BattleSaves = new ConcurrentDictionary<string, JObject>();
        public static string BattleSave(string user, string series) => user + "/" + series;
        /// <summary>
        /// Runs before a write is compared with what is kept, with the save's BattleSave key:
        /// another device writing first.
        /// </summary>
        public Action<string> BeforeBattleWrite;
        /// <summary>How many writes of a save the fixture took.</summary>
        public int BattleWrites;
        const string BattlePath = "/api/v2/game/battle/";
        static readonly Regex BattleSeriesId = new Regex("^[a-z0-9_]{1,32}$");

        bool Battle(HttpListenerContext context, string path, string user, string body)
        {
            if (!BattleSavesOn || !path.StartsWith(BattlePath, StringComparison.Ordinal)) return false;
            string series = path.Substring(BattlePath.Length);
            if (!BattleSeriesId.IsMatch(series)) { Reply(context, 404, new JObject { ["code"] = "NOT_FOUND" }); return true; }
            if (user == null) { Reply(context, 401, new JObject { ["code"] = "UNAUTHORIZED" }); return true; }
            string save = BattleSave(user, series);
            if (context.Request.HttpMethod == "GET")
            {
                Reply(context, 200, BattleSaves.TryGetValue(save, out var kept) ? kept.DeepClone() : new JObject { ["revision"] = 0, ["state"] = null });
                return true;
            }
            if (context.Request.HttpMethod != "PUT") { Reply(context, 405, new JObject()); return true; }
            var sent = JObject.Parse(body);
            BeforeBattleWrite?.Invoke(save);
            long current = BattleSaves.TryGetValue(save, out var now) ? (long)now["revision"] : 0;
            if ((long)sent["revision"] != current)
            {
                Reply(context, 409, new JObject { ["code"] = "BATTLE_CONFLICT", ["revision"] = current, ["state"] = now?["state"]?.DeepClone() });
                return true;
            }
            BattleSaves[save] = new JObject { ["revision"] = current + 1, ["state"] = sent["state"].DeepClone() };
            Interlocked.Increment(ref BattleWrites);
            Reply(context, 200, new JObject { ["revision"] = current + 1 });
            return true;
        }

        /// <summary>
        /// OurTaikoNet's presence (internal/presence), when on: PUT /api/v2/game/presence takes a
        /// report (PresenceReports: who, and the body) and answers with the friends in CameOnline,
        /// each once, and PresenceInterval; DELETE with ?session= ends a session (PresenceLeaves).
        /// Off, the routes are not there (404), as on a site from before presence.
        /// </summary>
        public bool PresenceOn;
        public int PresenceInterval = 30;
        public readonly ConcurrentQueue<(string User, JObject Body)> PresenceReports = new ConcurrentQueue<(string, JObject)>();
        public readonly ConcurrentQueue<(string User, string Session)> PresenceLeaves = new ConcurrentQueue<(string, string)>();
        public readonly ConcurrentQueue<JObject> CameOnline = new ConcurrentQueue<JObject>();

        /// <summary>The presence routes; false for any other request, and for all while presence is off.</summary>
        bool Presence(HttpListenerContext context, string path, string user, string body)
        {
            if (!PresenceOn || path != "/api/v2/game/presence") return false;
            if (user == null) { Reply(context, 401, new JObject()); return true; }
            if (context.Request.HttpMethod == "PUT")
            {
                PresenceReports.Enqueue((user, JObject.Parse(body)));
                var came = new JArray();
                while (CameOnline.TryDequeue(out var friend)) came.Add(friend);
                Reply(context, 200, new JObject { ["cameOnline"] = came, ["interval"] = PresenceInterval });
                return true;
            }
            if (context.Request.HttpMethod == "DELETE")
            {
                PresenceLeaves.Enqueue((user, context.Request.QueryString["session"] ?? ""));
                Reply(context, 200, new JObject { ["ok"] = true });
                return true;
            }
            return false;
        }

        /// <summary>The rewards' routes; false for any other request.</summary>
        bool Rewards(HttpListenerContext context, string path, string user, string body)
        {
            if (!RewardsOn || !path.StartsWith("/api/v2/game/rewards", StringComparison.Ordinal)) return false;
            if (user == null) { Reply(context, 401, new JObject()); return true; }
            if (context.Request.HttpMethod == "GET" && path == "/api/v2/game/rewards")
            {
                JArray list;
                lock (rewards) list = new JArray(rewards.TryGetValue(user, out var mine) ? mine.Select(r => r.DeepClone()) : Enumerable.Empty<JToken>());
                Reply(context, 200, new JObject { ["rewards"] = list });
                return true;
            }
            if (context.Request.HttpMethod == "POST" && path == "/api/v2/game/rewards/seen")
            {
                var ids = (JObject.Parse(body)["ids"] as JArray ?? new JArray()).Select(id => (long)id).ToList();
                int marked = 0;
                lock (rewards)
                    if (rewards.TryGetValue(user, out var mine))
                        marked = mine.RemoveAll(r => ids.Contains((long)r["id"]));
                foreach (long id in ids) SeenRewards.Enqueue(id);
                Reply(context, 200, new JObject { ["marked"] = marked });
                return true;
            }
            Reply(context, 404, new JObject());
            return true;
        }

        /// <summary>Gzip packs JSON replies for a client that asks for it, as OurTaiko Database does.</summary>
        public bool Gzip;
        public int GzippedReplies;

        public void Reply(HttpListenerContext context, int status, JToken body)
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            // As the site does on every answer to a signed-in request.
            string auth = context.Request.Headers["Authorization"] ?? "";
            if (RewardsOn && auth.StartsWith("Bearer ", StringComparison.Ordinal) && tokens.TryGetValue(auth.Substring(7), out string asker))
                context.Response.AddHeader("X-Pending-Rewards", PendingRewards(asker).ToString(System.Globalization.CultureInfo.InvariantCulture));
            byte[] bytes = Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None));
            if (Gzip && (context.Request.Headers["Accept-Encoding"] ?? "").Contains("gzip"))
            {
                using var packed = new MemoryStream();
                using (var zip = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Optimal, true)) zip.Write(bytes, 0, bytes.Length);
                bytes = packed.ToArray();
                context.Response.AddHeader("Content-Encoding", "gzip");
                Interlocked.Increment(ref GzippedReplies);
            }
            Bytes(context, bytes, status);
        }

        /// <summary>A file as the distribution network sends it: the range that is asked for, or all of it.</summary>
        public static void SendFile(HttpListenerContext context, byte[] bytes)
        {
            string range = context.Request.Headers["Range"];
            if (range == null) { Bytes(context, bytes); return; }
            var ends = range.Substring("bytes=".Length).Split('-');
            int from = int.Parse(ends[0]), to = Math.Min(int.Parse(ends[1]), bytes.Length - 1);
            context.Response.AddHeader("Content-Range", $"bytes {from}-{to}/{bytes.Length}");
            Bytes(context, bytes.AsSpan(from, to - from + 1).ToArray(), 206);
        }

        static void Bytes(HttpListenerContext context, byte[] bytes, int status = 200)
        {
            try
            {
                context.Response.StatusCode = status;
                context.Response.ContentLength64 = bytes.Length;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.OutputStream.Close();
            }
            catch (Exception) { }
        }

        public static string Sha(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2")));
        }

        static string Hex(int length)
        {
            var bytes = new byte[length / 2];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return string.Concat(bytes.Select(b => b.ToString("x2")));
        }
    }
}

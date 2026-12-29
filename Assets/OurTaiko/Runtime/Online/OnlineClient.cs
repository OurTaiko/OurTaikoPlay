using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// fanmade.cpp Client without rendering or Unity state, so it can be tested against a fixture
    /// server. One catalog request loads every category and chart when a server connects;
    /// song select shows each category as a folder without further catalog requests.
    ///
    /// Cache layout under the root: objects/&lt;first two hex digits>/&lt;sha256>, one verified file per
    /// content hash (TJA, audio, ...), shared by every server, account and chart. Paths stay
    /// short enough for Windows' 260-character limit. The playable TJA is never written to disk.
    /// Pending uploads live in the separate PendingScoreUploads SQLite table.
    /// </summary>
    public sealed partial class OnlineClient : IDisposable
    {
        public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);
        /// <summary>How long a 段位 attempt the server kept, but could not get OurTaikoProfile's answer for, is sent again.</summary>
        public static readonly TimeSpan DanAwardRetryPeriod = TimeSpan.FromDays(7);
        public readonly string CacheRoot;
        public string Status { get { lock (sync) return status; } }
        /// <summary>Bumped whenever charts or scores change, so views know to refresh.</summary>
        public long Revision => Interlocked.Read(ref revision);
        public bool IsUploading => uploads != null && !uploads.IsCompleted;

        readonly object sync = new object();
        readonly List<OnlineEndpoint> endpoints = new List<OnlineEndpoint>();
        readonly Dictionary<string, List<OnlineChart>> charts = new Dictionary<string, List<OnlineChart>>();
        readonly Dictionary<string, List<OnlineCategory>> categoryLists = new Dictionary<string, List<OnlineCategory>>();
        readonly Dictionary<string, List<OnlinePlaylist>> playlistLists = new Dictionary<string, List<OnlinePlaylist>>();
        /// <summary>
        /// The signed-in account's own playlists: as received at login, and read against the catalog
        /// once both are there (either may arrive first).
        /// </summary>
        readonly Dictionary<string, JToken> personalPlaylists = new Dictionary<string, JToken>();
        readonly Dictionary<string, List<OnlinePlaylist>> personalLists = new Dictionary<string, List<OnlinePlaylist>>();
        JArray danPacks;
        /// <summary>The request for the packs under way, and whether the last one failed.</summary>
        Task danPacksRequest;
        bool danPacksFailed;
        /// <summary>What each uploaded 段位 attempt (by its queue key) got back: OurTaikoProfile's reply, or why it has none.</summary>
        readonly Dictionary<string, DanAward> danAwards = new Dictionary<string, DanAward>();
        string status = "";
        long revision;
        Task uploads;
        DateTime retryAt = DateTime.MinValue;
        /// <summary>Work queued while a pass runs: that pass goes round once more instead of leaving it for the next one.</summary>
        volatile bool rerun;

        public PendingScoreQueue UploadQueue { get; }
        public PendingDanQueue DanQueue { get; }
        /// <summary>The charts prepared so far, playable while their server is not connected.</summary>
        public OfflineChartStore Offline { get; }
        /// <summary>What each played song's full audio measured, for its preview to sound the same.</summary>
        public AudioLevelStore AudioLevels { get; }
        /// <summary>The game settings of the accounts at the two seats, as the site keeps them.</summary>
        public OnlineSettings Settings { get; }
        public OnlineClient(string cacheRoot, string databasePath = null)
        {
            CacheRoot = Path.GetFullPath(cacheRoot);
            var database = new GameDatabase(databasePath ?? Path.Combine(CacheRoot, GameDatabase.FileName));
            UploadQueue = new PendingScoreQueue(database);
            DanQueue = new PendingDanQueue(database);
            Offline = new OfflineChartStore(database);
            AudioLevels = new AudioLevelStore(database);
            Settings = new OnlineSettings(new OnlineSettingsStore(database));
        }

        /// <summary>
        /// A 段位 attempt's answer: Profile is OurTaikoProfile's reply ({granted, nameplate}) or null
        /// when the server could not reach it (Error says why).
        /// </summary>
        public sealed class DanAward
        {
            public JObject Profile;
            public string Error = "";
        }

        /// <summary>
        /// The site's 段位 packs, as GET /api/v2/game/dans last listed them (LoadDanPacksAsync); null until
        /// it has. DanCourseLoader.LoadPacks reads them.
        /// </summary>
        public JArray DanPacks { get { lock (sync) return danPacks; } }

        /// <summary>Whether there are packs (Loaded, also while they are read again), or why not; None: nobody has asked for them.</summary>
        public enum DanPacksState { None, Loading, Failed, Loaded }

        public DanPacksState DanPacksNow
        {
            get
            {
                lock (sync) return danPacks != null ? DanPacksState.Loaded : danPacksRequest != null ? DanPacksState.Loading
                    : danPacksFailed ? DanPacksState.Failed : DanPacksState.None;
            }
        }

        public IReadOnlyList<OnlineEndpoint> Endpoints { get { lock (sync) return endpoints.ToArray(); } }

        /// <summary>Every chart of every connected server, in server then category order, one entry per chart id.</summary>
        public IReadOnlyList<OnlineChart> Charts
        {
            get
            {
                lock (sync)
                    return endpoints.Where(e => charts.ContainsKey(e.Id)).SelectMany(e => charts[e.Id]).ToArray();
            }
        }

        /// <summary>Every category of every connected server, in server then catalog order (empty ones included).</summary>
        public IReadOnlyList<OnlineCategory> Categories
        {
            get
            {
                lock (sync)
                    return endpoints.Where(e => categoryLists.ContainsKey(e.Id)).SelectMany(e => categoryLists[e.Id]).ToArray();
            }
        }

        /// <summary>
        /// Every playlist of every connected server: per server the account's own (owned, favorite,
        /// personal system ones) and then the catalog's, each in the server's order. Servers without
        /// playlists have none; a playlist without a playable catalog chart is left out.
        /// </summary>
        public IReadOnlyList<OnlinePlaylist> Playlists
        {
            get
            {
                lock (sync)
                    return endpoints.Where(e => playlistLists.ContainsKey(e.Id)).SelectMany(e =>
                        personalLists.TryGetValue(e.Id, out var own) ? own.Concat(playlistLists[e.Id]) : playlistLists[e.Id]).ToArray();
            }
        }

        public OnlineChart Chart(string server, string id)
        {
            lock (sync) return charts.TryGetValue(server, out var list) ? list.Find(c => c.Id == id) : null;
        }

        public OnlineEndpoint Endpoint(string id) { lock (sync) return EndpointLocked(id); }

        /// <summary>The endpoint `id`, under the lock; no delegate is made, as song select asks every frame (Best).</summary>
        OnlineEndpoint EndpointLocked(string id)
        {
            foreach (var e in endpoints) if (e.Id == id) return e;
            return null;
        }

        /// <summary>
        /// The endpoint of a server whose catalog is loaded now; null otherwise. A server that is
        /// listed but not connected (unreachable at start-up, start-up skipped) has
        /// no catalog to play from, so its charts play from the offline cache as if it were absent.
        /// </summary>
        OnlineEndpoint ConnectedEndpoint(string id) { lock (sync) return endpoints.Find(e => e.Id == id && e.IsConnected); }

        void SetStatus(string text) { lock (sync) status = text; }

        /// <summary>Drops every server and its catalog (uploads finish first). Pending scores stay on disk.</summary>
        public void Reset()
        {
            try { uploads?.Wait(); } catch (AggregateException) { }
            uploads = null;
            lock (sync)
            {
                endpoints.Clear(); charts.Clear(); categoryLists.Clear(); playlistLists.Clear();
                danPacks = null; danPacksRequest = null; danPacksFailed = false;
                personalPlaylists.Clear(); personalLists.Clear();
                retryAt = DateTime.MinValue;
            }
            Interlocked.Increment(ref revision);
        }

        /// <summary>Lists a server, not yet connected. A second entry for a connected server is reused.</summary>
        public OnlineEndpoint Add(ServerConfig config)
        {
            var endpoint = new OnlineEndpoint(config);
            lock (sync)
            {
                int existing = endpoints.FindIndex(e => e.Id == endpoint.Id);
                if (existing >= 0 && endpoints[existing].IsConnected) return endpoints[existing];
                // One that has not connected is replaced.
                if (existing >= 0) endpoints.RemoveAt(existing);
                endpoints.Add(endpoint);
            }
            return endpoint;
        }

        /// <summary>Drops the matching servers and their catalogs (uploads finish first); the others stay connected.</summary>
        public void Remove(Predicate<OnlineEndpoint> match)
        {
            try { uploads?.Wait(); } catch (AggregateException) { }
            uploads = null;
            lock (sync)
            {
                foreach (var e in endpoints.FindAll(match))
                {
                    charts.Remove(e.Id); categoryLists.Remove(e.Id); playlistLists.Remove(e.Id);
                    personalPlaylists.Remove(e.Id); personalLists.Remove(e.Id);
                }
                endpoints.RemoveAll(match);
                // A request through a server that is gone is no longer waited for (ReadDanPacksAsync).
                danPacksRequest = null;
                // The packs are the site's: they go with its last source.
                if (!endpoints.Exists(e => e.Config.site.Length > 0)) { danPacks = null; danPacksFailed = false; }
            }
            Interlocked.Increment(ref revision);
        }

        /// <summary>
        /// GET /game/scores (and, for 1P, GET /game/playlists) of a signed-in seat, with the caller
        /// holding the endpoint's transport. 2P's own playlists are not shown: the folders are 1P's.
        /// </summary>
        async Task LoadAccountDataAsync(OnlineEndpoint e, int seat, CancellationToken cancel)
        {
            var scores = new List<OnlineScore>();
            JToken playlists = null;
            try
            {
                if (e.Seats[seat].IsAuthenticated)
                {
                    scores = ReadScores(Json.Parse(await e.AuthorizedAsync("/api/v2/game/scores", cancel: cancel, seat: seat)));
                    if (seat == 0) playlists = Json.Parse(await e.AuthorizedAsync("/api/v2/game/playlists", cancel: cancel))["playlists"];
                }
            }
            catch (Exception error)
            {
                SetStatus(e.Config.DisplayName + ": " + error.Message);
                if (!e.Seats[seat].IsAuthenticated) SetAccountData(e, seat, scores, null);
                throw;
            }
            SetAccountData(e, seat, scores, playlists);
        }

        /// <summary>The scores of an answer of GET /game/scores.</summary>
        static List<OnlineScore> ReadScores(JToken reply)
        {
            if (!(reply?["scores"] is JArray scoreList)) throw new OnlineException("API_SCORES_INVALID");
            var scores = new List<OnlineScore>();
            foreach (var v in scoreList) scores.Add(OnlineScore.From(v));
            return scores;
        }

        /// <summary>
        /// The part of `answer` for an endpoint, by the name the site knows the source by.
        /// The servers that are sources of one site are loaded together: one request to the site
        /// answers for all of them what each would answer by itself (GET /api/v2/game/sources).
        /// </summary>
        static JToken SourceOf(JToken answer, OnlineEndpoint e)
        {
            if (answer?["sources"] is JArray sources)
                foreach (var source in sources)
                    if (Json.Str(source, "id") == e.Config.SourceId) return source;
            throw new OnlineException("API_SOURCES_INVALID");
        }

        /// <summary>
        /// Loads the song lists of every endpoint of a site in one request;
        /// accounts and scores are untouched. The request failing fails them all and keeps what
        /// each had; otherwise each endpoint's own failure is reported in the result (null: loaded).
        /// The site's 段位 packs are then asked for as well, without being waited for (LoadDanPacksAsync).
        /// </summary>
        public async Task<Exception[]> LoadSiteAsync(IReadOnlyList<OnlineEndpoint> site, CancellationToken cancel = default)
        {
            if (site.Count == 0) return Array.Empty<Exception>();
            foreach (var e in site) if (!e.HasValidUrl()) throw new OnlineException("SERVER_URL_INVALID");
            var failures = new Exception[site.Count];
            var held = new List<OnlineEndpoint>();
            try
            {
                foreach (var e in site) { await e.Transport.WaitAsync(cancel); held.Add(e); }
                CatalogAnswer answer;
                try
                {
                    foreach (var e in site) SetStatus(e.Config.DisplayName + ": loading catalog");
                    answer = await CatalogAnswer.ParseAsync(await site[0].SiteRequestBytesAsync("/api/v2/game/sources?parts=catalog", cancel), cancel);
                }
                catch (Exception error)
                {
                    foreach (var e in site) SetStatus(e.Config.DisplayName + ": " + error.Message);
                    throw;
                }
                for (int i = 0; i < site.Count; i++)
                {
                    var e = site[i];
                    try
                    {
                        var source = SourceOf(answer.Root, e);
                        var catalog = source["catalog"] as JObject ?? throw new OnlineException("API_SOURCES_INVALID");
                        ApplyCatalog(e, catalog, answer.ChartsOf(catalog), cancel);
                    }
                    catch (Exception error) when (!(error is OperationCanceledException))
                    {
                        SetStatus(e.Config.DisplayName + ": " + error.Message);
                        failures[i] = error;
                    }
                }
            }
            finally { foreach (var e in held) e.Transport.Release(); }
            _ = LoadDanPacksAsync();
            Update();
            return failures;
        }

        /// <summary>
        /// Signs a seat in to every endpoint of a site with one game session, and loads its scores
        /// (and 1P's playlists) on all of them in one request.
        /// </summary>
        /// <param name="renew">Trades again when the site refuses the session (GameSession).</param>
        public async Task UseAccountAsync(IReadOnlyList<OnlineEndpoint> site, int seat, string token, string userId, string nickname,
            Func<CancellationToken, Task<string>> renew, CancellationToken cancel = default)
        {
            if (site.Count == 0) return;
            var session = new GameSession(token, renew);
            var held = new List<OnlineEndpoint>();
            try
            {
                foreach (var e in site) { await e.Transport.WaitAsync(cancel); held.Add(e); }
                lock (sync)
                    foreach (var e in site)
                    {
                        e.UseAccount(seat, session, userId, nickname);
                        if (seat == 0) { personalPlaylists.Remove(e.Id); personalLists.Remove(e.Id); }
                    }
                string path = "/api/v2/game/sources?parts=" + (seat == 0 ? "scores,playlists" : "scores");
                JToken answer;
                try
                {
                    answer = Json.Parse(await session.SendAsync(bearer => site[0].SiteRequestAsync(path, cancel, bearer), cancel));
                    // Read before anything is kept: every endpoint gets its scores, or none does.
                    var read = site.Select(e =>
                    {
                        var source = SourceOf(answer, e);
                        return (Scores: ReadScores(source["scores"]), Playlists: seat == 0 ? source["playlists"]?["playlists"] : null);
                    }).ToArray();
                    for (int i = 0; i < site.Count; i++) SetAccountData(site[i], seat, read[i].Scores, read[i].Playlists);
                }
                catch (Exception error)
                {
                    foreach (var e in site) SetStatus(e.Config.DisplayName + ": " + error.Message);
                    throw;
                }
            }
            finally { foreach (var e in held) e.Transport.Release(); }
            Interlocked.Increment(ref revision);
            RetryNow();
        }

        /// <summary>
        /// Signs a seat in with a game session traded for its OurTaiko account and loads its scores
        /// (and 1P's playlists).
        /// </summary>
        /// <param name="renew">Trades again when the session expires.</param>
        public async Task UseAccountAsync(OnlineEndpoint e, int seat, string token, string userId, string nickname,
            Func<CancellationToken, Task<string>> renew, CancellationToken cancel = default)
        {
            var session = new GameSession(token, renew);
            await e.Transport.WaitAsync(cancel);
            try
            {
                lock (sync)
                {
                    e.UseAccount(seat, session, userId, nickname);
                    if (seat == 0) { personalPlaylists.Remove(e.Id); personalLists.Remove(e.Id); }
                }
                await LoadAccountDataAsync(e, seat, cancel);
            }
            finally { e.Transport.Release(); }
            Interlocked.Increment(ref revision);
            RetryNow();
        }

        /// <summary>A seat back to a guest: its scores (and 1P's playlists) are dropped. Pending scores stay queued.</summary>
        public void SignOut(OnlineEndpoint e, int seat)
        {
            // While the seat can still speak for its player: the site shows them offline at once.
            Presence.Shared.Leave(seat, e);
            lock (sync)
            {
                e.Seats[seat].SignOut();
                if (seat == 0) { personalPlaylists.Remove(e.Id); personalLists.Remove(e.Id); }
            }
            Interlocked.Increment(ref revision);
        }

        /// <summary>Replaces a seat's scores and, for 1P, the account's own playlists as received.</summary>
        void SetAccountData(OnlineEndpoint e, int seat, List<OnlineScore> scores, JToken playlists)
        {
            lock (sync)
            {
                var s = e.Seats[seat];
                s.Scores.Clear(); s.Best.Clear();
                foreach (var score in scores) { s.Scores.Add(score); s.IndexScore(score); }
                if (seat == 0)
                {
                    if (playlists == null) personalPlaylists.Remove(e.Id);
                    else personalPlaylists[e.Id] = playlists.DeepClone(); // a node of the answer it came in would hold all of it in memory
                    ReadPersonalPlaylists(e);
                }
            }
            Interlocked.Increment(ref revision);
        }

        /// <summary>
        /// Reads the account's own playlists against the endpoint's catalog.
        /// Called with `sync` held, whenever the account's playlists or the catalog changed. Playlists
        /// the client cannot read are left out; the catalog and the login are not affected.
        /// </summary>
        void ReadPersonalPlaylists(OnlineEndpoint e)
        {
            personalLists.Remove(e.Id);
            if (!personalPlaylists.TryGetValue(e.Id, out var received) || !charts.TryGetValue(e.Id, out var catalog)) return;
            try { personalLists[e.Id] = ReadPlaylists(received, e, new HashSet<string>(catalog.Select(c => c.Id))); }
            catch (OnlineException error) { status = e.Config.DisplayName + ": " + error.Message; }
        }

        /// <summary>
        /// Loads the complete catalog; the account and its scores are untouched. A failure keeps the
        /// catalog loaded before.
        /// </summary>
        public async Task LoadCatalogAsync(OnlineEndpoint e, CancellationToken cancel = default)
        {
            if (!e.HasValidUrl()) throw new OnlineException("SERVER_URL_INVALID");
            await e.Transport.WaitAsync(cancel);
            try { await BootstrapAsync(e, cancel); }
            finally { e.Transport.Release(); }
            Update();
        }

        /// <summary>
        /// The playlists of a catalog or of GET /game/playlists that have a chart of `catalog`, in
        /// their order. The field is optional: servers without playlists omit it.
        /// </summary>
        static List<OnlinePlaylist> ReadPlaylists(JToken value, OnlineEndpoint e, ICollection<string> catalog)
        {
            var playlists = new List<OnlinePlaylist>();
            if (value == null || value.Type == JTokenType.Null) return playlists;
            if (!(value is JArray list)) throw new OnlineException("API_PLAYLIST_INVALID");
            var ids = new HashSet<string>();
            foreach (var item in list)
            {
                var playlist = OnlinePlaylist.From(item, e.Id, e.Config.DisplayName, catalog);
                if (!ids.Add(playlist.Id)) throw new OnlineException("API_PLAYLIST_INVALID");
                if (playlist.ChartIds.Count > 0) playlists.Add(playlist);
            }
            return playlists;
        }

        /// <summary>
        /// One GET /game/catalog (the public song list, the same signed in or not), with the caller
        /// holding the endpoint's transport.
        /// </summary>
        async Task BootstrapAsync(OnlineEndpoint e, CancellationToken cancel)
        {
            try
            {
                SetStatus(e.Config.DisplayName + ": loading catalog");
                var answer = await CatalogAnswer.ParseAsync(await e.RequestBytesAsync("/api/v2/game/catalog", cancel: cancel), cancel);
                ApplyCatalog(e, answer.Root, answer.ChartsOf(answer.Root), cancel);
            }
            catch (Exception error)
            {
                SetStatus(e.Config.DisplayName + ": " + error.Message);
                throw;
            }
        }

        /// <summary>
        /// Takes a catalog (the answer of GET /game/catalog) as the endpoint's song list.
        /// </summary>
        /// <param name="snapshot">The catalog without its charts.</param>
        /// <param name="chartList">Its charts as they were read (CatalogAnswer); null when it has none.</param>
        void ApplyCatalog(OnlineEndpoint e, JObject snapshot, CatalogAnswer.Charts chartList, CancellationToken cancel)
        {
            {
                if (!SupportsProtocol(snapshot)) throw new OnlineException("SERVER_PROTOCOL_UNSUPPORTED");
                if (!(snapshot["categories"] is JArray categoryList)
                    || chartList == null || Json.Number(snapshot, "chartCount") != chartList.Count)
                    throw new OnlineException("API_BOOTSTRAP_INVALID");
                var folders = new List<OnlineCategory>();
                var byCategory = new Dictionary<string, OnlineCategory>();
                var expectedCounts = new Dictionary<string, long>();
                var actualCounts = new Dictionary<string, long>();
                foreach (var v in categoryList)
                {
                    string id = Json.Str(v, "id");
                    if (!ValidCategory(id) || byCategory.ContainsKey(id)) throw new OnlineException("API_CATEGORY_INVALID");
                    var folder = new OnlineCategory { Server = e.Id, ServerName = e.Config.DisplayName,
                        Id = id, Name = new OnlineTitle(Json.Str(v, "title"), v["titleTranslations"]), Genre = Json.Str(v, "genre"), ScenePreset = Json.Optional(v, "scenePreset") };
                    folders.Add(folder);
                    byCategory.Add(id, folder);
                    expectedCounts.Add(id, Json.Number(v, "chartCount"));
                    actualCounts.Add(id, 0);
                }
                var byId = new Dictionary<string, OnlineChart>();
                foreach (var (chart, memberships) in chartList.Read)
                {
                    cancel.ThrowIfCancellationRequested();
                    chart.Server = e.Id;
                    if (byId.ContainsKey(chart.Id)) throw new OnlineException("API_BOOTSTRAP_INVALID");
                    byId.Add(chart.Id, chart);
                    if (memberships == null) throw new OnlineException("API_CATEGORY_INVALID");
                    var seenCategories = new HashSet<string>();
                    foreach (string membership in memberships)
                    {
                        if (membership == null || !byCategory.TryGetValue(membership, out var folder)
                            || !seenCategories.Add(membership)) throw new OnlineException("API_CATEGORY_INVALID");
                        actualCounts[folder.Id]++;
                        if (chart.IsPlayable) folder.ChartIds.Add(chart.Id);
                    }
                }
                // The chart the reading stopped at, after the ones before it were found good.
                if (chartList.Error != null) throw chartList.Error;
                var list = new List<OnlineChart>();
                var seen = new HashSet<string>();
                foreach (var folder in folders)
                {
                    if (actualCounts[folder.Id] != expectedCounts[folder.Id]) throw new OnlineException("API_CATEGORY_INVALID");
                    foreach (var id in folder.ChartIds)
                    {
                        if (!seen.Add(id)) continue;
                        var chart = byId[id];
                        chart.Category = folder.Title; chart.Genre = folder.Genre;
                        list.Add(chart);
                    }
                }
                var playlists = ReadPlaylists(snapshot["playlists"], e, seen);
                var (issuer, service) = ReadSso(snapshot["sso"]);
                cancel.ThrowIfCancellationRequested();
                lock (sync)
                {
                    e.SsoIssuer = issuer; e.SsoService = service;
                    e.GenreFrame = ReadGenreFrame(snapshot["genreFrame"]);
                    e.TakesScoreMatches = snapshot["scoreMatchVersion"]?.Type == JTokenType.Integer && (long)snapshot["scoreMatchVersion"] == 1;
                    e.TakesRemoteScoreMatches = snapshot["remoteScoreMatchVersion"]?.Type == JTokenType.Integer && (long)snapshot["remoteScoreMatchVersion"] == 1;
                    e.RefusedRemoteScores.Clear();
                    charts[e.Id] = list;
                    categoryLists[e.Id] = folders;
                    playlistLists[e.Id] = playlists;
                    ReadPersonalPlaylists(e);
                    e.ChartCount = list.Count;
                    e.IsConnected = true;
                }
                Interlocked.Increment(ref revision);
                SetStatus(e.Config.DisplayName + ": " + list.Count + " songs ready" + (e.IsAuthenticated ? "" : " (guest; scores disabled)"));
            }
        }

        /// <summary>
        /// Asks the site for its 段位 packs in the background (GET /api/v2/game/dans); while that is under
        /// way, another call waits for the same request. Nothing else waits: the endpoint's transport is not
        /// taken. A failure throws nothing and keeps the packs there were (DanPacksNow). Does nothing while
        /// no source of the site is connected.
        /// </summary>
        public Task LoadDanPacksAsync()
        {
            lock (sync)
            {
                if (danPacksRequest != null) return danPacksRequest;
                var e = ConnectedSource();
                if (e == null) return Task.CompletedTask;
                return danPacksRequest = Task.Run(() => ReadDanPacksAsync(e));
            }
        }

        async Task ReadDanPacksAsync(OnlineEndpoint e)
        {
            JArray packs = null;
            try
            {
                var reply = Json.Parse(await e.SiteRequestAsync(DansRoute));
                if (Json.Number(reply, "danVersion") != 2) throw new OnlineException("API_DANS_INVALID");
                packs = reply["packs"] as JArray ?? throw new OnlineException("API_DANS_INVALID");
            }
            catch (Exception error) { Log.Warn("Online", "段位 packs unavailable: " + error.Message); }
            lock (sync)
            {
                // The server was dropped meanwhile, and its packs with it.
                if (!endpoints.Contains(e)) return;
                danPacksRequest = null;
                danPacksFailed = packs == null;
                danPacks = packs ?? danPacks;
            }
        }

        /// <summary>A source of the site that is connected, to ask the site through; null when none is.</summary>
        OnlineEndpoint ConnectedSource() { lock (sync) return endpoints.Find(e => e.IsConnected && e.Config.site.Length > 0); }

        /// <summary>The site's own 段位 routes: its packs (a course's code follows it), and where attempts go.</summary>
        const string DansRoute = "/api/v2/game/dans", DanResultsRoute = "/api/v2/game/dan-results";

        /// <summary>
        /// One 段位 course of the site by its code (GET /api/v2/game/dans/{code}), listed in a pack or
        /// not; DanCourseLoader.LoadCode reads it. HttpStatusException 404: no course has the code.
        /// SERVER_NOT_CONNECTED while no source of the site is connected.
        /// </summary>
        public async Task<JObject> DanByCodeAsync(string code, CancellationToken cancel = default)
        {
            var e = ConnectedSource();
            if (e == null) throw new OnlineException("SERVER_NOT_CONNECTED");
            return Json.Parse(await e.SiteRequestAsync(DansRoute + "/" + Uri.EscapeDataString(code), cancel));
        }

        /// <summary>A connected source of the site the seat is signed in to, whose session is the whole site's; null for a guest.</summary>
        OnlineEndpoint SiteEndpoint(int seat)
        {
            lock (sync) return endpoints.Find(e => e.Config.site.Length > 0 && e.IsConnected && HasAccount(e, seat));
        }

        /// <summary>The endpoint that is a source of the site `e` is one of.</summary>
        OnlineEndpoint SourceBeside(OnlineEndpoint e, string source)
        {
            lock (sync) return endpoints.Find(x => x.Config.site == e.Config.site && x.Config.SourceId == source);
        }

        /// <summary>
        /// A song's score for its 段位 attempt (SubmitDanAttempt's scores): the score as it is uploaded
        /// alone, with the source the chart is of and the hashes of the block and audio that were
        /// played, which the site checks as the game does for a score of its own. null when the seat is
        /// not signed in to the site or the chart is of no source of it: the score then goes up alone.
        /// </summary>
        public JObject DanAttemptScore(OnlineChart chart, int difficulty, OnlineScore score, PlayRecord replay, string side, int seat = 0)
        {
            var site = SiteEndpoint(seat);
            var e = Endpoint(chart.Server);
            if (site == null || e == null || e.Config.site != site.Config.site) return null;
            var block = SideBlock(chart, difficulty, side);
            if (block == null) return null;
            var body = ScoreBody(block, score, replay);
            body["source"] = e.Config.SourceId;
            body["chartHash"] = block.ChartHash; body["audioHash"] = chart.AudioHash;
            return body;
        }

        /// <summary>
        /// Queues an attempt at a 段位 course of the site for the seat's account, then sends it in the
        /// background like scores (POST /api/v2/game/dan-results); the site gives what it earns.
        /// </summary>
        /// <param name="scores">
        /// The played songs' scores in song order (DanAttemptScore; null for a song without one). They
        /// go with the attempt: the site saves each in its own source, and the attempt with their ids.
        /// </param>
        /// <returns>The queue key, or null when the seat is not signed in to the site.</returns>
        public string SubmitDanAttempt(string courseId, int verdict, int songsPlayed, IReadOnlyList<JObject> scores = null, int seat = 0)
        {
            var e = SiteEndpoint(seat);
            if (e == null) return null;
            // One entry a song played: a song whose score is not given has none.
            var sent = new JArray();
            for (int i = 0; i < songsPlayed; i++)
                sent.Add(scores != null && i < scores.Count && scores[i] != null ? scores[i] : (JToken)JValue.CreateNull());
            var body = new JObject { ["courseId"] = courseId, ["verdict"] = verdict, ["scores"] = sent };
            string key = RandomKey();
            try
            {
                DanQueue.Enqueue(e.SiteAccountIdOf(seat), key, body.ToString(Newtonsoft.Json.Formatting.None));
                RetryNow();
                return key;
            }
            catch (Exception error) { SetStatus("段位 queue error: " + error.Message); return null; }
        }

        /// <summary>The answer an uploaded attempt got; null while it waits in the queue.</summary>
        public DanAward Award(string key)
        {
            lock (sync) return key != null && danAwards.TryGetValue(key, out var award) ? award : null;
        }

        /// <summary>The catalog's "genreFrame": a bar_genre frame 0-12; anything else, or none, is 0.</summary>
        public static int ReadGenreFrame(JToken value) =>
            value?.Type == JTokenType.Integer && (long)value >= 0 && (long)value <= 12 ? (int)(long)value : 0;

        /// <summary>
        /// Whether a catalog names version 1 of each thing this client needs of a server:
        /// blocks as slots of course × side with their ids (Fanmade 042), signed resource links and replay uploads.
        /// </summary>
        static bool SupportsProtocol(JObject snapshot) =>
            snapshot["chartSlotVersion"]?.Type == JTokenType.Integer && (long)snapshot["chartSlotVersion"] == 1
            && snapshot["resourceDownloadVersion"]?.Type == JTokenType.Integer && (long)snapshot["resourceDownloadVersion"] == 1
            && snapshot["scoreReplayVersion"]?.Type == JTokenType.Integer && (long)snapshot["scoreReplayVersion"] == 1;

        /// <summary>
        /// The catalog's "sso": where a game signed in to an OurTaiko account trades it for a session
        /// of this server. Optional; anything but an https issuer (http only on loopback, for
        /// development) and a plain service name is ignored, and nobody can sign in to the server.
        /// </summary>
        static (string Issuer, string Service) ReadSso(JToken value)
        {
            if (!(value is JObject sso) || sso["issuer"]?.Type != JTokenType.String || sso["service"]?.Type != JTokenType.String) return ("", "");
            string issuer = ((string)sso["issuer"]).TrimEnd('/'), service = (string)sso["service"];
            bool secure = Uri.TryCreate(issuer, UriKind.Absolute, out var uri) && uri.Query.Length == 0 && uri.Fragment.Length == 0
                && uri.UserInfo.Length == 0 && (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback));
            bool named = service.Length > 0 && service.Length <= 100 && service.All(c => c > ' ' && c < 127);
            return secure && named ? (issuer, service) : ("", "");
        }

        static bool ValidCategory(string id) => id.Length > 0 && id.Length <= 64 && id[0] >= 'a' && id[0] <= 'z'
            && id.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-');

        /// <summary>The block of this course on the side played; without one, what the song list shows (1P alone).</summary>
        static OnlineDifficulty SideBlock(OnlineChart chart, int difficulty, string side)
            => chart == null || difficulty < 0 || difficulty >= 5 ? null
                : side == null ? chart.Difficulties[difficulty] : chart.BlockOn(difficulty, side);

        /// <summary>
        /// Whether the seat is signed in to the server. Each seat has its own account (2P signs in
        /// through the account center only).
        /// </summary>
        static bool HasAccount(OnlineEndpoint e, int seat) => seat >= 0 && seat < OnlineEndpoint.SeatCount && e.Seats[seat].IsAuthenticated;

        /// <summary>The seat's account's best on this chart and course; null for a guest.</summary>
        public OnlineScore Best(OnlineChart chart, int difficulty, int seat = 0, string side = null)
        {
            var block = SideBlock(chart, difficulty, side);
            if (block == null) return null;
            lock (sync)
            {
                var e = EndpointLocked(chart.Server);
                return e != null && HasAccount(e, seat) && e.Seats[seat].Best.TryGetValue(OnlineEndpoint.ScoreKey(chart.Id, block.Name), out var best) ? best : null;
            }
        }

        /// <summary>
        /// The queue key Submit would queue a play under (OnlineEndpoint.AccountIdOf); null when it
        /// would queue nothing: a guest, no block on the side played, or a chart neither connected nor cached.
        /// </summary>
        public string UploadAccount(OnlineChart chart, int difficulty, int seat = 0, string side = null, string offlineAccount = null)
        {
            if (SideBlock(chart, difficulty, side) == null) return null;
            var e = Endpoint(chart.Server);
            if (e != null && e.IsConnected) return HasAccount(e, seat) ? e.AccountIdOf(seat) : null;
            return string.IsNullOrEmpty(offlineAccount) || Offline.Get(chart.Server, chart.Id) == null ? null : offlineAccount;
        }

        /// <summary>
        /// Queues a finished play of a logged-in account, then sends it in the background. Guests
        /// and unknown charts are not uploaded. The request body and its idempotency key are fixed
        /// when queued, so retries never create a second score.
        /// </summary>
        /// <param name="seat">The account the play belongs to.</param>
        /// <param name="side">The block played (decided before the play).</param>
        /// <param name="offlineAccount">
        /// A play of a cached chart while its server is not connected is queued under
        /// this (the queue key the seat's account has there, OnlineEndpoint.AccountIdOf)
        /// and sent once that account is signed in to the server again; null queues nothing offline.
        /// </param>
        /// <param name="match">The two-player play it is one of the two scores of; null for any other.</param>
        public bool Submit(OnlineChart chart, int difficulty, OnlineScore score, PlayRecord replay = null, int seat = 0, string side = null,
            string offlineAccount = null, ScoreMatch match = null)
        {
            string account = UploadAccount(chart, difficulty, seat, side, offlineAccount);
            if (account == null) return false;
            var block = SideBlock(chart, difficulty, side);
            try
            {
                UploadQueue.Enqueue(account, RandomKey(), ScoreBody(block, score, replay).ToString(Newtonsoft.Json.Formatting.None), block.ChartHash, chart.AudioHash, chart.Id, match);
                RetryNow();
                return true;
            }
            catch (Exception error) { SetStatus("Score queue error: " + error.Message); return false; }
        }

        /// <summary>A score as POST /game/scores takes it.</summary>
        static JObject ScoreBody(OnlineDifficulty block, OnlineScore score, PlayRecord replay)
        {
            // The block that was played names the song and course.
            var body = new JObject { ["difficultyId"] = block.Id };
            // No score: the servers work it out from the counts by the chart's scoring (their
            // "score" field is deprecated), so every game version agrees.
            body["good"] = score.Good; body["ok"] = score.Ok; body["bad"] = score.Bad;
            body["drumroll"] = score.Drumroll; body["max_combo"] = score.MaxCombo;
            body["ClearStatus"] = score.ClearStatus;
            // Sent only when there are any, so a play without them reads the same as before they existed.
            if (score.AdLibGood > 0 || score.AdLibOk > 0) body["adlib"] = new JArray(score.AdLibGood, score.AdLibOk);
            if (score.Mines > 0) body["mines"] = score.Mines;
            body["replay_data"] = replay != null ? replay.ToJson() : JValue.CreateNull();
            return body;
        }

        /// <summary>
        /// A queued score's body with the two-player play it belongs to. The rest stays the text it was
        /// queued as: read and written again, a recording's time can come out as another number, and the
        /// server would take a repeat for a different score (409). ScoreBody wrote it: a JSON object
        /// with fields and nothing after its closing brace.
        /// </summary>
        static string WithMatch(PendingScoreUpload queued)
            => queued.Body.Substring(0, queued.Body.Length - 1) + ",\"match\":"
                + new ScoreMatch(queued.MatchId, queued.MatchSeat, queued.MatchRemote).ToJson().ToString(Newtonsoft.Json.Formatting.None) + "}";

        /// <summary>Called every frame: starts a background upload pass at most every 30 s and never waits for HTTP.</summary>
        public void Update()
        {
            lock (sync)
            {
                if (uploads != null && !uploads.IsCompleted) return;
                if (uploads != null && uploads.IsFaulted) status = "Score upload error: " + uploads.Exception?.GetBaseException().Message;
                var now = DateTime.UtcNow;
                if (endpoints.Count == 0 || now < retryAt) return;
                retryAt = now + RetryInterval;
                uploads = Task.Run(DrainAsync);
            }
        }

        /// <summary>Starts the next upload pass at once instead of after the 30 s retry interval.</summary>
        public void RetryNow()
        {
            lock (sync) { retryAt = DateTime.MinValue; rerun = true; }
            Update();
        }

        public Task WaitForUploadsAsync() => uploads ?? Task.CompletedTask;

        /// <summary>
        /// One upload pass: the queued scores, then the queued 段位 attempts; round again
        /// while work was queued meanwhile (rerun).
        /// </summary>
        async Task DrainAsync()
        {
            do
            {
                rerun = false;
                await DrainScoresAsync();
                await DrainDansAsync();
            } while (rerun);
        }

        /// <summary>
        /// Sends each signed-in seat's queued scores to its connected server. A score whose block or
        /// audio the song has replaced since, or that the server refuses for good, is kept aside
        /// (PendingScoreQueue.Reject); any other failure leaves that account's queue for a later pass.
        /// So does a 400 to a score that named its two-player play: the server may no longer know the
        /// field its catalog had, so from then on it is sent none, and what it says to the score
        /// without decides. A remote play's score is never sent without its play: it waits, and the ones
        /// after it go on, while the server's catalog does not take such plays, and until the next catalog
        /// after a 400. Once another player has the seat, the rest of the queue waits for its own.
        /// </summary>
        async Task DrainScoresAsync()
        {
            foreach (var e in Endpoints)
            for (int seat = 0; seat < OnlineEndpoint.SeatCount; seat++)
            {
                if (!e.IsConnected || !e.Seats[seat].IsAuthenticated) continue;
                // Both seats may be the same account: its scores go up once.
                if (seat == 1 && e.Seats[0].IsAuthenticated && e.AccountIdOf(0) == e.AccountIdOf(1)) continue;
                string user = e.Seats[seat].UserId;
                foreach (var queued in UploadQueue.Pending(e.AccountIdOf(seat)))
                {
                    bool named = false, remote = queued.MatchRemote;
                    if (remote)
                        lock (sync) if (!e.TakesRemoteScoreMatches || e.RefusedRemoteScores.Contains(queued.Key)) continue;
                    try
                    {
                        OnlineScore score;
                        await e.Transport.WaitAsync();
                        try
                        {
                            if (!IsSeated(e, seat, user)) break;
                            // A score belongs to the block it was played on and to the audio; if either
                            // changed since, keep it aside.
                            if (string.IsNullOrEmpty(queued.ChartHash) || !Json.HexId(queued.AudioHash ?? "", 64))
                            { UploadQueue.Reject(queued.Key); continue; }
                            var current = OnlineChart.From(Json.Parse(await e.AuthorizedAsync("/api/v2/charts/" + (queued.Song ?? Json.Str(Json.Parse(queued.Body), "songId")) + "?by=id")), e.Id);
                            var manifest = await e.ResourcesAsync(current.Id);
                            if (manifest.Audio.Hash != current.AudioHash)
                                throw new OnlineException("CHART_UPDATING");
                            if (!current.Blocks.Any(b => b.ChartHash == queued.ChartHash) || current.AudioHash != queued.AudioHash)
                            { UploadQueue.Reject(queued.Key); continue; }
                            named = remote || e.TakesScoreMatches && !string.IsNullOrEmpty(queued.MatchId);
                            score = OnlineScore.From(Json.Parse(await e.AuthorizedAsync("/api/v2/game/scores", named ? WithMatch(queued) : queued.Body, queued.Key, seat: seat)));
                        }
                        finally { e.Transport.Release(); }
                        KeepScore(e, user, score);
                        SetStatus(e.Config.DisplayName + ": score uploaded");
                        Interlocked.Increment(ref revision);
                        UploadQueue.Remove(queued.Key);
                    }
                    catch (HttpStatusException error)
                    {
                        SetStatus(e.Config.DisplayName + ": score pending (" + error.Message + ")");
                        if (remote && named && error.Status == 400)
                        {
                            lock (sync) e.RefusedRemoteScores.Add(queued.Key);
                            continue;
                        }
                        if (named && error.Status == 400)
                        {
                            lock (sync) e.TakesScoreMatches = false;
                            break;
                        }
                        // 409 (the chart's files changed mid-play) and other permanent refusals are kept aside.
                        if (error.Status >= 400 && error.Status < 500 && error.Status != 401 && error.Status != 408 && error.Status != 429)
                        {
                            UploadQueue.Reject(queued.Key);
                            SetStatus(e.Config.DisplayName + ": score rejected (" + error.Message + "), saved locally");
                        }
                        else break;
                    }
                    catch (Exception error) { SetStatus(e.Config.DisplayName + ": score pending (" + error.Message + ")"); break; }
                }
            }
        }

        /// <summary>How many scores of 1P's account on the server wait in the queue.</summary>
        public int PendingCount(OnlineEndpoint e) => UploadQueue.Pending(e.AccountId).Length;

        /// <summary>
        /// Each signed-in seat's queued 段位 attempts (2P's come from a lone 2P): to the site, and those a
        /// version before the site had courses of its own left queued for one of its sources, to that
        /// source as that version would have sent them.
        /// </summary>
        async Task DrainDansAsync()
        {
            var sent = new HashSet<string>();
            for (int seat = 0; seat < OnlineEndpoint.SeatCount; seat++)
            {
                // Both seats may be the same account: its attempts go up once.
                int account = seat;
                foreach (var e in Endpoints)
                {
                    // Before the queue, which is then this user's or not sent (IsSeated).
                    string user = e.Seats[account].UserId;
                    if (e.IsConnected && HasAccount(e, account) && sent.Add(e.AccountIdOf(account)))
                        await DrainDansAsync(e, account, user, e.AccountIdOf(account), _ => e,
                            queued => e.AuthorizedAsync(SourceDanRoute(queued), queued.Body, queued.Key, seat: account));
                }
                var site = SiteEndpoint(account);
                string player = site?.Seats[account].UserId;
                if (site != null && sent.Add(site.SiteAccountIdOf(account)))
                    await DrainDansAsync(site, account, player, site.SiteAccountIdOf(account), score => SourceBeside(site, Json.Optional(score, "source")),
                        queued => site.AuthorizedSiteAsync(DanResultsRoute, account, body: queued.Body, key: queued.Key));
            }
        }

        /// <summary>
        /// Where an old attempt goes on its source: dan-results. One from still earlier was queued as a
        /// count of songs, which only the deprecated dan-attempts takes.
        /// </summary>
        static string SourceDanRoute(PendingDanAttempt queued)
            => Json.Parse(queued.Body)["scores"] is JArray ? DanResultsRoute : "/api/v2/game/dan-attempts";

        /// <summary>
        /// Sends the attempts queued under one account key, until one should be tried again later or
        /// another player has the seat.
        /// </summary>
        /// <param name="account">The seat the account is signed in to.</param>
        /// <param name="user">The user whose queue it is.</param>
        /// <param name="sourceOf">The endpoint a sent score was played on (null: not known here).</param>
        async Task DrainDansAsync(OnlineEndpoint e, int account, string user, string queue, Func<JToken, OnlineEndpoint> sourceOf, Func<PendingDanAttempt, Task<string>> send)
        {
            foreach (var queued in DanQueue.Pending(queue))
            {
                try
                {
                    JObject reply;
                    await e.Transport.WaitAsync();
                    try
                    {
                        if (!IsSeated(e, account, user)) return;
                        reply = Json.Parse(await send(queued));
                    }
                    finally { e.Transport.Release(); }
                    // The scores saved with the attempt, one for each sent: the seat's, as if each had gone up alone.
                    if (reply["scores"] is JArray saved && Json.Parse(queued.Body)["scores"] is JArray scores)
                        for (int i = 0; i < saved.Count && i < scores.Count; i++)
                            if (saved[i] is JObject && scores[i] is JObject && sourceOf(scores[i]) is OnlineEndpoint source)
                                KeepScore(source, user, OnlineScore.From(saved[i]));
                    var award = new DanAward
                    {
                        Profile = reply["profile"] as JObject,
                        Error = reply["profileError"]?.Type == JTokenType.String ? (string)reply["profileError"] : "",
                    };
                    // The server kept the attempt but OurTaikoProfile did not answer. The server asks it
                    // again when the same attempt (key) comes again, so it stays queued for a while.
                    bool again = award.Profile == null && award.Error.Length > 0 && DateTime.UtcNow.Ticks - queued.Created < DanAwardRetryPeriod.Ticks;
                    lock (sync) { danAwards[queued.Key] = award; status = e.Config.DisplayName + (again ? ": 段位 result uploaded, reward pending" : ": 段位 result uploaded"); }
                    Interlocked.Increment(ref revision);
                    if (again) continue;
                    DanQueue.Remove(queued.Key);
                }
                catch (HttpStatusException error)
                {
                    SetStatus(e.Config.DisplayName + ": 段位 result pending (" + error.Message + ")");
                    if (error.Status >= 400 && error.Status < 500 && error.Status != 401 && error.Status != 408 && error.Status != 429)
                    {
                        DanQueue.Reject(queued.Key);
                        lock (sync) danAwards[queued.Key] = new DanAward { Error = error.Message };
                    }
                    else return;
                }
                catch (Exception error) { SetStatus(e.Config.DisplayName + ": 段位 result pending (" + error.Message + ")"); return; }
            }
        }

        /// <summary>
        /// Whether the seat is still signed in as that user. A sign-in takes the transport before it
        /// changes the seat (UseAccountAsync), so what is sent with it held is sent as the user asked for.
        /// </summary>
        bool IsSeated(OnlineEndpoint e, int seat, string user)
        {
            lock (sync) return e.Seats[seat].IsAuthenticated && e.Seats[seat].UserId == user;
        }

        /// <summary>Adds a score a server saved to the seats signed in as the user it is of: none any more, or both.</summary>
        void KeepScore(OnlineEndpoint e, string user, OnlineScore score)
        {
            lock (sync)
                for (int i = 0; i < e.Seats.Length; i++)
                {
                    var s = e.Seats[i];
                    if (!IsSeated(e, i, user)) continue;
                    if (!s.Scores.Any(x => x.Id == score.Id)) s.Scores.Add(score);
                    s.IndexScore(score);
                }
        }

        /// <summary>A new idempotency key for a queued upload: 64 hex digits.</summary>
        static string RandomKey()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return OnlineEndpoint.Sha256Hex(bytes);
        }

        static Task<T> CacheWork<T>(Func<T> work, CancellationToken cancel)
        {
            return Task.Run(work, cancel);
        }

        /// <summary>The cached file for a content hash (the manifest only accepts 64-digit hex hashes).</summary>
        string ObjectPath(string hash) => ObjectPath(CacheRoot, hash);
        internal static string ObjectPath(string cacheRoot, string hash) => Path.Combine(cacheRoot, "objects", hash.Substring(0, 2), hash);

        /// <summary>
        /// The cached file of a resource, downloaded and verified (size and SHA-256) first when the
        /// cache does not hold it. `transfer` and `publish` report the steps to a progress display.
        /// </summary>
        async Task<string> EnsureObjectAsync(OnlineEndpoint e, OnlineResource resource, CancellationToken cancel,
            FileProgress transfer = null, Action publish = null)
        {
            string file = ObjectPath(resource.Hash);
            void Report(FileProgress.State status)
            {
                if (transfer == null) return;
                transfer.Status = status; publish?.Invoke();
            }
            Report(FileProgress.State.Verifying);
            if (await CacheWork(() => Matches(file, resource), cancel))
            {
                if (transfer != null) transfer.Received = transfer.Total = resource.Size;
                Report(FileProgress.State.Cached);
                return file;
            }
            if (transfer != null) { transfer.Total = resource.Size; transfer.Received = 0; }
            Report(FileProgress.State.Downloading);
            var bytes = await e.ResourceBytesAsync(resource, cancel, transfer == null ? (Action<long, long>)null
                : (received, total) => { transfer.Received = received; transfer.Total = total; publish?.Invoke(); });
            // ResourceBytesAsync has checked the size and SHA-256 (and tried the canonical root when
            // the player's root sent other bytes).
            Report(FileProgress.State.Verifying);
            await CacheWork(() => { cancel.ThrowIfCancellationRequested(); StoreObject(file, bytes, resource); return true; }, cancel);
            Report(FileProgress.State.Complete);
            return file;
        }

        static bool Matches(string path, OnlineResource resource)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != resource.Size) return false;
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant() == resource.Hash;
        }

        /// <summary>
        /// Publishes verified bytes atomically. Two downloads of the same object can race (a preview
        /// requested again before the first finished, or one file on two servers): when the other
        /// one already published a matching file, or holds it open, that file is kept.
        /// </summary>
        static void StoreObject(string path, byte[] bytes, OnlineResource resource)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
            try
            {
                File.WriteAllBytes(temporary, bytes);
                try
                {
                    if (File.Exists(path)) File.Replace(temporary, path, null);
                    else File.Move(temporary, path);
                }
                catch (IOException) when (Matches(path, resource)) { }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public void Dispose() => Reset();
    }
}

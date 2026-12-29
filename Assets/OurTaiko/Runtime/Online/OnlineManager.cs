using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace OurTaiko.Online
{
    /// <summary>
    /// How seating a player as an account ended (OnlineManager.SeatAsync): nobody to sign in,
    /// signed in to a server, seated without the account center answering, refused by it (the
    /// account is gone from this device), or seated with no server signed in to.
    /// </summary>
    public enum SeatSignIn { Guest, SignedIn, Offline, Expired, Failed }

    /// <summary>
    /// Global holder of the online servers, created before the first scene and kept across loads
    /// (like SettingManager). It loads the built-in servers' song lists (at startup from the
    /// Presented scene, later from the settings), signs each player who joins in to them
    /// (LoginPanel), owns the OnlineClient, pumps its score
    /// uploads every frame and turns the connected catalog into SongDefinitions and category
    /// folders for song select.
    /// </summary>
    public sealed class OnlineManager : MonoBehaviour
    {
        public static OnlineManager Instance { get; private set; }

        public OnlineClient Client { get; private set; }
        /// <summary>The connected catalog as playable songs; the same instance for a chart until Reset.</summary>
        public IReadOnlyList<SongDefinition> Songs => songs;
        /// <summary>One folder per server category that has a song to play, in server then catalog order.</summary>
        public IReadOnlyList<SongFolder> Folders => folders;
        /// <summary>
        /// The charts downloaded before from the servers that are not connected now, playable from
        /// the object cache: one folder per category they were listed under (ServerName names the
        /// server), in server then category order. A server that is connected shows its catalog
        /// instead, so nothing of its cache is listed.
        /// </summary>
        public IReadOnlyList<SongFolder> OfflineFolders { get { if (cacheScan != null || !cacheScanned) RefreshSongs(); return offlineFolders; } }
        public IReadOnlyList<SongDefinition> OfflineSongs { get { if (cacheScan != null || !cacheScanned) RefreshSongs(); return offlineSongs; } }

        readonly List<SongDefinition> songs = new List<SongDefinition>();
        readonly List<SongFolder> folders = new List<SongFolder>();
        /// <summary>The names of Folders and OfflineFolders, which follow the game's language.</summary>
        readonly List<(SongFolder Folder, OnlineTitle Name)> folderNames = new List<(SongFolder, OnlineTitle)>();
        readonly List<SongDefinition> offlineSongs = new List<SongDefinition>();
        readonly List<SongFolder> offlineFolders = new List<SongFolder>();
        /// <summary>The names of the servers OfflineFolders stand in for, by endpoint id.</summary>
        readonly Dictionary<string, string> offlineServerNames = new Dictionary<string, string>();
        /// <summary>The offline store as last scanned (OfflineChartStore.Scan on a worker, like the songs folder).</summary>
        CachedChart[] cached = Array.Empty<CachedChart>();
        Task<CachedChart[]> cacheScan;
        bool cacheScanned;
        readonly Dictionary<string, (SongDefinition Song, OnlineChart Chart)> byKey = new Dictionary<string, (SongDefinition, OnlineChart)>();
        readonly Dictionary<SongDefinition, OnlineChart> charts = new Dictionary<SongDefinition, OnlineChart>();
        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        /// <summary>Decoded playlist covers by content hash.</summary>
        readonly Dictionary<string, Sprite> covers = new Dictionary<string, Sprite>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap() => EnsureInstance();

        public static OnlineManager EnsureInstance()
        {
            if (Instance != null) return Instance;
            // Also handles entering Play mode with scene/domain reload disabled.
            var existing = FindAnyObjectByType<OnlineManager>();
            if (existing != null) { existing.Initialize(); return Instance; }
            new GameObject(nameof(OnlineManager)).AddComponent<OnlineManager>();
            return Instance;
        }

        void Awake() => Initialize();

        /// <summary>Where the online files are kept (the object cache, the remembered catalogs).</summary>
        public static string DefaultCacheRoot => Path.Combine(GamePaths.Root, "cache", "fanmade");

        void Initialize()
        {
            if (Instance == this) return;
            if (Instance != null) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            UseCache(DefaultCacheRoot, GameDatabase.DefaultPath);
            UseAccounts(new AccountStore(Path.Combine(GamePaths.Root, AccountStore.FileName), DeviceSecret()), new AccountCenter());
            UseProfiles(new ProfileCenter());
            L10n.LanguageChanged += NameFolders;
            var settings = SettingManager.EnsureInstance();
            settings.Changed += FollowServerLine;
            // Automatic is settled with the song list (LoadSongListAsync), the first to ask the site.
            line = settings.Settings.general.ServerLine;
            if (line != ServerLine.Automatic) _ = SiteLines.ChooseAsync(line);
        }

        /// <summary>The server line last asked for in the settings.</summary>
        ServerLine line;

        /// <summary>Another line picked in the settings is used from the next request on.</summary>
        void FollowServerLine(GameSettings settings)
        {
            if (settings.general.ServerLine == line) return;
            line = settings.general.ServerLine;
            _ = ChooseLineAsync(default);
        }

        /// <summary>
        /// Settles which of the site's addresses is asked (SiteLines). Servers that are not the
        /// built-in site's (tests') have one address, and nothing is asked for them.
        /// </summary>
        Task ChooseLineAsync(CancellationToken cancel)
            => builtIn.Any(b => b.Site == ServerConfig.Site) ? SiteLines.ChooseAsync(line, cancel) : Task.CompletedTask;

        /// <summary>What the account file is encrypted with: something of this device and this game.</summary>
        static string DeviceSecret() => SystemInfo.deviceUniqueIdentifier + "\n" + Application.identifier;

        void Update() => Client?.Update();

        void OnDestroy()
        {
            if (Instance != this) return;
            L10n.LanguageChanged -= NameFolders;
            if (SettingManager.Instance != null) SettingManager.Instance.Changed -= FollowServerLine;
            ahead.Drop();
            Client?.Dispose();
            ClearSongs();
            Instance = null;
        }

        (string Name, string Url, string Api, string Site)[] builtIn = ServerConfig.BuiltIn;

        /// <summary>
        /// The servers the game connects to: the built-in ones (tests name their own). Players sign
        /// in to them through their OurTaiko accounts.
        /// </summary>
        public IReadOnlyList<ServerConfig> BuiltInServers => builtIn.Select(b => new ServerConfig { name = b.Name, baseUrl = b.Url, api = b.Api, site = b.Site }).ToArray();

        /// <summary>1P's and 2P's OurTaiko accounts on this device, and the account center they sign in at.</summary>
        public AccountStore Accounts { get; private set; }
        public AccountCenter Center { get; private set; }
        /// <summary>Where the signed-in seats' nameplates (title and 段位) come from.</summary>
        public ProfileCenter Profiles { get; private set; }
        /// <summary>
        /// Seats whose sign-in the account center refused (expired, signed out elsewhere, password
        /// changed) since Entry last said so.
        /// </summary>
        readonly bool[] expired = new bool[OnlineEndpoint.SeatCount];

        /// <summary>
        /// What the running sign-in or song list request is doing, for the screen that started it,
        /// and how the last one of each ended.
        /// </summary>
        public string Activity { get; private set; } = "";
        public string LoginSummary { get; private set; } = "";
        public string SongListSummary { get; private set; } = "";
        public bool IsBusy { get; private set; }
        /// <summary>The built-in servers' connections.</summary>
        readonly List<OnlineEndpoint> builtInEndpoints = new List<OnlineEndpoint>();

        /// <summary>
        /// Startup: load every built-in song list and what every screen shows of any player
        /// (ReadPresentationAsync). Nobody is signed in here: a player picks an account when they
        /// join (LoginPanel, SeatAsync). Cancelling stops at the current request and keeps what has
        /// arrived.
        /// </summary>
        public async Task StartUpAsync(CancellationToken cancel = default)
        {
            // One rebuild of the song list for every step, also when the startup is cancelled midway.
            await LoadSongListAsync(cancel, refresh: false);
            if (!cancel.IsCancellationRequested) await MigrateSettingsPasswordsAsync(cancel);
            if (!IsBusy)
            {
                IsBusy = true;
                try { await ReadPresentationAsync(cancel); }
                finally { Activity = ""; IsBusy = false; }
            }
            if (this != null) RefreshSongs();
        }

        /// <summary>
        /// Sets the account file, read at once, and the account center. Tests use an account file
        /// and account center of their own.
        /// </summary>
        public void UseAccounts(AccountStore accounts, AccountCenter center)
        {
            Accounts = accounts;
            Center = center;
            Accounts.Load();
            Array.Clear(expired, 0, expired.Length);
        }

        public void UseProfiles(ProfileCenter profiles)
        {
            Profiles = profiles;
        }

        /// <summary>True once after the account center refused this seat's sign-in; Entry tells the player.</summary>
        public bool TakeExpired(int seat)
        {
            bool was = expired[seat];
            expired[seat] = false;
            return was;
        }

        /// <summary>
        /// Versions before game accounts kept the passwords in settings.json: each signs in once,
        /// its account is saved for its seat's player to pick, and the passwords are erased from
        /// the file.
        /// </summary>
        async Task MigrateSettingsPasswordsAsync(CancellationToken cancel)
        {
            var manager = SettingManager.EnsureInstance();
            var settings = manager.Settings.Clone();
            var account = settings.accounts;
            string[] usernames = { account.p1Username, account.p2Username }, passwords = { account.p1Password, account.p2Password };
            if (string.IsNullOrEmpty(passwords[0]) && string.IsNullOrEmpty(passwords[1])) return;
            for (int seat = 0; seat < usernames.Length; seat++)
            {
                if (string.IsNullOrEmpty(usernames[seat]) || string.IsNullOrEmpty(passwords[seat])
                    || Accounts.Saved.Any(a => string.Equals(a.Username, usernames[seat], StringComparison.OrdinalIgnoreCase))) continue;
                try { await SignInAsync(seat, usernames[seat], passwords[seat], cancel, connect: false); }
                catch (Exception error) { Log.Warn("Online", $"Signing {seat + 1}P in with the saved password failed: {error.Message}"); }
            }
            account.p1Password = ""; account.p2Password = "";
            manager.Set(settings);
        }

        /// <summary>
        /// Signs in with a username and password at the account center and saves the account (never
        /// the password) for the seat's player. The game asks
        /// nobody for a password: this serves the passwords older versions kept, and tests. Throws
        /// what the account center answered (HTTP 401: wrong username or password, 429: too many
        /// attempts).
        /// </summary>
        /// <param name="connect">Also seats them now (SeatAsync).</param>
        public async Task SignInAsync(int seat, string username, string password, CancellationToken cancel = default, bool connect = true)
        {
            var account = await Center.LoginAsync(username, password, DeviceName(seat), cancel);
            if (connect) { await SeatAsync(seat, account, save: true, cancel); return; }
            Accounts.Remember(account);
            Accounts.Prefer(seat, account);
            SaveAccounts();
        }

        /// <summary>
        /// Signs in through the player's browser, here or on their phone. The account
        /// is the caller's to seat (SeatAsync); nothing of it is kept yet. Throws DEVICE_EXPIRED,
        /// DEVICE_DENIED or DEVICE_UNAVAILABLE (OnlineException), or what the account center answered.
        /// </summary>
        /// <param name="authorize">
        /// Given the page to open (or show as a QR code) and the code the player checks there.
        /// </param>
        /// <param name="returned">
        /// Told when the player comes back from the page, so that they are not kept waiting.
        /// </param>
        public Task<OurTaikoAccount> AuthorizeAsync(int seat, Action<string, string> authorize, CancellationToken cancel,
            PageReturn returned = null)
            => Center.BrowserLoginAsync(DeviceName(seat), authorize, cancel, returned);

        /// <summary>
        /// Seats a player who joined as an account: a saved one, or one just signed in to.
        /// The seat is signed in to the built-in servers, with its
        /// scores, nameplate and Don.
        /// </summary>
        /// <param name="save">Keeps an account just signed in to on this device.</param>
        /// <returns>
        /// Expired: the account center refused it; the seat is a guest's
        /// and the account is no longer saved. Any other outcome leaves the player seated, online
        /// or not.
        /// </returns>
        public async Task<SeatSignIn> SeatAsync(int seat, OurTaikoAccount account, bool save, CancellationToken cancel = default)
        {
            if (account == null || !account.IsSignedIn) throw new ArgumentException("An account that is signed in", nameof(account));
            while (IsBusy) await Task.Yield();
            IsBusy = true;
            var results = new List<string>();
            try
            {
                var previous = Accounts.Seats[seat];
                var endpoints = BuiltInEndpoints();
                // The player of the last credit joining again: their sign-in is as it was.
                bool seated = previous.IsSignedIn && previous.Token == account.Token && endpoints.Any(e => e.Seats[seat].IsAuthenticated);
                if (save) Accounts.Remember(account);
                Accounts.Seat(seat, account);
                SaveAccounts();
                expired[seat] = false;
                if (previous.IsSignedIn && previous.Token != account.Token && !Accounts.IsSaved(previous)) _ = LogoutAsync(previous.Token);
                ShowAccount(seat);
                if (seated)
                {
                    // What they changed on the website since is read without keeping them waiting.
                    _ = Client.Settings.FetchAsync(seat, endpoints.FirstOrDefault(e => e.IsConnected && e.Seats[seat].IsAuthenticated));
                    return SeatSignIn.SignedIn;
                }
                var outcome = await ConnectAsync(seat, endpoints, results, cancel);
                if (outcome == SeatSignIn.Expired) { expired[seat] = false; return outcome; }
                // The account's own playlists are folders too.
                if (this != null) RefreshSongs();
                if (presentationRead) await FetchDonsAsync(cancel, seat);
                else await ReadPresentationAsync(cancel);
                return outcome;
            }
            finally { Activity = ""; LoginSummary = string.Join("   •   ", results); IsBusy = false; }
        }

        /// <summary>
        /// A seat back to a guest: the built-in servers forget its session. An account that is not
        /// saved here is signed out at the account center, as nothing else would. Pending scores
        /// stay queued for when the player signs in again.
        /// </summary>
        public void LeaveSeat(int seat)
        {
            var account = Accounts.Seats[seat];
            Unseat(seat);
            if (account.IsSignedIn && !Accounts.IsSaved(account)) _ = LogoutAsync(account.Token);
        }

        /// <summary>
        /// The seat is a guest's: on this device, on the built-in servers, on its plate and its Don.
        /// The song list is rebuilt without the account's own playlists.
        /// </summary>
        void Unseat(int seat)
        {
            Accounts.Seat(seat, null);
            SaveAccounts();
            foreach (var e in builtInEndpoints) Client.SignOut(e, seat);
            Client.Settings.Leave(seat);
            ShowAccount(seat);
            Chara.DonDownloads.Forget(seat);
            if (this != null) RefreshSongs();
        }

        /// <summary>
        /// Signs a seat out on this device: its account is no longer saved here and the account
        /// center forgets the token.
        /// </summary>
        public Task SignOutAsync(int seat, CancellationToken cancel = default) => ForgetAsync(Accounts.Seats[seat], cancel);

        /// <summary>
        /// Removes an account from this device: not saved any more, signed out at the account
        /// center, and a seat it sits on is a guest's.
        /// </summary>
        public async Task ForgetAsync(OurTaikoAccount account, CancellationToken cancel = default)
        {
            if (account == null || !account.IsSignedIn) return;
            Accounts.Forget(account.UserId);
            SaveAccounts();
            for (int seat = 0; seat < Accounts.Seats.Length; seat++)
                if (Accounts.Seats[seat].Token == account.Token) Unseat(seat);
            await LogoutAsync(account.Token, cancel);
        }

        /// <summary>Signs a token out at the account center; a failure is only logged.</summary>
        async Task LogoutAsync(string token, CancellationToken cancel = default)
        {
            try { await Center.LogoutAsync(token, cancel); }
            catch (Exception error) { Log.Warn("Online", "Account center sign-out failed: " + error.Message); }
        }

        /// <summary>
        /// Signs each seated account in to every built-in server whose catalog names its account
        /// center again, then reads what every screen shows of a player (ReadPresentationAsync); no
        /// song list is requested.
        /// </summary>
        /// <returns>True when some seat is signed in somewhere.</returns>
        public async Task<bool> LoginAsync(CancellationToken cancel = default, bool refresh = true)
        {
            if (IsBusy) return false;
            IsBusy = true;
            var results = new List<string>();
            bool any = false;
            try
            {
                var endpoints = BuiltInEndpoints();
                for (int seat = 0; seat < Accounts.Seats.Length; seat++) any |= await ConnectAsync(seat, endpoints, results, cancel) == SeatSignIn.SignedIn;
                // The account's own playlists are folders too.
                if (this != null && refresh) RefreshSongs();
                await ReadPresentationAsync(cancel);
            }
            finally { Activity = ""; LoginSummary = string.Join("   •   ", results); IsBusy = false; }
            return any;
        }

        /// <summary>
        /// Signs one seat in to the servers, its outcome on each added to results. The trade for a
        /// server's game session is also the check of the account: a seat the account center refuses
        /// is a guest's again, its account no longer saved (Expired); one whose account center cannot
        /// be reached stays seated and plays offline.
        /// </summary>
        /// <returns>SignedIn when it is signed in somewhere.</returns>
        async Task<SeatSignIn> ConnectAsync(int seat, IReadOnlyList<OnlineEndpoint> endpoints, List<string> results, CancellationToken cancel)
        {
            var account = Accounts.Seats[seat];
            string who = (seat + 1) + "P";
            if (!account.IsSignedIn)
            {
                Client.Settings.Leave(seat);
                foreach (var e in endpoints) Client.SignOut(e, seat);
                if (seat == 0) results.Add(Item(who, L10n.Get("Online", "summary.guest")));
                return SeatSignIn.Guest;
            }
            // The account's own game settings as last read, at once: they are theirs offline too.
            Client.Settings.Seat(seat, account.UserId);
            // The sources of one site take one session: one trade, one request for the scores.
            // Every other server is signed in to by itself.
            var together = Together(endpoints).Where(e => e.SsoService.Length > 0 && e.SsoIssuer == Center.Issuer).ToArray();
            if (together.Length < 2 || together.Select(e => e.SsoService).Distinct().Count() != 1 || cancel.IsCancellationRequested)
                together = Array.Empty<OnlineEndpoint>();
            var groups = new List<OnlineEndpoint[]>();
            if (together.Length > 0) groups.Add(together);
            groups.AddRange(endpoints.Except(together).Select(e => new[] { e }));
            bool any = false;
            foreach (var group in groups)
            {
                var e = group[0];
                string name = group.Length > 1 ? SiteName(e) : e.Config.DisplayName;
                if (cancel.IsCancellationRequested) { results.Add(Item(who + " " + name, L10n.Get("Online", "summary.cancelled"))); continue; }
                if (e.SsoService.Length == 0 || e.SsoIssuer != Center.Issuer)
                {
                    Client.SignOut(e, seat);
                    results.Add(Item(who + " " + name, L10n.Get("Online", e.IsConnected ? "summary.noAccountSignIn" : "summary.songListNotLoaded")));
                    continue;
                }
                string service = e.SsoService, accountToken = account.Token, session;
                var center = Center;
                Activity = L10n.Format("Online", "activity.checkingAccount", who);
                try
                {
                    session = await center.TradeAsync(account, service, cancel);
                    SaveAccounts();
                }
                catch (HttpStatusException error) when (error.Status == 401)
                {
                    Expire(seat, endpoints);
                    results.Add(Item(who, L10n.Get("Online", "summary.signInExpired")));
                    return SeatSignIn.Expired;
                }
                catch (HttpStatusException error)
                {
                    // The account center answered, for this service alone.
                    Log.Warn("Online", $"{who}'s sign-in to {name} failed: {error.Message}");
                    results.Add(Item(who + " " + name, Describe(error)));
                    continue;
                }
                catch (Exception error)
                {
                    // The account center did not answer: it would not for another server either.
                    Log.Warn("Online", $"{who}'s account check failed: {error.Message}");
                    results.Add(Item(who, cancel.IsCancellationRequested ? L10n.Get("Online", "summary.cancelled") : L10n.Format("Online", "summary.offline", error.Message)));
                    return any ? SeatSignIn.SignedIn : SeatSignIn.Offline;
                }
                Activity = L10n.Format("Online", "activity.signingIn", who, name);
                try
                {
                    Func<CancellationToken, Task<string>> renew = c => center.TradeAsync(accountToken, service, c);
                    if (group.Length > 1) await Client.UseAccountAsync(group, seat, session, account.UserId, account.Nickname, renew, cancel);
                    else await Client.UseAccountAsync(e, seat, session, account.UserId, account.Nickname, renew, cancel);
                    any = true;
                    results.Add(Item(who + " " + name, L10n.Format("Online", "summary.signedInAs", account.Nickname)));
                }
                catch (HttpStatusException error) when (error.Status == 401)
                {
                    Expire(seat, endpoints);
                    results.Add(Item(who, L10n.Get("Online", "summary.signInExpired")));
                    return SeatSignIn.Expired;
                }
                catch (Exception error)
                {
                    Log.Warn("Online", $"{who}'s sign-in to {name} failed: {error.Message}");
                    results.Add(Item(who + " " + name, cancel.IsCancellationRequested ? L10n.Get("Online", "summary.cancelled") : Describe(error)));
                }
            }
            // The account's own game settings as the site has them now, from a server the seat is signed in to.
            if (any && !cancel.IsCancellationRequested)
                await Client.Settings.FetchAsync(seat, endpoints.FirstOrDefault(e => e.IsConnected && e.Seats[seat].IsAuthenticated), cancel);
            // After the trades, which bring the nickname the plate shows.
            ShowAccount(seat, cancel.IsCancellationRequested ? null : await NameplateAsync(account, cancel));
            return any ? SeatSignIn.SignedIn : SeatSignIn.Failed;
        }

        /// <summary>
        /// What every screen shows of a player and the game does not carry: the nameplate set, the
        /// play backdrops' catalog and each seat's Don. Read at startup, so Presented waits for them
        /// and the first screen is drawn whole; a start that was interrupted leaves them to the
        /// first player seated (SeatAsync) or to Refresh Login.
        /// </summary>
        async Task ReadPresentationAsync(CancellationToken cancel)
        {
            await FetchNameplatesAsync(cancel);
            await FetchStageCatalogAsync(cancel);
            await FetchDonsAsync(cancel);
            presentationRead = !cancel.IsCancellationRequested;
        }

        /// <summary>Whether ReadPresentationAsync has run through for the servers connected to now.</summary>
        bool presentationRead;

        /// <summary>
        /// The account center refused the seat's account: it is no longer saved on this device, the
        /// seat is a guest's on every server, and TakeExpired says so once.
        /// </summary>
        void Expire(int seat, IEnumerable<OnlineEndpoint> endpoints)
        {
            Accounts.Forget(Accounts.Seats[seat].UserId);
            Accounts.Seats[seat] = new OurTaikoAccount();
            SaveAccounts();
            expired[seat] = true;
            Client.Settings.Leave(seat);
            foreach (var e in endpoints) Client.SignOut(e, seat);
            ShowAccount(seat);
            Chara.DonDownloads.Forget(seat);
        }

        /// <summary>
        /// The nameplate set, which the game does not carry (NameplateDownloads): read in every
        /// sign-in check, guest or not, so Presented waits for it like the Dons and the first screen
        /// draws whole plates.
        /// </summary>
        async Task FetchNameplatesAsync(CancellationToken cancel)
        {
            if (cancel.IsCancellationRequested) { NameplateDownloads.UseKept(Client.CacheRoot); return; }
            Activity = L10n.Get("Online", "activity.nameplateArt");
            // Asked where this game's site reads are (Profiles), as a seat's own plate is.
            try { await NameplateDownloads.RefreshAsync(Client.CacheRoot, ServerConfig.Site, cancel, Profiles?.Base ?? ProfileCenter.DefaultBase); }
            catch (OperationCanceledException) { }
        }

        /// <summary>
        /// The play backdrops' catalog and index (StageDownloads), read with every sign-in check like
        /// the nameplate set; a backdrop's own files come when a play that uses it is loaded.
        /// </summary>
        async Task FetchStageCatalogAsync(CancellationToken cancel)
        {
            if (cancel.IsCancellationRequested) return;
            try { await StageDownloads.RefreshAsync(ServerConfig.Site, cancel); }
            catch (OperationCanceledException) { }
        }

        /// <summary>
        /// Each signed-in seat's 3D Don as its player chose it on the website, its files downloaded
        /// (the progress is Activity); a seat without an account wears the plain Don. Part of every
        /// sign-in, so the login panel waits for it and a play never starts with a look still on its
        /// way.
        /// </summary>
        /// <param name="only">That seat alone.</param>
        async Task FetchDonsAsync(CancellationToken cancel, int only = -1)
        {
            for (int seat = 0; seat < Accounts.Seats.Length; seat++)
            {
                if (only >= 0 && seat != only) continue;
                var account = Accounts.Seats[seat];
                if (!account.IsSignedIn || account.UserId.Length == 0) { Chara.DonDownloads.Forget(seat); continue; }
                if (cancel.IsCancellationRequested) return;
                string who = (seat + 1) + "P";
                Activity = L10n.Format("Online", "activity.donLook", who);
                DonActivitySeat = who;
                try { await Chara.DonDownloads.FetchAsync(seat, account.UserId, Profiles?.Base ?? ProfileCenter.DefaultBase, Client.CacheRoot, cancel); }
                catch (OperationCanceledException) { return; }
                finally { DonActivitySeat = ""; }
            }
        }

        /// <summary>The seat whose Don is being fetched ("1P"), "" when none: Activity then follows the bytes.</summary>
        public string DonActivitySeat { get; private set; } = "";

        void SaveAccounts()
        {
            try { Accounts.Save(); }
            catch (Exception error) { Log.Warn("Online", "Could not save the OurTaiko accounts: " + error.Message); }
        }

        /// <summary>What the account center lists under 登录设备 for this sign-in.</summary>
        static string DeviceName(int seat) => $"OurTaikoPlay {seat + 1}P · {SystemInfo.deviceName}";

        /// <summary>
        /// Loads the built-in servers' song lists again, on the server line that answers now;
        /// accounts and scores stay as they are. A server that fails keeps the list it had.
        /// </summary>
        public async Task LoadSongListAsync(CancellationToken cancel = default, bool refresh = true)
        {
            if (IsBusy) return;
            IsBusy = true;
            var results = new List<string>();
            try
            {
                Activity = L10n.Get("Online", "activity.choosingLine");
                await ChooseLineAsync(cancel);
                var all = BuiltInEndpoints();
                // The sources of one site are loaded in one request.
                var together = Together(all);
                if (together.Length > 1 && !cancel.IsCancellationRequested)
                {
                    string site = SiteName(together[0]);
                    Activity = L10n.Format("Online", "activity.loadingSongList", 1, 1 + all.Count - together.Length, site);
                    try
                    {
                        var failures = await Client.LoadSiteAsync(together, cancel);
                        for (int i = 0; i < together.Length; i++)
                        {
                            string name = together[i].Config.DisplayName;
                            if (failures[i] == null)
                            {
                                results.Add(Item(name, L10n.Format("Online", "summary.songs", together[i].ChartCount)));
                                Log.Info("Online", $"Song list of {name}: {together[i].ChartCount} songs");
                            }
                            else
                            {
                                Log.Warn("Online", $"Song list of {name} failed: {failures[i].Message}");
                                results.Add(Item(name, Describe(failures[i])));
                            }
                        }
                    }
                    catch (Exception error)
                    {
                        Log.Warn("Online", $"Song lists of {site} failed: {error.Message}");
                        results.Add(Item(site, cancel.IsCancellationRequested ? L10n.Get("Online", "summary.cancelled") : Describe(error)));
                    }
                }
                else together = Array.Empty<OnlineEndpoint>();
                var endpoints = all.Except(together).ToArray();
                int done = together.Length > 0 ? 1 : 0;
                for (int i = 0; i < endpoints.Length; i++)
                {
                    var e = endpoints[i];
                    string name = e.Config.DisplayName;
                    if (cancel.IsCancellationRequested) { results.Add(Item(name, L10n.Get("Online", "summary.cancelled"))); continue; }
                    Activity = L10n.Format("Online", "activity.loadingSongList", done + i + 1, done + endpoints.Length, name);
                    try
                    {
                        await Client.LoadCatalogAsync(e, cancel);
                        results.Add(Item(name, L10n.Format("Online", "summary.songs", e.ChartCount)));
                        Log.Info("Online", $"Song list of {name}: {e.ChartCount} songs");
                    }
                    catch (Exception error)
                    {
                        Log.Warn("Online", $"Song list of {name} failed: {error.Message}");
                        results.Add(Item(name, cancel.IsCancellationRequested ? L10n.Get("Online", "summary.cancelled") : Describe(error)));
                    }
                }
                if (this != null && refresh) RefreshSongs();
            }
            finally { Activity = ""; SongListSummary = string.Join("   •   ", results); IsBusy = false; }
        }

        /// <summary>
        /// A failure as the summaries word it: a wrong password (HTTP 401 or 403), too many attempts
        /// (429), else the failure's own message.
        /// </summary>
        public static string Describe(Exception error) =>
            error is HttpStatusException status && (status.Status == 401 || status.Status == 403) ? L10n.Get("Online", "error.wrongPassword")
            : error is HttpStatusException { Status: 429 } ? L10n.Get("Online", "error.tooManyAttempts")
            : L10n.Format("Online", "error.failed", error.Message);

        /// <summary>One line of LoginSummary or SongListSummary: "1P Fanmade: …".</summary>
        static string Item(string who, string what) => L10n.Format("Online", "summary.item", who, what);

        /// <summary>
        /// The built-in servers that are sources of one site, which loads and signs in to them
        /// together; none when there are not at least two of one site. They are never asked one
        /// by one instead: a site that cannot answer for them fails as a whole.
        /// </summary>
        static OnlineEndpoint[] Together(IReadOnlyList<OnlineEndpoint> endpoints)
        {
            var sites = endpoints.Where(e => e.Config.site.Length > 0 && e.Config.SourceId.Length > 0).GroupBy(e => e.Config.site).ToArray();
            var site = sites.FirstOrDefault(g => g.Count() > 1);
            return site == null ? Array.Empty<OnlineEndpoint>() : site.ToArray();
        }

        /// <summary>
        /// The built-in server a seat's account is signed in to now, the first of them; null for a
        /// guest's seat and while none is connected. Asked every frame (PresenceTracker): no list is made.
        /// </summary>
        public OnlineEndpoint SignedInEndpoint(int seat)
        {
            foreach (var e in builtInEndpoints)
                if (e.IsConnected && e.Seats[seat].IsAuthenticated) return e;
            return null;
        }

        /// <summary>
        /// What its site calls a connected server (ServerConfig.SourceId), by endpoint id or by the
        /// address the server is known by; empty for one that is not connected or no source of a site.
        /// </summary>
        public string SourceOf(string server)
        {
            if (string.IsNullOrEmpty(server) || Client == null) return "";
            foreach (var e in Client.Endpoints)
                if (e.IsConnected && e.Config.site.Length > 0
                    && (e.Id == server || string.Equals(e.Config.baseUrl, server.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
                    return e.Config.SourceId;
            return "";
        }

        /// <summary>
        /// The song of a site's source by its id, from the song list or, while the source is not
        /// connected, from the offline cache; null when it is in neither.
        /// </summary>
        public SongDefinition SourceSong(string source, string id)
        {
            var endpoint = SiteRooms.EndpointOf(source);
            return endpoint != null && byKey.TryGetValue(SongKey(endpoint.Id, id), out var entry) ? entry.Song : null;
        }

        /// <summary>What a site is called: the built-in one by its name, another by its address.</summary>
        static string SiteName(OnlineEndpoint e) => e.Config.site == ServerConfig.Site ? ServerConfig.SiteName : e.Config.site;

        /// <summary>One connection per built-in server, created signed out; the accounts are set when signing in.</summary>
        IReadOnlyList<OnlineEndpoint> BuiltInEndpoints()
        {
            var current = Client.Endpoints;
            if (builtInEndpoints.Count != builtIn.Length || builtInEndpoints.Any(e => !current.Contains(e)))
            {
                Client.Remove(builtInEndpoints.Contains);
                builtInEndpoints.Clear();
                foreach (var (name, url, api, site) in builtIn) builtInEndpoints.Add(Client.Add(new ServerConfig { name = name, baseUrl = url, api = api, site = site }));
            }
            return builtInEndpoints.ToArray();
        }

        /// <summary>
        /// The seat's nameplate from Profile, or null while Profile does not answer (the plate keeps
        /// what it showed).
        /// </summary>
        async Task<ProfileNameplate> NameplateAsync(OurTaikoAccount account, CancellationToken cancel)
        {
            try { return await ReadNameplateAsync(account.UserId, cancel); }
            catch (Exception error)
            {
                Log.Warn("Online", "Nameplate unavailable: " + error.Message);
                return null;
            }
        }

        Task<ProfileNameplate> ReadNameplateAsync(string userId, CancellationToken cancel)
            => Profiles.NameplateAsync(userId, SettingManager.EnsureInstance().Settings.general.Language, cancel);

        /// <summary>
        /// The nameplate of a player who need not be anybody's here (the partner of a remote room), its title's
        /// pictures in the cache: a plate that wears it is drawn whole at once. Nobody's account here changes.
        /// Throws when it cannot be had.
        /// </summary>
        public async Task<ProfileNameplate> NameplateOfAsync(string userId, CancellationToken cancel)
        {
            var plate = await ReadNameplateAsync(userId, cancel);
            if (plate.Layers is TitleParts parts) await NameplateDownloads.HaveAsync(parts, cancel);
            return plate;
        }

        /// <summary>The same player's 3D Don as it is worn at `side` (0 1P, 1 2P), its files here (DonDownloads.LookOfAsync).</summary>
        public Task<Chara.DonLook> DonOfAsync(string userId, int side, CancellationToken cancel)
            => Chara.DonDownloads.LookOfAsync(userId, side, Profiles?.Base ?? ProfileCenter.DefaultBase, Client.CacheRoot, cancel);

        /// <summary>Reads a seat's nameplate from Profile again, e.g. after a 段位 gave it something new.</summary>
        public async Task RefreshNameplateAsync(int seat, CancellationToken cancel = default)
        {
            var account = Accounts.Seats[seat];
            if (account.IsSignedIn) ShowAccount(seat, await NameplateAsync(account, cancel));
        }

        /// <summary>
        /// A seat's plate: its account's nickname, with the title and 段位 Profile gives it (plate
        /// null keeps the ones shown). A seat without an account wears the guest plate. 1P's goes
        /// into player.json, 2P's lasts this run.
        /// </summary>
        void ShowAccount(int seat, ProfileNameplate plate = null)
        {
            if (this == null) return;
            var account = Accounts.Seats[seat];
            var player = PlayerInfoController.EnsureInstance();
            var info = !account.IsSignedIn ? (seat == 0 ? new PlayerInfo() : PlayerInfo.SecondPlayer)
                : seat == 0 ? player.Info.Clone() : player.SecondInfo.Clone();
            if (account.IsSignedIn)
            {
                if (account.Nickname.Length > 0) info.name = account.Nickname;
                plate?.WearOn(info);
            }
            if (seat == 1) player.SetSecond(info);
            else if (player.Info.ToJson() != info.ToJson()) player.Set(info);
        }

        /// <summary>
        /// As UseUnsaved, the servers being sources of one site (a test's own): Url is the address
        /// each is known by, Source the name the site has for it.
        /// </summary>
        public void UseUnsavedSite(string cacheRoot, string site, params (string Name, string Url, string Source)[] sources)
        {
            UseUnsaved(cacheRoot);
            builtIn = sources.Select(s => (s.Name, s.Url, site.TrimEnd('/') + "/api/v2/sources/" + s.Source, site.TrimEnd('/'))).ToArray();
            builtInEndpoints.Clear();
        }

        /// <summary>
        /// Tests use a cache folder and accounts that never touch the player's files, and no server
        /// unless they name their own in place of the built-in ones.
        /// </summary>
        public void UseUnsaved(string cacheRoot = null, params (string Name, string Url)[] servers)
        {
            // A test's server has its API at its own address.
            builtIn = (servers ?? Array.Empty<(string, string)>()).Select(s => (s.Name, s.Url, "", "")).ToArray();
            builtInEndpoints.Clear();
            // Nothing listens there: a test that signs in names its own account center.
            UseAccounts(new AccountStore(null, "test"), new AccountCenter("http://127.0.0.1:9"));
            UseProfiles(new ProfileCenter("http://127.0.0.1:9"));
            if (cacheRoot != null) UseCache(cacheRoot);
            else Disconnect();
        }

        /// <summary>
        /// A new client over a cache folder; the old one's connections and every song made from
        /// them are dropped.
        /// </summary>
        void UseCache(string root, string databasePath = null)
        {
            ahead.Drop();
            Client?.Dispose();
            ClearSongs();
            builtInEndpoints.Clear();
            Client = new OnlineClient(root, databasePath);
            cached = Array.Empty<CachedChart>();
            cacheScan = null; cacheScanned = false;
        }

        /// <summary>
        /// Reads the offline store again in the background: LocalSongLibrary starts it with each
        /// rescan of the songs folder, and the next RefreshSongs waits for it.
        /// </summary>
        public void RescanCache()
        {
            if (Client == null) return;
            var store = Client.Offline;
            string root = Client.CacheRoot;
            cacheScan = Task.Run(() => store.Scan(root));
        }

        /// <summary>
        /// Takes what the scan of the offline store found, waiting for it; the first call starts
        /// the scan itself when none has run.
        /// </summary>
        void CompleteCacheScan()
        {
            if (cacheScan == null && !cacheScanned) RescanCache();
            if (cacheScan == null) return;
            var task = cacheScan;
            cacheScan = null;
            cacheScanned = true;
            try { cached = task.Result; }
            catch (AggregateException error) { Log.Warn("Online", "Could not read the cached charts: " + error.GetBaseException().Message); }
        }

        /// <summary>Forgets every connection and catalog song.</summary>
        public void Disconnect()
        {
            Client.Reset();
            builtInEndpoints.Clear();
            presentationRead = false;
            ClearSongs();
        }

        /// <summary>
        /// Publishes the client's catalog as songs, reusing the instances of charts already listed,
        /// and the offline cache of the servers that are not connected after it.
        /// </summary>
        public void RefreshSongs()
        {
            CompleteCacheScan();
            var keep = new HashSet<string>();
            songs.Clear(); charts.Clear(); folderNames.Clear();
            foreach (var chart in Client.Charts.Where(c => c.IsPlayable)) songs.Add(Register(chart, keep));
            AddOfflineSongs(keep);
            foreach (string key in byKey.Keys.Where(k => !keep.Contains(k)).ToList()) byKey.Remove(key);
            folders.Clear();
            // Indexed once: looking each id up among every song took seconds with a catalog of a
            // few thousand songs.
            var byChart = new Dictionary<(string Server, string Id), List<SongDefinition>>();
            foreach (var song in songs)
            {
                var chart = charts[song];
                if (!byChart.TryGetValue((chart.Server, chart.Id), out var list)) byChart[(chart.Server, chart.Id)] = list = new List<SongDefinition>(1);
                list.Add(song);
            }
            SongDefinition[] SongsOf(string server, IEnumerable<string> ids) =>
                ids.SelectMany(id => byChart.TryGetValue((server, id), out var list) ? list : Enumerable.Empty<SongDefinition>()).ToArray();
            // A category with no song this game can play is no folder: a server lists every category
            // it has, those nobody has filed a song under yet too.
            foreach (var category in Client.Categories)
            {
                var categorySongs = SongsOf(category.Server, category.ChartIds);
                if (categorySongs.Length == 0) continue;
                var folder = new SongFolder
                {
                    Key = category.Server + "/" + category.Id, ServerName = category.ServerName, Server = category.Server,
                    Genre = GenreFrame(category.Genre), ScenePreset = category.ScenePreset, Songs = categorySongs,
                };
                folders.Add(folder);
                folderNames.Add((folder, category.Name));
            }
            // Playlists follow the categories as further folders, drawn in their own genre.
            foreach (var playlist in Client.Playlists)
            {
                var folder = new SongFolder
                {
                    Key = playlist.Server + "/playlist/" + playlist.Id, ServerName = playlist.ServerName, Server = playlist.Server,
                    Genre = GenreFrame(playlist.Genre), ScenePreset = playlist.ScenePreset, Songs = SongsOf(playlist.Server, playlist.ChartIds),
                };
                folders.Add(folder);
                folderNames.Add((folder, playlist.Name));
                if (playlist.Cover != null) LoadCover(folder, playlist);
            }
            NameFolders();
        }

        /// <summary>
        /// Puts a chart in one of a seat's own playlists. 1P's are folders of song select too: those
        /// are read again in the background. False when the server did not do it.
        /// </summary>
        public async Task<bool> AddToPlaylistAsync(OnlineChart chart, string playlist, int seat)
        {
            if (!await Client.AddToPlaylistAsync(chart, playlist, seat)) return false;
            if (seat == 0) _ = ReloadPlaylistsAsync(chart.Server);
            return true;
        }

        async Task ReloadPlaylistsAsync(string server)
        {
            if (await Client.ReloadPlaylistsAsync(server) && this != null) RefreshSongs();
        }

        /// <summary>Names the servers' folders in the game's language, also when it changes.</summary>
        void NameFolders()
        {
            foreach (var (folder, name) in folderNames) folder.Title = name.In(L10n.Language);
        }

        /// <summary>The longest side a playlist cover is kept at.</summary>
        public const int CoverSide = 512;

        /// <summary>
        /// Fills folder.Cover once the picture (WebP) is cached and decoded; the folder shows without it
        /// until then, and for good when the download or the image is bad.
        /// </summary>
        async void LoadCover(SongFolder folder, OnlinePlaylist playlist)
        {
            string hash = playlist.Cover.Hash;
            if (covers.TryGetValue(hash, out var known)) { folder.Cover = known; return; }
            var client = Client;
            try
            {
                byte[] bytes = await client.PlaylistCoverAsync(playlist);
                // The servers may have been reset while the picture was loading.
                if (this == null || client != Client) return;
                if (!covers.TryGetValue(hash, out var sprite))
                {
                    // The server keeps covers up to 1600 px on a side; the open board needs far
                    // fewer, so a bigger one is scaled down to CoverSide as it is decoded.
                    var texture = Pictures.Decode(bytes, 2048, CoverSide, readable: false) ?? throw new OnlineException("PLAYLIST_COVER_INVALID");
                    texture.name = "PlaylistCover " + hash; texture.hideFlags = HideFlags.DontSave; texture.wrapMode = TextureWrapMode.Clamp;
                    owned.Add(texture);
                    sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect);
                    sprite.name = texture.name; sprite.hideFlags = HideFlags.DontSave;
                    owned.Add(sprite);
                    covers[hash] = sprite;
                }
                folder.Cover = sprite;
            }
            catch (Exception error) { Log.Warn("Online", "Playlist cover unavailable: " + error.Message); }
        }

        /// <summary>
        /// The song of a chart that came from somewhere other than the song list (a room's pick, a
        /// replay's chart): registered for preview, download and score lookup without rebuilding or
        /// replacing the browsing catalog.
        /// </summary>
        public SongDefinition SearchSong(OnlineChart chart) => Register(chart, null);

        /// <summary>
        /// The song of a chart (the same instance for a chart until Reset), listed by its metadata
        /// until SongLoadingScene prepares it: a copy downloaded earlier may be an older version,
        /// so loading always prepares the chart again.
        /// </summary>
        /// <param name="keep">Collects the keys a rebuild retains.</param>
        SongDefinition Register(OnlineChart chart, HashSet<string> keep)
        {
            string key = SongKey(chart);
            keep?.Add(key);
            if (!byKey.TryGetValue(key, out var entry))
            {
                var song = ScriptableObject.CreateInstance<SongDefinition>();
                song.name = key; song.hideFlags = HideFlags.DontSave;
                owned.Add(song); entry = (song, chart);
            }
            entry.Chart = chart;
            entry.Song.onlineChart = chart;
            if (keep != null) SetChartText(entry.Song, null);
            entry.Song.genre = GenreFrame(chart.Genre);
            entry.Song.course = chart.Difficulties.First(d => d != null).Course;
            byKey[key] = entry; charts[entry.Song] = chart;
            return entry.Song;
        }

        /// <summary>
        /// The cached charts of every server that is not connected, as songs under one folder per
        /// category (a chart found by search only, with no category, lists under "Other"). The
        /// charts of a server keep the server's endpoint id, so PrepareAsync finds them in the
        /// offline store, and they become the catalog's songs again once it connects.
        /// </summary>
        void AddOfflineSongs(HashSet<string> keep)
        {
            offlineSongs.Clear(); offlineFolders.Clear(); offlineServerNames.Clear();
            if (cached.Length == 0) return;
            var connected = new HashSet<string>(Client.Endpoints.Where(e => e.IsConnected).Select(e => Url(e.Config.baseUrl)), StringComparer.OrdinalIgnoreCase);
            foreach (var server in cached.Where(entry => !connected.Contains(Url(entry.ServerUrl))).GroupBy(entry => entry.Server))
            {
                string url = Url(server.First().ServerUrl);
                // The name the server has now, else the one it had when the chart was cached.
                string name = BuiltInServers.FirstOrDefault(s => string.Equals(Url(s.baseUrl), url, StringComparison.OrdinalIgnoreCase))?.DisplayName
                    ?? server.First().ServerName;
                string label = name + " · " + OfflineLabel;
                var categories = new List<(string Id, OnlineTitle Name, string Genre, List<SongDefinition> Songs)>();
                var other = new List<SongDefinition>();
                int count = 0;
                foreach (var entry in server.OrderBy(x => x.ChartId, StringComparer.Ordinal))
                {
                    OnlineChart chart;
                    try { chart = entry.ToChart(); }
                    catch (OnlineException error) { Log.Warn("Online", "Skipping cached chart " + entry.Key + ": " + error.Message); continue; }
                    if (!chart.IsPlayable) continue;
                    var song = Register(chart, keep);
                    offlineSongs.Add(song);
                    count++;
                    var listed = entry.CategoryList();
                    if (listed.Count == 0) other.Add(song);
                    foreach (var (id, categoryName, genre) in listed)
                    {
                        int at = categories.FindIndex(c => c.Id == id);
                        if (at < 0) { categories.Add((id, categoryName, genre, new List<SongDefinition>())); at = categories.Count - 1; }
                        // The charts cached before categories had translations know the title alone.
                        else if (!categories[at].Name.IsTranslated) categories[at] = (id, categoryName, categories[at].Genre, categories[at].Songs);
                        if (!categories[at].Songs.Contains(song)) categories[at].Songs.Add(song);
                    }
                }
                if (count == 0) continue;
                offlineServerNames[server.Key] = name;
                SongDefinition[] ByTitle(List<SongDefinition> list) => list.OrderBy(s => s.onlineChart.Title, StringComparer.OrdinalIgnoreCase).ToArray();
                foreach (var category in categories.OrderBy(c => c.Name.Default, StringComparer.OrdinalIgnoreCase))
                {
                    var folder = new SongFolder
                    {
                        Key = server.Key + "/offline/" + category.Id, ServerName = label, Server = server.Key,
                        Genre = GenreFrame(category.Genre), Songs = ByTitle(category.Songs),
                    };
                    offlineFolders.Add(folder);
                    folderNames.Add((folder, category.Name));
                }
                if (other.Count > 0)
                    offlineFolders.Add(new SongFolder { Key = server.Key + "/offline/", Title = OtherLabel, ServerName = label, Server = server.Key, Songs = ByTitle(other) });
            }
        }

        /// <summary>A server's address as addresses are compared: trimmed, without a trailing slash.</summary>
        static string Url(string baseUrl) => (baseUrl ?? "").Trim().TrimEnd('/');

        /// <summary>
        /// Queues a finished play for upload: on a connected server under the seat's account there;
        /// on an unreachable one under the account the seat would sign in with (OfflineAccountId),
        /// sent once that server connects again.
        /// </summary>
        /// <returns>
        /// False when nothing is queued (a guest, or a server
        /// the game does not connect to).
        /// </returns>
        public bool Submit(OnlineChart chart, int difficulty, OnlineScore score, PlayRecord replay = null, int seat = 0, string side = null, ScoreMatch match = null)
            => Client.Submit(chart, difficulty, score, replay, seat, side, OfflineAccountId(chart.Server, seat), match);

        /// <summary>The queue key Submit would queue the seat's play under; null when it would queue nothing.</summary>
        public string UploadAccount(OnlineChart chart, int difficulty, int seat, string side)
            => Client.UploadAccount(chart, difficulty, seat, side, OfflineAccountId(chart.Server, seat));

        /// <summary>
        /// The queue key a seat's scores have on a server that is not connected (what
        /// OnlineEndpoint.AccountIdOf gives once it is): the seat's remembered OurTaiko account on
        /// a built-in server. null without one, and for the cache of any other server.
        /// </summary>
        public string OfflineAccountId(string server, int seat)
        {
            var entry = cached.FirstOrDefault(x => x.Server == server);
            if (entry == null || seat < 0 || seat >= Accounts.Seats.Length) return null;
            string url = Url(entry.ServerUrl);
            if (!builtIn.Any(b => string.Equals(Url(b.Url), url, StringComparison.OrdinalIgnoreCase))) return null;
            var account = Accounts.Seats[seat];
            if (!account.IsSignedIn || account.UserId.Length == 0) return null;
            return OnlineEndpoint.Sha256Hex(System.Text.Encoding.UTF8.GetBytes(url + "\n" + "sso:" + account.UserId));
        }

        /// <summary>
        /// The display name of a server by endpoint id: a connected one's, else the name its
        /// offline cache remembers; the id itself when neither knows it.
        /// </summary>
        public string ServerDisplayName(string server)
        {
            var endpoint = Client?.Endpoint(server);
            if (endpoint != null) return endpoint.Config.DisplayName;
            return offlineServerNames.TryGetValue(server ?? "", out string name) ? name : server;
        }

        /// <summary>
        /// The bar_genre frame of a server's own folder by endpoint id, as its catalog names it: the
        /// connected server's, else the newest its offline cache remembers.
        /// </summary>
        public int ServerGenre(string server)
        {
            var endpoint = Client?.Endpoint(server);
            if (endpoint != null && endpoint.IsConnected) return endpoint.GenreFrame;
            return cached.Where(x => x.Server == server).OrderByDescending(x => x.Cached).FirstOrDefault()?.ServerGenre ?? 0;
        }

        /// <summary>What the folders of an unreachable server's cache say they are, in the player's language.</summary>
        public static string OfflineLabel => L10n.Get("Online", "label.offlineCache");
        static string OtherLabel => L10n.Get("Online", "label.other");

        /// <summary>The key a chart's song is kept under, also the song's name.</summary>
        public static string SongKey(OnlineChart chart) => SongKey(chart.Server, chart.Id);
        static string SongKey(string server, string id) => "fanmade/" + server + "/" + id;

        public bool IsOnline(SongDefinition song) => song != null && charts.ContainsKey(song);
        public OnlineChart ChartOf(SongDefinition song) => song != null && charts.TryGetValue(song, out var chart) ? chart : null;

        readonly AheadDownload ahead = new AheadDownload();

        /// <summary>The song's course is being picked: a server's song is downloaded meanwhile, for DownloadOf.</summary>
        public void DownloadAhead(SongDefinition song)
        {
            if (!IsOnline(song)) { ahead.Drop(); return; }
            var display = SettingManager.EnsureInstance().Settings.display;
            ahead.Start(Client, ChartOf(song), display.lyrics, display.backgroundImage);
        }

        /// <summary>The song was left unplayed, or its files are about to go.</summary>
        public void DropAhead() => ahead.Drop();

        /// <summary>The download of a server's song to be played now, which goes on from the one made ahead.</summary>
        /// <param name="backdrop">Whether its BGMOVIE and BGIMAGE may be fetched, each as its setting says.</param>
        public ChartDownload DownloadOf(SongDefinition song, bool backdrop)
        {
            var display = SettingManager.EnsureInstance().Settings.display;
            return ahead.Take(Client, ChartOf(song), backdrop && display.backgroundMovie, display.lyrics, backdrop && display.backgroundImage);
        }

        /// <summary>After a download: the song plays the verified copy (the chart may be a newer version).</summary>
        public void SetPrepared(SongDefinition song, OnlineChart chart, string playableTja, AudioClip music)
        {
            charts[song] = chart;
            song.onlineChart = chart;
            if (byKey.ContainsKey(song.name)) byKey[song.name] = (song, chart);
            SetChartText(song, playableTja);
            if (song.music != null && song.music != music && owned.Remove(song.music)) Destroy(song.music);
            song.music = music;
            if (music != null && !owned.Contains(music)) owned.Add(music);
        }

        /// <summary>Replaces the song's playable chart text.</summary>
        /// <param name="text">
        /// null drops the chart: the song lists from its metadata until SongLoadingScene downloads it.
        /// </param>
        void SetChartText(SongDefinition song, string text)
        {
            if (song.chart != null && owned.Remove(song.chart)) Destroy(song.chart);
            song.chart = text == null ? null : new TextAsset(text) { name = song.name, hideFlags = HideFlags.DontSave };
            if (song.chart != null) owned.Add(song.chart);
        }

        void ClearSongs()
        {
            foreach (var item in owned) if (item != null) Destroy(item);
            owned.Clear(); songs.Clear(); byKey.Clear(); charts.Clear(); folders.Clear(); folderNames.Clear(); covers.Clear();
            offlineSongs.Clear(); offlineFolders.Clear(); offlineServerNames.Clear();
        }

        /// <summary>box.def GENRE names (enums.h GENRE_MAP) to the Nijiiro bar_genre frame (GENRE_TO_REF_FRAME).</summary>
        public static int GenreFrame(string genre)
        {
            switch ((genre ?? "").Trim().ToUpperInvariant())
            {
                case "J-POP": case "POP": case "ポップス": return 1;
                case "ANIME": case "アニメ": return 2;
                case "GAME": case "GAME MUSIC": case "ゲームミュージック": return 3;
                case "NAMCO": case "NAMCO ORIGINAL": case "ナムコオリジナル": return 4;
                case "CLASSICAL": case "CLASSIC": case "クラシック": return 5;
                case "VARIETY": case "バラエティー": case "バラエティ": return 6;
                case "CHILDREN": case "どうよう": return 7;
                case "VOCALOID": case "ボーカロイド": return 8;
                default: return 0;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// A player's OurTaiko account as this device remembers it: the account center's token (never
    /// the password) and who it belongs to. The token slides forward on each use; the center
    /// forgets it after 30 days without use. LastUsed is when a player last joined as it on this
    /// device (Unix seconds; 0 for one kept before that was noted): the login panel lists the
    /// accounts by it.
    /// </summary>
    public sealed class OurTaikoAccount
    {
        public string Token = "", UserId = "", Username = "", Nickname = "", AvatarUrl = "";
        public long LastUsed;

        public bool IsSignedIn => Token.Length > 0;

        public JObject ToJson() => new JObject
        {
            ["token"] = Token, ["userId"] = UserId, ["username"] = Username, ["nickname"] = Nickname, ["avatarUrl"] = AvatarUrl,
            ["lastUsed"] = LastUsed,
        };

        /// <summary>
        /// An account as ToJson wrote it; one without a well-formed token and user id is the empty
        /// (signed-out) account.
        /// </summary>
        public static OurTaikoAccount From(JToken value)
        {
            string Text(string key) => value?[key]?.Type == JTokenType.String ? (string)value[key] : "";
            var account = new OurTaikoAccount
            {
                Token = Text("token"), UserId = Text("userId"), Username = Text("username"), Nickname = Text("nickname"), AvatarUrl = Text("avatarUrl"),
                LastUsed = value?["lastUsed"]?.Type == JTokenType.Integer ? Math.Max(0, (long)value["lastUsed"]) : 0,
            };
            return Json.HexId(account.Token, 64) && Json.HexId(account.UserId, 32) ? account : new OurTaikoAccount();
        }

        /// <summary>
        /// Takes who the account belongs to from the user object of the account center's replies.
        /// </summary>
        internal void SetUser(JToken user)
        {
            UserId = Json.Str(user, "id");
            if (!Json.HexId(UserId, 32)) throw new OnlineException("API_USER_INVALID");
            Username = Json.Str(user, "username");
            Nickname = user["nickname"]?.Type == JTokenType.String ? (string)user["nickname"] : "";
            AvatarUrl = user["avatarUrl"]?.Type == JTokenType.String ? (string)user["avatarUrl"] : "";
        }
    }

    /// <summary>
    /// The OurTaiko accounts of this device. Saved are the ones players chose to keep here, in one
    /// file beside settings.json; Seats are who sits at 1P and 2P now, which is never written: a
    /// player picks an account each time they join (LoginPanel), a saved one or one signed in to
    /// for this sitting only. The file is encrypted with a key of this device (AES-CBC and
    /// HMAC-SHA256): a copy taken to another device is unreadable. It does not stop software
    /// running as the player on this device; the account center's 登录设备 page signs a device out.
    /// </summary>
    public sealed class AccountStore
    {
        public const string FileName = "account.dat";
        /// <summary>What Last holds for a seat that last played without an account.</summary>
        public const string Guest = "guest";
        /// <summary>As many as the login panel lists.</summary>
        public const int SavedLimit = 6;
        readonly string path;
        readonly byte[] encryptionKey, macKey;
        public readonly OurTaikoAccount[] Seats = { new OurTaikoAccount(), new OurTaikoAccount() };
        readonly List<OurTaikoAccount> saved = new List<OurTaikoAccount>();
        /// <summary>Whom each seat last played as: a saved account's user id, Guest, or "" (nobody yet).</summary>
        readonly string[] last = { "", "" };

        /// <summary>The time a player joining as an account is noted to have done so (tests set it).</summary>
        public Func<DateTimeOffset> Now = () => DateTimeOffset.UtcNow;

        public IReadOnlyList<OurTaikoAccount> Saved => saved;
        public string LastOf(int seat) => last[seat];

        /// <summary>
        /// The saved accounts from the one a player joined as last to the one longest ago; among
        /// those never noted (LastUsed 0), the one kept later first.
        /// </summary>
        public List<OurTaikoAccount> ByLastUse()
            => saved.Select((account, index) => (account, index)).OrderByDescending(a => a.account.LastUsed).ThenByDescending(a => a.index)
                .Select(a => a.account).ToList();

        /// <summary>The store of the file at `path`, its two keys made from `deviceSecret`.</summary>
        /// <param name="path">Null: kept in memory only (tests).</param>
        public AccountStore(string path, string deviceSecret)
        {
            this.path = path;
            using var sha = SHA256.Create();
            encryptionKey = sha.ComputeHash(Encoding.UTF8.GetBytes("OurTaikoPlay account encryption\n" + deviceSecret));
            macKey = sha.ComputeHash(Encoding.UTF8.GetBytes("OurTaikoPlay account authentication\n" + deviceSecret));
        }

        public OurTaikoAccount Find(string userId) => saved.FirstOrDefault(a => a.UserId == userId);
        public bool IsSaved(OurTaikoAccount account) => account != null && account.IsSignedIn && Find(account.UserId) != null;

        /// <summary>
        /// Keeps an account on this device, in place of what was kept of the same player. The oldest
        /// goes when there are more than SavedLimit.
        /// </summary>
        public void Remember(OurTaikoAccount account)
        {
            if (account == null || !account.IsSignedIn) return;
            int index = saved.FindIndex(a => a.UserId == account.UserId);
            if (index >= 0) saved[index] = account;
            else saved.Add(account);
            if (saved.Count > SavedLimit) saved.RemoveAt(0);
        }

        /// <summary>
        /// Drops a saved account, also as whom a seat last played; false when it was not saved.
        /// </summary>
        public bool Forget(string userId)
        {
            for (int seat = 0; seat < last.Length; seat++)
                if (last[seat] == userId) last[seat] = "";
            return saved.RemoveAll(a => a.UserId == userId) > 0;
        }

        /// <summary>
        /// Seats a player: an account (saved or not), or null for a guest. Whom the seat last
        /// played as follows, for the next time its player joins, and when the account was last
        /// used.
        /// </summary>
        public void Seat(int seat, OurTaikoAccount account)
        {
            Seats[seat] = account ?? new OurTaikoAccount();
            if (Seats[seat].IsSignedIn)
            {
                Seats[seat].LastUsed = Now().ToUnixTimeSeconds();
                var kept = Find(Seats[seat].UserId);
                if (kept != null) kept.LastUsed = Seats[seat].LastUsed;
            }
            last[seat] = !Seats[seat].IsSignedIn ? Guest : IsSaved(Seats[seat]) ? Seats[seat].UserId : "";
        }

        /// <summary>The saved account a seat's player is offered first when they next join, nobody seated.</summary>
        public void Prefer(int seat, OurTaikoAccount account)
        {
            if (IsSaved(account)) last[seat] = account.UserId;
        }

        /// <summary>
        /// Reads the saved accounts and whom each seat last played as from the file.
        /// A missing, foreign or damaged file is no account: the player signs in again. An
        /// in-memory store keeps what it holds. Nobody is seated by loading.
        /// </summary>
        public void Load()
        {
            if (path == null) return;
            for (int i = 0; i < Seats.Length; i++) { Seats[i] = new OurTaikoAccount(); last[i] = ""; }
            saved.Clear();
            try
            {
                if (!File.Exists(path)) return;
                var data = JToken.Parse(Decrypt(File.ReadAllBytes(path)));
                // Before saved accounts the file held the two seats' accounts ("seats"): they
                // become the saved ones, each the last of its seat.
                bool seats = !(data["accounts"] is JArray) && data["seats"] is JArray;
                var accounts = (seats ? data["seats"] : data["accounts"]) as JArray ?? new JArray();
                for (int i = 0; i < accounts.Count; i++)
                {
                    var account = OurTaikoAccount.From(accounts[i]);
                    if (account.IsSignedIn && Find(account.UserId) == null) saved.Add(account);
                    if (seats && i < last.Length && account.IsSignedIn) last[i] = account.UserId;
                }
                if (!seats && data["last"] is JArray lasts)
                    for (int i = 0; i < last.Length && i < lasts.Count; i++)
                    {
                        string value = lasts[i]?.Type == JTokenType.String ? (string)lasts[i] : "";
                        last[i] = value == Guest || Find(value) != null ? value : "";
                    }
                while (saved.Count > SavedLimit) saved.RemoveAt(0);
            }
            catch (Exception)
            {
                saved.Clear();
                for (int i = 0; i < last.Length; i++) last[i] = "";
            }
        }

        public void Save()
        {
            if (path == null) return;
            var json = new JObject
            {
                ["accounts"] = new JArray(saved.Select(s => (JToken)s.ToJson())),
                ["last"] = new JArray(last.Select(l => (JToken)l)),
            };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temporary = path + ".tmp";
            File.WriteAllBytes(temporary, Encrypt(json.ToString(Newtonsoft.Json.Formatting.None)));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temporary, path);
        }

        /// <summary>
        /// The file's bytes: the IV (16 bytes), the AES-CBC ciphertext, then the HMAC-SHA256 of both
        /// (32 bytes).
        /// </summary>
        byte[] Encrypt(string text)
        {
            using var aes = Aes.Create();
            aes.Key = encryptionKey; aes.GenerateIV();
            using var encryptor = aes.CreateEncryptor();
            byte[] plain = Encoding.UTF8.GetBytes(text);
            byte[] cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
            byte[] body = aes.IV.Concat(cipher).ToArray();
            using var hmac = new HMACSHA256(macKey);
            return body.Concat(hmac.ComputeHash(body)).ToArray();
        }

        /// <summary>
        /// The text Encrypt was given; ACCOUNT_FILE_INVALID when the bytes are too short or their
        /// HMAC is not this device's.
        /// </summary>
        string Decrypt(byte[] data)
        {
            if (data.Length < 16 + 16 + 32) throw new OnlineException("ACCOUNT_FILE_INVALID");
            byte[] body = data.Take(data.Length - 32).ToArray(), mac = data.Skip(data.Length - 32).ToArray();
            using var hmac = new HMACSHA256(macKey);
            byte[] expected = hmac.ComputeHash(body);
            int difference = 0;
            for (int i = 0; i < 32; i++) difference |= expected[i] ^ mac[i];
            if (difference != 0) throw new OnlineException("ACCOUNT_FILE_INVALID");
            using var aes = Aes.Create();
            aes.Key = encryptionKey; aes.IV = body.Take(16).ToArray();
            using var decryptor = aes.CreateDecryptor();
            return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(body, 16, body.Length - 16));
        }
    }

    /// <summary>
    /// The player's return from the account center's authorization page, told to the sign-in that
    /// waits for their answer there (AccountCenter.BrowserLoginAsync), which then asks the account
    /// center at once instead of at its next poll. From any thread.
    /// </summary>
    public sealed class PageReturn
    {
        readonly object gate = new object();
        TaskCompletionSource<bool> heard = Fresh();

        static TaskCompletionSource<bool> Fresh() => new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Signal()
        {
            lock (gate) heard.TrySetResult(true);
        }

        /// <summary>
        /// Completes with the next return from now on: an earlier one is answered by the poll the
        /// caller is about to make.
        /// </summary>
        internal Task Next()
        {
            lock (gate)
            {
                if (heard.Task.IsCompleted) heard = Fresh();
                return heard.Task;
            }
        }
    }

    /// <summary>
    /// The account center's game account routes (sso.ourtaiko.org /api/v1/game/...: the account
    /// center's own API, which has no version 2; the site's is ServerConfig.OwnRoot). The password
    /// only ever goes here, never to a game server; the token it returns is traded here for a game
    /// session of each server that names this account center in its catalog.
    /// </summary>
    public sealed class AccountCenter
    {
        const string DeviceStart = "/api/v1/game/account/device";
        const string DeviceToken = DeviceStart + "/token";
        public const string DefaultIssuer = "https://sso.ourtaiko.org";
        /// <summary>
        /// Where the authorization page goes once the player has answered, when it was opened
        /// through Returning: an address of the game's own (RFC 8252, section 7.1), which the
        /// window showing the page takes as its end. It carries nothing and proves nothing: the
        /// account still comes only to the device code, which never leaves the game.
        /// </summary>
        public const string ReturnScheme = "org.ourtaiko.play";
        /// <summary>
        /// A poll brought forward by the player's return, at most one in this long: the account
        /// center takes three polls in ten seconds, and the usual ones are five seconds apart.
        /// </summary>
        static readonly TimeSpan EarlyPollEvery = TimeSpan.FromSeconds(10);
        public readonly string Issuer;

        public AccountCenter(string issuer = DefaultIssuer)
        {
            Issuer = (issuer ?? DefaultIssuer).TrimEnd('/');
        }

        /// <summary>
        /// Signs in with a username and password; the account (with its token) on success. A wrong
        /// password is HTTP 401, too many attempts 429.
        /// </summary>
        public async Task<OurTaikoAccount> LoginAsync(string username, string password, string deviceName, CancellationToken cancel = default)
        {
            var body = new JObject { ["username"] = username ?? "", ["password"] = password ?? "", ["deviceName"] = deviceName ?? "" };
            var reply = await SendAsync(HttpMethod.Post, "/api/v1/game/account/login", null, body, cancel);
            return ReadAccount(reply);
        }

        /// <summary>
        /// The authorization page for a window that ends at ReturnScheme: only what shows the
        /// page in such a window, on the device the game runs on, may open this address. The page
        /// answers with a redirect there, which leaves a browser that cannot follow it on the form.
        /// </summary>
        public static string Returning(string page) => page + "&return=app";

        /// <summary>
        /// The authorization page for the player's browser on a device where ReturnScheme opens
        /// the game: the page shows the answer and opens the address from there. Neither is for
        /// a phone that read the page as a QR code, which is not where the game is.
        /// </summary>
        public static string ReturningFromBrowser(string page) => page + "&return=browser";

        /// <summary>
        /// Signs in by the player's approval on the account center's page. authorize is given the
        /// page and the code the player checks on it, then the account center is asked every few
        /// seconds until they have answered, and at once when returned says they are back.
        /// locale (en / ja / zh-Hans) is what a player who is not signed in there reads the page in,
        /// and what a new account starts with; without one the account center chooses.
        /// </summary>
        public async Task<OurTaikoAccount> BrowserLoginAsync(string deviceName, Action<string, string> authorize,
            CancellationToken cancel, PageReturn returned = null, string locale = null)
        {
            JObject grant;
            try
            {
                grant = await SendAsync(HttpMethod.Post, DeviceStart, null, new JObject { ["deviceName"] = deviceName }, cancel);
            }
            catch (HttpStatusException error) when (error.Status == 404)
            {
                throw new OnlineException("DEVICE_UNAVAILABLE", error);
            }
            string secret = Json.Str(grant, "deviceCode"), code = Json.Str(grant, "userCode");
            if (!Json.HexId(secret, 64) || code.Length != 8 || !code.All(ch => "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".Contains(ch)))
                throw new OnlineException("API_TOKEN_INVALID");
            int seconds = (int?)grant["expiresIn"] ?? 0, interval = (int?)grant["interval"] ?? 0;
            if (seconds < 1 || seconds > 600 || interval < 1 || interval > seconds) throw new OnlineException("API_TOKEN_INVALID");
            using var expires = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            expires.CancelAfter(TimeSpan.FromSeconds(seconds));
            cancel.ThrowIfCancellationRequested();
            var back = returned?.Next();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            TimeSpan? early = null;
            authorize(Issuer + "/game/authorize/?code=" + code + (string.IsNullOrEmpty(locale) ? "" : "&lang=" + locale), code);
            try
            {
                while (true)
                {
                    var due = Task.Delay(TimeSpan.FromSeconds(interval), expires.Token);
                    if (back != null && (early == null || clock.Elapsed - early.Value >= EarlyPollEvery)
                        && await Task.WhenAny(due, back) == back)
                        early = clock.Elapsed;
                    else
                        await due;
                    back = returned?.Next();
                    try
                    {
                        var reply = await SendAsync(HttpMethod.Post, DeviceToken, null,
                            new JObject { ["deviceCode"] = secret }, expires.Token);
                        if ((bool?)reply["pending"] != true) return ReadAccount(reply);
                    }
                    catch (HttpStatusException error) when (error.Status == 410)
                    {
                        throw new OnlineException("DEVICE_EXPIRED", error);
                    }
                    catch (HttpStatusException error) when (error.Status == 403 && error.ErrorCode == "DEVICE_DENIED")
                    {
                        throw new OnlineException("DEVICE_DENIED", error);
                    }
                    catch (HttpStatusException error) when (error.Status == 429)
                    {
                        interval = Math.Min(seconds, Math.Max(interval + 5, error.RetryAfterSeconds));
                    }
                    catch (OnlineException error) when (error.Message is "NETWORK_ERROR" or "NETWORK_TIMEOUT")
                    {
                        interval = (int)Math.Min((long)interval * 2, seconds);
                    }
                }
            }
            catch (Exception) when (!cancel.IsCancellationRequested && expires.IsCancellationRequested)
            {
                throw new OnlineException("DEVICE_EXPIRED");
            }
        }

        static OurTaikoAccount ReadAccount(JObject reply)
        {
            var account = new OurTaikoAccount { Token = Json.Str(reply, "token") };
            if (!Json.HexId(account.Token, 64)) throw new OnlineException("API_TOKEN_INVALID");
            account.SetUser(reply["user"]);
            return account;
        }

        public Task LogoutAsync(string token, CancellationToken cancel = default)
            => SendAsync(HttpMethod.Post, "/api/v1/game/account/logout", token, new JObject(), cancel);

        /// <summary>
        /// A game session of one server (its catalog's sso.service), the same kind its own game/login gives.
        /// Every trade is a use of the account's token, which moves its expiry forward; HTTP 401
        /// means the sign-in expired or was revoked.
        /// </summary>
        public async Task<string> TradeAsync(string token, string service, CancellationToken cancel = default)
            => (await TradeReplyAsync(token, service, cancel)).Session;

        /// <summary>
        /// The same for a remembered account, which the answer also checks: its nickname and avatar
        /// are refreshed from it.
        /// </summary>
        public async Task<string> TradeAsync(OurTaikoAccount account, string service, CancellationToken cancel = default)
        {
            var (session, user) = await TradeReplyAsync(account.Token, service, cancel);
            account.SetUser(user);
            return session;
        }

        async Task<(string Session, JToken User)> TradeReplyAsync(string token, string service, CancellationToken cancel)
        {
            var reply = await SendAsync(HttpMethod.Post, "/api/v1/game/tokens", token, new JObject { ["service"] = service }, cancel);
            string session = Json.Str(reply, "accessToken");
            if (!Json.HexId(session, 64)) throw new OnlineException("API_TOKEN_INVALID");
            return (session, reply["user"]);
        }

        /// <summary>
        /// One JSON request to the account center, answered within 15 seconds. A status outside
        /// 2xx throws HttpStatusException with its Retry-After and its body's "code"; otherwise a
        /// failure is an OnlineException: NETWORK_ERROR, NETWORK_TIMEOUT, or DOWNLOAD_CANCELLED when
        /// `cancel` was cancelled.
        /// </summary>
        async Task<JObject> SendAsync(HttpMethod method, string path, string token, JObject body, CancellationToken cancel)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, timeout.Token);
            using var request = new HttpRequestMessage(method, Issuer + path);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (!string.IsNullOrEmpty(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body != null) request.Content = new StringContent(body.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json");
            try
            {
                using var response = await OurTaikoHttpClient.Shared.SendAsync(request, linked.Token);
                int status = (int)response.StatusCode;
                Log.Debug("Account", $"{method} {path}: {status}");
                string text = await response.Content.ReadAsStringAsync();
                if (status < 200 || status >= 300)
                {
                    var retryAfter = response.Headers.RetryAfter;
                    double delay = (retryAfter?.Delta ?? (retryAfter?.Date - DateTimeOffset.UtcNow))?.TotalSeconds ?? 0;
                    string code = null;
                    if (text.Length <= 64 * 1024 && response.Content.Headers.ContentType?.MediaType == "application/json")
                    {
                        try
                        {
                            var value = JObject.Parse(text)["code"];
                            if (value?.Type == JTokenType.String) code = (string)value;
                        }
                        catch (Newtonsoft.Json.JsonException) { /* A malformed error body still carries its HTTP status. */ }
                    }
                    throw new HttpStatusException(status, (int)Math.Clamp(Math.Ceiling(delay), 0, int.MaxValue), code);
                }
                if (text.Length > 64 * 1024) throw new OnlineException("RESPONSE_SIZE_LIMIT_EXCEEDED");
                return Json.Parse(text);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw new OnlineException("DOWNLOAD_CANCELLED"); }
            catch (OperationCanceledException error) { throw new OnlineException("NETWORK_TIMEOUT", error); }
            catch (HttpRequestException error) { throw new OnlineException("NETWORK_ERROR", error); }
            catch (IOException error) { throw new OnlineException("NETWORK_ERROR", error); }
        }
    }

    /// <summary>
    /// A player's nameplate as the site keeps it (net.ourtaiko.org, /api/v2/users/...): the title worn
    /// (its text, its layers, and the band of six an older site gives) and the highest 段位 shown.
    /// </summary>
    public sealed class ProfileNameplate
    {
        public string Title = "";
        public string BandStyle = "wood";
        /// <summary>The title's band, effect and icon (NameplateSlots ids); null from a site without them.</summary>
        public TitleParts? Layers;
        public int Dan = -1;
        public bool Gold;
        /// <summary>The ring of the emblem (PlayerInfo.danCombo): from the badge's verdict, 1..6.</summary>
        public int Combo;

        /// <summary>
        /// The nameplate of the site's answer, its title in `language` where the site has it in
        /// that language.
        /// </summary>
        /// <param name="language">The settings' song language (en, ja, zh, zh_tw, ko).</param>
        public static ProfileNameplate From(JObject value, string language)
        {
            var plate = new ProfileNameplate();
            if (value["title"] is JObject title && title["name"]?.Type == JTokenType.String)
            {
                string key = language == "zh" ? "zh-Hans" : language;
                plate.Title = title["nameTranslations"]?[key]?.Type == JTokenType.String && ((string)title["nameTranslations"][key]).Length > 0
                    ? (string)title["nameTranslations"][key] : (string)title["name"];
                string style = title["style"]?.Type == JTokenType.String ? (string)title["style"] : "";
                plate.BandStyle = style;
                plate.Layers = ReadLayers(title["layers"]);
            }
            if (value["dan"] is JObject dan && dan["index"]?.Type == JTokenType.Integer)
            {
                int index = (int)dan["index"];
                if (index >= PlayerInfo.DanFirst && index < PlayerInfo.DanCount)
                {
                    plate.Dan = index;
                    int verdict = dan["verdict"]?.Type == JTokenType.Integer ? (int)dan["verdict"] : 0;
                    plate.Gold = verdict >= 4 || (dan["gold"]?.Type == JTokenType.Boolean && (bool)dan["gold"]);
                    plate.Combo = verdict >= 1 && verdict <= 6 ? (verdict - 1) % 3 : 0;
                }
            }
            return plate;
        }

        /// <summary>Puts the title and the 段位 on a player's plate; their name stays.</summary>
        public void WearOn(PlayerInfo info)
        {
            info.title = Title.Length > 0 ? Title : PlayerInfo.DefaultTitle;
            info.profileBand = BandStyle;
            info.SetProfileLayers(Layers);
            info.dan = Dan; info.gold = Gold; info.danCombo = Combo;
        }

        /// <summary>
        /// A title's parts, read from {band, effect, icon, effectOverflow} as the site gives a
        /// title's layers: each an item of its
        /// own slot, the band there, and whether the effect is drawn over the whole plate (false from
        /// a site that does not say); anything else is no layers (the title is drawn as its style).
        /// "hashes" says which picture each part is ({band, effect, icon}: SHA-256), where the site
        /// gives it.
        /// </summary>
        public static TitleParts? ReadLayers(JToken value)
        {
            if (value is not JObject layers) return null;
            string Item(NameplateSlot slot)
            {
                var item = layers[NameplateSlots.Folder(slot)];
                return item?.Type == JTokenType.String && NameplateSlots.TryParse((string)item, out var named, out _) && named == slot ? (string)item : null;
            }
            string band = Item(NameplateSlot.Band);
            string effect = Item(NameplateSlot.Effect);
            bool overflow = effect != null && layers["effectOverflow"]?.Type == JTokenType.Boolean && (bool)layers["effectOverflow"];
            if (band == null) return null;
            string Hash(NameplateSlot slot)
            {
                var hash = (layers["hashes"] as JObject)?[NameplateSlots.Folder(slot)];
                return hash?.Type == JTokenType.String && ObjectCache.ValidHash((string)hash) ? (string)hash : null;
            }
            return new TitleParts(band, effect, Item(NameplateSlot.Icon), overflow).WithHashes(Hash(NameplateSlot.Band), Hash(NameplateSlot.Effect), Hash(NameplateSlot.Icon));
        }
    }

    /// <summary>The public reads of players the game needs. They are the site's own, of no song source.</summary>
    public sealed class ProfileCenter
    {
        public const string DefaultBase = ServerConfig.Site;
        public readonly string Base;

        public ProfileCenter(string baseUrl = DefaultBase)
        {
            Base = (baseUrl ?? DefaultBase).TrimEnd('/');
        }

        public async Task<ProfileNameplate> NameplateAsync(string userId, string language, CancellationToken cancel = default)
        {
            if (!Json.HexId(userId ?? "", 32)) throw new OnlineException("API_USER_INVALID");
            try
            {
                using var response = await OurTaikoHttpClient.GetAsync(SiteLines.Address(Base + "/api/v2/users/" + userId + "/nameplate"), TimeSpan.FromSeconds(10), cancel);
                int status = (int)response.StatusCode;
                if (status < 200 || status >= 300) throw new HttpStatusException(status);
                string text = await response.Content.ReadAsStringAsync();
                if (text.Length > 64 * 1024) throw new OnlineException("RESPONSE_SIZE_LIMIT_EXCEEDED");
                return ProfileNameplate.From(Json.Parse(text), language);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw new OnlineException("DOWNLOAD_CANCELLED"); }
            catch (OperationCanceledException error) { throw new OnlineException("NETWORK_TIMEOUT", error); }
            catch (HttpRequestException error) { throw new OnlineException("NETWORK_ERROR", error); }
        }
    }
}

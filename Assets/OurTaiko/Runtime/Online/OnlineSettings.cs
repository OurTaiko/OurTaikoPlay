using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// An account's own game settings as the site keeps them (OurTaikoNet internal/gamesettings):
    /// each stands in for this device's default wherever the player plays signed in, and one the
    /// player has not set is null here and follows the device (PlayerDefaults).
    /// </summary>
    public sealed class PlayerGameSettings
    {
        /// <summary>The courses song select's score table counts on; null follows the device.</summary>
        public ScoreTallyCourses? ScoreTableCourses;
        /// <summary>What song select's score table counts, the folder the player is in or every song; null follows the device.</summary>
        public ScoreTallyScope? ScoreTableScope;
        /// <summary>The 演奏オプション each song starts with (never オート); null follows the device.</summary>
        public PlayOptions PlayOptions;
        /// <summary>Which pressed judgments show their offset beside the player's lane; null follows the device.</summary>
        public TimingDisplay? TimingDisplay;
        /// <summary>Whether the judgment counter shows beside the player's lane; null follows the device.</summary>
        public bool? JudgeCounter;
        /// <summary>Whether a paused or finished practice attempt shows its timing; null follows the device.</summary>
        public bool? PracticeTimingReview;

        /// <summary>The interface's language (GeneralSettings.Languages); null follows the device.</summary>
        public string InterfaceLanguage;
        /// <summary>What song titles are in (GeneralSettings.SongLanguages); null follows the device.</summary>
        public string SongLanguage;
        /// <summary>What the small second titles are in (GeneralSettings.SongSecondLanguages); null follows the device.</summary>
        public string SongSecondLanguage;

        // Each in the order of its enum.
        static readonly string[] Courses = { "oni_ura", "easy", "normal", "hard", "oni", "ura" };
        static readonly string[] Scopes = { "folder", "all" };
        static readonly string[] Randoms = { "none", "kimagure", "detarame" };
        static readonly string[] TimingDisplays = { "good_ok", "ok", "off" };

        /// <summary>
        /// The "settings" object of the site's answer. A setting that is absent, or whose value this
        /// game does not know (a later site's), follows the device: it never fails the others.
        /// </summary>
        public static PlayerGameSettings Read(JToken settings)
        {
            var read = new PlayerGameSettings();
            if (!(settings is JObject o)) return read;
            read.ScoreTableCourses = (ScoreTallyCourses?)Choice(o["scoreTableCourses"], Courses);
            read.ScoreTableScope = (ScoreTallyScope?)Choice(o["scoreTableScope"], Scopes);
            read.PlayOptions = ReadOptions(o["playOptions"]);
            read.TimingDisplay = (TimingDisplay?)Choice(o["timingDisplay"], TimingDisplays);
            read.JudgeCounter = Switch(o["judgeCounter"]);
            read.PracticeTimingReview = Switch(o["practiceTimingReview"]);
            read.InterfaceLanguage = Named(o["interfaceLanguage"], GeneralSettings.Languages);
            read.SongLanguage = Named(o["songLanguage"], GeneralSettings.SongLanguages);
            read.SongSecondLanguage = Named(o["songSecondLanguage"], GeneralSettings.SongSecondLanguages);
            return read;
        }

        /// <summary>A setting that is one of choices, by its place among them; anything else follows the device.</summary>
        static int? Choice(JToken value, string[] choices)
        {
            int index = value?.Type == JTokenType.String ? Array.IndexOf(choices, (string)value) : -1;
            return index >= 0 ? index : (int?)null;
        }

        /// <summary>The same for a setting the game keeps by the site's own name for it.</summary>
        static string Named(JToken value, string[] choices) => Choice(value, choices) is int index ? choices[index] : null;

        /// <summary>A setting that is on or off: true or false, anything else follows the device.</summary>
        static bool? Switch(JToken value) => value?.Type == JTokenType.Boolean ? (bool)value : (bool?)null;

        /// <summary>The options when every one of them is there with a value this game knows, else null.</summary>
        static PlayOptions ReadOptions(JToken value)
        {
            if (!(value is JObject o)) return null;
            if (!(Choice(o["random"], Randoms) is int random) || o["speed"]?.Type != JTokenType.Integer || o["neiro"]?.Type != JTokenType.Integer
                || o["doron"]?.Type != JTokenType.Boolean || o["abekobe"]?.Type != JTokenType.Boolean) return null;
            long speed = (long)o["speed"], neiro = (long)o["neiro"];
            if (speed < PlayOptions.MinSpeed || speed > PlayOptions.MaxSpeed || neiro < PlayOptions.Mute || neiro > int.MaxValue) return null;
            return new PlayOptions { speed = (int)speed, display = (bool)o["doron"], inverse = (bool)o["abekobe"], random = (RandomMode)random, neiro = (int)neiro };
        }
    }

    /// <summary>
    /// What the site last said of each account's game settings, one row an account in the scores
    /// database (CachedAccountSettings), so that a player's settings are theirs when the site
    /// cannot be reached.
    /// </summary>
    public sealed class OnlineSettingsStore
    {
        readonly GameDatabase database;
        readonly object sync = new object();

        public OnlineSettingsStore(GameDatabase database) => this.database = database;

        /// <summary>Keeps the "settings" object the site answered for the account, as text.</summary>
        public void Save(string userId, string settings)
        {
            if (!Json.HexId(userId ?? "", 32)) return;
            var entry = new CachedAccountSettings { UserId = userId, Settings = settings ?? "", Fetched = DateTime.UtcNow.Ticks };
            lock (sync) { using var db = database.Open(); db.InsertOrReplace(entry); }
        }

        /// <summary>The text kept for the account; null when the site was never read for it on this device.</summary>
        public string Get(string userId)
        {
            if (!Json.HexId(userId ?? "", 32)) return null;
            lock (sync) { using var db = database.Open(); return db.Find<CachedAccountSettings>(userId)?.Settings; }
        }
    }

    /// <summary>
    /// The game settings of the accounts at the two seats (PlayerGameSettings). The game only reads
    /// them (GET /api/v2/game/settings): a player changes them on the website. A seat's are known
    /// from the moment its account sits down, as the site last gave them (OnlineSettingsStore),
    /// and again once the site has answered; a guest's seat has none.
    ///
    /// It never fails a screen: with no site, no answer or an answer that cannot be read, the seat
    /// keeps what was known.
    /// </summary>
    public sealed class OnlineSettings
    {
        public const string Route = "/api/v2/game/settings";

        /// <summary>
        /// A seat's settings are others than they were: another player sat down or left, or the site
        /// answered otherwise than last time. Raised on the thread that seated or fetched (the
        /// main one).
        /// </summary>
        public static event Action<int> Changed;

        readonly OnlineSettingsStore store;
        readonly PlayerGameSettings[] seats = new PlayerGameSettings[2];
        readonly string[] users = { "", "" }, texts = { "", "" };

        public OnlineSettings(OnlineSettingsStore store) => this.store = store;

        /// <summary>The settings of the account at a seat; null for a guest's seat.</summary>
        public PlayerGameSettings Of(int seat) => seat >= 0 && seat < seats.Length ? seats[seat] : null;

        /// <summary>An account sits down: its settings are the ones last read for it, until the site answers.</summary>
        public void Seat(int seat, string userId)
        {
            if (string.IsNullOrEmpty(userId)) { Leave(seat); return; }
            if (users[seat] == userId) return;
            users[seat] = userId;
            Use(seat, store.Get(userId) ?? "", true);
        }

        /// <summary>The seat is a guest's: it has no settings of its own.</summary>
        public void Leave(int seat)
        {
            if (users[seat].Length == 0) return;
            users[seat] = ""; texts[seat] = ""; seats[seat] = null;
            Changed?.Invoke(seat);
        }

        /// <summary>
        /// Reads the seat's settings from the site through a server it is signed in to, and keeps
        /// them for the next time.
        /// </summary>
        /// <returns>Whether the site answered with the settings.</returns>
        public async Task<bool> FetchAsync(int seat, OnlineEndpoint endpoint, CancellationToken cancel = default)
        {
            string user = users[seat];
            if (user.Length == 0 || endpoint == null || !endpoint.Seats[seat].IsAuthenticated) return false;
            try
            {
                // A source of a site is asked at the site; a server by itself has the route as its own.
                string answer = endpoint.Config.site.Length > 0 ? await endpoint.AuthorizedSiteAsync(Route, seat, cancel)
                    : await endpoint.AuthorizedAsync(Route, cancel: cancel, seat: seat);
                if (!(Json.Parse(answer)["settings"] is JObject settings)) throw new OnlineException("API_JSON_INVALID");
                // The player may have left the seat while the site answered.
                if (users[seat] != user) return false;
                string text = settings.ToString(Newtonsoft.Json.Formatting.None);
                store.Save(user, text);
                Use(seat, text, false);
                return true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) when (error is OnlineException || error is Newtonsoft.Json.JsonException)
            {
                Log.Warn("Online", "The account's game settings were not read from the site: " + error.Message);
                return false;
            }
        }

        /// <summary>Makes the settings of `text` the seat's; `seated` says another player sat down, which is a change whatever they are.</summary>
        void Use(int seat, string text, bool seated)
        {
            if (!seated && texts[seat] == text) return;
            JToken settings = null;
            try { if (text.Length > 0) settings = Json.Parse(text); }
            catch (OnlineException) { }
            texts[seat] = text;
            seats[seat] = PlayerGameSettings.Read(settings);
            Changed?.Invoke(seat);
        }
    }
}

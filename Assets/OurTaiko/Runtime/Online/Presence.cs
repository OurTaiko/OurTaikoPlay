using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OurTaiko.Online
{
    /// <summary>
    /// What a player is doing, as the site shows it to others (OurTaikoNet's internal/presence): one
    /// of the site's activities and, for some, what it is done with. Two with the same values are
    /// the same activity.
    /// </summary>
    public sealed class PresenceActivity : IEquatable<PresenceActivity>
    {
        /// <summary>The site's activities. One it does not know (a later game's) it shows as Menu.</summary>
        public const string Menu = "menu", SongSelect = "song_select", Playing = "playing", Result = "result", Dan = "dan",
            Battle = "battle", Story = "story", MultiRoom = "multi_room", RemoteRoom = "remote_room", WorldLobby = "world_lobby";
        /// <summary>How a song is played, with Playing and Result.</summary>
        public const string Single = "single", Double = "double", Practice = "practice", Ghost = "ghost", Multi = "multi", Remote = "remote";

        public readonly string Kind;
        /// <summary>
        /// The site's name of the source (ServerConfig.SourceId) that ChartId or DanId is of; empty
        /// without either. A song of the player's own folders names none: nothing of it leaves
        /// the device.
        /// </summary>
        public readonly string Source, ChartId, DanId;
        /// <summary>The course as the site names it (SongInfo.CourseNames), and one of the modes above; empty without.</summary>
        public readonly string Course, Mode;
        /// <summary>
        /// How long the report stands by itself, in seconds: while it does, nothing more is sent
        /// (a play is not interrupted by requests). 0: the site's own time, kept up by a report every
        /// interval.
        /// </summary>
        public readonly int HoldSeconds;

        public PresenceActivity(string kind, string source = "", string chartId = "", string danId = "", string course = "", string mode = "",
            int holdSeconds = 0)
        {
            Kind = string.IsNullOrEmpty(kind) ? Menu : kind;
            // The site refuses an id that is not one of its own (PRESENCE_INVALID), and one without its source.
            ChartId = Json.HexId(chartId ?? "", 32) && !string.IsNullOrEmpty(source) ? chartId : "";
            DanId = Json.HexId(danId ?? "", 32) && !string.IsNullOrEmpty(source) ? danId : "";
            Source = ChartId.Length > 0 || DanId.Length > 0 ? source : "";
            Course = course ?? ""; Mode = mode ?? "";
            HoldSeconds = holdSeconds <= 0 ? 0 : Math.Max(Presence.MinHoldSeconds, Math.Min(Presence.MaxHoldSeconds, holdSeconds));
        }

        public bool Equals(PresenceActivity other) => other != null && Kind == other.Kind && Source == other.Source && ChartId == other.ChartId
            && DanId == other.DanId && Course == other.Course && Mode == other.Mode && HoldSeconds == other.HoldSeconds;
        public override bool Equals(object other) => Equals(other as PresenceActivity);
        public override int GetHashCode() => (Kind, Source, ChartId, DanId, Course, Mode, HoldSeconds).GetHashCode();

        /// <summary>The body of the report (PUT /api/v2/game/presence). The site refuses a field it does not know, so only its own are written.</summary>
        public string Body(string session)
        {
            var body = new JObject { ["session"] = session, ["activity"] = Kind };
            if (Source.Length > 0) body["source"] = Source;
            if (ChartId.Length > 0) body["chartId"] = ChartId;
            if (DanId.Length > 0) body["danId"] = DanId;
            if (Course.Length > 0) body["course"] = Course;
            if (Mode.Length > 0) body["mode"] = Mode;
            if (HoldSeconds > 0) body["ttl"] = HoldSeconds;
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }
    }

    /// <summary>
    /// A player the one at a seat follows, and who follows them back, has come: one entry of a
    /// report's answer ("cameOnline"). Who is told of whom is the site's to decide.
    /// </summary>
    public sealed class FriendOnline
    {
        /// <summary>They opened the game (Game), or came to the website (Online).</summary>
        public const string Game = "game", Online = "online";

        public string UserId = "", Nickname = "", Kind = Online;
        /// <summary>Their account picture's path under the distribution root; empty without one.</summary>
        public string AvatarPath = "";
        /// <summary>The seat whose report was answered with them.</summary>
        public int Seat;

        /// <summary>
        /// The picture's address on the canonical root, which the picture cache reads from the
        /// player's own root (MultiAvatars.DownloadAsync); empty without a picture.
        /// </summary>
        public string AvatarUrl => AvatarPath.Length > 0 ? Distribution.CanonicalBase + AvatarPath : "";

        /// <summary>One entry of the answer; null for one without a user id.</summary>
        public static FriendOnline From(JToken value)
        {
            if (!(value is JObject o) || o["userId"]?.Type != JTokenType.String || !Json.HexId((string)o["userId"], 32)) return null;
            string path = o["avatarPath"]?.Type == JTokenType.String ? (string)o["avatarPath"] : "";
            return new FriendOnline
            {
                UserId = (string)o["userId"],
                Nickname = o["nickname"]?.Type == JTokenType.String ? (string)o["nickname"] : "",
                AvatarPath = Distribution.ValidPath(path) ? path : "",
                // A kind of a later site reads as the plain one.
                Kind = o["kind"]?.Type == JTokenType.String && (string)o["kind"] == Game ? Game : Online,
            };
        }
    }

    /// <summary>
    /// Where one player's presence is reported: the site of a server, as a seat signed in there
    /// (EndpointPresenceSite). Tests give their own.
    /// </summary>
    public interface IPresenceSite
    {
        /// <summary>Reports (PUT) with the body and gives the site's answer, as text.</summary>
        Task<string> ReportAsync(string body, CancellationToken cancel);
        /// <summary>The session is over (DELETE): the player is offline at once, without waiting for the report to run out.</summary>
        Task LeaveAsync(string session, CancellationToken cancel);
        /// <summary>The seat still holds the player the reports are for: not signed out, not someone else.</summary>
        bool Current { get; }
    }

    /// <summary>A seat's player at the site a server is a source of. A server that names no site has no presence.</summary>
    sealed class EndpointPresenceSite : IPresenceSite
    {
        readonly OnlineEndpoint endpoint;
        readonly int seat;
        readonly string user;
        public EndpointPresenceSite(OnlineEndpoint endpoint, int seat)
        {
            this.endpoint = endpoint; this.seat = seat; user = endpoint.Seats[seat].UserId;
        }
        public bool Current => endpoint.Seats[seat].IsAuthenticated && endpoint.Seats[seat].UserId == user;
        public Task<string> ReportAsync(string body, CancellationToken cancel)
            => endpoint.AuthorizedSiteAsync(Presence.Route, seat, cancel, body, HttpMethod.Put);
        public Task LeaveAsync(string session, CancellationToken cancel)
            => endpoint.AuthorizedSiteAsync(Presence.Route + "?session=" + session, seat, cancel, "", HttpMethod.Delete);
    }

    /// <summary>
    /// Tells the site that the players at the two seats are here and what they are doing, and hears
    /// from it which of their friends came. Each seat with an account reports its activity when it
    /// changes (never sooner than MinGapSeconds after its last report) and again every interval the
    /// site asks for, so the site knows the player is still there; a report that holds
    /// (PresenceActivity.HoldSeconds: a play) is not repeated until it runs out. A seat whose player
    /// leaves says so (DELETE), and so do all when the game is put away or closed.
    ///
    /// It knows nothing of scenes: whoever does (PresenceTracker) says who sits where (Follow) and
    /// what they do (Set), and calls Pump from an Update. It never fails a screen: a site without
    /// the route (an older one answers 404) is not asked again for that player, any other failure
    /// waits for the next interval.
    ///
    /// Everything runs on the main thread.
    /// </summary>
    public sealed class Presence
    {
        public const string Route = "/api/v2/game/presence";
        /// <summary>The interval between reports until the site names its own, and the bounds a named one is kept in.</summary>
        public const int DefaultIntervalSeconds = 30, MinIntervalSeconds = 10, MaxIntervalSeconds = 300;
        /// <summary>The least time between two reports of a seat.</summary>
        public const double MinGapSeconds = 5;
        /// <summary>The site's bounds of a report's "ttl".</summary>
        public const int MinHoldSeconds = 30, MaxHoldSeconds = 1200;
        /// <summary>How long before a held report runs out it is made again, should the player still be at it.</summary>
        public const double HoldMarginSeconds = 15;
        /// <summary>A friend both seats are told of, or told of twice, is passed on once in this time.</summary>
        public const double RepeatSeconds = 60;

        sealed class Seat
        {
            public IPresenceSite Site;
            /// <summary>What Site was made for (Follow), so that it is made once.</summary>
            public OnlineEndpoint Endpoint;
            public string User = "";
            /// <summary>The session's name at the site: this game's run at this seat (8 to 64 of A-Z a-z 0-9 _ -).</summary>
            public readonly string Session = Guid.NewGuid().ToString("N");
            public PresenceActivity Activity = new PresenceActivity(PresenceActivity.Menu), Reported;
            public double ReportedAt = double.NegativeInfinity;
            public int Interval = DefaultIntervalSeconds;
            public bool Sending, Unsupported;
        }

        /// <summary>The game's own, which the screens report to and hear from.</summary>
        public static Presence Shared { get; private set; } = new Presence();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Shared = new Presence();

        readonly Seat[] seats = { new Seat(), new Seat() };
        readonly Func<double> clock;
        readonly Dictionary<string, double> told = new Dictionary<string, double>();
        bool suspended;

        /// <summary>A friend of a seat's player came, as an answer said. Raised on the main thread.</summary>
        public event Action<FriendOnline> CameOnline;

        /// <param name="clock">Seconds that only go forward; real time when none is given.</param>
        public Presence(Func<double> clock = null)
            => this.clock = clock ?? (() => (double)System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency);

        /// <summary>The session a seat reports as, for tests.</summary>
        public string SessionOf(int seat) => seats[seat].Session;

        /// <summary>
        /// Who sits at a seat: the endpoint its account is signed in to (one of a site), or null for
        /// a seat nobody reports from (a guest's, one not played at, a server without a site).
        /// Called every frame; nothing happens while the same player stays.
        /// </summary>
        public void Follow(int seat, OnlineEndpoint endpoint)
        {
            var s = seats[seat];
            if (endpoint != null && (endpoint.Config.site.Length == 0 || !endpoint.Seats[seat].IsAuthenticated)) endpoint = null;
            string user = endpoint?.Seats[seat].UserId ?? "";
            if (s.Endpoint == endpoint && s.User == user) return;
            Use(seat, user, endpoint != null ? new EndpointPresenceSite(endpoint, seat) : null);
            s.Endpoint = endpoint;
        }

        /// <summary>A player sits down at a seat, to report at `site`; with no user or site the seat is left.</summary>
        public void Use(int seat, string userId, IPresenceSite site)
        {
            Leave(seat);
            if (string.IsNullOrEmpty(userId) || site == null) return;
            var s = seats[seat];
            s.Site = site; s.User = userId;
        }

        /// <summary>
        /// The seat's player is gone: the site is told while they can still be spoken for (call it
        /// before the seat is signed out), and nothing more is reported.
        /// </summary>
        public void Leave(int seat)
        {
            var s = seats[seat];
            if (s.Site != null) SayGone(s);
            s.Site = null; s.Endpoint = null; s.User = "";
            s.Reported = null; s.ReportedAt = double.NegativeInfinity;
            s.Interval = DefaultIntervalSeconds; s.Unsupported = false;
        }

        /// <summary>The same when the seat reports through `endpoint` (which is about to sign it out); nothing otherwise.</summary>
        public void Leave(int seat, OnlineEndpoint endpoint)
        {
            if (endpoint != null && seats[seat].Endpoint == endpoint) Leave(seat);
        }

        /// <summary>Tells the site the seat's session is over, if it was told of it and the player is still the seat's.</summary>
        void SayGone(Seat s)
        {
            if (s.Reported == null || s.Unsupported || !s.Site.Current) return;
            s.Reported = null;
            _ = LeaveAsync(s.Site, s.Session);
        }

        static async Task LeaveAsync(IPresenceSite site, string session)
        {
            try { await site.LeaveAsync(session, CancellationToken.None); }
            // The report runs out by itself.
            catch (Exception error) when (error is OnlineException || error is OperationCanceledException)
            {
                Log.Debug("Presence", "Leaving was not said: " + error.Message);
            }
        }

        /// <summary>What the player at a seat is doing now.</summary>
        public void Set(int seat, PresenceActivity activity)
            => seats[seat].Activity = activity ?? throw new ArgumentNullException(nameof(activity));

        public PresenceActivity ActivityOf(int seat) => seats[seat].Activity;

        /// <summary>
        /// The game is put away (a phone's home screen) or closed: every seat says it is gone, and
        /// nothing is reported until Resume.
        /// </summary>
        public void Suspend()
        {
            suspended = true;
            foreach (var s in seats)
                if (s.Site != null) { SayGone(s); s.ReportedAt = double.NegativeInfinity; }
        }

        /// <summary>The game is back: every seat reports again at the next Pump.</summary>
        public void Resume() => suspended = false;

        /// <summary>Sends the reports that are due.</summary>
        public void Pump()
        {
            if (suspended) return;
            double now = clock();
            for (int i = 0; i < seats.Length; i++)
            {
                var s = seats[i];
                if (s.Site == null || s.Sending || s.Unsupported) continue;
                // Signed out without a word (the account center refused it): nobody to speak for.
                if (!s.Site.Current) { Leave(i); continue; }
                if (IsDue(s, now)) _ = ReportAsync(i, s, now);
            }
        }

        static bool IsDue(Seat s, double now)
        {
            double since = now - s.ReportedAt;
            if (since < MinGapSeconds) return false;
            if (s.Reported == null || !s.Reported.Equals(s.Activity)) return true;
            return s.Reported.HoldSeconds > 0 ? since >= s.Reported.HoldSeconds - HoldMarginSeconds : since >= s.Interval;
        }

        async Task ReportAsync(int seat, Seat s, double now)
        {
            var site = s.Site;
            var activity = s.Activity;
            s.Sending = true;
            s.ReportedAt = now;
            string answer = null;
            try { answer = await site.ReportAsync(activity.Body(s.Session), CancellationToken.None); }
            catch (HttpStatusException error) when (error.Status == 404)
            {
                // A site from before presence. Asked again when another player sits down.
                if (s.Site == site) s.Unsupported = true;
            }
            catch (HttpStatusException error) when (error.Status == 400)
            {
                // Saying it again would be refused again: it counts as said until the activity changes.
                Log.Warn("Presence", "The site refused the report of " + activity.Kind + ": " + error.Message);
                if (s.Site == site) s.Reported = activity;
            }
            catch (Exception error) when (error is OnlineException || error is OperationCanceledException)
            {
                // Said again after the interval.
                Log.Debug("Presence", "Not reported: " + error.Message);
            }
            finally { s.Sending = false; }
            // The player may have left the seat while the site answered.
            if (answer == null || s.Site != site) return;
            s.Reported = activity;
            JToken read;
            try { read = Json.Parse(answer); }
            catch (OnlineException) { return; }
            if (read["interval"]?.Type == JTokenType.Integer)
                s.Interval = (int)Math.Max(MinIntervalSeconds, Math.Min(MaxIntervalSeconds, (long)read["interval"]));
            if (read["cameOnline"] is JArray came) Tell(seat, came);
        }

        /// <summary>
        /// Passes on the friends of an answer: not the player at the other seat (who sits beside
        /// them), and not one passed on a moment ago (a friend of both seats' players).
        /// </summary>
        void Tell(int seat, JArray came)
        {
            double now = clock();
            foreach (var entry in came)
            {
                var friend = FriendOnline.From(entry);
                if (friend == null || friend.UserId == seats[1 - seat].User) continue;
                if (told.TryGetValue(friend.UserId, out double at) && now - at < RepeatSeconds) continue;
                told[friend.UserId] = now;
                friend.Seat = seat;
                CameOnline?.Invoke(friend);
            }
        }
    }
}

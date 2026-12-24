using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.World.Proto;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>Where the hall's connection stands.</summary>
    public enum WorldStatus
    {
        /// <summary>Looking for the server, signing in or entering; there is no hall yet.</summary>
        Connecting,
        Connected,
        /// <summary>The connection was lost and is being made again; the hall is as it was last seen.</summary>
        Reconnecting,
        /// <summary>Over for good: ClosedCode says why.</summary>
        Closed,
    }

    /// <summary>Something the hall tells the player while it goes on (world.proto's Notice, and WorldSession.EnteredAnew).</summary>
    public readonly struct WorldNotice
    {
        public readonly string Code;
        /// <summary>For the log; with SEAT_LOST the reason, a code of duo.proto or this protocol.</summary>
        public readonly string Message;
        public WorldNotice(string code, string message) { Code = code; Message = message; }
    }

    /// <summary>
    /// The player's place in a hall of world mode, from entering to leaving. It outlives scenes (Current, run
    /// by WorldLoop): the hall's scene is left for a play at a cabinet and this is not. Everything about it, its
    /// events too, is on the main thread; only the streams are worked elsewhere (LiveConnection).
    /// <para>
    /// Entry shows FindAsync's halls and calls Enter. The hall's scene draws Players (WorldPlayer.PoseAt) and
    /// Cabinets, says where the player walks (Move) and goes where Placed puts them. SeatGiven answers sitting
    /// down: the play is a RemoteSession of its own (RemoteSession.SeatAt with SeatServices and the ticket) whose
    /// turn is Turn. What the others play is Watch's.
    /// </para>
    /// <para>
    /// A lost connection is made again for a minute, longer than a new version of the server takes to come up.
    /// The place, a queue's too, is as it was while the server keeps it (Limits); a server that does not have it
    /// any more lets the player in anew (EnteredAnew), at the door.
    /// </para>
    /// </summary>
    public sealed class WorldSession : IDisposable
    {
        /// <summary>The newest version of the protocol this game speaks (world.proto).</summary>
        public const int Protocol = 1;
        /// <summary>
        /// A notice of the game's own: back in the hall, but not in the place of before. Who came in anew stands
        /// at the door, in no queue and at no cabinet.
        /// </summary>
        public const string EnteredAnew = "ENTERED_ANEW";
        /// <summary>The server's notice that a turn was not answered in time; the session's own when that was while the line was down.</summary>
        const string TurnMissed = "TURN_MISSED";

        const double EnterSeconds = 20, ResumeSeconds = 10, LeaveSeconds = 2;
        /// <summary>A lost connection is given up after this long.</summary>
        const double ReconnectSeconds = 60;
        /// <summary>The first try is made at once, the ones after it this far apart.</summary>
        static readonly double[] RetrySeconds = { 0, 0.5, 1, 2, 4 };
        /// <summary>A server that said it restarts is not back at once.</summary>
        const double RestartSeconds = 1;
        /// <summary>The others are shown this long ago: a frame and a half.</summary>
        const double ShownLateMs = 150;
        /// <summary>The most the clock and the lateness are corrected by, in ms a second, so that nobody jumps by it; more than SnapMs is set at once.</summary>
        const double SlewMs = 20, SnapMs = 250;

        // ---------------------------------------------------------------- the game's one session

        /// <summary>The session last opened, also after it closed; null before the first and after Forget.</summary>
        public static WorldSession Current { get; private set; }
        /// <summary>What the sessions the game opens use; tests replace it.</summary>
        public static WorldServices Services { get; set; } = new WorldServices();
        /// <summary>Whether the leading player is signed in to the site: it takes an account.</summary>
        public static bool IsSignedIn => SiteRooms.IsSignedIn;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Current?.Dispose();
            Current = null;
            Services = new WorldServices();
        }

        /// <summary>
        /// Whether there is a world to enter, and how full its halls are, without entering: a WorldException with
        /// NOT_AVAILABLE, UPDATE_REQUIRED or SERVER_UNREACHABLE when not.
        /// </summary>
        public static Task<WorldPlace> FindAsync(CancellationToken cancel = default) => Services.Find(cancel);

        /// <summary>Goes into a hall.</summary>
        /// <param name="hallId">WorldHall.Id; empty: the first.</param>
        public static WorldSession Enter(string hallId = "")
        {
            if (Current != null && Current.Status != WorldStatus.Closed) throw new InvalidOperationException("A hall is open.");
            WorldLoop.Ensure();
            return Current = new WorldSession(Services, hallId);
        }

        /// <summary>Drops a closed session, once nothing shows it any more.</summary>
        public static void Forget()
        {
            if (Current?.Status == WorldStatus.Closed) Current = null;
        }

        // ---------------------------------------------------------------- what the screens show

        public WorldStatus Status { get; private set; } = WorldStatus.Connecting;
        /// <summary>
        /// Why the session ended; null while it has not. The server's: LEFT (the player's own leaving),
        /// LOBBY_FULL, UPDATE_REQUIRED, REPLACED (the account came in from elsewhere), REMOVED (by a moderator),
        /// DRAINING (it is about to restart and lets nobody in), PROTOCOL_ERROR. The game's own: NOT_AVAILABLE,
        /// SIGN_IN_REQUIRED, AUTH_REQUIRED, AUTH_UNAVAILABLE, BANNED, SERVER_UNREACHABLE, TIMEOUT, SERVER_FULL,
        /// CONNECTION_LOST, TOO_MANY_MESSAGES, as RemoteSession.ClosedCode has them.
        /// </summary>
        public string ClosedCode { get; private set; }

        /// <summary>The hall and its settings; null until Connected.</summary>
        public Lobby Lobby { get; private set; }
        public Limits Limits { get; private set; }
        public string MyUserId { get; private set; } = "";
        /// <summary>The server is about to be replaced: what is played goes on, and nobody sits down any more.</summary>
        public bool IsDraining { get; private set; }

        /// <summary>Everybody in the hall by user id, the player too, without those the player has blocked.</summary>
        public IReadOnlyDictionary<string, WorldPlayer> Players => players;
        /// <summary>The player's own entry in Players; null until Connected.</summary>
        public WorldPlayer Me => players.TryGetValue(MyUserId, out var me) ? me : null;
        /// <summary>Whether the player has blocked somebody: cabinets and queues still name them.</summary>
        public bool IsBlocked(string userId) => blocked.Contains(userId);

        /// <summary>The cabinets by their ids, each as the server last described it.</summary>
        public IReadOnlyList<Cabinet> Cabinets => cabinets;
        /// <summary>The cabinet of an id; null when there is none.</summary>
        public Cabinet Cabinet(uint id) => cabinets.Find(cabinet => cabinet.Id == id);
        /// <summary>Milliseconds until a cabinet's state ends by itself; -1 when it does not. It goes on while the connection is lost.</summary>
        public double RemainingMs(Cabinet cabinet) => cabinet == null || cabinet.DeadlineMs <= 0 ? -1
            : Math.Max(0, cabinet.DeadlineMs - cabinet.ServerTimeMs - (Now - (cabinetAt.TryGetValue(cabinet.Id, out double at) ? at : Now)) * 1000);

        /// <summary>The id of the cabinet the player queues for, 0 for none, and how many entries are before theirs.</summary>
        public int QueuedAt { get; private set; }
        public int Ahead { get; private set; }

        /// <summary>
        /// The player is asked to a cabinet (they are the head of its queue), or to queue with somebody; null when
        /// not. Answered with Answer and AnswerParty within the time left.
        /// </summary>
        public Offer Offer { get; private set; }
        public double OfferRemainingMs => Offer == null ? 0 : Math.Max(0, (offerBy - Now) * 1000);
        public PartyInvite Invite { get; private set; }
        public double InviteRemainingMs => Invite == null ? 0 : Math.Max(0, (inviteBy - Now) * 1000);

        /// <summary>The player's turn at the cabinet they have a seat at, from SeatGiven on; null without one.</summary>
        public ICabinetTurn Turn => turn;

        /// <summary>What the others play.</summary>
        public WorldWatch Watch { get; }

        /// <summary>
        /// What a RemoteSession at a cabinet reaches the outside with (RemoteSession.SeatAt): the hall's server and
        /// account, and a Seat stream on its connection. One session takes one of these.
        /// </summary>
        public RemoteServices SeatServices
        {
            get
            {
                IRemoteStream stream = null;
                return new RemoteServices
                {
                    FindServer = _ => Task.FromResult((place?.Url ?? "", RemoteSession.Protocol)),
                    GameSession = async (renew, cancel) =>
                    {
                        try { return await services.GameSession(renew, cancel); }
                        catch (WorldException error) { throw new RemoteException(error.Code, error); }
                    },
                    OpenStream = (_, session, cancel) =>
                    {
                        // Not the first: the one before was lost, with the connection for all that is known.
                        if (stream != null) line.Renew(stream);
                        return stream = line.Seat(session, cancel);
                    },
                    Now = services.Now,
                };
            }
        }

        /// <summary>
        /// A cabinet's song as one of the game's; null when this game cannot have it, or the room does not bring its
        /// chart. A WatchedPlay's room always does; a Cabinet's only from LOADING until the song starts, and at other
        /// times just names the song.
        /// </summary>
        public static SongDefinition SongOf(Remote.Proto.Room room)
        {
            if (room?.Song == null || room.Song.ChartJson.IsEmpty) return null;
            try { return SiteRooms.SongOf(room.Song.Source, room.Song.ChartId, room.Song.ChartJson.ToStringUtf8(), RemoteException.Of); }
            catch (Exception error)
            {
                Log.Warn("World", "The song " + room.Song.Source + "/" + room.Song.ChartId + " cannot be had: " + error.Message);
                return null;
            }
        }

        // ---------------------------------------------------------------- the time

        /// <summary>The clock of PoseAt and of everything here, in seconds.</summary>
        public double Now => services.Now();
        /// <summary>Whether the server's clock has been measured.</summary>
        public bool IsClockReady => timed && clock.IsReady;
        /// <summary>The server's clock now, as *_server_ms have it.</summary>
        public double ServerMsNow => ServerMs(Now);
        double ServerMs(double at) => at * 1000 + offsetMs;
        /// <summary>
        /// What is shown of the others at a time: ShownLateMs ago, and as long as a frame is on its way, for on a
        /// long line they would else always be ahead of the last one.
        /// </summary>
        internal double ShownMs(double now) => ServerMs(now) - lateMs;

        // ---------------------------------------------------------------- events

        /// <summary>Anything above is not what it was; raised before the ones below.</summary>
        public event Action Changed;
        /// <summary>Somebody is in the hall, or no longer (or is blocked, or no longer).</summary>
        public event Action<WorldPlayer> PlayerEntered, PlayerLeft;
        public event Action<Cabinet> CabinetChanged;
        /// <summary>The player has a seat: 1P or 2P of a cabinet, and the ticket for its stream, good for 30 s.</summary>
        public event Action<SeatTicket> SeatGiven;
        /// <summary>The player is where the server says: after a step too far, on sitting down and standing up, and in a hall entered anew.</summary>
        public event Action<HallPose> Placed;
        /// <summary>Somebody (a user id, the player's own too) shows an emote (1 to 6, world.proto's Emote).</summary>
        public event Action<string, int> EmoteShown;
        /// <summary>Codes: world.proto's at the requests and at Notice, and EnteredAnew.</summary>
        public event Action<WorldNotice> Noticed;
        /// <summary>The session ended, with ClosedCode; also when it never got into a hall.</summary>
        public event Action<string> Closed;

        // ---------------------------------------------------------------- commands

        /// <summary>
        /// Where the player has walked to; called every frame, and sent when it is news and not sooner than the
        /// server listens. Ignored at a cabinet: the server has put them there.
        /// </summary>
        /// <param name="xz">x and z.</param>
        public void Move(Vector2 xz, float yaw, Gait gait)
        {
            if (Lobby == null || Me?.CabinetId != 0) return;
            walked = (new HallPose(xz.x, xz.y, Mathf.Repeat(yaw, 360)), gait);
        }

        /// <summary>1 wave, 2 clap, 3 cheer, 4 thanks, 5 point, 6 bow.</summary>
        public void Emote(int id) => Send(new ClientMessage { Emote = new Emote { Id = (uint)id } });

        /// <summary>Takes 1P of an idle cabinet: SeatGiven answers, or a notice.</summary>
        /// <param name="open">Wait for a second player instead of beginning alone.</param>
        public void Sit(uint cabinet, bool open)
        {
            stands = false;
            Send(new ClientMessage { Sit = new Sit { CabinetId = cabinet, Open = open } });
        }

        /// <summary>Takes 2P of a cabinet whose 1P waits for somebody.</summary>
        public void TakeSeat(uint cabinet)
        {
            stands = false;
            Send(new ClientMessage { TakeSeat = new TakeSeat { CabinetId = cabinet } });
        }

        /// <summary>Queues for a cabinet, and leaves any other queue.</summary>
        /// <param name="party">The user id of a player who is asked to queue for the two seats together.</param>
        public void Enqueue(uint cabinet, string party = null)
        {
            dequeues = false;
            Send(new ClientMessage { Enqueue = new Enqueue { CabinetId = cabinet, PartyUserId = party ?? "" } });
        }

        public void Dequeue()
        {
            dequeues = QueuedAt != 0;
            Send(new ClientMessage { Dequeue = new Dequeue() });
        }

        /// <summary>Answers Offer.</summary>
        /// <param name="open">For a turn offered to one player: wait for a second one, as with Sit.</param>
        public void Answer(bool accept, bool open = false)
        {
            if (Offer == null) return;
            if (accept) stands = false;
            answer = new ClientMessage { OfferAnswer = new OfferAnswer { OfferId = Offer.Id, Accept = accept, Open = open } };
            Offer = null;
            Send(answer);
            Changed?.Invoke();
        }

        /// <summary>Answers Invite.</summary>
        public void AnswerParty(bool accept)
        {
            if (Invite == null) return;
            Send(new ClientMessage { PartyAnswer = new PartyAnswer { InviteId = Invite.Id, Accept = accept } });
            Invite = null;
            Changed?.Invoke();
        }

        /// <summary>Leaves the cabinet; a play under way is given up.</summary>
        public void Stand()
        {
            stands = turn != null;
            seatShownBy = double.NegativeInfinity;
            Send(new ClientMessage { Stand = new Stand() });
        }

        /// <summary>
        /// The player blocked somebody, or no longer does, and the site has it (WorldModeration): they are hidden or
        /// shown here at once, and the server reads the list again.
        /// </summary>
        internal void SetBlocked(string userId, bool isBlocked)
        {
            if (Status == WorldStatus.Closed) return;
            blocksChanged = true;
            Send(new ClientMessage { BlocksChanged = new BlocksChanged() });
            if (isBlocked ? !blocked.Add(userId) : !blocked.Remove(userId)) return;
            if (everybody.TryGetValue(userId, out var player)) Show(player);
            Changed?.Invoke();
        }

        /// <summary>
        /// Leaves the hall, or stops looking for one: the session closes (LEFT) with the server's answer, or
        /// after a moment without one.
        /// </summary>
        public void Leave()
        {
            if (Status == WorldStatus.Closed || IsLeaving) return;
            if (connection == null) { Close("LEFT"); return; }
            leaveBy = Now + LeaveSeconds;
            connection.Send(new ClientMessage { Leave = new Leave() });
        }

        /// <summary>Leave has been called: the session is about to close.</summary>
        public bool IsLeaving => leaveBy < double.PositiveInfinity;

        // ---------------------------------------------------------------- the hall

        readonly Dictionary<string, WorldPlayer> everybody = new Dictionary<string, WorldPlayer>(), players = new Dictionary<string, WorldPlayer>();
        readonly Dictionary<uint, WorldPlayer> byNumber = new Dictionary<uint, WorldPlayer>();
        readonly HashSet<string> blocked = new HashSet<string>();
        readonly List<Cabinet> cabinets = new List<Cabinet>();
        readonly Dictionary<uint, double> cabinetAt = new Dictionary<uint, double>();
        double offerBy, inviteBy;
        CabinetTurn turn;
        /// <summary>The seat was given and the hall does not show it yet; how long that may take.</summary>
        double seatShownBy = double.NegativeInfinity;
        const double SeatShownSeconds = 30;
        string ticket = "";

        /// <summary>What the player asked for that the hall does not show yet: said again after a lost connection.</summary>
        ClientMessage answer;
        bool stands, dequeues, blocksChanged;
        Task<IEnumerable<string>> readingBlocked;

        (HallPose Pose, Gait Gait)? walked, told;
        double toldAt = double.NegativeInfinity;

        // ---------------------------------------------------------------- the connection

        enum Step { FindingServer, SigningIn, Entering, Online, Waiting, Over }

        readonly WorldServices services;
        readonly string hallId;
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        Step step = Step.FindingServer;
        Task<WorldPlace> finding;
        Task<string> signingIn;
        WorldPlace place;
        IWorldLine line;
        LiveConnection<ClientMessage, ServerMessage> connection;
        bool renewed, enteredAgain;
        double enterBy, retryAt, leaveBy = double.PositiveInfinity;
        /// <summary>When the connection was found lost, NaN while it is not, and the tries since.</summary>
        double lostAt = double.NaN;
        int tries;
        string resumeToken = "";

        /// <summary>The server's clock, by this connection's pings, and by the last one's until these are enough.</summary>
        RemoteClock clock = NewClock(), nextClock;
        /// <summary>What is added to Now for the server's clock, and how late the others are shown; both follow what is measured evenly.</summary>
        double offsetMs, lateMs = ShownLateMs, updatedAt = double.NaN;
        /// <summary>offsetMs has been measured on this server.</summary>
        bool timed;

        static RemoteClock NewClock() => new RemoteClock(kept: 12);

        /// <summary>A session of its own, which its owner has to Update; the game's is opened by Enter.</summary>
        public WorldSession(WorldServices services, string hallId = "")
        {
            this.services = services;
            this.hallId = hallId ?? "";
            Watch = new WorldWatch(this, services);
            finding = Begin(() => services.Find(cancel.Token));
        }

        internal static Task<T> Begin<T>(Func<Task<T>> start)
        {
            try { return start(); }
            catch (Exception error) { return Task.FromException<T>(error); }
        }

        /// <summary>Sends to the server; without a connection nothing goes.</summary>
        void Send(ClientMessage message)
        {
            if (step == Step.Online && !IsLeaving) connection.Send(message);
        }

        /// <summary>Everything that has happened since the last frame, and what is due. WorldLoop calls it every frame.</summary>
        public void Update()
        {
            if (step == Step.Over) return;
            Advance();
            if (step == Step.Over) return;
            KeepTime();
            Watch.Update(step == Step.Online ? line : null);
        }

        void Advance()
        {
            if (step == Step.FindingServer && finding.IsCompleted) ServerFound();
            // An attempt under way when the time is up may still be answered.
            if (step == Step.Waiting && Now - lostAt > ReconnectSeconds) { Close("CONNECTION_LOST"); return; }
            if (step == Step.Waiting && Now >= retryAt) SignIn(false);
            if (step == Step.SigningIn && signingIn.IsCompleted) SignedIn();
            if (step != Step.Entering && step != Step.Online) return;

            var reading = connection;
            while (reading == connection && reading.TryTake(out var message, out double at)) Take(message, at);
            if (reading != connection || step == Step.Over) return;
            if (Now >= leaveBy) Close("LEFT");
            else if (reading.HasEnded) Lost(reading.Failure);
            else if (step == Step.Entering && Now >= enterBy) Lost(new WorldException("TIMEOUT"));
            else if (step == Step.Online) Attend();
        }

        void ServerFound()
        {
            if (finding.Status != TaskStatus.RanToCompletion) { Close(WorldException.CodeOf(finding.Exception?.GetBaseException())); return; }
            place = finding.Result;
            line = services.Open(place.Url);
            SignIn(false);
        }

        void SignIn(bool renew)
        {
            renewed = renew;
            step = Step.SigningIn;
            signingIn = Begin(() => services.GameSession(renew, cancel.Token));
        }

        void SignedIn()
        {
            string session = signingIn.Status == TaskStatus.RanToCompletion ? signingIn.Result : null;
            if (string.IsNullOrEmpty(session)) { Lost(signingIn.Exception?.GetBaseException() ?? new WorldException("SIGN_IN_REQUIRED")); return; }
            var enter = new Enter { Protocol = place.Protocol, Rules = RemoteSession.Rules, LobbyId = hallId, ResumeToken = resumeToken };
            step = Step.Entering;
            enterBy = Now + (resumeToken.Length > 0 ? ResumeSeconds : EnterSeconds);
            nextClock = NewClock();
            var way = line;
            connection = new LiveConnection<ClientMessage, ServerMessage>(HallMessages.Shared, token => way.Connect(session, token),
                new ClientMessage { Enter = enter }, nextClock, services.Now);
        }

        /// <summary>
        /// The connection, or an attempt at one, failed. The first entering is tried once more by itself; a hall
        /// that was entered is gone back to for ReconnectSeconds. A refused session is traded for a new one
        /// once (it may have been revoked).
        /// </summary>
        /// <param name="restarts">The server said that it restarts.</param>
        void Lost(Exception failure, bool restarts = false)
        {
            string code = WorldException.CodeOf(failure);
            var lost = connection?.Stream;
            Drop();
            if (IsLeaving) { Close("LEFT"); return; }
            if (code == "AUTH_REQUIRED" && !renewed) { SignIn(true); return; }
            line.Renew(lost);
            bool refused = code == "AUTH_REQUIRED" || code == "SIGN_IN_REQUIRED" || code == "BANNED" || code == "NOT_AVAILABLE";
            if (resumeToken.Length == 0 && !enteredAgain && (code == "CONNECTION_LOST" || code == "TIMEOUT"))
            {
                Log.Warn("World", "The entering was not answered (" + code + "), trying it again");
                enteredAgain = true;
                SignIn(false);
                return;
            }
            if (resumeToken.Length == 0 || refused) { Close(code); return; }
            Log.Warn("World", "Connection lost: " + (failure?.Message ?? "the server ended the stream"));
            if (double.IsNaN(lostAt)) { lostAt = Now; tries = 0; }
            retryAt = Now + (restarts ? RestartSeconds : RetrySeconds[Math.Min(tries, RetrySeconds.Length - 1)]);
            tries++;
            step = Step.Waiting;
            if (Status == WorldStatus.Reconnecting) return;
            Status = WorldStatus.Reconnecting;
            Changed?.Invoke();
        }

        void Drop()
        {
            connection?.Dispose();
            connection = null;
        }

        void Close(string code)
        {
            End(code);
            Log.Info("World", "Session closed: " + code);
            Changed?.Invoke();
            Closed?.Invoke(code);
        }

        void End(string code)
        {
            step = Step.Over;
            cancel.Cancel();
            Drop();
            Watch.Stop();
            // A play at a cabinet has its own stream, which keeps the connection until it is over.
            line?.Dispose();
            Offer = null;
            Invite = null;
            Status = WorldStatus.Closed;
            ClosedCode = code;
        }

        /// <summary>Closes the connection without a word to anyone.</summary>
        public void Dispose()
        {
            if (step != Step.Over) End("LEFT");
        }

        /// <summary>Takes up what the clocks say.</summary>
        void KeepTime()
        {
            if (nextClock != null && nextClock.IsReady) (clock, nextClock) = (nextClock, null);
            double now = Now, passed = double.IsNaN(updatedAt) ? 0 : Math.Max(0, now - updatedAt);
            updatedAt = now;
            var measured = clock.IsMeasured ? clock : nextClock;
            if (measured == null || !measured.IsMeasured) return;
            double before = offsetMs;
            offsetMs = Follow(offsetMs, measured.OffsetMs, timed ? passed : double.PositiveInfinity);
            lateMs = Follow(lateMs, ShownLateMs + Math.Min(measured.RoundTripMs / 2, SnapMs), passed);
            timed = true;
            // Another time altogether: where everybody stands is as of now.
            if (Math.Abs(offsetMs - before) > SnapMs)
                foreach (var player in everybody.Values) player.Track.Jump(ServerMs(now), player.Track.Last, Gait.Standing);
        }

        static double Follow(double value, double target, double seconds)
        {
            double most = Math.Abs(target - value) > SnapMs ? double.PositiveInfinity : SlewMs * seconds;
            return value + Math.Max(-most, Math.Min(most, target - value));
        }

        // ---------------------------------------------------------------- what is due

        void Attend()
        {
            if (readingBlocked != null && readingBlocked.IsCompleted) BlockedRead();
            // What was asked and not answered in time was no; the server says so too, unless it cannot.
            if (Offer != null && Now > offerBy + 1 || Invite != null && Now > inviteBy + 1)
            {
                if (Now > offerBy + 1) Offer = null;
                if (Now > inviteBy + 1) Invite = null;
                Changed?.Invoke();
            }
            if (turn != null && Now > seatShownBy && Me?.CabinetId == 0) SeatLost();
            if (walked is not { } here || IsLeaving) return;
            double interval = (Limits.PositionIntervalMs > 0 ? Limits.PositionIntervalMs : 100) / 1000.0;
            if (told is { } before && before.Gait == here.Gait && before.Pose.DistanceTo(here.Pose) < 0.001f
                && Mathf.Abs(Mathf.DeltaAngle(before.Pose.Yaw, here.Pose.Yaw)) < 0.1f || Now - toldAt < interval) return;
            told = here;
            toldAt = Now;
            Me?.Track.Jump(ServerMs(Now), here.Pose, here.Gait);
            Send(new ClientMessage { Move = new Move { X = here.Pose.X, Z = here.Pose.Z, Yaw = here.Pose.Yaw, Gait = here.Gait } });
        }

        void BlockedRead()
        {
            var read = readingBlocked;
            readingBlocked = null;
            if (read.Status != TaskStatus.RanToCompletion)
            {
                // The server keeps the two apart all the same; only seeing them is this game's.
                Log.Warn("World", "Whom the player has blocked is not known: " + read.Exception?.GetBaseException().Message);
                return;
            }
            foreach (string userId in read.Result)
                if (blocked.Add(userId) && everybody.TryGetValue(userId, out var player)) Show(player);
            Changed?.Invoke();
        }

        /// <summary>Puts somebody into Players or takes them out, as they are blocked.</summary>
        void Show(WorldPlayer player)
        {
            if (blocked.Contains(player.UserId)) { if (players.Remove(player.UserId)) PlayerLeft?.Invoke(player); }
            else if (!players.ContainsKey(player.UserId)) { players.Add(player.UserId, player); PlayerEntered?.Invoke(player); }
        }

        // ---------------------------------------------------------------- what the server says

        void Take(ServerMessage message, double at)
        {
            if (step == Step.Entering && message.KindCase != ServerMessage.KindOneofCase.Welcome && message.KindCase != ServerMessage.KindOneofCase.Closed) return;
            switch (message.KindCase)
            {
                case ServerMessage.KindOneofCase.Welcome: TakeWelcome(message.Welcome, at); break;
                case ServerMessage.KindOneofCase.Roster: TakeRoster(message.Roster, at); break;
                case ServerMessage.KindOneofCase.Positions:
                    double shown = ShownMs(Now);
                    foreach (var moved in message.Positions.Moved)
                    {
                        if (!byNumber.TryGetValue(moved.Player, out var player) || player.IsMe) continue;
                        var pose = new HallPose(moved.X, moved.Z, moved.Yaw);
                        if (timed) player.Track.Add(message.Positions.ServerMs, pose, moved.Gait, shown);
                        else player.Track.Jump(ServerMs(at), pose, moved.Gait);
                    }
                    break;
                case ServerMessage.KindOneofCase.Cabinet:
                    if (!TakeCabinet(message.Cabinet, at)) break;
                    Requeue();
                    Changed?.Invoke();
                    CabinetChanged?.Invoke(message.Cabinet);
                    break;
                case ServerMessage.KindOneofCase.SeatTicket: TakeTicket(message.SeatTicket); break;
                case ServerMessage.KindOneofCase.Offer:
                    // Asked again after a lost connection, and answered before it.
                    if (answer?.OfferAnswer.OfferId == message.Offer.Id) { Send(answer); break; }
                    answer = null;
                    Offer = message.Offer;
                    offerBy = at + Offer.AnswerMs / 1000.0;
                    Changed?.Invoke();
                    break;
                case ServerMessage.KindOneofCase.PartyInvite:
                    Invite = message.PartyInvite;
                    inviteBy = at + Invite.AnswerMs / 1000.0;
                    Changed?.Invoke();
                    break;
                case ServerMessage.KindOneofCase.OfferEnded:
                    if (Offer?.Id == message.OfferEnded.Id) Offer = null;
                    if (Invite?.Id == message.OfferEnded.Id) Invite = null;
                    if (answer?.OfferAnswer.OfferId == message.OfferEnded.Id) answer = null;
                    Changed?.Invoke();
                    break;
                case ServerMessage.KindOneofCase.Emote:
                    if (!blocked.Contains(message.Emote.UserId)) EmoteShown?.Invoke(message.Emote.UserId, (int)message.Emote.Id);
                    break;
                case ServerMessage.KindOneofCase.Placed: Place(new HallPose(message.Placed.X, message.Placed.Z, message.Placed.Yaw)); break;
                case ServerMessage.KindOneofCase.Notice: TakeNotice(message.Notice); break;
                case ServerMessage.KindOneofCase.Closed:
                    string code = message.Closed.Code;
                    Log.Info("World", "Closed " + code + ": " + message.Closed.Message);
                    // It is back in a moment, as any server whose connection was lost.
                    if (code == "DRAINING" && resumeToken.Length > 0 && !IsLeaving) Lost(new WorldException(code), restarts: true);
                    else Close(IsLeaving ? "LEFT" : code);
                    break;
            }
        }

        void TakeWelcome(Welcome welcome, double at)
        {
            bool first = Lobby == null, anew = !first && !welcome.Resumed, waited = QueuedAt != 0 && !dequeues && answer == null;
            step = Step.Online;
            renewed = false;
            lostAt = double.NaN;
            resumeToken = welcome.ResumeToken;
            MyUserId = welcome.UserId;
            Lobby = welcome.Lobby;
            Limits = welcome.Limits;
            Status = WorldStatus.Connected;
            // Another server's clock is another one, and it is not draining.
            if (!welcome.Resumed) { (clock, nextClock) = (nextClock ?? clock, null); timed = IsDraining = false; }

            var there = new HashSet<string>(welcome.Players.Select(player => player.UserId));
            foreach (string userId in everybody.Keys.Where(userId => !there.Contains(userId)).ToList()) Remove(userId);
            foreach (var player in welcome.Players) Take(player, at, anew: true);
            cabinets.Clear();
            cabinetAt.Clear();
            foreach (var cabinet in welcome.Cabinets) TakeCabinet(cabinet, at);
            Requeue();
            // What still waits for an answer the server asks again.
            Offer = null;
            Invite = null;
            told = null;
            if (welcome.Resumed)
            {
                Log.Info("World", "Back in the hall");
                if (stands && turn != null) Send(new ClientMessage { Stand = new Stand() });
                if (dequeues && QueuedAt != 0) Send(new ClientMessage { Dequeue = new Dequeue() });
                if (blocksChanged) Send(new ClientMessage { BlocksChanged = new BlocksChanged() });
            }
            else
            {
                Log.Info("World", "In hall " + Lobby.Id + " with " + (everybody.Count - 1) + " others");
                (answer, stands, dequeues, turn, walked, ticket) = (null, false, false, null, null, "");
                Watch.Forget();
            }
            FindSeat();
            if (first) readingBlocked = Begin(() => services.Blocked(cancel.Token));
            Changed?.Invoke();
            // Their turn came and passed while the line was down, so the server's word of it did not get here.
            if (welcome.Resumed && waited && QueuedAt == 0 && Me?.CabinetId == 0) Noticed?.Invoke(new WorldNotice(TurnMissed, ""));
            if (!anew) return;
            if (Me != null) Placed?.Invoke(Me.Track.Last);
            Noticed?.Invoke(new WorldNotice(EnteredAnew, ""));
        }

        void TakeRoster(Roster roster, double at)
        {
            foreach (var player in roster.Changed) Take(player, at, anew: false);
            foreach (string userId in roster.Left) if (userId != MyUserId) Remove(userId);
            FindSeat();
            Changed?.Invoke();
        }

        void Take(Player player, double at, bool anew)
        {
            if (!everybody.TryGetValue(player.UserId, out var known))
            {
                everybody.Add(player.UserId, known = new WorldPlayer(this, player.UserId));
                anew = true;
            }
            FreeNumber(known);
            known.Take(player, ServerMs(at), ShownMs(Now), anew);
            byNumber[known.Number] = known;
            Show(known);
        }

        /// <summary>A server that restarted gives numbers anew: theirs may be somebody else's already.</summary>
        void FreeNumber(WorldPlayer player)
        {
            if (byNumber.TryGetValue(player.Number, out var holder) && holder == player) byNumber.Remove(player.Number);
        }

        void Remove(string userId)
        {
            if (!everybody.Remove(userId, out var player)) return;
            FreeNumber(player);
            if (players.Remove(userId)) PlayerLeft?.Invoke(player);
        }

        /// <returns>Whether it is news.</returns>
        bool TakeCabinet(Cabinet cabinet, double at)
        {
            int index = cabinets.FindIndex(known => known.Id >= cabinet.Id);
            if (index < 0) cabinets.Add(cabinet);
            else if (cabinets[index].Id != cabinet.Id) cabinets.Insert(index, cabinet);
            else if (cabinets[index].Rev >= cabinet.Rev) return false;
            else cabinets[index] = cabinet;
            cabinetAt[cabinet.Id] = at;
            return true;
        }

        void Requeue()
        {
            (QueuedAt, Ahead) = (0, 0);
            foreach (var cabinet in cabinets)
                for (int i = 0; i < cabinet.Queue.Count; i++)
                    if (cabinet.Queue[i].UserIds.Contains(MyUserId)) (QueuedAt, Ahead) = ((int)cabinet.Id, i);
            if (QueuedAt == 0) dequeues = false;
        }

        void TakeTicket(SeatTicket given)
        {
            // Given again after a lost connection, or to somebody who has stood up in the meantime and is about to say so.
            if (given.Ticket == ticket || stands) return;
            ticket = given.Ticket;
            answer = null;
            seatShownBy = Now + SeatShownSeconds;
            if (turn?.CabinetId != given.CabinetId) turn = new CabinetTurn(this, given.CabinetId);
            Changed?.Invoke();
            SeatGiven?.Invoke(given);
        }

        /// <summary>The seat the hall shows the player at; one just given may not be shown yet.</summary>
        void FindSeat()
        {
            uint at = Me?.CabinetId ?? 0;
            if (at != 0)
            {
                seatShownBy = double.NegativeInfinity;
                walked = null;
                if (turn?.CabinetId != at) turn = new CabinetTurn(this, at);
            }
            else if (Now > seatShownBy) SeatLost();
        }

        void SeatLost()
        {
            turn = null;
            stands = false;
            seatShownBy = double.NegativeInfinity;
        }

        void Place(HallPose pose)
        {
            walked = null;
            told = (pose, Gait.Standing);
            Me?.Track.Jump(ServerMs(Now), pose, Gait.Standing);
            Placed?.Invoke(pose);
        }

        void TakeNotice(Notice notice)
        {
            Log.Info("World", "Notice " + notice.Code + ": " + notice.Message);
            switch (notice.Code)
            {
                case "DRAINING": IsDraining = true; break;
                case "DRAIN_ENDED": IsDraining = false; break;
                case "SEAT_LOST": if (Me?.CabinetId == 0) SeatLost(); else seatShownBy = double.NegativeInfinity; break;
            }
            Changed?.Invoke();
            Noticed?.Invoke(new WorldNotice(notice.Code, notice.Message));
        }
    }
}

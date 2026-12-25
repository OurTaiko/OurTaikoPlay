using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using OurTaiko.Remote.Proto;
using UnityEngine;

namespace OurTaiko.Remote
{
    /// <summary>Where the session's connection stands.</summary>
    public enum RemoteStatus
    {
        /// <summary>Looking for the server, signing in or joining; there is no Room yet.</summary>
        Connecting,
        Connected,
        /// <summary>The connection was lost and is being made again; the room is as it was last seen, and what the player does is sent once it is back.</summary>
        Reconnecting,
        /// <summary>Over for good: ClosedCode says why. Room, Match and its link keep what was last known.</summary>
        Closed,
    }

    /// <summary>Something the room tells the player while it goes on (duo.proto's Notice).</summary>
    public readonly struct RemoteNotice
    {
        public readonly string Code;
        /// <summary>The seat (0 is 1P, 1 is 2P) whose doing it was; null when it was nobody's in particular.</summary>
        public readonly int? Seat;
        public RemoteNotice(string code, int? seat) { Code = code; Seat = seat; }
    }

    /// <summary>
    /// The player's place in a room of remote two-player play, or at a cabinet of the hall (SeatAt), from the join to
    /// its end: one session is one room. It outlives scenes (Current, run by RemoteLoop), and everything about it, its
    /// events too, is on the main thread; only the stream itself is worked elsewhere (LiveConnection).
    /// <para>
    /// A screen opens one (QuickMatch, CreatePrivate, JoinRoom), draws what Status, Phase and Room say
    /// whenever Changed is raised, and calls the commands. When LoadBegan is raised it starts the play with
    /// PlayRequest.Remote = the match. From there the play talks to Match.Link (RemoteLink).
    /// </para>
    /// <para>
    /// A lost connection is made again for as long as the server keeps the place (Welcome.reconnect_ms,
    /// 15 s): nothing the player did meanwhile is lost, because what the server lacks is seen in the first
    /// snapshot afterwards and sent then. Messages of an earlier round or match change nothing. A seat's
    /// ticket keeps the place in the same way until it is too old: the join is made again until then.
    /// </para>
    /// </summary>
    public sealed class RemoteSession : IDisposable
    {
        /// <summary>The newest version of the protocol this game speaks (duo.proto).</summary>
        public const int Protocol = 1;
        /// <summary>
        /// The version of what both games must do alike: reading a chart, its options, judging and scoring.
        /// Any change to those that could make two versions disagree about a play raises it.
        /// </summary>
        public const int Rules = 1;

        const double JoinSeconds = 20, ResumeSeconds = 5, LeaveSeconds = 2;
        /// <summary>The first try is made at once, the ones after it this far apart.</summary>
        const double RetrySeconds = 0.5;
        /// <summary>How long the hall's ticket for a seat is good (world.proto's SeatTicket).</summary>
        const double TicketSeconds = 30;

        // ---------------------------------------------------------------- the game's one session

        /// <summary>The session last opened, also after it closed; null before the first and after Forget.</summary>
        public static RemoteSession Current { get; private set; }
        /// <summary>What the sessions the game opens use; tests replace it.</summary>
        public static RemoteServices Services { get; set; } = new RemoteServices();
        /// <summary>Whether the leading player is signed in to the site: it takes an account.</summary>
        public static bool IsSignedIn => SiteRooms.IsSignedIn;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Current?.Dispose();
            Current = null;
            Services = new RemoteServices();
        }

        /// <summary>找人一起玩: a waiting player of the same rules, or waits for one.</summary>
        public static RemoteSession QuickMatch() => Open(new Join { QuickMatch = new QuickMatch() });
        /// <summary>开房: a new private room; its number is Room.Code once Connected.</summary>
        public static RemoteSession CreatePrivate() => Open(new Join { CreatePrivate = new CreatePrivate() });
        /// <summary>输入号码: the private room of a 5-digit number.</summary>
        public static RemoteSession JoinRoom(string code) => Open(new Join { RoomCode = code });

        /// <summary>
        /// A seat at a drum cabinet of the hall, by the ticket the hall gave for it (world.proto's SeatTicket). It is a
        /// room in which one can also play alone: Partner is null then, and Match has no seat for one.
        /// <para>
        /// The hall gives another ticket when the way to the seat was cut off, and the one before is good no more: a
        /// session still on its way to a seat is dropped for the new one, without its Closed being raised. Whoever has
        /// come to their seat stays there, and it is that session that is returned.
        /// </para>
        /// </summary>
        /// <param name="services">Those of the hall's connection, whose OpenStream opens a World.Seat stream.</param>
        public static RemoteSession SeatAt(RemoteServices services, string ticket)
        {
            if (Current is { IsSeat: true, Status: not RemoteStatus.Closed } before)
            {
                if (before.Room != null) return before;
                before.Dispose();
            }
            return Open(new Join { SeatTicket = ticket }, services);
        }

        static RemoteSession Open(Join join, RemoteServices services = null)
        {
            if (Current != null && Current.Status != RemoteStatus.Closed) throw new InvalidOperationException("A remote session is open.");
            RemoteLoop.Ensure();
            return Current = new RemoteSession(services ?? Services, join);
        }

        /// <summary>Drops a closed session, once nothing shows it any more.</summary>
        public static void Forget()
        {
            if (Current?.Status == RemoteStatus.Closed) Current = null;
        }

        // ---------------------------------------------------------------- what the screens show

        public RemoteStatus Status { get; private set; } = RemoteStatus.Connecting;
        /// <summary>
        /// Why the session ended; null while it has not. The server's: LEFT (the player's own leaving),
        /// PARTNER_LEFT, ROOM_NOT_FOUND, ROOM_FULL, SAME_ACCOUNT, RULES_MISMATCH, UPDATE_REQUIRED,
        /// RESUME_REFUSED, REPLACED, IDLE, DRAINING, PROTOCOL_ERROR. The game's own: NOT_AVAILABLE (the site
        /// has no such service), UPDATE_REQUIRED (it only takes newer games), SIGN_IN_REQUIRED (no account),
        /// AUTH_REQUIRED (the sign-in is no longer good), AUTH_UNAVAILABLE (it cannot be checked now), BANNED,
        /// SERVER_UNREACHABLE (the site did not answer), TIMEOUT (the server did not), SERVER_FULL,
        /// CONNECTION_LOST, TOO_MANY_MESSAGES.
        /// </summary>
        public string ClosedCode { get; private set; }

        /// <summary>
        /// The session of a ticket (SeatAt) closed, for whatever reason, without the seat having been come to. The hall
        /// may still have the player down for it, and has to be told that they are not (WorldSession.Stand).
        /// </summary>
        public bool NeverSat => Status == RemoteStatus.Closed && IsSeat && Room == null;
        bool IsSeat => first.TargetCase == Join.TargetOneofCase.SeatTicket;

        /// <summary>The room as the server last described it; null until Connected.</summary>
        public Room Room { get; private set; }
        public Phase Phase => Room?.Phase ?? Phase.Unspecified;
        /// <summary>
        /// The own seat, 0 (1P) or 1 (2P), as the last welcome gave it: a player alone in a room who comes back
        /// after a lost connection can find themselves at the other one. With a partner it stays.
        /// </summary>
        public int LocalSeat { get; private set; }
        public string MyUserId { get; private set; } = "";
        public Member Me => MemberAt(LocalSeat);
        /// <summary>The other player; null while waiting for one and, at a cabinet, for a player alone.</summary>
        public Member Partner => MemberAt(1 - LocalSeat);
        /// <summary>The player sitting at a seat (0 is 1P); null when nobody does.</summary>
        public Member MemberAt(int seat) => Room?.Members.FirstOrDefault(member => SeatIndex(member.Seat) == seat);
        /// <summary>The two have been in the room together (PartnerEntered), also once one of them is gone.</summary>
        public bool HasMet => entered;
        /// <summary>Whether choosing the next song is this player's.</summary>
        public bool IsChooser => Room != null && SeatIndex(Room.Chooser) == LocalSeat;
        /// <summary>A pick has been sent and the room has not answered it: neither with the song nor with a notice.</summary>
        public bool IsPicking => Phase == Phase.Select && pick != null;

        /// <summary>
        /// The song being loaded, played or just finished: from LOADING until the next song's choosing, made anew
        /// each time. The players' names are the room's nicknames; the screens may put a whole nameplate there.
        /// </summary>
        public RemoteMatch Match { get; private set; }
        /// <summary>Match.Link as what it is.</summary>
        public RemoteLink Link { get; private set; }

        /// <summary>Milliseconds left in the phase; -1 when it has no deadline.</summary>
        public long RemainingMs => Room == null || Room.DeadlineMs <= 0 ? -1
            : (long)Math.Max(0, Room.DeadlineMs - Room.ServerTimeMs - (Now - roomAt) * 1000);

        /// <summary>Whether a song can be played remotely: its source takes a remote play's scores.</summary>
        public static bool Takes(OnlineChart chart)
            => chart != null && OnlineManager.Instance != null && OnlineManager.Instance.Client?.Endpoint(chart.Server) is OnlineEndpoint endpoint
               && endpoint.Config.SourceId.Length > 0 && endpoint.TakesRemoteScoreMatches;

        /// <summary>The room's song as one of the game's (a RemoteException when this game cannot have it); null when it has none.</summary>
        public SongDefinition Song()
            => Room?.Song == null ? null : SiteRooms.SongOf(Room.Song.Source, Room.Song.ChartId, Room.Song.ChartJson.ToStringUtf8(), RemoteException.Of);

        // ---------------------------------------------------------------- events

        /// <summary>Status or Room is not what it was; raised before the ones below.</summary>
        public event Action Changed;
        /// <summary>The partner has come; once a session.</summary>
        public event Action PartnerEntered;
        /// <summary>The partner is out of the room, which goes on without them: a cabinet's. Any other room closes (PARTNER_LEFT).</summary>
        public event Action PartnerLeft;
        /// <summary>Everybody is ready and the round loads: play this match. Once a round.</summary>
        public event Action<RemoteMatch> LoadBegan;
        /// <summary>Codes: NOT_CHOOSER, SONG_UNAVAILABLE, LOAD_FAILED, AUDIO_MISMATCH, CHART_MISMATCH, LOAD_TIMEOUT, START_VOIDED, DRAINING.</summary>
        public event Action<RemoteNotice> Noticed;
        /// <summary>The session ended, with ClosedCode; also when it never got into a room.</summary>
        public event Action<string> Closed;

        // ---------------------------------------------------------------- commands

        /// <summary>The chooser's song, by the source and id its server's catalog has it under. Ignored when it is not theirs to choose.</summary>
        public void PickSong(OnlineChart chart) => PickSong(SiteRooms.SourceOf(chart.Server), chart.Id);
        public void PickSong(string source, string chartId)
        {
            if (Phase != Phase.Select || !IsChooser) return;
            Send(pick = new ClientMessage { PickSong = new PickSong { Round = Room.Round, Source = source ?? "", ChartId = chartId ?? "" } });
            Changed?.Invoke();
        }

        /// <summary>The chooser takes the song back: the room returns to SELECT.</summary>
        public void UnpickSong()
        {
            if (Phase != Phase.Setup || !IsChooser) return;
            Send(unpick = new ClientMessage { UnpickSong = new UnpickSong { Round = Room.Round } });
        }

        /// <summary>
        /// How this player will play the room's song, and whether they are ready; sent whenever either
        /// changes, ready taken back included. The room shows it to both.
        /// </summary>
        public void SetSetup(Setup setup, bool ready)
        {
            if (Phase != Phase.Setup) return;
            Send(this.setup = new ClientMessage { SetSetup = new SetSetup { Round = Room.Round, Setup = setup.Clone(), Ready = ready } });
        }

        /// <summary>
        /// The block this player's seat reads on a course (a Difficulty's number) of the song, as it is played: by two,
        /// or alone (SeatBlocks). null when the song has none for the seat.
        /// </summary>
        public OnlineDifficulty BlockOf(OnlineChart chart, int course) => chart.Block(course, SeatBlocks.Seats[LocalSeat], together: Partner != null);

        /// <summary>The setup of this player's seat on a course: its block and the options. null when it has none (BlockOf).</summary>
        public Setup SetupFor(OnlineChart chart, int course, PlayOptions options)
        {
            var block = BlockOf(chart, course);
            return block == null ? null : new Setup
            {
                Course = block.Course, Side = block.Side, DifficultyId = block.Id, ChartHash = block.ChartHash, Level = block.Level,
                Speed = options.speed, Inverse = options.inverse, Display = options.display, Random = (int)options.random,
            };
        }

        /// <summary>再来一首: ready for the next song, or not after all. Both ready begins the next SELECT.</summary>
        public void Again(bool ready)
        {
            if (Phase != Phase.Result) return;
            Send(again = new ClientMessage { Again = new Again { Round = Room.Round, Ready = ready } });
        }

        /// <summary>
        /// Leaves the room, or stops looking for one. The server has the last word on what came first, so the
        /// session closes (LEFT) with its answer, or after a moment without one. The own play goes on by itself.
        /// </summary>
        public void Leave()
        {
            if (Status == RemoteStatus.Closed || IsLeaving) return;
            if (connection == null) { Close("LEFT"); return; }
            leaveBy = Now + LeaveSeconds;
            connection.Send(new ClientMessage { Leave = new Leave() });
        }

        /// <summary>Leave has been called: the session is about to close, and begins nothing more.</summary>
        public bool IsLeaving => leaveBy < double.PositiveInfinity;

        // ---------------------------------------------------------------- the connection

        enum Step { FindingServer, SigningIn, Joining, Online, Waiting, Over }

        readonly RemoteServices services;
        readonly Join first;
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        Step step = Step.FindingServer;
        Task<(string Url, int Protocol)> finding;
        Task<string> signingIn;
        LiveConnection<ClientMessage, ServerMessage> connection;
        (string Url, int Protocol) server;
        bool renewed;
        /// <summary>Until when a seat's ticket is worth another try; no other join has such a time.</summary>
        readonly double ticketBy;
        /// <summary>The first join has been made a second time.</summary>
        bool joinedAgain;
        /// <summary>The join has to be answered by then; the next try is made then; the leaving is over by then.</summary>
        double joinBy, retryAt, leaveBy = double.PositiveInfinity;
        /// <summary>When the connection was found lost; NaN while it is not.</summary>
        double lostAt = double.NaN;
        string resumeToken = "";
        double reconnectSeconds = 15;
        uint acknowledged;
        double roomAt;
        bool entered;
        double[] measured;

        /// <summary>What the player last asked for in this round, until the room shows it: sent again after a lost connection.</summary>
        ClientMessage pick, unpick, setup, again;

        internal RemoteClock Clock { get; } = new RemoteClock();
        internal double Now => services.Now();
        /// <summary>In the room, with everything the server lacked of before sent.</summary>
        internal bool IsOnline => step == Step.Online;

        /// <summary>A session of its own, which its owner has to Update; the game's are opened by the statics.</summary>
        public RemoteSession(RemoteServices services, Join join)
        {
            this.services = services;
            first = join;
            ticketBy = IsSeat ? Now + TicketSeconds : double.PositiveInfinity;
            finding = Begin(() => services.FindServer(cancel.Token));
        }

        static Task<T> Begin<T>(Func<Task<T>> start)
        {
            try { return start(); }
            catch (Exception error) { return Task.FromException<T>(error); }
        }

        /// <summary>Sends to the server; without a connection nothing goes, and Resume says it again.</summary>
        internal void Send(ClientMessage message)
        {
            if (step == Step.Online && !IsLeaving) connection.Send(message);
        }

        /// <summary>Everything that has happened since the last frame, and what is due. RemoteLoop calls it every frame.</summary>
        public void Update()
        {
            if (step == Step.Over) return;
            if (step == Step.FindingServer && finding.IsCompleted) ServerFound();
            // A join under way when the time is up may still be answered.
            if ((step == Step.Waiting || step == Step.SigningIn) && Now > GivesUpAt) { Close("CONNECTION_LOST"); return; }
            if (step == Step.Waiting && Now >= retryAt) SignIn(false);
            if (step == Step.SigningIn && signingIn.IsCompleted) SignedIn();
            if (step != Step.Joining && step != Step.Online) return;

            var reading = connection;
            while (reading == connection && reading.TryTake(out var message, out double at)) Take(message, at);
            if (reading != connection || step == Step.Over) return;
            if (Now >= leaveBy) Close("LEFT");
            else if (reading.HasEnded) Lost(reading.Failure);
            else if (step == Step.Joining && Now >= joinBy) Lost(new RemoteException("TIMEOUT"));
            else Link?.Flush();
        }

        /// <summary>The server keeps the place until then: after a loss the one joined, before that the one a ticket is for.</summary>
        double GivesUpAt => resumeToken.Length > 0 ? lostAt + reconnectSeconds : ticketBy;

        void ServerFound()
        {
            if (finding.Status == TaskStatus.RanToCompletion) { server = finding.Result; SignIn(false); }
            else Close(CodeOf(finding.Exception?.GetBaseException()));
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
            if (string.IsNullOrEmpty(session)) { Lost(signingIn.Exception?.GetBaseException() ?? new RemoteException("SIGN_IN_REQUIRED")); return; }
            var join = first.Clone();
            bool resumes = resumeToken.Length > 0;
            if (resumes)
            {
                join.Resume = new Resume { Token = resumeToken };
                Link?.Describe(join.Resume);
            }
            join.Protocol = server.Protocol;
            join.Rules = Rules;
            step = Step.Joining;
            joinBy = Now + (resumes || IsSeat ? ResumeSeconds : JoinSeconds);
            string url = server.Url;
            connection = new LiveConnection<ClientMessage, ServerMessage>(RemoteMessages.Shared, token => services.OpenStream(url, session, token), new ClientMessage { Join = join }, Clock, services.Now);
        }

        /// <summary>
        /// The connection, or an attempt at one, failed. A first join is tried once more by itself, for the server
        /// may have seated the player whose welcome was lost and gives them that seat again; not a new private
        /// room's, which would be a second one while nobody knows the first one's number. After that it is the
        /// player's to try again. A room already joined is gone back to while the server keeps the place, and a
        /// seat tried for while its ticket is good, which has the same welcome for whoever it has seated already.
        /// A refused session is traded for a new one once (it may have been revoked).
        /// </summary>
        void Lost(Exception failure)
        {
            string code = CodeOf(failure);
            bool joined = resumeToken.Length > 0, joining = step == Step.Joining;
            Drop();
            if (IsLeaving) { Close("LEFT"); return; }
            if (code == "AUTH_REQUIRED" && !renewed) { SignIn(true); return; }
            bool refused = code == "AUTH_REQUIRED" || code == "SIGN_IN_REQUIRED" || code == "BANNED" || code == "NOT_AVAILABLE";
            if (joining && !joined && !IsSeat && !joinedAgain && first.TargetCase != Join.TargetOneofCase.CreatePrivate && (code == "CONNECTION_LOST" || code == "TIMEOUT"))
            {
                Log.Warn("Remote", "The join was not answered (" + code + "), trying it again");
                joinedAgain = true;
                SignIn(false);
                return;
            }
            if (!joined && !IsSeat || refused) { Close(code); return; }
            Log.Warn("Remote", "Connection lost: " + (failure?.Message ?? "the server ended the stream"));
            bool again = joined ? !double.IsNaN(lostAt) : joinedAgain;
            retryAt = again ? Now + RetrySeconds : Now;
            step = Step.Waiting;
            // Nothing was there yet to be lost: it is still the first way in.
            if (!joined) { joinedAgain = true; return; }
            if (!again) lostAt = Now;
            if (Status == RemoteStatus.Reconnecting) return;
            Status = RemoteStatus.Reconnecting;
            Link?.Disconnected();
            Changed?.Invoke();
        }

        static string CodeOf(Exception failure) => failure is RemoteException known ? known.Code : "CONNECTION_LOST";

        void Drop()
        {
            connection?.Dispose();
            connection = null;
            Clock.Forget();
        }

        /// <param name="told">The server closed the room itself, and has shown it on this connection.</param>
        void Close(string code, bool told = false)
        {
            step = Step.Over;
            cancel.Cancel();
            Drop();
            Link?.End(partnerGone: code == "PARTNER_LEFT", told);
            Status = RemoteStatus.Closed;
            ClosedCode = code;
            Log.Info("Remote", "Session closed: " + code);
            Changed?.Invoke();
            Closed?.Invoke(code);
        }

        /// <summary>Closes the connection without a word to anyone.</summary>
        public void Dispose()
        {
            if (step == Step.Over) return;
            step = Step.Over;
            cancel.Cancel();
            Drop();
            Link?.End(partnerGone: false, told: false);
            Status = RemoteStatus.Closed;
            ClosedCode = "LEFT";
        }

        // ---------------------------------------------------------------- what the server says

        void Take(ServerMessage message, double at)
        {
            switch (message.KindCase)
            {
                case ServerMessage.KindOneofCase.Welcome:
                    var welcome = message.Welcome;
                    MyUserId = welcome.UserId;
                    LocalSeat = SeatIndex(welcome.Seat);
                    resumeToken = welcome.ResumeToken;
                    acknowledged = welcome.AckedBatch;
                    if (welcome.ReconnectMs > 0) reconnectSeconds = welcome.ReconnectMs / 1000.0;
                    break;
                case ServerMessage.KindOneofCase.Room: TakeRoom(message.Room, at); break;
                case ServerMessage.KindOneofCase.StartPlay: if (Link != null && message.StartPlay.Round == Link.Round) Link.Started(message.StartPlay, at); break;
                case ServerMessage.KindOneofCase.Inputs: Link?.Received(message.Inputs, at); break;
                case ServerMessage.KindOneofCase.InputAck: Link?.Acknowledged(message.InputAck.MatchId, message.InputAck.Batch); break;
                case ServerMessage.KindOneofCase.PartnerFinish: Link?.PartnerFinished(message.PartnerFinish); break;
                case ServerMessage.KindOneofCase.FinishAck: Link?.FinishAcknowledged(message.FinishAck.MatchId); break;
                case ServerMessage.KindOneofCase.Notice:
                    var notice = message.Notice;
                    Log.Info("Remote", "Notice " + notice.Code + ": " + notice.Message);
                    // The only answer a pick that was turned down gets.
                    if (notice.Code == "NOT_CHOOSER" || notice.Code == "SONG_UNAVAILABLE" || notice.Code == "DRAINING") pick = null;
                    Noticed?.Invoke(new RemoteNotice(notice.Code, notice.Seat == Seat.Unspecified ? (int?)null : SeatIndex(notice.Seat)));
                    break;
                case ServerMessage.KindOneofCase.Closed:
                    Log.Info("Remote", "Closed " + message.Closed.Code + ": " + message.Closed.Message);
                    Close(IsLeaving ? "LEFT" : message.Closed.Code, told: step == Step.Online);
                    break;
            }
        }

        void TakeRoom(Room room, double at)
        {
            if (Room != null && room.Round < Room.Round) return;
            var before = Room;
            bool had = Partner != null;
            Room = room;
            roomAt = at;
            if (before == null || room.Round != before.Round || room.Phase != before.Phase) ForgetAnswered();
            // The next song's choosing still has the last one's round.
            if (Link != null && (room.Round != Link.Round || room.Phase == Phase.Select))
            {
                measured = Link.Delay.Measured;
                Link.End(partnerGone: false, told: true);
                Link = null;
                Match = null;
            }
            if (step == Step.Joining)
            {
                // Before anything newer: batches have to reach the server in their order.
                step = Step.Online;
                renewed = false;
                lostAt = double.NaN;
                if (before != null) Resume();
            }
            bool loads = room.Phase == Phase.Loading && Link == null && !IsLeaving;
            if (loads)
            {
                Match = MatchOf(room, LocalSeat);
                Match.Link = Link = new RemoteLink(this, room.Round, Match, measured);
            }
            Link?.Follow(room, Partner, at);
            Status = RemoteStatus.Connected;
            Changed?.Invoke();
            if (!entered && !IsLeaving && room.Members.Count > 1) { entered = true; PartnerEntered?.Invoke(); }
            if (had && Partner == null && !IsLeaving) PartnerLeft?.Invoke();
            if (loads && Match != null) LoadBegan?.Invoke(Match);
        }

        /// <summary>The room moved on: what was asked for in the phase before is answered, or came too late.</summary>
        void ForgetAnswered() => pick = unpick = setup = again = null;

        /// <summary>Back in the room: what the player did that the room does not show was lost, and is sent again.</summary>
        void Resume()
        {
            Log.Info("Remote", "Back in the room, round " + Room.Round + ", " + Room.Phase);
            var me = Me;
            if (pick != null) Send(pick);
            if (unpick != null) Send(unpick);
            if (setup != null && me != null && (!setup.SetSetup.Setup.Equals(me.Setup) || setup.SetSetup.Ready != me.Ready)) Send(setup);
            if (again != null && me != null && again.Again.Ready != me.Again) Send(again);
            Link?.Resumed(Room, me, acknowledged);
        }

        /// <summary>The round a room is loading, as the seat's player plays it; still without its link.</summary>
        public static RemoteMatch MatchOf(Room room, int localSeat)
        {
            var match = new RemoteMatch { LocalSeat = localSeat, StageSeed = room.StageSeed, Seats = new RemoteSeat[2] };
            foreach (var member in room.Members) match.Seats[SeatIndex(member.Seat)] = RemoteSeat.Of(member);
            return match;
        }

        static int SeatIndex(Seat seat) => seat == Seat._2P ? 1 : 0;
    }
}

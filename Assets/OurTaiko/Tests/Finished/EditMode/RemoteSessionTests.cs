using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Tests
{
    /// <summary>
    /// RemoteSession and RemoteLink against a server that lives in the test: it answers joins and clock
    /// pings by itself and says what the test tells it otherwise. The stream is worked by real threads, as
    /// in the game; time is the real one plus what a test skips, and stands still from a play's start on.
    /// </summary>
    public sealed class RemoteSessionTests
    {
        const string MatchId = "0123456789abcdef0123456789abcdef";
        /// <summary>The server's clock is this far ahead of the game's.</summary>
        const double Ahead = 7000000;

        /// <summary>One stream's far end.</summary>
        sealed class FakeStream : IRemoteStream
        {
            readonly RemoteSessionTests test;
            readonly SemaphoreSlim any = new SemaphoreSlim(0);
            readonly ConcurrentQueue<object> inbox = new ConcurrentQueue<object>();
            public readonly ConcurrentQueue<ClientMessage> Received = new ConcurrentQueue<ClientMessage>();
            public string Session;
            public volatile bool Disposed;

            public FakeStream(RemoteSessionTests test) { this.test = test; }

            public IEnumerable<T> Got<T>(Func<ClientMessage, T> part) where T : class => Received.Select(part).Where(p => p != null);

            public Task SendAsync(ClientMessage message)
            {
                if (message.KindCase == ClientMessage.KindOneofCase.Clock)
                {
                    if (!test.mute) Push(new ServerMessage { Clock = new ClockPong { Id = message.Clock.Id, ServerMs = test.Now * 1000 + Ahead } });
                    return Task.CompletedTask;
                }
                Received.Enqueue(message.Clone());
                if (message.KindCase == ClientMessage.KindOneofCase.Join) test.Joined?.Invoke(this, message.Join);
                if (message.KindCase == ClientMessage.KindOneofCase.Leave) Close("LEFT");
                return Task.CompletedTask;
            }

            public async Task<ServerMessage> ReceiveAsync(CancellationToken cancel)
            {
                await any.WaitAsync(cancel);
                inbox.TryDequeue(out var next);
                if (next is Exception error) throw error;
                return (ServerMessage)next;
            }

            void Put(object item) { inbox.Enqueue(item); any.Release(); }
            public void Push(ServerMessage message) => Put(message);
            public void Close(string code) { Put(new ServerMessage { Closed = new Closed { Code = code } }); Put(null); }
            public void Break(string code = "CONNECTION_LOST") => Put(new RemoteException(code));
            public void Dispose() => Disposed = true;
        }

        readonly List<FakeStream> streams = new List<FakeStream>();
        readonly Stopwatch watch = new Stopwatch();
        readonly List<string> events = new List<string>();
        readonly List<bool> sessions = new List<bool>();
        double skipped;
        volatile bool mute;
        /// <summary>What the server does with a join; Welcomes by default.</summary>
        Action<FakeStream, Join> Joined;
        Func<CancellationToken, Task<(string, int)>> find;
        Func<bool, Task<string>> signIn;
        uint acknowledged;
        /// <summary>The room as the server has it; Show sends it.</summary>
        Room room;
        RemoteSession session;

        double Now => watch.Elapsed.TotalSeconds + Volatile.Read(ref skipped);
        FakeStream Stream { get { lock (streams) return streams[^1]; } }

        [SetUp]
        public void SetUp()
        {
            lock (streams) streams.Clear();
            events.Clear(); sessions.Clear();
            skipped = 0; mute = false; acknowledged = 0;
            watch.Start();
            Joined = Welcome;
            find = _ => Task.FromResult(("http://duo.test", 1));
            signIn = _ => Task.FromResult("session");
            room = new Room { Code = "48213", Phase = Phase.Waiting, Round = 1, Chooser = Seat._1P };
            room.Members.Add(new Member { Seat = Seat._1P, UserId = "me", Nickname = "Don", Connected = true });
            session = null;
        }

        [TearDown] public void TearDown() => session?.Dispose();

        void Welcome(FakeStream stream, Join join)
        {
            stream.Push(new ServerMessage { Welcome = new Welcome { UserId = "me", Seat = MeInRoom.Seat, ResumeToken = "token", Protocol = 1, ReconnectMs = 15000, AckedBatch = acknowledged } });
            stream.Push(new ServerMessage { Room = room.Clone() });
        }

        RemoteSession Open(Join join = null)
        {
            session = new RemoteSession(new RemoteServices
            {
                FindServer = cancel => find(cancel), Now = () => Now,
                GameSession = (renew, _) => { sessions.Add(renew); return signIn(renew); },
                OpenStream = (url, token, _) =>
                {
                    var stream = new FakeStream(this) { Session = token };
                    lock (streams) streams.Add(stream);
                    return stream;
                },
            }, join ?? new Join { CreatePrivate = new CreatePrivate() });
            session.PartnerEntered += () => events.Add("entered");
            session.PartnerLeft += () => events.Add("left");
            session.LoadBegan += match => events.Add("load");
            session.Noticed += notice => events.Add(notice.Code + "/" + notice.Seat);
            session.Closed += code => events.Add("closed " + code);
            return session;
        }

        void Until(Func<bool> condition, string what)
        {
            var limit = Stopwatch.StartNew();
            while (!condition())
            {
                if (limit.Elapsed.TotalSeconds > 5) Assert.Fail(what + " (" + session.Status + " " + session.Phase + " " + session.ClosedCode + ")");
                Thread.Sleep(1);
                session.Update();
            }
        }

        /// <summary>Everything the server has said so far has been taken: a notice sent after it has come.</summary>
        void Settle()
        {
            int before = events.Count(e => e == "SETTLED/");
            Stream.Push(new ServerMessage { Notice = new Notice { Code = "SETTLED" } });
            Until(() => events.Count(e => e == "SETTLED/") > before, "The server's messages were not read");
            events.RemoveAll(e => e == "SETTLED/");
        }

        /// <summary>The messages of a kind the player has sent on this connection: this many, waited for (they are written by another thread).</summary>
        List<T> Sent<T>(int count, Func<ClientMessage, T> part) where T : class
        {
            Until(() => Stream.Got(part).Count() >= count, "Only " + Stream.Got(part).Count() + " of " + count + " " + typeof(T).Name);
            var sent = Stream.Got(part).ToList();
            Assert.That(sent, Has.Count.EqualTo(count), typeof(T).Name);
            return sent;
        }

        void Show(Phase phase) { room.Phase = phase; Show(); }
        void Show() { Stream.Push(new ServerMessage { Room = room.Clone() }); Settle(); }

        Member MeInRoom => room.Members[0];
        Member PartnerInRoom => room.Members[1];

        /// <summary>In a room with a partner, whose song the player chooses.</summary>
        void Meet()
        {
            Open();
            Until(() => session.Status == RemoteStatus.Connected, "Never joined");
            room.Members.Add(new Member { Seat = Seat._2P, UserId = "ka", Nickname = "Ka", Connected = true });
            Show(Phase.Select);
        }

        static Setup SetupOf(string course, string side) => new Setup { Course = course, Side = side, ChartHash = "hash", DifficultyId = 3, Level = 8, Speed = 15, Random = 1 };

        /// <summary>Both ready with a song: the round loads.</summary>
        void Load(int round = 2)
        {
            room.Round = round;
            room.Song = new Song { Source = "fanmade", ChartId = "chart", Title = "Song" };
            MeInRoom.Setup = SetupOf("Oni", "p1");
            if (room.Members.Count > 1) PartnerInRoom.Setup = SetupOf("Hard", "p2");
            foreach (var member in room.Members) { member.Prepared = member.Loaded = member.Finished = member.LeftPlay = member.Again = false; member.Flipped.Clear(); }
            room.MatchId = "";
            room.StageSeed = 70 + (uint)round;
            Show(Phase.Loading);
        }

        /// <summary>The connection is lost, and made again after `meanwhile`.</summary>
        void Lose(Action meanwhile = null)
        {
            int before = streams.Count;
            Stream.Break();
            Until(() => session.Status == RemoteStatus.Reconnecting, "Never noticed");
            meanwhile?.Invoke();
            Until(() => streams.Count > before && session.Status == RemoteStatus.Connected, "Never came back");
            Settle();
        }

        /// <summary>Loaded, and the start named and agreed to: song time 0 is this many seconds from now.</summary>
        void Start(double inSeconds = 2, string match = MatchId)
        {
            StartNamed(inSeconds, match);
            session.Link.AnswerStart(true);
        }

        void StartNamed(double inSeconds = 2, string match = MatchId)
        {
            session.Link.Prepared("audio", new[] { 1, 4 });
            MeInRoom.Prepared = true;
            session.Link.Loaded("one", "two", 1.5);
            Until(() => Stream.Got(m => m.Loaded).Any(), "Never loaded");
            // The clock is measured; what is due from here on is due when the test says so.
            watch.Stop();
            room.MatchId = match;
            Stream.Push(new ServerMessage { StartPlay = new StartPlay { Round = room.Round, MatchId = match, StartServerMs = (Now + inSeconds) * 1000 + Ahead } });
            Show(Phase.Starting);
        }

        void Play(double inSeconds = 2) { Start(inSeconds); Show(Phase.Playing); }

        static List<(double Ms, int Type)> Inputs(params double[] times) => times.Select((ms, i) => (ms, i % 4)).ToList();
        List<InputBatch> Batches(int count) => Sent(count, m => m.Inputs);

        // ---------------------------------------------------------------- joining

        [Test]
        public void WhyARoomCannotBeJoinedIsSaid()
        {
            void Refused(string code, Action arrange)
            {
                session?.Dispose();
                SetUp();
                arrange();
                Open(new Join { RoomCode = "12345" });
                Until(() => session.Status == RemoteStatus.Closed, "Never refused with " + code);
                Assert.That(session.ClosedCode, Is.EqualTo(code));
                Assert.That(events, Is.EqualTo(new[] { "closed " + code }));
                Assert.That(session.Room, Is.Null);
            }
            Refused("NOT_AVAILABLE", () => find = _ => throw new RemoteException("NOT_AVAILABLE"));
            Refused("UPDATE_REQUIRED", () => find = _ => Task.FromException<(string, int)>(new RemoteException("UPDATE_REQUIRED")));
            Refused("SIGN_IN_REQUIRED", () => signIn = _ => throw new RemoteException("SIGN_IN_REQUIRED"));
            foreach (string code in new[] { "ROOM_NOT_FOUND", "ROOM_FULL", "SAME_ACCOUNT", "RULES_MISMATCH" }) Refused(code, () => Joined = (stream, _) => stream.Close(code));
            Refused("CONNECTION_LOST", () => Joined = (stream, _) => stream.Break());
            Assert.That(streams, Has.Count.EqualTo(2), "Tried once more, then it is the player's.");

            var join = Stream.Got(m => m.Join).Single();
            Assert.That(join.RoomCode, Is.EqualTo("12345"));
            Assert.That((join.Protocol, join.Rules), Is.EqualTo((RemoteSession.Protocol, RemoteSession.Rules)));
        }

        /// <summary>The welcome can be lost with the player already seated: the same join gives them that seat.</summary>
        [Test]
        public void AJoinWithoutAnAnswerIsMadeAgainOnce()
        {
            foreach (var join in new[] { new Join { RoomCode = "12345" }, new Join { QuickMatch = new QuickMatch() } })
            {
                session?.Dispose();
                SetUp();
                Joined = (stream, asked) => { if (streams.Count > 1) Welcome(stream, asked); else stream.Break(); };
                Open(join);
                Until(() => session.Status == RemoteStatus.Connected, "Not tried again");
                Assert.That(streams.Select(stream => stream.Got(m => m.Join).Single().TargetCase), Is.EqualTo(new[] { join.TargetCase, join.TargetCase }));
                Assert.That(events, Is.Empty, "Nothing of it is the player's to know.");
            }

            // A server that does not answer, twice.
            SetUp();
            Joined = (_, _) => { };
            Open(new Join { RoomCode = "12345" });
            Until(() => streams.Count == 1, "Never connected");
            skipped += 60;
            Until(() => streams.Count == 2, "Not tried again");
            Until(() => Stream.Got(m => m.Join).Any(), "Not joined again");
            skipped += 60;
            Until(() => session.Status == RemoteStatus.Closed, "Never gave up");
            Assert.That((session.ClosedCode, streams.Count), Is.EqualTo(("TIMEOUT", 2)));

            // A private room may have been made: another would leave nobody knowing which number is the right one.
            SetUp();
            Joined = (stream, _) => stream.Break();
            Open();
            Until(() => session.Status == RemoteStatus.Closed, "Never gave up");
            Assert.That((session.ClosedCode, streams.Count), Is.EqualTo(("CONNECTION_LOST", 1)));
        }

        /// <summary>
        /// A ticket may have seated the player whose welcome was lost: it is good for that seat until it is too old. A
        /// seat not come to by then, or refused, is one the hall has to be told of.
        /// </summary>
        [Test]
        public void ATicketIsTriedUntilItIsTooOld()
        {
            Joined = (stream, join) => { if (streams.Count > 3) Welcome(stream, join); else stream.Break(); };
            Open(new Join { SeatTicket = "ticket" });
            Until(() => streams.Count == 3, "Not tried again");
            Assert.That((session.Status, session.NeverSat), Is.EqualTo((RemoteStatus.Connecting, false)));
            Until(() => session.Status == RemoteStatus.Connected, "Not tried a third time");
            Assert.That(streams.Select(stream => stream.Got(m => m.Join).Single()).Select(join => (join.SeatTicket, join.Resume)), Is.All.EqualTo(("ticket", (Resume)null)));
            Assert.That(events, Is.Empty, "Nothing of it is the player's to know.");
            Stream.Close("TURN_OVER");
            Until(() => session.Status == RemoteStatus.Closed, "Never closed");
            Assert.That(session.NeverSat, Is.False);

            // A server that does not answer is tried again while the ticket is good.
            SetUp();
            Joined = (_, _) => { };
            Open(new Join { SeatTicket = "ticket" });
            for (int tries = 1; tries <= 3; tries++)
            {
                Until(() => streams.Count == tries && Stream.Got(m => m.Join).Any(), "Not tried a time " + tries);
                skipped += 9;
            }
            Until(() => streams.Count == 4 && Stream.Got(m => m.Join).Any(), "Given up too early");
            skipped += 9;
            Until(() => session.Status == RemoteStatus.Closed, "Never gave up");
            Assert.That((session.ClosedCode, session.NeverSat, streams.Count), Is.EqualTo(("CONNECTION_LOST", true, 4)));

            // One the server does not take is not good any more.
            SetUp();
            Joined = (stream, _) => stream.Close("ROOM_NOT_FOUND");
            Open(new Join { SeatTicket = "ticket" });
            Until(() => session.Status == RemoteStatus.Closed, "Never refused");
            Assert.That((session.ClosedCode, session.NeverSat, streams.Count), Is.EqualTo(("ROOM_NOT_FOUND", true, 1)));
        }

        /// <summary>The game was closed and opened again: the room is entered in the middle of something.</summary>
        [TestCase(Phase.Setup), TestCase(Phase.Playing), TestCase(Phase.Result)]
        public void ARoomIsComeBackToWithoutTheRound(Phase phase)
        {
            room.Members.Add(new Member { Seat = Seat._2P, UserId = "ka", Nickname = "Ka", Connected = true });
            room.Round = 3; room.Phase = phase; room.Completed = 1;
            room.Song = new Song { Source = "fanmade", ChartId = "chart", Title = "Song" };
            if (phase != Phase.Setup) { room.MatchId = MatchId; MeInRoom.LeftPlay = true; }
            Open(new Join { RoomCode = "48213" });
            Until(() => session.Status == RemoteStatus.Connected, "Never joined");
            Settle();
            Assert.That((session.Match, session.Link), Is.EqualTo(((RemoteMatch)null, (RemoteLink)null)));
            Assert.That(events, Is.EqualTo(new[] { "entered" }), "Nothing is loaded.");
            Assert.That(RemoteFlow.ViewOf(session, true), Is.EqualTo(phase == Phase.Setup ? RemoteView.Setup : phase == Phase.Playing ? RemoteView.PartnerPlaying : RemoteView.Over));

            // What the partner's play still says concerns nobody here.
            Stream.Push(new ServerMessage { Inputs = new InputBatch { MatchId = MatchId, Batch = 1, ProgressMs = 100 } });
            Stream.Push(new ServerMessage { PartnerFinish = new PartnerFinish { MatchId = MatchId, Stats = new PlayStats() } });
            Settle();
            if (phase == Phase.Setup) return;
            if (phase == Phase.Playing) Show(Phase.Result);
            session.Again(true);
            Assert.That(Sent(1, m => m.Again).Single().Round, Is.EqualTo(3));
            room.Chooser = Seat._2P;
            Show(Phase.Select);
            Load(4);
            Assert.That(session.Match, Is.Not.Null);
            Assert.That(events, Is.EqualTo(new[] { "entered", "load" }), "The next song is played as any.");
        }

        [Test]
        public void ARefusedSessionIsTradedForANewOneOnce()
        {
            signIn = renew => Task.FromResult(renew ? "new" : "old");
            Joined = (stream, join) => { if (stream.Session == "new") Welcome(stream, join); else stream.Break("AUTH_REQUIRED"); };
            Open();
            Until(() => session.Status == RemoteStatus.Connected, "Never joined with a new session");
            Assert.That(sessions, Is.EqualTo(new[] { false, true }));

            session.Dispose();
            SetUp();
            Joined = (stream, _) => stream.Break("AUTH_REQUIRED");
            Open();
            Until(() => session.Status == RemoteStatus.Closed, "Never gave up");
            Assert.That(session.ClosedCode, Is.EqualTo("AUTH_REQUIRED"));
            Assert.That(streams, Has.Count.EqualTo(2));
        }

        [Test]
        public void LookingForAPartnerCanBeStoppedAtAnyTime()
        {
            find = _ => new TaskCompletionSource<(string, int)>().Task;
            Open(new Join { QuickMatch = new QuickMatch() });
            session.Update();
            session.Leave();
            Assert.That(session.ClosedCode, Is.EqualTo("LEFT"), "Nothing to tell the server yet.");

            // A partner comes while the leaving is on its way: the leaving stands.
            SetUp();
            Open(new Join { QuickMatch = new QuickMatch() });
            Until(() => session.Status == RemoteStatus.Connected, "Never joined");
            Assert.That((session.Phase, session.LocalSeat, session.Partner), Is.EqualTo((Phase.Waiting, 0, (Member)null)));
            session.Leave();
            room.Members.Add(new Member { Seat = Seat._2P, UserId = "ka", Connected = true });
            room.Phase = Phase.Select;
            Stream.Push(new ServerMessage { Room = room.Clone() });
            Until(() => session.Status == RemoteStatus.Closed, "Never left");
            Assert.That(events, Is.EqualTo(new[] { "closed LEFT" }));

            // A server that says nothing does not keep the player.
            SetUp();
            Joined = (_, _) => { };
            Open();
            Until(() => streams.Count == 1, "Never connected");
            session.Leave();
            Assert.That(session.IsLeaving, Is.True);
            skipped += 3;
            session.Update();
            Assert.That(session.ClosedCode, Is.EqualTo("LEFT"));
        }

        // ---------------------------------------------------------------- a round

        [Test]
        public void ASongIsChosenSetUpAndLoaded()
        {
            Meet();
            Assert.That(events, Is.EqualTo(new[] { "entered" }));
            Assert.That((session.IsChooser, session.Partner.Nickname), Is.EqualTo((true, "Ka")));
            session.PickSong("fanmade", "gone");
            Assert.That(session.IsPicking, Is.True);
            Stream.Push(new ServerMessage { Notice = new Notice { Code = "SONG_UNAVAILABLE", Seat = Seat._1P } });
            Settle();
            Assert.That(session.IsPicking, Is.False, "Another can be picked.");
            // The server is about to go and takes no song for now.
            session.PickSong("fanmade", "late");
            Stream.Push(new ServerMessage { Notice = new Notice { Code = "DRAINING" } });
            Settle();
            Assert.That(session.IsPicking, Is.False, "Another can be picked.");
            session.PickSong("fanmade", "chart");
            room.Round = 2; room.Song = new Song { ChartId = "chart" };
            Show(Phase.Setup);
            Assert.That(session.IsPicking, Is.False);
            session.SetSetup(SetupOf("Oni", "p1"), true);
            session.SetSetup(SetupOf("Oni", "p1"), false);
            session.UnpickSong();
            session.Again(true);
            Settle();
            Assert.That(Sent(3, m => m.PickSong).Select(p => (p.Round, p.ChartId)), Is.EqualTo(new[] { (1, "gone"), (1, "late"), (1, "chart") }));
            Assert.That(Sent(2, m => m.SetSetup).Select(s => (s.Round, s.Ready)), Is.EqualTo(new[] { (2, true), (2, false) }));
            Assert.That(Sent(1, m => m.UnpickSong).Single().Round, Is.EqualTo(2));
            Assert.That(Stream.Got(m => m.Again), Is.Empty, "Not in this phase.");

            room.Chooser = Seat._2P;
            Show(Phase.Select);
            session.PickSong("fanmade", "chart");
            Settle();
            Assert.That((session.IsChooser, Stream.Got(m => m.PickSong).Count()), Is.EqualTo((false, 3)), "Not this player's to choose.");

            Load(3);
            Show();
            Assert.That(events, Is.EqualTo(new[] { "entered", "SONG_UNAVAILABLE/0", "DRAINING/", "load" }), "Each once.");
            var match = session.Match;
            Assert.That((match.LocalSeat, match.Seats[0].Course, match.Seats[0].Side, match.Seats[1].Course, match.Seats[1].Side), Is.EqualTo((0, "Oni", "p1", "Hard", "p2")));
            Assert.That((match.Seats[1].Options.Speed, match.Seats[1].Options.Random, match.Seats[1].Player.name), Is.EqualTo((15, 1, "Ka")));
            Assert.That(match.StageSeed, Is.EqualTo(room.StageSeed).And.Not.Zero, "What the server draws the round's stage with.");
        }

        [Test]
        public void BothSeatsLoadAndTheStartIsOnTheOwnClock()
        {
            Meet();
            Load();
            var link = session.Link;
            Assert.That((link.PartnerFlipped, link.SongZeroAt, link.MatchId), Is.EqualTo(((IReadOnlyList<int>)null, (double?)null, (string)null)));
            // The loading hands over the seat's own list.
            session.Match.Seats[0].Options.Flipped.AddRange(new[] { 1, 4 });
            link.Prepared("audio", session.Match.Seats[0].Options.Flipped);
            PartnerInRoom.Prepared = true; PartnerInRoom.Flipped.Add(2);
            Show();
            Assert.That(link.PartnerFlipped, Is.EqualTo(new[] { 2 }));
            Assert.That(session.Match.Seats[0].Options.Flipped, Is.EqualTo(new[] { 1, 4 }));
            Assert.That(session.Match.Seats[1].Options.Flipped, Is.EqualTo(new[] { 2 }));
            link.Loaded("one", "two", 1.2345);
            var loaded = Sent(1, m => m.Loaded).Single();
            Assert.That((loaded.Round, loaded.Ok, loaded.Digest1P, loaded.Digest2P, loaded.LeadMs), Is.EqualTo((2, true, "one", "two", 1235)));

            // A start of an earlier round, and this one's.
            Stream.Push(new ServerMessage { StartPlay = new StartPlay { Round = 1, MatchId = "old", StartServerMs = 1 } });
            Settle();
            Assert.That(link.SongZeroAt, Is.Null);
            double zero = Now + 4;
            Stream.Push(new ServerMessage { StartPlay = new StartPlay { Round = 2, MatchId = MatchId, StartServerMs = zero * 1000 + Ahead } });
            room.MatchId = MatchId;
            Show(Phase.Starting);
            Assert.That(link.SongZeroAt.Value, Is.EqualTo(zero).Within(0.05));
            double told = link.SongZeroAt.Value;
            link.AnswerStart(true);
            link.AnswerStart(false);
            Settle();
            var answer = Sent(1, m => m.StartAnswer).Single();
            Assert.That((answer.Round, answer.MatchId, answer.Ok), Is.EqualTo((2, MatchId, true)));
            Assert.That((link.MatchId, link.Abandoned), Is.EqualTo((MatchId, false)), "Agreed to here; only a voided start takes it back.");
            Show(Phase.Playing);
            Assert.That((link.MatchId, link.SongZeroAt.Value), Is.EqualTo((MatchId, told)));
        }

        [Test]
        public void ARoundGivenUpBeforeThePlayIsAbandoned()
        {
            Meet();
            Load();
            var failed = session.Link;
            failed.LoadFailed("NETWORK_ERROR");
            Settle();
            Assert.That((Sent(1, m => m.Prepared).Single().Ok, Sent(1, m => m.Prepared).Single().Error), Is.EqualTo((false, "NETWORK_ERROR")));
            room.Round = 3;
            Show(Phase.Setup);
            Assert.That((failed.Abandoned, session.Match), Is.EqualTo((true, (RemoteMatch)null)));

            // The start is voided: its match id names nothing.
            Load(4);
            Start();
            var voided = session.Link;
            Assert.That(voided.Abandoned, Is.False);
            Assert.That(session.Match.StageSeed, Is.EqualTo(74), "The new round's seed, not that of the one given up.");
            room.Round = 5; room.MatchId = "";
            Show(Phase.Setup);
            Assert.That((voided.Abandoned, voided.MatchId), Is.EqualTo((true, (string)null)));

            // The player goes before the start.
            Load(6);
            session.Link.Prepared("audio", new int[0]);
            session.Link.Leave();
            Settle();
            Assert.That(session.Link.Abandoned, Is.True);
            Assert.That(Sent(2, m => m.Loaded).Last().Ok, Is.False);
            Assert.That(Stream.Got(m => m.Abandon), Is.Empty);

            Load(7);
            var left = session.Link;
            Stream.Close("PARTNER_LEFT");
            Until(() => session.Status == RemoteStatus.Closed, "Never closed");
            Assert.That((left.Abandoned, session.ClosedCode), Is.EqualTo((true, "PARTNER_LEFT")));
            Assert.That(session.Room, Is.Not.Null, "The screens can still say who it was.");
        }

        /// <summary>
        /// Loaded, but the start has not come: whoever goes now has to take their word back, or the partner waits
        /// for the server to give up on them. Said again when the line was lost, and to a start that crossed it.
        /// </summary>
        [Test]
        public void GoingAfterHavingLoadedIsSaid()
        {
            Meet();
            Load();
            Loaded();
            session.Link.Leave();
            Settle();
            var said = Sent(2, m => m.Loaded).Last();
            Assert.That((said.Round, said.Ok, said.Error, session.Link.Abandoned), Is.EqualTo((2, false, "LEFT", true)));

            // The start was already on its way.
            room.MatchId = MatchId;
            Stream.Push(new ServerMessage { StartPlay = new StartPlay { Round = 2, MatchId = MatchId, StartServerMs = (Now + 4) * 1000 + Ahead } });
            Show(Phase.Starting);
            Assert.That((Sent(1, m => m.StartAnswer).Single().Ok, session.Link.MatchId), Is.EqualTo((false, (string)null)));

            // Gone while the line was lost: the room still has them as loaded.
            Load(3);
            Loaded();
            MeInRoom.Loaded = true;
            Show();
            Lose(() => session.Link.Leave());
            Assert.That(Sent(1, m => m.Loaded).Single().Ok, Is.False);

            // The song could not be loaded, which was said into the lost line: the room never had them as loaded.
            Load(4);
            session.Link.Prepared("audio", new int[0]);
            MeInRoom.Prepared = true;
            Show();
            Lose(() => session.Link.LoadFailed("DECODE_FAILED"));
            Assert.That((Sent(1, m => m.Loaded).Single().Ok, Sent(1, m => m.Loaded).Single().Error), Is.EqualTo((false, "DECODE_FAILED")));

            // The same, and the partner's loading had begun the start meanwhile.
            Load(5);
            Loaded();
            Joined = (stream, join) =>
            {
                room.Phase = Phase.Starting; room.MatchId = MatchId; MeInRoom.Loaded = PartnerInRoom.Loaded = true;
                stream.Push(new ServerMessage { Welcome = new Welcome { UserId = "me", Seat = Seat._1P, ResumeToken = "token", Protocol = 1, ReconnectMs = 15000 } });
                stream.Push(new ServerMessage { StartPlay = new StartPlay { Round = 5, MatchId = MatchId, StartServerMs = (Now + 4) * 1000 + Ahead } });
                stream.Push(new ServerMessage { Room = room.Clone() });
            };
            Lose(() => session.Link.Leave());
            Assert.That(Sent(1, m => m.StartAnswer).Single().Ok, Is.False);

            void Loaded()
            {
                int before = Stream.Got(m => m.Loaded).Count();
                session.Link.Prepared("audio", new int[0]);
                MeInRoom.Prepared = PartnerInRoom.Prepared = true;
                Show();
                session.Link.Loaded("one", "two", 1);
                Until(() => Stream.Got(m => m.Loaded).Count() > before, "Never loaded");
            }
        }

        /// <summary>
        /// Said yes to the start and the line went for good before the partner's yes came: the play goes on, and its
        /// score names the match it is of. A start the server took back names none.
        /// </summary>
        [Test]
        public void AStartAgreedToKeepsItsMatchUnlessItIsTakenBack()
        {
            Meet();
            Load();
            Start();
            var link = session.Link;
            Joined = (stream, _) => stream.Break();
            Stream.Break();
            Until(() => session.Status == RemoteStatus.Reconnecting, "Never noticed");
            skipped += 16;
            Until(() => session.Status == RemoteStatus.Closed, "Never gave up");
            Assert.That((session.ClosedCode, link.MatchId), Is.EqualTo(("CONNECTION_LOST", MatchId)));
            Assert.That((link.Abandoned, link.Voided), Is.EqualTo((true, false)), "Nobody said that there is no match.");

            // Not in time here: never this player's.
            SetUp();
            Meet();
            Load();
            StartNamed();
            session.Link.AnswerStart(false);
            Assert.That(session.Link.MatchId, Is.Null);

            // The partner went, which the server says itself.
            session.Dispose();
            SetUp();
            Meet();
            Load();
            Start();
            var taken = session.Link;
            Stream.Close("PARTNER_LEFT");
            Until(() => session.Status == RemoteStatus.Closed, "Never closed");
            Assert.That((taken.MatchId, taken.Abandoned, taken.Voided), Is.EqualTo(((string)null, true, true)));
            Assert.That((taken.Line, taken.PartnerState), Is.EqualTo((RemoteLine.Up, RemotePartnerState.Left)));
        }

        // ---------------------------------------------------------------- the play

        [Test]
        public void TheOwnDrumGoesOutAsItIsPlayed()
        {
            Meet();
            Load();
            Start();
            var link = session.Link;
            link.Report(Inputs(), -900);
            Settle();
            Assert.That(Batches(0), Is.Empty, "Not before both have agreed.");
            Show(Phase.Playing);
            var first = Batches(1).Single();
            Assert.That((first.Batch, first.ProgressMs, first.TimesMs.Count), Is.EqualTo((1u, -900.0, 0)));

            var drum = Inputs(10, 12, 12);
            link.Report(drum, 13);
            Settle();
            var strikes = Batches(2).Last();
            Assert.That((strikes.Batch, strikes.MatchId, strikes.ProgressMs), Is.EqualTo((2u, MatchId, 13.0)));
            Assert.That(strikes.TimesMs, Is.EqualTo(new[] { 10.0, 12, 12 }));
            Assert.That(strikes.Types_, Is.EqualTo(new byte[] { 0, 1, 2 }));
            link.Report(drum, 20);
            Settle();
            Assert.That(Batches(2), Has.Count.EqualTo(2), "The progress alone waits for a tenth of a second.");
            skipped += 0.1;
            // The audio went back a little: the progress does not.
            drum.Add((8, 3));
            link.Report(drum, 9);
            Settle();
            var third = Batches(3).Last();
            Assert.That((third.Batch, third.TimesMs.Single(), third.ProgressMs), Is.EqualTo((3u, 8.0, 20.0)));

            // More than a batch holds goes in several, none promising what the next one brings.
            drum.AddRange(Enumerable.Range(0, 300).Select(i => (100.0 + i, i % 4)));
            link.Report(drum, 500);
            Settle();
            var split = Batches(5).Skip(3);
            Assert.That(split.Select(b => (b.TimesMs.Count, b.ProgressMs)), Is.EqualTo(new[] { (256, 356.0), (44, 500.0) }));
        }

        [Test]
        public void ThePartnersDrumAndEndAreTakenOnce()
        {
            Meet();
            Load();
            Play();
            var link = session.Link;
            link.Report(Inputs(), -500);
            InputBatch Batch(uint number, double progress, params double[] times)
            {
                var batch = new InputBatch { MatchId = MatchId, Batch = number, ProgressMs = progress, Types_ = Google.Protobuf.ByteString.CopyFrom(times.Select(_ => (byte)2).ToArray()) };
                batch.TimesMs.AddRange(times);
                return batch;
            }
            void Push(InputBatch batch) => Stream.Push(new ServerMessage { Inputs = batch });
            Push(Batch(2, 40, 30));
            Push(Batch(1, 20, 5, 6));
            Push(Batch(2, 40, 30));
            var old = Batch(3, 9999, 1); old.MatchId = "another";
            Push(old);
            Settle();
            Assert.That(link.Partner.Inputs, Is.EqualTo(new[] { (5.0, 2), (6.0, 2), (30.0, 2) }));
            Assert.That((link.Partner.CompleteMs, link.PartnerState), Is.EqualTo((40.0, RemotePartnerState.Playing)));

            PartnerInRoom.Connected = false; Show();
            Assert.That(link.PartnerState, Is.EqualTo(RemotePartnerState.Reconnecting));
            PartnerInRoom.Connected = true; Show();
            Stream.Push(new ServerMessage { PartnerFinish = new PartnerFinish { MatchId = "another", LastBatch = 1 } });
            Settle();
            Assert.That(link.PartnerStats, Is.Null);
            Stream.Push(new ServerMessage { PartnerFinish = new PartnerFinish { MatchId = MatchId, LastBatch = 2, FinalMs = 90, Stats = new PlayStats { Score = 1234, Good = 5, Gauge = 7000.5, Cleared = true, Crown = 2 } } });
            Settle();
            Assert.That((link.Partner.IsWhole, link.Partner.CompleteMs, link.PartnerState), Is.EqualTo((true, 90.0, RemotePartnerState.Finished)));
            Assert.That((link.PartnerStats.Score, link.PartnerStats.GaugePoints, link.PartnerStats.IsClear, link.PartnerStats.Crown), Is.EqualTo((1234, 7000.5, true, Crown.FullCombo)));
        }

        [Test]
        public void WhatALossHeldBackDoesNotMeasureTheLine()
        {
            Meet();
            Load();
            Play();
            var link = session.Link;
            uint number = 0;
            void Come(double progress) => Stream.Push(new ServerMessage { Inputs = new InputBatch { MatchId = MatchId, Batch = ++number, ProgressMs = progress } });
            link.Report(Inputs(), 1000);
            Come(980);
            Settle();
            Assert.That(link.Delay.Measured, Is.EqualTo(new[] { 20.0 }).Within(1e-6));

            // The partner's line goes, and what was played meanwhile comes in at once.
            PartnerInRoom.Connected = false; Show();
            link.Report(Inputs(), 3000);
            Come(1200);
            PartnerInRoom.Connected = true; Show();
            Come(2100); Come(2900); Come(3000);
            Settle();
            Assert.That(link.Delay.Measured, Is.EqualTo(new[] { 20.0, 0 }).Within(1e-6));

            // The own: the server sends what is missing before it shows the room.
            Joined = (stream, join) =>
            {
                stream.Push(new ServerMessage { Welcome = new Welcome { UserId = "me", Seat = Seat._1P, ResumeToken = "token", Protocol = 1, ReconnectMs = 15000 } });
                Come(4100);
                stream.Push(new ServerMessage { Room = room.Clone() });
            };
            int before = streams.Count;
            Stream.Break();
            Until(() => session.Status == RemoteStatus.Reconnecting, "Never noticed");
            link.Report(Inputs(), 5000);
            Until(() => streams.Count > before && session.Status == RemoteStatus.Connected, "Never came back");
            Come(4900);
            Settle();
            link.Report(Inputs(), 5100);
            Come(5050);
            Settle();
            Assert.That(link.Delay.Measured, Is.EqualTo(new[] { 20.0, 0, 50 }).Within(1e-6));
            Assert.That(link.Partner.LastBatch, Is.EqualTo(number), "All of it is played all the same.");
        }

        [Test]
        public void TheEndIsSaidUntilTheServerHasIt()
        {
            Meet();
            Load();
            Play();
            var link = session.Link;
            link.Report(Inputs(10), 11);
            link.Finish(new PlayResult { Score = 900, Good = 3, Bad = 1, MaxCombo = 2, GaugePoints = 8000, IsClear = true }, 4000);
            link.Report(Inputs(10, 5000), 6000);
            Settle();
            var finish = Sent(1, m => m.Finish).Single();
            var last = Batches(2).Last();
            Assert.That((finish.MatchId, finish.LastBatch, finish.FinalMs), Is.EqualTo((MatchId, last.Batch, 4000.0)));
            Assert.That(last.ProgressMs, Is.EqualTo(4000), "The end is in the last batch, and nothing after it counts.");
            Assert.That((finish.Stats.Score, finish.Stats.Cleared, finish.Stats.Crown), Is.EqualTo((900, true, (int)Crown.Clear)));
            skipped += 2.5;
            Settle();
            Sent(2, m => m.Finish);
            Stream.Push(new ServerMessage { FinishAck = new FinishAck { MatchId = MatchId } });
            Settle();
            skipped += 5;
            Settle();
            Assert.That((Stream.Got(m => m.Finish).Count(), link.IsFinishAcknowledged), Is.EqualTo((2, true)));

            // The next song of the same room: another link, and the last one's messages change nothing.
            MeInRoom.Finished = PartnerInRoom.Finished = true;
            Show(Phase.Result);
            session.Again(true);
            Settle();
            Assert.That((Sent(1, m => m.Again).Single().Round, Sent(1, m => m.Again).Single().Ready), Is.EqualTo((2, true)));
            room.Chooser = Seat._2P; room.MatchId = "";
            Show(Phase.Select);
            Assert.That(session.Match, Is.Null);
            Load(3);
            Assert.That(session.Link, Is.Not.SameAs(link));
            const string next = "fedcba9876543210fedcba9876543210";
            Start(match: next);
            Stream.Push(new ServerMessage { PartnerFinish = new PartnerFinish { MatchId = MatchId, LastBatch = 0 } });
            Stream.Push(new ServerMessage { FinishAck = new FinishAck { MatchId = MatchId } });
            Show(Phase.Playing);
            Assert.That((session.Link.MatchId, session.Link.PartnerState, session.Link.IsFinishAcknowledged), Is.EqualTo((next, RemotePartnerState.Playing, false)));
            Assert.That((link.MatchId, link.Abandoned), Is.EqualTo((MatchId, false)), "What was played stays played.");
        }

        [Test]
        public void LeavingThePlayStopsTheDrumAndKeepsTheRoom()
        {
            Meet();
            Load();
            Play();
            session.Link.Report(Inputs(10), 11);
            session.Link.Leave();
            session.Link.Report(Inputs(10, 20), 30);
            session.Link.Finish(new PlayResult(), 40);
            Settle();
            Assert.That(Sent(1, m => m.Abandon).Single().MatchId, Is.EqualTo(MatchId));
            Assert.That((Stream.Got(m => m.Finish).Count(), Batches(1).Last().ProgressMs, session.Status), Is.EqualTo((0, 11.0, RemoteStatus.Connected)));
        }

        // ---------------------------------------------------------------- at a cabinet of the hall

        /// <summary>At a cabinet by the hall's ticket, alone, as 1P or 2P: the song is this player's to choose at once.</summary>
        void Sit(int seat)
        {
            MeInRoom.Seat = room.Chooser = seat == 0 ? Seat._1P : Seat._2P;
            room.Code = ""; room.Phase = Phase.Select;
            Open(new Join { SeatTicket = "ticket" });
            Until(() => session.Status == RemoteStatus.Connected, "Never seated");
            Settle();
        }

        [Test]
        public void ACabinetIsPlayedAloneAtEitherSeat([Values(0, 1)] int seat)
        {
            Sit(seat);
            Assert.That(Sent(1, m => m.Join).Single().SeatTicket, Is.EqualTo("ticket"));
            Assert.That((session.LocalSeat, session.Partner, session.IsChooser), Is.EqualTo((seat, (Member)null, true)));
            Assert.That(session.SetupFor(RemoteFlowTests.Chart(), 3, new PlayOptions()).DifficultyId, Is.EqualTo(12), "The course as one plays it.");
            Load();
            var match = session.Match;
            var link = session.Link;
            Assert.That((match.LocalSeat, match.IsAlone, match.Seats[1 - seat], match.Seats[seat].Course), Is.EqualTo((seat, true, (RemoteSeat)null, "Oni")));

            // Its own chart's digest, and none for the empty seat; then the start, the drum and the end as with a partner.
            link.Prepared("audio", new[] { 1, 4 });
            MeInRoom.Prepared = true;
            link.Loaded(seat == 0 ? "own" : null, seat == 1 ? "own" : null, 1.5);
            var loaded = Sent(1, m => m.Loaded).Single();
            Assert.That((loaded.Ok, loaded.Digest1P, loaded.Digest2P), Is.EqualTo((true, seat == 0 ? "own" : "", seat == 1 ? "own" : "")));
            StartNamed();
            link.AnswerStart(true);
            Show(Phase.Playing);
            var drum = Inputs(10);
            link.Report(drum, 11);
            Assert.That(Batches(1).Single().TimesMs, Is.EqualTo(new[] { 10.0 }));

            // Cut off in the middle: what the server lacks is sent when the line is back.
            Lose(() => { drum.Add((20, 1)); link.Report(drum, 21); });
            var join = Sent(1, m => m.Join).Single();
            Assert.That((join.Resume.Token, join.Resume.MatchId), Is.EqualTo(("token", MatchId)));
            Assert.That(Batches(2).Select(b => b.TimesMs.Single()), Is.EqualTo(new[] { 10.0, 20 }));
            Assert.That((session.Link, link.PartnerState, link.PartnerStats), Is.EqualTo((link, RemotePartnerState.Playing, (RemoteStats)null)), "Nobody is said to have left.");
            link.Finish(new PlayResult { Score = 900 }, 4000);
            Sent(1, m => m.Finish);
            Stream.Push(new ServerMessage { FinishAck = new FinishAck { MatchId = MatchId } });
            MeInRoom.Finished = true;
            Show(Phase.Result);
            Assert.That(link.IsFinishAcknowledged, Is.True);
            session.Again(true);
            Assert.That(Sent(1, m => m.Again).Single().Ready, Is.True);

            // The next song is left in the middle, and the seat kept; then the turn is over.
            Show(Phase.Select);
            Load(3);
            Play();
            session.Link.Leave();
            Assert.That(Sent(1, m => m.Abandon).Single().MatchId, Is.EqualTo(MatchId));
            MeInRoom.LeftPlay = true;
            Show(Phase.Result);
            Assert.That(session.Status, Is.EqualTo(RemoteStatus.Connected));
            Stream.Close("TURN_OVER");
            Until(() => session.Status == RemoteStatus.Closed, "Never closed");
            Assert.That(events, Is.EqualTo(new[] { "load", "load", "closed TURN_OVER" }), "Nobody came or left.");
        }

        [Test]
        public void ACabinetGoesOnWithoutThePartner()
        {
            Sit(1);
            void Come() => room.Members.Add(new Member { Seat = Seat._1P, UserId = "ka", Nickname = "Ka", Connected = true });
            Come();
            Show(Phase.Select);
            Load();
            var together = session.Link;
            Assert.That((session.Match.IsAlone, session.Match.Seats[0].Course), Is.EqualTo((false, "Hard")));

            // They go before the start: that round comes to nothing and the song is this player's to choose.
            room.Members.RemoveAt(1);
            room.MatchId = "";
            Show(Phase.Select);
            Assert.That((together.Abandoned, session.Match, session.Partner, session.IsChooser), Is.EqualTo((true, (RemoteMatch)null, (Member)null, true)));
            Load(3);
            Assert.That(session.Match.IsAlone, Is.True);
            Show(Phase.Select);

            // They go in the middle of a song: it is played to its end as the two's, and the next one alone.
            Come();
            Show();
            Load(4);
            Play();
            var link = session.Link;
            PartnerInRoom.LeftPlay = true; PartnerInRoom.Connected = false;
            Show();
            Assert.That((link.PartnerState, link.Abandoned), Is.EqualTo((RemotePartnerState.Left, false)));
            link.Report(Inputs(10), 11);
            Assert.That(Batches(1).Single().TimesMs, Is.EqualTo(new[] { 10.0 }));
            MeInRoom.Finished = true;
            Show(Phase.Result);
            Assert.That(session.Match, Is.Not.Null, "The result still has both.");
            room.Members.RemoveAt(1);
            Show(Phase.Select);
            Load(5);
            Assert.That(session.Match.IsAlone, Is.True);
            Assert.That(events, Is.EqualTo(new[] { "entered", "load", "left", "load", "load", "left", "load" }), "They come in once a session.");
        }

        // ---------------------------------------------------------------- lost connections

        [Test]
        public void ALostConnectionIsMadeAgainAndBothSidesCatchUp()
        {
            Meet();
            Load();
            Play();
            var link = session.Link;
            var drum = Inputs(10);
            link.Report(drum, 11);
            drum.Add((20, 1)); link.Report(drum, 21);
            drum.Add((30, 1)); link.Report(drum, 31);
            Stream.Push(new ServerMessage { InputAck = new InputAck { MatchId = MatchId, Batch = 1 } });
            Stream.Push(new ServerMessage { Inputs = new InputBatch { MatchId = MatchId, Batch = 1, ProgressMs = 12 } });
            Settle();
            var lost = Stream;
            // The server got one more than it could say; the next attempts reach nobody.
            acknowledged = 2;
            int attempts = 0;
            Joined = (stream, join) => { if (++attempts < 6) stream.Break(); else Welcome(stream, join); };
            lost.Break();
            Until(() => session.Status == RemoteStatus.Reconnecting, "Never noticed");
            // The drum goes on meanwhile.
            for (int i = 0; i < 300; i++) drum.Add((40 + i, i % 4));
            link.Report(drum, 400);
            for (int known = 2; session.Status != RemoteStatus.Connected; known++)
            {
                Until(() => streams.Count >= known, "Never tried again");
                Until(() => Stream.Disposed || session.Status == RemoteStatus.Connected, "The try never ended");
                session.Update();
                skipped += 0.6;
            }
            Settle();
            Assert.That(attempts, Is.EqualTo(6), "Tried for as long as the place is kept.");
            Assert.That(lost.Disposed, Is.True);
            var join = Sent(1, m => m.Join).Single();
            Assert.That((join.Resume.Token, join.Resume.MatchId, join.Resume.HaveBatch), Is.EqualTo(("token", MatchId, 1u)));
            Assert.That(Batches(3).Select(b => (b.Batch, b.TimesMs.Count)), Is.EqualTo(new[] { (3u, 1), (4u, 256), (5u, 44) }), "From the first the server lacks, in order.");
            Assert.That(Batches(3).First(), Is.EqualTo(lost.Got(m => m.Inputs).Single(b => b.Batch == 3)), "Sent again as it was.");
            Assert.That(events, Is.EqualTo(new[] { "entered", "load" }), "Coming back is not coming in.");
        }

        [Test]
        public void WhatWasSaidIntoALostConnectionIsSaidAgain()
        {
            Meet();
            room.Round = 2; room.Song = new Song { ChartId = "chart" };
            Show(Phase.Setup);
            session.SetSetup(SetupOf("Oni", "p1"), true);
            Lose();
            Assert.That(Sent(1, m => m.SetSetup).Single().Ready, Is.True, "The room did not show it.");
            MeInRoom.Setup = SetupOf("Oni", "p1"); MeInRoom.Ready = true;
            Show();
            Lose();
            Assert.That(Stream.Got(m => m.SetSetup), Is.Empty, "It does now.");

            Load(3);
            session.Link.Prepared("audio", new[] { 1 });
            Lose();
            Assert.That(Sent(1, m => m.Prepared).Single().AudioHash, Is.EqualTo("audio"));
            Assert.That(events.Count(e => e == "load"), Is.EqualTo(1));
            Start();
            Lose();
            Assert.That(Sent(1, m => m.StartAnswer).Single().Ok, Is.True);
            Show(Phase.Playing);
            session.Link.Finish(new PlayResult(), 100);
            Lose();
            Assert.That(Sent(1, m => m.Finish).Single().LastBatch, Is.EqualTo(Batches(1).Single().Batch));
        }

        [Test]
        public void APlaceLostForGoodLeavesThePlayItsOwn()
        {
            Meet();
            Load();
            Play();
            var link = session.Link;
            PartnerInRoom.Connected = false;
            Show();
            Joined = (stream, _) => stream.Break();
            Stream.Break();
            Until(() => session.Status == RemoteStatus.Reconnecting, "Never noticed");
            Assert.That((link.Line, link.PartnerState), Is.EqualTo((RemoteLine.Reconnecting, RemotePartnerState.Reconnecting)));
            skipped += 16;
            Until(() => session.Status == RemoteStatus.Closed, "Never gave up");
            Assert.That(session.ClosedCode, Is.EqualTo("CONNECTION_LOST"));
            Assert.That((link.MatchId, link.Abandoned), Is.EqualTo((MatchId, false)), "The score still names its match.");
            Assert.That((link.Line, link.PartnerState), Is.EqualTo((RemoteLine.Lost, RemotePartnerState.Playing)), "It is the own line that is gone: nobody said that the partner left.");
            link.Report(Inputs(1), 2);
            link.Finish(new PlayResult(), 3);

            SetUp();
            Meet();
            Joined = (stream, _) => stream.Close("RESUME_REFUSED");
            Stream.Break();
            Until(() => session.Status == RemoteStatus.Closed, "Never gave up");
            Assert.That(session.ClosedCode, Is.EqualTo("RESUME_REFUSED"));
        }

        [Test]
        public void ASilentLineIsALostOne()
        {
            Open();
            Until(() => session.Status == RemoteStatus.Connected, "Never joined");
            mute = true;
            var silent = Stream;
            // The connection listens by its own thread: skip the time under it in ticks it counts whole.
            var limit = Stopwatch.StartNew();
            while (streams.Count == 1 && limit.Elapsed.TotalSeconds < 5) { Volatile.Write(ref skipped, skipped + 0.4); Thread.Sleep(100); session.Update(); }
            Assert.That(streams, Has.Count.EqualTo(2), "Never found out");
            Assert.That(silent.Disposed, Is.True);
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World;
using OurTaiko.World.Proto;
using UnityEngine;
using ClientMessage = OurTaiko.World.Proto.ClientMessage;
using ClockPong = OurTaiko.World.Proto.ClockPong;
using Closed = OurTaiko.World.Proto.Closed;
using Notice = OurTaiko.World.Proto.Notice;
using ServerMessage = OurTaiko.World.Proto.ServerMessage;
using Welcome = OurTaiko.World.Proto.Welcome;

namespace OurTaiko.Tests
{
    /// <summary>
    /// WorldSession and WorldWatch against a server that lives in the test: it answers who enters and the clock
    /// by itself and says what the test tells it otherwise. The streams are worked by real threads, as in the
    /// game; time is the real one plus what a test skips, and stands still once a test Holds it.
    /// </summary>
    public sealed class WorldSessionTests
    {
        const string Match = "0123456789abcdef0123456789abcdef";
        /// <summary>The server's clock is this far ahead of the game's.</summary>
        const double Ahead = 7000000;

        /// <summary>One stream's far end.</summary>
        class FakeStream<TSend, TReceive> : ILiveStream<TSend, TReceive> where TSend : class, IDeepCloneable<TSend> where TReceive : class
        {
            readonly SemaphoreSlim any = new SemaphoreSlim(0);
            readonly ConcurrentQueue<object> inbox = new ConcurrentQueue<object>();
            /// <summary>What the server says to a message by itself; it keeps those that are answered with nothing.</summary>
            readonly Func<TSend, TReceive> answer;
            readonly ConcurrentQueue<TSend> received = new ConcurrentQueue<TSend>();

            public FakeStream(Func<TSend, TReceive> answer) => this.answer = answer;

            public Task SendAsync(TSend message)
            {
                var said = answer(message);
                if (said != null) Push(said);
                else received.Enqueue(message.Clone());
                return Task.CompletedTask;
            }

            public async Task<TReceive> ReceiveAsync(CancellationToken cancel)
            {
                await any.WaitAsync(cancel);
                inbox.TryDequeue(out var next);
                if (next is Exception error) throw error;
                return (TReceive)next;
            }

            void Put(object item) { inbox.Enqueue(item); any.Release(); }
            public void Push(TReceive message) => Put(message);
            /// <summary>The server ends the stream.</summary>
            public void End() => Put(null);
            public void Break(string code = "CONNECTION_LOST") => Put(new WorldException(code));
            public List<T> Got<T>(Func<TSend, T> part) where T : class => received.Select(part).Where(p => p != null).ToList();
            public void Dispose() { }
        }

        sealed class FakeSeat : FakeStream<OurTaiko.Remote.Proto.ClientMessage, OurTaiko.Remote.Proto.ServerMessage>, IRemoteStream
        {
            public FakeSeat() : base(_ => null) { }
        }

        sealed class FakeLine : IWorldLine
        {
            readonly WorldSessionTests test;
            public int Renewed;
            public bool Disposed;
            public FakeLine(WorldSessionTests test) => this.test = test;

            public ILiveStream<ClientMessage, ServerMessage> Connect(string session, CancellationToken cancel)
            {
                FakeStream<ClientMessage, ServerMessage> stream = null;
                stream = new FakeStream<ClientMessage, ServerMessage>(message =>
                {
                    if (message.Clock != null) return new ServerMessage { Clock = test.Pong(message.Clock) };
                    if (message.Enter != null) test.Entered(stream, message.Enter);
                    if (message.Leave != null) { stream.Push(ClosedWith("LEFT")); stream.End(); }
                    return null;
                });
                lock (test.halls) test.halls.Add(stream);
                return stream;
            }
            public IRemoteStream Seat(string session, CancellationToken cancel) { test.seats++; return new FakeSeat(); }
            public ILiveStream<WatchRequest, WatchEvent> Watch(string session, CancellationToken cancel)
            {
                var stream = new FakeStream<WatchRequest, WatchEvent>(message => message.Clock != null ? new WatchEvent { Clock = test.Pong(message.Clock) } : null);
                lock (test.watches) test.watches.Add(stream);
                return stream;
            }
            public void Renew(IDisposable lost) => Interlocked.Increment(ref Renewed);
            public void Dispose() => Disposed = true;
        }

        readonly List<FakeStream<ClientMessage, ServerMessage>> halls = new List<FakeStream<ClientMessage, ServerMessage>>();
        readonly List<FakeStream<WatchRequest, WatchEvent>> watches = new List<FakeStream<WatchRequest, WatchEvent>>();
        readonly Stopwatch watch = new Stopwatch();
        readonly List<string> events = new List<string>();
        readonly List<bool> sessions = new List<bool>();
        FakeLine line;
        int seats;
        double skipped;
        /// <summary>What the server does with who enters; LetIn by default.</summary>
        Action<FakeStream<ClientMessage, ServerMessage>, Enter> Entered;
        Func<CancellationToken, Task<WorldPlace>> find;
        Func<bool, Task<string>> signIn;
        Func<Task<IEnumerable<string>>> readBlocked;
        /// <summary>The hall as the server has it, and the place's token; a token it does not know enters anew.</summary>
        Welcome hall;
        WorldSession session;

        double Now => watch.Elapsed.TotalSeconds + Volatile.Read(ref skipped);
        FakeStream<ClientMessage, ServerMessage> Hall { get { lock (halls) return halls[^1]; } }
        FakeStream<WatchRequest, WatchEvent> Watching { get { lock (watches) return watches[^1]; } }
        ClockPong Pong(OurTaiko.World.Proto.ClockPing ping) => new ClockPong { Id = ping.Id, ServerMs = Now * 1000 + Ahead };
        static ServerMessage ClosedWith(string code) => new ServerMessage { Closed = new Closed { Code = code } };

        [SetUp]
        public void SetUp()
        {
            lock (halls) halls.Clear();
            lock (watches) watches.Clear();
            events.Clear(); sessions.Clear();
            (skipped, seats) = (0, 0);
            watch.Start();
            Entered = LetIn;
            find = _ => Task.FromResult(new WorldPlace { Url = "http://world.test" });
            signIn = _ => Task.FromResult("session");
            readBlocked = () => Task.FromResult(Enumerable.Empty<string>());
            hall = new Welcome
            {
                UserId = "me", ResumeToken = "first", Protocol = 1, Lobby = new Lobby { Id = "arcade-1", Capacity = 30 },
                Limits = new Limits { PositionIntervalMs = 100, WatchCabinets = 3 },
            };
            hall.Players.Add(new Player { UserId = "me", Number = 1, Nickname = "Don", Z = -4.8f, Gait = Gait.Standing, Rules = 1 });
            hall.Players.Add(new Player { UserId = "ka", Number = 2, Nickname = "Ka", Gait = Gait.Standing, Rules = 1 });
            for (uint id = 1; id <= 4; id++) hall.Cabinets.Add(new Cabinet { Id = id, Rev = 1, State = CabinetState.Idle });
            session = null;
        }

        [TearDown] public void TearDown() => session?.Dispose();

        void LetIn(FakeStream<ClientMessage, ServerMessage> stream, Enter enter)
        {
            var welcome = hall.Clone();
            welcome.Resumed = enter.ResumeToken == hall.ResumeToken;
            stream.Push(new ServerMessage { Welcome = welcome });
        }

        void Open(string id = "")
        {
            session = new WorldSession(new WorldServices
            {
                Find = cancel => find(cancel), Now = () => Now, Blocked = _ => readBlocked(),
                GameSession = (renew, _) => { sessions.Add(renew); return signIn(renew); },
                Open = address => line = new FakeLine(this),
            }, id);
            session.PlayerEntered += player => events.Add("+" + player.UserId);
            session.PlayerLeft += player => events.Add("-" + player.UserId);
            session.SeatGiven += ticket => events.Add("seat " + ticket.Ticket);
            session.Placed += pose => events.Add("placed " + pose.X + "," + pose.Z);
            session.EmoteShown += (userId, emote) => events.Add(userId + " emotes " + emote);
            session.Noticed += notice => events.Add(notice.Code);
            session.Closed += code => events.Add("closed " + code);
            session.Watch.Began += play => events.Add("begin " + play.CabinetId + " " + play.MatchId[..4]);
            session.Watch.Ended += play => events.Add("end " + play.CabinetId + " " + play.MatchId[..4]);
            session.Watch.Refused += (cabinet, code) => events.Add("refused " + cabinet + " " + code);
        }

        void Until(Func<bool> condition, string what)
        {
            var limit = Stopwatch.StartNew();
            while (!condition())
            {
                if (limit.Elapsed.TotalSeconds > 5) Assert.Fail(what + " (" + session.Status + " " + session.ClosedCode + "; " + string.Join(", ", events) + ")");
                Thread.Sleep(1);
                session.Update();
            }
        }

        void EnterHall()
        {
            Open();
            Until(() => session.Status == WorldStatus.Connected, "Never entered");
            events.Clear();
        }

        /// <summary>Entered, with the clock measured; from here on only what a test skips passes.</summary>
        void Hold()
        {
            EnterHall();
            Until(() => session.IsClockReady, "The clock was not measured");
            watch.Stop();
            // What the clocks' first trips had wrong is made up for.
            for (int i = 0; i < 50; i++) Pass(0.1);
        }

        void Pass(double seconds) { skipped += seconds; session.Update(); }

        /// <summary>The server says something, and it has been taken.</summary>
        void Say(ServerMessage message)
        {
            Hall.Push(message);
            Settle();
        }

        void Settle()
        {
            Hall.Push(new ServerMessage { Notice = new Notice { Code = "SETTLED" } });
            Until(() => events.Remove("SETTLED"), "The server's messages were not read");
        }

        void Show(Cabinet cabinet) => Say(new ServerMessage { Cabinet = cabinet });
        void Tell(params Player[] changed)
        {
            var roster = new Roster();
            roster.Changed.AddRange(changed);
            Say(new ServerMessage { Roster = roster });
        }

        /// <summary>The messages of a kind the player has sent on this connection: this many, waited for.</summary>
        List<T> Sent<T>(int count, Func<ClientMessage, T> part) where T : class
        {
            Until(() => Hall.Got(part).Count >= count, "Not " + count + " " + typeof(T).Name);
            Assert.That(Hall.Got(part), Has.Count.EqualTo(count), typeof(T).Name);
            return Hall.Got(part);
        }

        /// <summary>The connection is lost, and made again after `meanwhile`.</summary>
        void Lose(Action meanwhile)
        {
            int before = halls.Count;
            Hall.Break();
            Until(() => session.Status == WorldStatus.Reconnecting, "Never noticed");
            meanwhile();
            Until(() => halls.Count > before && session.Status == WorldStatus.Connected, "Never came back");
        }

        // ---------------------------------------------------------------- coming and going

        [Test]
        public void WhyAHallCannotBeEnteredIsSaid()
        {
            void Refused(string code, Action arrange, int tries = 1)
            {
                session?.Dispose();
                SetUp();
                arrange();
                Open("arcade-1");
                Until(() => session.Status == WorldStatus.Closed, "Never refused with " + code);
                Assert.That((session.ClosedCode, session.Lobby, halls.Count), Is.EqualTo((code, (Lobby)null, tries)));
                Assert.That(events, Is.EqualTo(new[] { "closed " + code }));
            }
            Refused("NOT_AVAILABLE", () => find = _ => throw new WorldException("NOT_AVAILABLE"), 0);
            Refused("SIGN_IN_REQUIRED", () => signIn = _ => throw new WorldException("SIGN_IN_REQUIRED"), 0);
            foreach (string code in new[] { "LOBBY_FULL", "UPDATE_REQUIRED", "REMOVED", "DRAINING" })
                Refused(code, () => Entered = (stream, _) => { stream.Push(ClosedWith(code)); stream.End(); });
            Refused("AUTH_REQUIRED", () => Entered = (stream, _) => stream.Break("AUTH_REQUIRED"), 2);
            Assert.That(sessions, Is.EqualTo(new[] { false, true }), "Traded for a new one once.");
            Refused("CONNECTION_LOST", () => Entered = (stream, _) => stream.Break(), 2);
            Assert.That(line.Disposed, Is.True);

            Entered = LetIn;
            Open("arcade-1");
            Until(() => session.Status == WorldStatus.Connected, "Never entered");
            var enter = Sent(1, m => m.Enter).Single();
            Assert.That((enter.Protocol, enter.Rules, enter.LobbyId, enter.ResumeToken), Is.EqualTo((WorldSession.Protocol, RemoteSession.Rules, "arcade-1", "")));
        }

        [Test]
        public void TheSitesAnswerNamesTheHalls()
        {
            var named = WorldServices.HallsOf(Json.Parse(@"{""url"":""https://x"",""lobbies"":[{""id"":""arcade-1"",""name"":""Arcade 1"",""capacity"":30,""online"":7},{""name"":""without an id""}]}"));
            Assert.That(named.Select(h => (h.Id, h.Name, h.Capacity, h.Online)), Is.EqualTo(new[] { ("arcade-1", "Arcade 1", 30, 7) }));
            Assert.That(WorldServices.HallsOf(Json.Parse(@"{""url"":""https://x""}")), Is.Empty);
        }

        [Test]
        public void WhoComesAndGoesIsKnownWithoutTheBlocked()
        {
            readBlocked = () => Task.FromResult<IEnumerable<string>>(new[] { "ka", "stranger" });
            Open();
            Until(() => events.Contains("-ka"), "The blocked one stayed");
            Assert.That(session.Players.Keys, Is.EqualTo(new[] { "me" }));
            Assert.That((session.Me.Nickname, session.Me.IsMe, session.IsBlocked("ka")), Is.EqualTo(("Don", true, true)));
            events.Clear();

            Tell(new Player { UserId = "kat", Nickname = "Kat" }, new Player { UserId = "stranger" });
            Assert.That(events, Is.EqualTo(new[] { "+kat" }));
            Say(new ServerMessage { Emote = new EmoteShown { UserId = "ka", Id = 1 } });
            Say(new ServerMessage { Emote = new EmoteShown { UserId = "kat", Id = 3 } });
            Tell(new Player { UserId = "kat", Nickname = "Kat", Away = true, CabinetId = 2, Seat = Seat._2P });
            var kat = session.Players["kat"];
            Assert.That((kat.IsAway, kat.CabinetId, kat.Seat), Is.EqualTo((true, 2u, 1)));
            Say(new ServerMessage { Roster = new Roster { Left = { "kat", "ka" } } });
            Assert.That(events, Is.EqualTo(new[] { "+kat", "kat emotes 3", "-kat" }));

            session.Leave();
            Until(() => session.Status == WorldStatus.Closed, "Never left");
            Assert.That((session.ClosedCode, line.Disposed), Is.EqualTo(("LEFT", true)));
        }

        [Test]
        public void ALostPlaceIsTakenBackAndWhatWasAskedIsAskedAgain()
        {
            EnterHall();
            var queued = new Cabinet { Id = 2, Rev = 5, Queue = { new QueueEntry { UserIds = { "ka" } }, new QueueEntry { UserIds = { "me" } } } };
            Show(queued);
            Assert.That((session.QueuedAt, session.Ahead), Is.EqualTo((2, 1)));
            Show(new Cabinet { Id = 2, Rev = 4 });
            Assert.That(session.QueuedAt, Is.EqualTo(2), "Older than what is known.");
            Say(new ServerMessage { Offer = new Offer { Id = 9, What = Offer.Types.What.Turn, CabinetId = 2, AnswerMs = 20000 } });
            Assert.That(session.OfferRemainingMs, Is.InRange(15000, 20000));

            hall.Cabinets[1] = queued;
            Lose(() =>
            {
                session.Answer(true, open: true);
                session.Dequeue();
                Assert.That(session.Offer, Is.Null);
            });
            Assert.That(Sent(1, m => m.Enter).Single().ResumeToken, Is.EqualTo("first"));
            Assert.That(line.Renewed, Is.EqualTo(1), "On another connection: that one may be dead.");
            Sent(1, m => m.Dequeue);
            Say(new ServerMessage { Offer = new Offer { Id = 9, CabinetId = 2, AnswerMs = 15000 } });
            var answer = Sent(1, m => m.OfferAnswer).Single();
            Assert.That((answer.OfferId, answer.Accept, answer.Open, session.Offer), Is.EqualTo((9ul, true, true, (Offer)null)), "Asked again, and answered long ago.");
            Assert.That(events, Is.Empty, "The place is what it was.");

            // One that is not answered runs out here too.
            Say(new ServerMessage { Offer = new Offer { Id = 10, CabinetId = 2, AnswerMs = 2000 } });
            Say(new ServerMessage { PartyInvite = new PartyInvite { Id = 11, FromUserId = "ka", CabinetId = 3, AnswerMs = 60000 } });
            Assert.That((session.Offer?.Id, session.Invite?.Id), Is.EqualTo(((ulong?)10, (ulong?)11)));
            Pass(5);
            Assert.That((session.Offer?.Id, session.Invite?.Id), Is.EqualTo(((ulong?)null, (ulong?)11)));
            session.AnswerParty(false);
            Assert.That((session.Invite, Sent(1, m => m.PartyAnswer).Single().InviteId), Is.EqualTo(((PartyInvite)null, 11ul)));

            // A turn that passed while the line was down: nobody else says so.
            Show(new Cabinet { Id = 2, Rev = 7 });
            Show(new Cabinet { Id = 2, Rev = 8, Queue = { new QueueEntry { UserIds = { "me" } } } });
            hall.Cabinets[1] = new Cabinet { Id = 2, Rev = 9 };
            events.Clear();
            Lose(() => { });
            Assert.That((session.QueuedAt, events.Single()), Is.EqualTo((0, "TURN_MISSED")));
        }

        /// <summary>The server is replaced: it says so, is away for a while, and knows nobody when it is back.</summary>
        [Test]
        public void AServerThatRestartsIsComeBackTo()
        {
            EnterHall();
            Say(new ServerMessage { Notice = new Notice { Code = "DRAINING" } });
            Assert.That((session.IsDraining, events.Single()), Is.EqualTo((true, "DRAINING")));
            session.Watch.Subscribe(1);
            Until(() => watches.Count == 1, "Not watched");
            Begin(1, Match, 1);
            Show(new Cabinet { Id = 1, Rev = 8, State = CabinetState.Playing, Queue = { new QueueEntry { UserIds = { "me" } } } });
            events.Clear();

            hall.ResumeToken = "second";
            hall.Players.RemoveAt(1);
            Entered = (stream, _) => stream.Break();
            Hall.Push(ClosedWith("DRAINING"));
            Hall.End();
            Until(() => session.Status == WorldStatus.Reconnecting, "Never noticed");
            Assert.That(halls, Has.Count.EqualTo(1), "Not at once.");
            for (int tries = 2; tries < 9; tries++) { skipped += 4; Until(() => halls.Count >= tries, "Not tried again"); }
            Assert.That(session.Status, Is.EqualTo(WorldStatus.Reconnecting));
            Entered = LetIn;
            skipped += 4;
            Until(() => session.Status == WorldStatus.Connected, "Never came back");
            Assert.That(events, Is.EqualTo(new[] { "-ka", "end 1 0123", "placed 0,-4.8", WorldSession.EnteredAnew }));
            Assert.That((session.IsDraining, session.QueuedAt, session.Cabinet(1).Rev), Is.EqualTo((false, 0, 1ul)), "The new one counts from the start.");

            // The play may still be on, when it was the player who was away for too long: all of it comes again.
            Until(() => watches.Count == 2 && Watching.Got(m => m.Subscribe).Count == 1, "Not asked for again");
            Assert.That(Watching.Got(m => m.Subscribe).Single().MatchId, Is.Empty);
            events.Clear();
            Begin(1, Match, 1);
            Until(() => session.Watch.PlayAt(1) is { Ended: false }, "The play that broke off stands in its way");
            Assert.That(events, Is.EqualTo(new[] { "begin 1 0123" }));
            Sync(1, 100, Batch(1, 1, 100, 20));
            Assert.That(session.Watch.PlayAt(1).Inputs[0].LastBatch, Is.EqualTo(1));

            // A minute without an answer is enough.
            Entered = (stream, _) => stream.Break();
            Hall.Break();
            Until(() => session.Status == WorldStatus.Reconnecting, "Never noticed");
            skipped += 61;
            Until(() => session.Status == WorldStatus.Closed, "Never gave up");
            Assert.That(session.ClosedCode, Is.EqualTo("CONNECTION_LOST"));
        }

        [TestCase("REPLACED"), TestCase("REMOVED")]
        public void WhoIsSentAwayStaysAway(string code)
        {
            EnterHall();
            Hall.Push(ClosedWith(code));
            Hall.End();
            Until(() => session.Status == WorldStatus.Closed, "Never closed");
            Assert.That((session.ClosedCode, halls.Count), Is.EqualTo((code, 1)));
        }

        // ---------------------------------------------------------------- walking

        [Test]
        public void TheOwnWayIsToldWhenItIsNewsAndNotTooOften()
        {
            Hold();
            for (int i = 0; i < 20; i++) { session.Move(new Vector2(i * 0.05f, -4.8f), 90, Gait.Walking); Pass(0.02); }
            session.Move(new Vector2(1, -4.8f), 90, Gait.Standing);
            for (int i = 0; i < 20; i++) Pass(0.1);
            Until(() => Hall.Got(m => m.Move).LastOrDefault()?.Gait == Gait.Standing, "Standing was not told");
            var moves = Hall.Got(m => m.Move);
            Assert.That(moves.Count, Is.InRange(4, 6), "Ten a second, and none for standing still.");
            Assert.That(moves[^1].X, Is.EqualTo(1f));

            // Taken back by the server: that is no news to it.
            Say(new ServerMessage { Placed = new Placed { X = 0.5f, Z = -4 } });
            Assert.That(events, Is.EqualTo(new[] { "placed 0.5,-4" }));
            session.Move(new Vector2(0.5f, -4), 0, Gait.Standing);
            Pass(1);

            // At a cabinet the place is the server's.
            Tell(new Player { UserId = "me", X = -4, Z = 3.4f, CabinetId = 1, Seat = Seat._1P });
            session.Move(new Vector2(0, 0), 0, Gait.Walking);
            Pass(1);
            session.Emote(1);
            Sent(1, m => m.Emote);
            Assert.That(Hall.Got(m => m.Move), Has.Count.EqualTo(moves.Count));
        }

        void Frame(double serverMs, float x, Gait gait = Gait.Walking, float yaw = 90)
            => Say(new ServerMessage { Positions = new Positions { ServerMs = serverMs, Moved = { new Position { Player = 2, X = x, Yaw = yaw, Gait = gait } } } });

        /// <summary>
        /// Somebody walks at 2.5 m/s, stops for a second, and walks on; one frame is lost. Drawn at 60 frames a
        /// second they never jump, never go back, and stand still where they stopped.
        /// </summary>
        [Test]
        public void TheOthersWalkEvenly()
        {
            Hold();
            var ka = session.Players["ka"];
            double start = session.ServerMsNow;
            // Where they are, by ms since the start.
            float Way(double ms) => (float)(2.5 / 1000 * (Math.Min(ms, 2000) + Math.Max(0, ms - 3000)));
            float before = 0, most = 0;
            int told = 0;
            for (int draw = 1; draw < 210; draw++)
            {
                Pass(1 / 60.0);
                double ms = draw * 1000 / 60.0;
                int frame = (int)(ms / 100);
                if (frame > told)
                {
                    told = frame;
                    // The server says nothing of who stands, after the one frame that says that they do.
                    if (frame != 8 && (frame <= 20 || frame > 30)) Frame(start + frame * 100, Way(frame * 100), frame == 20 ? Gait.Standing : Gait.Walking);
                }
                float x = ka.PoseAt(Now).X, speed = ka.SpeedAt(Now);
                Assert.That(x, Is.GreaterThanOrEqualTo(before - 0.0001f), "Back at " + ms);
                most = Math.Max(most, x - before);
                before = x;
                if (ms > 500 && ms < 700 || ms > 1500 && ms < 2000)
                {
                    Assert.That(x, Is.EqualTo(Way(ms - 150)).Within(0.02f), "A moment ago, at " + ms);
                    Assert.That(speed, Is.EqualTo(2.5f).Within(0.01f));
                }
                if (ms > 2500 && ms < 3100) Assert.That((x, speed), Is.EqualTo((5f, 0f)), "Standing at " + ms);
            }
            Assert.That(most, Is.LessThan(1.5f * 2.5f / 60), "In one frame, hardly more than they walk in one.");
            Assert.That(before, Is.EqualTo(Way(3483 - 150)).Within(0.05f), "They went on.");
        }

        [Test]
        public void AJumpIsAJumpAndATurnGoesTheShorterWay()
        {
            Hold();
            var ka = session.Players["ka"];
            double start = session.ServerMsNow;
            Frame(start + 100, 0, yaw: 350);
            Frame(start + 200, 0.2f, yaw: 10);
            for (int i = 0; i < 40; i++)
            {
                Pass(0.01);
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(ka.PoseAt(Now).Yaw, 0)), Is.LessThan(31), "Not round by the back.");
            }
            Frame(start + 400, 5, Gait.Standing);
            Assert.That((ka.PoseAt(Now).X, ka.SpeedAt(Now)), Is.EqualTo((5f, 0f)));
            Frame(start + 350, 4, Gait.Standing);
            Assert.That(ka.PoseAt(Now).X, Is.EqualTo(5f), "Older than the last.");

            // Another server has the numbers the other way round, and a frame of who has just left says nothing.
            (hall.ResumeToken, hall.Players[0].Number, hall.Players[1].Number) = ("second", 2, 1);
            hall.Players.Add(new Player { UserId = "kat", Number = 3 });
            Lose(() => skipped += 2);
            Frame(0, 8, Gait.Standing);
            Assert.That((ka.PoseAt(Now).X, session.Players["kat"].PoseAt(Now).X), Is.EqualTo((0f, 0f)), "That was the player here.");
            Say(new ServerMessage { Positions = new Positions { ServerMs = session.ServerMsNow, Moved = { new Position { Player = 1, X = 9 }, new Position { Player = 7, X = 9 } } } });
            Assert.That((ka.PoseAt(Now).X, session.Players["kat"].PoseAt(Now).X), Is.EqualTo((9f, 0f)));
        }

        // ---------------------------------------------------------------- the cabinets

        [Test]
        public void ACabinetsTimeGoesOnWithoutTheConnection()
        {
            EnterHall();
            Assert.That((session.Turn, session.RemainingMs(session.Cabinet(1))), Is.EqualTo(((ICabinetTurn)null, -1.0)));
            session.Sit(1, open: false);
            Say(new ServerMessage { SeatTicket = new SeatTicket { CabinetId = 1, Seat = Seat._1P, Ticket = "ticket" } });
            Assert.That(events, Is.EqualTo(new[] { "seat ticket" }));
            var turn = session.Turn;
            Tell(new Player { UserId = "me", CabinetId = 1, Seat = Seat._1P });
            var cabinet = new Cabinet { Id = 1, Rev = 2, State = CabinetState.Result, DeadlineMs = 1030000, ServerTimeMs = 1000000, SongsThisTurn = 2 };
            Show(cabinet);
            Assert.That((turn.SongsThisTurn, turn.SongsPerTurn, turn.MayPlayAgain), Is.EqualTo((2, 0, true)));
            Assert.That(turn.RemainingMs, Is.InRange(25000, 30000));
            cabinet = cabinet.Clone();
            (cabinet.Rev, cabinet.SongsPerTurn) = (3, 2);
            Show(cabinet);
            Assert.That(turn.MayPlayAgain, Is.False, "Somebody queues now.");

            Entered = (_, _) => { };
            Hall.Break();
            Until(() => session.Status == WorldStatus.Reconnecting && halls.Count == 2, "Never noticed");
            skipped += 9;
            session.Update();
            Assert.That((session.Turn, turn.SongsThisTurn), Is.EqualTo((turn, 2)));
            Assert.That(turn.RemainingMs, Is.InRange(15000, 21000));
            hall.Cabinets[0] = cabinet;
            hall.Players[0].CabinetId = 1;
            session.Stand();
            Entered = LetIn;
            skipped += 2;
            Until(() => session.Status == WorldStatus.Connected, "Never came back");
            Sent(1, m => m.Stand);
            Say(new ServerMessage { SeatTicket = new SeatTicket { CabinetId = 1, Seat = Seat._1P, Ticket = "ticket" } });
            Assert.That(events, Is.EqualTo(new[] { "seat ticket" }), "The same one, said again.");
            Say(new ServerMessage { SeatTicket = new SeatTicket { CabinetId = 1, Seat = Seat._1P, Ticket = "another" } });
            Assert.That(events, Is.EqualTo(new[] { "seat ticket" }), "They have stood up.");
            Tell(new Player { UserId = "me" });
            Assert.That(session.Turn, Is.Null);
        }

        [Test]
        public void ARoomWithoutItsChartHasNoSongYet()
        {
            Assert.That(WorldSession.SongOf(null), Is.Null);
            Assert.That(WorldSession.SongOf(new Room { Song = new Song { Source = "fanmade", ChartId = "a", Title = "A Song" } }), Is.Null);
        }

        [Test]
        public void ASeatUsesTheHallsServerAndConnection()
        {
            EnterHall();
            var services = session.SeatServices;
            Assert.That(services.FindServer(default).Result, Is.EqualTo(("http://world.test", RemoteSession.Protocol)));
            Assert.That(services.GameSession(false, default).Result, Is.EqualTo("session"));
            services.OpenStream("", "session", default);
            Assert.That((seats, line.Renewed), Is.EqualTo((1, 0)));
            services.OpenStream("", "session", default);
            Assert.That((seats, line.Renewed), Is.EqualTo((2, 1)), "The first was lost.");
        }

        // ---------------------------------------------------------------- watching

        void Begin(uint cabinet, string match, params int[] seated)
        {
            var room = new Room { MatchId = match, Phase = Phase.Playing };
            foreach (int seat in seated) room.Members.Add(new Member { Seat = (Seat)seat, UserId = "p" + seat });
            Watching.Push(new WatchEvent { Begin = new WatchBegin { CabinetId = cabinet, Room = room, StartServerMs = 5000, DelayMs = 1000, Rules = 1, Digest1P = "one" } });
            Until(() => session.Watch.PlayAt(cabinet)?.MatchId == match, "The play did not begin");
        }

        static SeatBatch Batch(int seat, uint number, double progress, params double[] times)
        {
            var batch = new InputBatch { MatchId = Match, Batch = number, ProgressMs = progress, Types_ = ByteString.CopyFrom(new byte[times.Length]) };
            batch.TimesMs.AddRange(times);
            return new SeatBatch { Seat = (Seat)seat, Batch = batch };
        }

        void Sync(uint cabinet, double sync, params SeatBatch[] batches)
        {
            var frame = new WatchFrame { CabinetId = cabinet, MatchId = Match, SyncMs = sync };
            frame.Batches.AddRange(batches);
            Watching.Push(new WatchEvent { Frame = frame });
            var play = session.Watch.PlayAt(cabinet);
            Until(() => play.SyncMs >= sync, "The frame was not taken");
        }

        void Seated(uint cabinet, int seat, SeatStatus.Types.State state)
            => Watching.Push(new WatchEvent { Seat = new SeatStatus { CabinetId = cabinet, MatchId = Match, Seat = (Seat)seat, State = state } });

        [Test]
        public void APlayIsWatchedAcrossALostStream()
        {
            EnterHall();
            Assert.That(watches, Is.Empty, "Only when something is watched.");
            Assert.That(session.Watch.Subscribe(2), Is.Null);
            Until(() => watches.Count == 1 && Watching.Got(m => m.Subscribe).Count == 1, "Not asked for");
            var asked = Watching.Got(m => m.Subscribe).Single();
            Assert.That((asked.CabinetId, asked.MatchId, asked.Have.Count), Is.EqualTo((2u, "", 0)));

            Begin(2, Match, 1, 2);
            var play = session.Watch.PlayAt(2);
            Assert.That((play.StartServerMs, play.DelayMs, play.Rules, play.Digests[0], play.Seats[1], play.SyncMs),
                Is.EqualTo((5000.0, 1000.0, 1, "one", SeatStatus.Types.State.Live, double.NegativeInfinity)));
            Sync(2, 90, Batch(1, 1, 100, 20, 60), Batch(2, 1, 90));
            Sync(2, 190, Batch(1, 2, 200, 150), Batch(2, 2, 190, 110));
            Assert.That(play.Inputs[0].Inputs.Select(input => input.Ms), Is.EqualTo(new[] { 20.0, 60, 150 }));
            Seated(2, 1, SeatStatus.Types.State.Stalled);
            Until(() => play.Seats[0] == SeatStatus.Types.State.Stalled, "Not told that 1P is stuck");

            // The stream breaks: the hall's does not, and what is held is not asked for again.
            Watching.Break();
            Until(() => watches.Count == 2 && Watching.Got(m => m.Subscribe).Count == 1, "Not asked for again");
            asked = Watching.Got(m => m.Subscribe).Single();
            Assert.That((asked.MatchId, asked.Have[0], asked.Have[1]), Is.EqualTo((Match, 2u, 2u)));
            Assert.That(session.Status, Is.EqualTo(WorldStatus.Connected));
            Begin(2, Match, 1, 2);
            Assert.That(session.Watch.PlayAt(2), Is.SameAs(play), "The same play goes on.");
            Until(() => play.Seats[0] == SeatStatus.Types.State.Live, "1P is stuck no longer: nothing says that they are");

            // 2P is stuck and 1P goes on alone; what 2P did meanwhile comes late and in one piece. Then 1P leaves.
            Seated(2, 2, SeatStatus.Types.State.Stalled);
            Sync(2, 300, Batch(1, 3, 300));
            Assert.That((play.Seats[1], play.Inputs[1].CompleteMs), Is.EqualTo((SeatStatus.Types.State.Stalled, 190.0)));
            Sync(2, 400, Batch(1, 4, 400), Batch(2, 3, 250, 200), Batch(2, 4, 400, 399));
            Seated(2, 1, SeatStatus.Types.State.Left);
            Seated(2, 2, SeatStatus.Types.State.Finished);
            Watching.Push(new WatchEvent { End = new WatchEnd { CabinetId = 2, MatchId = Match, Stats = { new SeatStats { Seat = Seat._2P, Stats = new PlayStats { Score = 7 } } } } });
            Until(() => play.Ended, "Never over");
            Assert.That((play.Inputs[1].LastBatch, play.Stats[0], play.Stats[1].Stats.Score, play.Faults), Is.EqualTo((4u, (SeatStats)null, 7, 0)));
            Assert.That((play.Inputs[0].IsWhole, play.Inputs[1].IsWhole), Is.EqualTo((false, true)), "Who left stays where they were.");

            string next = "f" + Match[1..];
            Begin(2, next, 1);
            Assert.That(session.Watch.PlayAt(2).Inputs[1], Is.Null, "Nobody plays there.");
            Assert.That(events, Is.EqualTo(new[] { "begin 2 0123", "end 2 0123", "begin 2 f123" }));
            session.Watch.Unsubscribe(2);
            Assert.That(session.Watch.PlayAt(2), Is.Null);
            Until(() => Watching.Got(m => m.Unsubscribe).Count == 1, "The server was not told");
        }

        [Test]
        public void WhatTheServerMustNotDoIsCounted()
        {
            EnterHall();
            session.Watch.Subscribe(1);
            Until(() => watches.Count == 1, "Not asked for");
            Begin(1, Match, 1);
            var play = session.Watch.PlayAt(1);
            Sync(1, 100, Batch(1, 1, 100));
            Sync(1, 200, Batch(1, 3, 200));
            Assert.That(play.Faults, Is.EqualTo(1), "Batch 2 is missing.");
            Watching.Push(new WatchEvent { Frame = new WatchFrame { CabinetId = 1, MatchId = Match, SyncMs = 150 } });
            Until(() => play.Faults == 2, "The sync point went back");
            Assert.That(play.SyncMs, Is.EqualTo(200));
        }

        [Test]
        public void ThreeCabinetsAreWatchedAtMost()
        {
            EnterHall();
            for (uint id = 1; id <= 4; id++) session.Watch.Subscribe(id);
            Assert.That(session.Watch.Cabinets, Is.EqualTo(new[] { 1u, 2u, 3u }));
            Until(() => watches.Count == 1 && Watching.Got(m => m.Subscribe).Count == 3, "Not asked for");
            Watching.Push(new WatchEvent { Refused = new WatchRefused { CabinetId = 2, Code = "RULES_MISMATCH" } });
            Until(() => events.Count == 2, "Not refused");
            Assert.That(events, Is.EqualTo(new[] { "refused 4 TOO_MANY_CABINETS", "refused 2 RULES_MISMATCH" }));
            Assert.That(session.Watch.Cabinets, Is.EqualTo(new[] { 1u, 3u }));
        }
    }
}

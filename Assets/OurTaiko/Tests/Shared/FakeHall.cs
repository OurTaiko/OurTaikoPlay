using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.World;
using OurTaiko.World.Proto;
using UnityEngine;
using InputBatch = OurTaiko.Remote.Proto.InputBatch;
using Member = OurTaiko.Remote.Proto.Member;
using Phase = OurTaiko.Remote.Proto.Phase;
using Seat = OurTaiko.Remote.Proto.Seat;
using Setup = OurTaiko.Remote.Proto.Setup;
using Song = OurTaiko.Remote.Proto.Song;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The hall of OurTaikoNet's cmd/world, as far as the game's tests need one: it answers what the player asks on the
    /// stream's threads. Fill makes it a full one, with plays that can be watched (Source for CabinetScreen).
    /// </summary>
    public sealed class FakeHall : IWorldLine, IWatchSource
    {
        sealed class Stream : ILiveStream<ClientMessage, ServerMessage>, ILiveStream<WatchRequest, WatchEvent>
        {
            readonly FakeHall hall;
            readonly SemaphoreSlim any = new SemaphoreSlim(0);
            readonly ConcurrentQueue<object> inbox = new ConcurrentQueue<object>();
            public Stream(FakeHall hall) => this.hall = hall;
            public void Put(object item) { inbox.Enqueue(item); any.Release(); }
            async Task<object> Next(CancellationToken cancel) { await any.WaitAsync(cancel); inbox.TryDequeue(out var next); return next; }
            public Task SendAsync(ClientMessage message) { lock (hall) hall.Take(this, message.Clone()); return Task.CompletedTask; }
            public Task SendAsync(WatchRequest message) { lock (hall) hall.Take(this, message.Clone()); return Task.CompletedTask; }
            async Task<ServerMessage> ILiveStream<ClientMessage, ServerMessage>.ReceiveAsync(CancellationToken cancel) => (ServerMessage)await Next(cancel);
            async Task<WatchEvent> ILiveStream<WatchRequest, WatchEvent>.ReceiveAsync(CancellationToken cancel) => (WatchEvent)await Next(cancel);
            public void Dispose() { }
        }

        /// <summary>No ticket is good here.</summary>
        sealed class NoSeat : IRemoteStream
        {
            bool said;
            public Task SendAsync(OurTaiko.Remote.Proto.ClientMessage message) => Task.CompletedTask;
            public Task<OurTaiko.Remote.Proto.ServerMessage> ReceiveAsync(CancellationToken cancel)
            {
                var answer = said ? null : new OurTaiko.Remote.Proto.ServerMessage { Closed = new OurTaiko.Remote.Proto.Closed { Code = "ROOM_NOT_FOUND" } };
                said = true;
                return Task.FromResult(answer);
            }
            public void Dispose() { }
        }

        readonly Stopwatch watch = Stopwatch.StartNew();
        readonly List<ClientMessage> received = new List<ClientMessage>();
        readonly HashSet<uint> watched = new HashSet<uint>();
        readonly Dictionary<uint, (double UntilMs, uint Batch)> sent = new Dictionary<uint, (double, uint)>();
        Stream line, watching;
        public readonly Welcome Welcome;
        /// <summary>By cabinet, what each of its players strikes.</summary>
        readonly Dictionary<uint, List<(double Ms, int Type)>[]> plays = new Dictionary<uint, List<(double, int)>[]>();
        /// <summary>What everybody plays, some two minutes of it.</summary>
        static readonly string Chart = "TITLE:Hall\nBPM:150\nOFFSET:0\nCOURSE:Oni\nLEVEL:8\nBALLOON:9,9,9,9,9,9,9,9,9,9,9,9\n#START\n0,\n"
            + string.Concat(Enumerable.Repeat("1020112010201120,\n1011201110112010,\n3000400030001120,\n1010202010102020,\n#GOGOSTART\n1121112111211121,\n1000500000080000,\n#GOGOEND\n1120112011201120,\n7000000080003000,\n", 10)) + "#END\n";

        public FakeHall()
        {
            Welcome = new Welcome
            {
                UserId = "me", ResumeToken = "token", Protocol = WorldSession.Protocol,
                Lobby = new Lobby { Id = "arcade-1", Scene = "arcade-1", Capacity = 30, MinX = -8.6f, MaxX = 8.6f, MinZ = -5.6f, MaxZ = 5.6f, SpawnZ = -4.8f },
                Limits = new Limits { WalkSpeed = 2.5f, RunSpeed = 4.5f, MaxSpeed = 6, PositionIntervalMs = 100, OfferMs = 20000, SongsPerTurn = 3, QueueLength = 20, WatchDelayMs = 1500, WatchCabinets = 3 },
            };
            Welcome.Players.Add(new Player { UserId = "me", Number = 1, Nickname = "Don", Z = -4.8f, Gait = Gait.Standing, Rules = 1 });
            for (uint id = 1; id <= 4; id++) Welcome.Cabinets.Add(new Cabinet { Id = id, Rev = 1, State = CabinetState.Idle });
        }

        public double NowMs => watch.Elapsed.TotalMilliseconds + 1000000;
        public ILiveStream<ClientMessage, ServerMessage> Connect(string session, CancellationToken cancel) { lock (this)
        {
            var stream = new Stream(this);
            if (IsDown) stream.Put(null);
            return line = stream;
        } }
        /// <summary>The way to the hall is lost, and stays so while this is true.</summary>
        public bool IsDown
        {
            get => isDown;
            set { lock (this) { isDown = value; if (value) line?.Put(null); } }
        }
        bool isDown;
        public ILiveStream<WatchRequest, WatchEvent> Watch(string session, CancellationToken cancel) { lock (this) return watching = new Stream(this); }
        IRemoteStream IWorldLine.Seat(string session, CancellationToken cancel) => new NoSeat();
        public void Renew(IDisposable lost) { }
        public void Dispose() { }

        public List<T> Got<T>(Func<ClientMessage, T> part) where T : class { lock (this) return received.Select(part).Where(p => p != null).ToList(); }
        public Cabinet Cabinet(uint id) => Welcome.Cabinets[(int)id - 1];
        public void Say(ServerMessage message) { lock (this) line.Put(message); }

        /// <summary>The test changes a cabinet, and the player is shown it.</summary>
        public void Change(uint id, Action<Cabinet> change)
        {
            lock (this)
            {
                var cabinet = Cabinet(id);
                change(cabinet);
                cabinet.Rev++; cabinet.ServerTimeMs = (long)NowMs;
                line?.Put(new ServerMessage { Cabinet = cabinet.Clone() });
            }
        }

        public void Come(Player player)
        {
            lock (this)
            {
                player.Number = (uint)Welcome.Players.Count + 1;
                Welcome.Players.Add(player);
                if (line == null) return;
                var roster = new Roster();
                roster.Changed.Add(player.Clone());
                line.Put(new ServerMessage { Roster = roster });
            }
        }

        /// <summary>Who has been moved, as the server says it every 100 ms, and what has been struck.</summary>
        public void Frame(Func<Player, bool> move)
        {
            lock (this)
            {
                var frame = new Positions { ServerMs = NowMs };
                foreach (var player in Welcome.Players)
                    if (player.UserId != "me" && player.CabinetId == 0 && move(player))
                        frame.Moved.Add(new Position { Player = player.Number, X = player.X, Z = player.Z, Yaw = player.Yaw, Gait = player.Gait });
                line.Put(new ServerMessage { Positions = frame });
                foreach (uint id in watched) SendPlay(id);
            }
        }

        void SendPlay(uint id)
        {
            var cabinet = Cabinet(id);
            double to = NowMs - cabinet.StartServerMs;
            var (from, batch) = sent[id];
            var frame = new WatchFrame { CabinetId = id, MatchId = cabinet.Room.MatchId, SyncMs = to };
            foreach (var member in cabinet.Room.Members)
            {
                var strikes = plays[id][member.Seat == Seat._2P ? 1 : 0].Where(strike => strike.Ms > from && strike.Ms <= to).ToList();
                var struck = new InputBatch { MatchId = cabinet.Room.MatchId, Batch = batch + 1, ProgressMs = to };
                struck.TimesMs.AddRange(strikes.Select(strike => strike.Ms));
                struck.Types_ = ByteString.CopyFrom(strikes.Select(strike => (byte)strike.Type).ToArray());
                frame.Batches.Add(new SeatBatch { Seat = member.Seat, Batch = struck });
            }
            sent[id] = (to, batch + 1);
            watching.Put(new WatchEvent { Frame = frame });
        }

        void Take(Stream from, WatchRequest message)
        {
            if (message.Clock != null) from.Put(new WatchEvent { Clock = new ClockPong { Id = message.Clock.Id, ServerMs = NowMs } });
            if (message.Unsubscribe != null) watched.Remove(message.Unsubscribe.CabinetId);
            if (message.Subscribe == null) return;
            uint id = message.Subscribe.CabinetId;
            var cabinet = Cabinet(id);
            if (!plays.ContainsKey(id)) return;
            watched.Add(id);
            sent[id] = (double.NegativeInfinity, 0);
            string digest = ChartDigest.Of(TjaParser.Parse(Chart, "Oni", "single"));
            var begin = new WatchBegin { CabinetId = id, Room = cabinet.Room.Clone(), StartServerMs = cabinet.StartServerMs, DelayMs = 1500, Rules = RemoteSession.Rules, Digest1P = digest };
            if (cabinet.Room.Members.Count > 1) begin.Digest2P = digest;
            from.Put(new WatchEvent { Begin = begin });
        }

        void Take(Stream from, ClientMessage message)
        {
            received.Add(message);
            if (message.Clock != null) from.Put(new ServerMessage { Clock = new ClockPong { Id = message.Clock.Id, ServerMs = NowMs } });
            if (message.Enter != null) from.Put(new ServerMessage { Welcome = Welcome.Clone() });
            if (message.Emote != null) from.Put(new ServerMessage { Emote = new EmoteShown { UserId = "me", Id = message.Emote.Id } });
            if (message.Leave != null) { from.Put(new ServerMessage { Closed = new Closed { Code = "LEFT" } }); from.Put(null); }
            if (message.Enqueue != null) Change(message.Enqueue.CabinetId, cabinet => { var entry = new QueueEntry(); entry.UserIds.Add("me"); cabinet.Queue.Add(entry); });
            if (message.Dequeue == null && message.OfferAnswer is not { Accept: false }) return;
            foreach (var cabinet in Welcome.Cabinets)
                if (cabinet.Queue.FirstOrDefault(entry => entry.UserIds.Contains("me")) is { } mine) Change(cabinet.Id, _ => cabinet.Queue.Remove(mine));
        }

        // ---------------------------------------------------------------- who is in it

        public static Player Somebody(string id, string name, float x, float z, float yaw) => new Player { UserId = id, Nickname = name, X = x, Z = z, Yaw = yaw, Gait = Gait.Standing, Rules = 1 };

        public static OurTaiko.Remote.Proto.Room RoomOf(string title, params (string Id, string Name)[] members)
        {
            var room = new OurTaiko.Remote.Proto.Room { MatchId = Guid.NewGuid().ToString("N"), Song = new Song { Source = "fanmade", ChartId = "x", Title = title } };
            for (int i = 0; i < members.Length; i++) room.Members.Add(new Member { Seat = i == 0 ? Seat._1P : Seat._2P, UserId = members[i].Id, Nickname = members[i].Name, Connected = true, Setup = new Setup { Course = "Oni", Side = "single", DifficultyId = 1, Level = 8, Speed = PlayOptions.DefaultSpeed } });
            return room;
        }

        /// <summary>Somebody at a cabinet's drum, 1P or 2P.</summary>
        public void Sit(string id, string name, uint cabinet, int seat)
        {
            var stand = HallPlan.Stand((int)cabinet, seat);
            var player = Somebody(id, name, stand.x, stand.z, HallPlan.StandYaw(seat));
            player.CabinetId = cabinet; player.Seat = seat == 1 ? Seat._1P : Seat._2P;
            Come(player);
        }

        static readonly string[] Names = { "カツ", "どんだー", "Miko", "太鼓侍", "はなび", "りんご飴", "Tetsu", "ハチマキ", "さくら", "Kuma", "まめしば", "ゆず", "Nagi", "そら", "たいやき", "Rin", "モカ", "あずき", "Taro", "ひなた", "ラムネ", "Leo", "すず", "Yuki" };
        readonly System.Random random = new System.Random(4);
        readonly HashSet<string> walkers = new HashSet<string>();

        /// <summary>As full as it gets: plays at the first two cabinets with somebody queueing, two who choose a song at the last, and the rest about the floor.</summary>
        public void Fill()
        {
            for (int i = 0; i < Names.Length; i++)
            {
                Come(Somebody("p" + i, Names[i], (float)random.NextDouble() * 13 - 6.5f, (float)random.NextDouble() * 7 - 4.6f, random.Next(360)));
                if (random.Next(3) == 0) walkers.Add("p" + i);
            }
            Sit("a1", "ドン・キング", 1, 1);
            Sit("b1", "Mikan", 2, 1);
            Sit("b2", "ぽんず", 2, 2);
            Sit("c1", "Haru", 4, 1);
            Sit("c2", "ナツ", 4, 2);
            Play(1, "天ノ弱", ("a1", "ドン・キング"));
            Play(2, "千本桜", ("b1", "Mikan"), ("b2", "ぽんず"));
            Cabinet(4).State = CabinetState.Choosing;
            Cabinet(4).Room = RoomOf("", ("c1", "Haru"), ("c2", "ナツ"));
            foreach (string id in new[] { "p1", "p2" }) { var entry = new QueueEntry(); entry.UserIds.Add(id); Cabinet(2).Queue.Add(entry); }
        }

        void Play(uint id, string title, params (string, string)[] members)
        {
            var cabinet = Cabinet(id);
            cabinet.State = CabinetState.Playing; cabinet.Room = RoomOf(title, members);
            cabinet.StartServerMs = NowMs - 3000; cabinet.WatchDelayMs = 1500; cabinet.SongsThisTurn = 2; cabinet.SongsPerTurn = 3;
            var chart = TjaParser.Parse(Chart, "Oni", "single");
            plays[id] = new[] { RemoteTrialPartner.Play(chart, (int)id), RemoteTrialPartner.Play(chart, (int)id + 7) };
        }

        SongDefinition IWatchSource.Find(Song song) => null;
        Task<string> IWatchSource.LoadAsync(Song song, CancellationToken cancel) => Task.FromResult(Chart);
        Task<SongAudio> IWatchSource.OpenMusicAsync(Song song, double from, CancellationToken cancel) => Task.FromResult<SongAudio>(null);
        void IWatchSource.Dress(RemotePartner partner, Phase phase) { }

        /// <summary>A tenth of a second of everybody's walking about: a third of them does.</summary>
        public void Walk() => Frame(player =>
        {
            if (!walkers.Contains(player.UserId)) return false;
            player.Yaw += (float)random.NextDouble() * 24 - 12;
            if (Mathf.Abs(player.X) > 7 || player.Z > 2.6f || player.Z < -5) player.Yaw = Mathf.Atan2(-player.X, -1 - player.Z) * Mathf.Rad2Deg;
            player.X += Mathf.Sin(player.Yaw * Mathf.Deg2Rad) * 0.15f; player.Z += Mathf.Cos(player.Yaw * Mathf.Deg2Rad) * 0.15f;
            player.Gait = Gait.Walking;
            return true;
        });
    }
}

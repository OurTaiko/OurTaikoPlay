using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Grpc.Core;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.World.Proto;

namespace OurTaiko.World
{
    /// <summary>
    /// Something the player should be told about the hall or its connection. Code is the server's
    /// (LOBBY_FULL, REMOVED, …), the site's (WorldModeration) or this client's own (WorldSession.ClosedCode
    /// lists them).
    /// </summary>
    public sealed class WorldException : Exception
    {
        public WorldException(string code, Exception inner = null) : base(code, inner) { Code = code; }
        public string Code { get; }
        /// <summary>As SiteRooms and GrpcStream make them.</summary>
        internal static Exception Of(string code, Exception inner) => new WorldException(code, inner);
        internal static string CodeOf(Exception failure) => failure is WorldException known ? known.Code : "CONNECTION_LOST";
    }

    /// <summary>
    /// The way to one world server: its three streams, each signed in with a game session, on one
    /// connection. Streams are opened on workers.
    /// </summary>
    public interface IWorldLine : IDisposable
    {
        ILiveStream<ClientMessage, ServerMessage> Connect(string session, CancellationToken cancel);
        IRemoteStream Seat(string session, CancellationToken cancel);
        ILiveStream<WatchRequest, WatchEvent> Watch(string session, CancellationToken cancel);
        /// <summary>
        /// One of its streams was lost, and the connection that was on may be dead without knowing it: those opened
        /// from now on get a new one, and those still open keep theirs. The streams of one connection are lost
        /// together and share the next one again.
        /// </summary>
        void Renew(IDisposable lost);
    }

    /// <summary>
    /// The gRPC side of world mode: OurTaikoNet's service ourtaiko.world.v1.World
    /// (proto/ourtaiko/world/v1/world.proto there, from which Proto/World.cs is generated).
    /// </summary>
    public sealed class WorldTransport : IWorldLine
    {
        const string Service = "ourtaiko.world.v1.World";

        readonly string address;
        readonly object sync = new object();
        /// <summary>The connection each stream is on.</summary>
        readonly ConditionalWeakTable<object, GrpcLine> lines = new ConditionalWeakTable<object, GrpcLine>();
        GrpcLine line;
        bool disposed;

        public WorldTransport(string address) => this.address = address;

        GrpcLine Line
        {
            get
            {
                lock (sync)
                {
                    if (disposed) throw new ObjectDisposedException(nameof(WorldTransport));
                    return line ??= new GrpcLine(address, RemoteTransport.MaxSendBytes);
                }
            }
        }

        public ILiveStream<ClientMessage, ServerMessage> Connect(string session, CancellationToken cancel)
            => On(Line, line => new Stream<ClientMessage, ServerMessage>(line, "Connect", session, cancel));
        public IRemoteStream Seat(string session, CancellationToken cancel)
            => On(Line, line => RemoteTransport.OpenGrpc(line, Service, "Seat", session, cancel));
        public ILiveStream<WatchRequest, WatchEvent> Watch(string session, CancellationToken cancel)
            => On(Line, line => new Stream<WatchRequest, WatchEvent>(line, "Watch", session, cancel));

        T On<T>(GrpcLine line, Func<GrpcLine, T> open) where T : class
        {
            var stream = open(line);
            lines.Add(stream, line);
            return stream;
        }

        public void Renew(IDisposable lost)
        {
            lock (sync)
            {
                if (lost != null && lines.TryGetValue(lost, out var of) && of == line) LetGo();
            }
        }

        void LetGo()
        {
            line?.Dispose();
            line = null;
        }

        public void Dispose()
        {
            lock (sync)
            {
                disposed = true;
                LetGo();
            }
        }

        sealed class Stream<TSend, TReceive> : GrpcStream<TSend, TReceive>
            where TSend : class, Google.Protobuf.IMessage<TSend>, new() where TReceive : class, Google.Protobuf.IMessage<TReceive>, new()
        {
            public Stream(GrpcLine line, string method, string session, CancellationToken cancel) : base(line, Service, method, session, "World", Fail, cancel) { }

            /// <summary>As RemoteTransport's: a server without room for more streams.</summary>
            static Exception Fail(string code, Exception error)
                => WorldException.Of(error is RpcException { StatusCode: StatusCode.ResourceExhausted } call && call.Status.Detail == "SERVER_FULL" ? "SERVER_FULL" : code, error);
        }
    }

    /// <summary>What the Connect and Watch streams have in common: the time asked every 5 s, and an end after 15 s of silence (world.proto).</summary>
    abstract class WorldMessages<TSend, TReceive> : LiveMessages<TSend, TReceive>
    {
        public override string Tag => "World";
        public override double PingSeconds => 5;
        public override double SilenceSeconds => 15;
        public override Exception Lost(Exception inner) => new WorldException("CONNECTION_LOST", inner);
    }

    sealed class HallMessages : WorldMessages<ClientMessage, ServerMessage>
    {
        public static readonly HallMessages Shared = new HallMessages();

        /// <summary>The hall's clock is what everything is shown by, so it is measured at once.</summary>
        public override int FastPings => 8;

        public override ClientMessage Ping(uint id) => new ClientMessage { Clock = new ClockPing { Id = id } };
        public override bool IsPing(ClientMessage message, out uint id)
        {
            id = message.Clock?.Id ?? 0;
            return message.KindCase == ClientMessage.KindOneofCase.Clock;
        }
        public override bool IsPong(ServerMessage message, out uint id, out double serverMs)
        {
            (id, serverMs) = (message.Clock?.Id ?? 0, message.Clock?.ServerMs ?? 0);
            return message.KindCase == ServerMessage.KindOneofCase.Clock;
        }
    }

    sealed class WatchMessages : WorldMessages<WatchRequest, WatchEvent>
    {
        public static readonly WatchMessages Shared = new WatchMessages();

        /// <summary>A cabinet nobody plays at is answered with nothing.</summary>
        public override bool PingsAfterFirstAnswer => false;

        public override WatchRequest Ping(uint id) => new WatchRequest { Clock = new ClockPing { Id = id } };
        public override bool IsPing(WatchRequest message, out uint id)
        {
            id = message.Clock?.Id ?? 0;
            return message.KindCase == WatchRequest.KindOneofCase.Clock;
        }
        public override bool IsPong(WatchEvent message, out uint id, out double serverMs)
        {
            (id, serverMs) = (message.Clock?.Id ?? 0, message.Clock?.ServerMs ?? 0);
            return message.KindCase == WatchEvent.KindOneofCase.Clock;
        }
    }
}

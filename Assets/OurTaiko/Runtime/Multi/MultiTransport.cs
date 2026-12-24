using System;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Multi.Proto;
using OurTaiko.Online;

namespace OurTaiko.Multi
{
    /// <summary>
    /// Something the player should be told about a room or its connection. Code is the server's
    /// (ROOM_FULL, KICKED, …) or this client's own; MultiText.Describe gives its text.
    /// </summary>
    public sealed class MultiException : Exception
    {
        public MultiException(string code, Exception inner = null) : base(code, inner) { Code = code; }
        public string Code { get; }
    }

    /// <summary>One open stream to the room server: messages out, messages in.</summary>
    public interface IMultiLink : IDisposable
    {
        Task SendAsync(ClientMessage message);
        /// <summary>The next message; null once the server has ended the stream.</summary>
        Task<ServerMessage> ReceiveAsync(CancellationToken cancel);
    }

    /// <summary>
    /// The gRPC side of マルチ演奏: OurTaikoNet's room server's one bidirectional call,
    /// ourtaiko.multiplay.v1.MultiEnso/Connect, on a GrpcStream (the proto is OurTaikoNet's
    /// proto/ourtaiko/multiplay/v1/multiplay.proto; Proto/Multiplay.cs is generated from it).
    /// </summary>
    public static class MultiTransport
    {
        /// <summary>
        /// Opens a stream to the server at an address, signed in with a game session. Tests put a
        /// room server of their own here.
        /// </summary>
        public static Func<string, string, CancellationToken, IMultiLink> Open { get; set; } = OpenGrpc;

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Open = OpenGrpc;

        /// <summary>The real link: the Connect call, the game session as its bearer token.</summary>
        public static IMultiLink OpenGrpc(string address, string session, CancellationToken cancel) => new GrpcLink(address, session, cancel);

        sealed class GrpcLink : GrpcStream<ClientMessage, ServerMessage>, IMultiLink
        {
            public GrpcLink(string address, string session, CancellationToken cancel)
                : base("ourtaiko.multiplay.v1.MultiEnso", address, session, "Multi", (code, error) => new MultiException(code, error), cancel) { }
        }
    }
}

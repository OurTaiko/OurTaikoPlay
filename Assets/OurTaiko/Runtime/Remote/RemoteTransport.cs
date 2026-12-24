using System;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using OurTaiko.Online;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Remote
{
    /// <summary>
    /// Something the player should be told about remote two-player play or its connection. Code is the
    /// server's (ROOM_FULL, PARTNER_LEFT, …) or this client's own (RemoteSession.ClosedCode lists them).
    /// </summary>
    public sealed class RemoteException : Exception
    {
        public RemoteException(string code, Exception inner = null) : base(code, inner) { Code = code; }
        public string Code { get; }
        /// <summary>As SiteRooms and GrpcStream make them.</summary>
        internal static Exception Of(string code, Exception inner) => new RemoteException(code, inner);
    }

    /// <summary>One open stream to the server: messages out, messages in. Used from worker threads only (RemoteConnection).</summary>
    public interface IRemoteStream : IDisposable
    {
        Task SendAsync(ClientMessage message);
        /// <summary>The next message; null once the server has ended the stream.</summary>
        Task<ServerMessage> ReceiveAsync(CancellationToken cancel);
    }

    /// <summary>
    /// The gRPC side of remote two-player play: OurTaikoNet's one bidirectional call
    /// ourtaiko.duo.v1.Duo/Connect (proto/ourtaiko/duo/v1/duo.proto there, from which Proto/Duo.cs is
    /// generated) on a GrpcStream.
    /// </summary>
    public static class RemoteTransport
    {
        /// <summary>Opens a stream to the server at an address, signed in with a game session.</summary>
        public static IRemoteStream OpenGrpc(string address, string session, CancellationToken cancel) => new Stream(address, session, cancel);

        sealed class Stream : GrpcStream<ClientMessage, ServerMessage>, IRemoteStream
        {
            public Stream(string address, string session, CancellationToken cancel)
                // `prepared` names every note ランダム flipped: the server takes 512 KB for it.
                : base("ourtaiko.duo.v1.Duo", address, session, "Remote", Fail, cancel, maxSendBytes: 512 * 1024) { }

            /// <summary>The server has no room left: the same status as for a client it cannot keep up with, told apart by its detail.</summary>
            static Exception Fail(string code, Exception error)
                => RemoteException.Of(error is RpcException { StatusCode: StatusCode.ResourceExhausted } call && call.Status.Detail == "SERVER_FULL" ? "SERVER_FULL" : code, error);
        }
    }
}

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Net.Http;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;

namespace OurTaiko.Online
{
    /// <summary>One open bidirectional stream, as those who talk over it see it: a GrpcStream, or a test's own.</summary>
    public interface ILiveStream<TSend, TReceive> : IDisposable
    {
        Task SendAsync(TSend message);
        /// <summary>The next message; null once the server has ended the stream.</summary>
        Task<TReceive> ReceiveAsync(CancellationToken cancel);
    }

    /// <summary>
    /// One HTTP/2 connection to a server of the site, which one or several streams share. gRPC needs
    /// HTTP/2, which Unity's own HttpClient (and so OurTaikoHttpClient) does not speak, so the handler is
    /// YetAnotherHttpHandler (native, every platform the game builds for), under the game's User-Agent.
    /// The connection is made with the first stream. It closes once its maker has let go of it (Dispose)
    /// and the last stream on it is over; streams are opened and closed on any thread.
    /// </summary>
    public sealed class GrpcLine : IDisposable
    {
        readonly GrpcChannel channel;
        readonly object sync = new object();
        int holders = 1;
        bool released;

        public GrpcLine(string address, int maxSendBytes = 64 * 1024)
        {
            var uri = new Uri(address);
            var handler = new YetAnotherHttpHandler
            {
                // Plain http:// (a local server) is HTTP/2 without TLS; https:// negotiates h2 by ALPN.
                Http2Only = uri.Scheme == Uri.UriSchemeHttp,
                Http2KeepAliveInterval = TimeSpan.FromSeconds(20),
                Http2KeepAliveTimeout = TimeSpan.FromSeconds(10),
                Http2KeepAliveWhileIdle = true,
            };
            channel = GrpcChannel.ForAddress(uri, new GrpcChannelOptions
            {
                HttpHandler = new OurTaikoHttpClient.UserAgentHandler(handler),
                DisposeHttpClient = true,
                MaxReceiveMessageSize = 1024 * 1024,
                MaxSendMessageSize = maxSendBytes,
            });
        }

        /// <summary>For one more stream, which Leaves when it is over.</summary>
        internal CallInvoker Join()
        {
            lock (sync)
            {
                if (holders == 0) throw new ObjectDisposedException(nameof(GrpcLine));
                holders++;
            }
            return channel.CreateCallInvoker();
        }

        internal void Leave()
        {
            lock (sync) if (--holders > 0) return;
            try { channel.Dispose(); } catch (Exception error) { Log.Debug("Online", "Closing a gRPC channel: " + error.Message); }
        }

        /// <summary>No more streams will be opened; those that are open go on.</summary>
        public void Dispose()
        {
            lock (sync)
            {
                if (released) return;
                released = true;
            }
            Leave();
        }
    }

    /// <summary>
    /// One bidirectional gRPC call to a server of the site, signed in with a game session as its bearer
    /// token: what マルチ演奏 (MultiTransport) and remote two-player play (RemoteTransport) connect with,
    /// each stream on a connection of its own, and world mode (WorldTransport), whose three share one.
    /// There are no generated clients, the method is declared here from its two message types.
    /// </summary>
    public class GrpcStream<TSend, TReceive> : ILiveStream<TSend, TReceive>
        where TSend : class, IMessage<TSend>, new() where TReceive : class, IMessage<TReceive>, new()
    {
        static readonly Marshaller<TSend> SendMarshaller = Marshallers.Create(message => message.ToByteArray(), new MessageParser<TSend>(() => new TSend()).ParseFrom);
        static readonly Marshaller<TReceive> ReceiveMarshaller = Marshallers.Create(message => message.ToByteArray(), new MessageParser<TReceive>(() => new TReceive()).ParseFrom);

        readonly string tag;
        readonly Func<string, Exception, Exception> fail;
        readonly GrpcLine line;
        readonly AsyncDuplexStreamingCall<TSend, TReceive> call;
        int disposed;

        /// <summary>A stream on a connection of its own, to the service's one method, Connect.</summary>
        /// <param name="service">The service's full name ("ourtaiko.multiplay.v1.MultiEnso").</param>
        /// <param name="tag">What the log says the stream is of.</param>
        /// <param name="fail">The exception for a failed call, by its code (CodeOf).</param>
        protected GrpcStream(string service, string address, string session, string tag, Func<string, Exception, Exception> fail, CancellationToken cancel,
            int maxSendBytes = 64 * 1024)
            : this(new GrpcLine(address, maxSendBytes), service, "Connect", session, tag, fail, cancel) => line.Dispose();

        /// <summary>A stream on a connection it shares with others.</summary>
        protected GrpcStream(GrpcLine line, string service, string method, string session, string tag, Func<string, Exception, Exception> fail, CancellationToken cancel)
        {
            this.tag = tag;
            this.fail = fail;
            this.line = line;
            var called = new Method<TSend, TReceive>(MethodType.DuplexStreaming, service, method, SendMarshaller, ReceiveMarshaller);
            var headers = new Metadata { { "authorization", "Bearer " + session } };
            var invoker = line.Join();
            try { call = invoker.AsyncDuplexStreamingCall(called, null, new CallOptions(headers, cancellationToken: cancel)); }
            catch { line.Leave(); throw; }
        }

        public async Task SendAsync(TSend message)
        {
            try { await call.RequestStream.WriteAsync(message); }
            catch (RpcException error) { throw fail(CodeOf(error), error); }
        }

        /// <summary>The next message; null once the server has ended the stream.</summary>
        public async Task<TReceive> ReceiveAsync(CancellationToken cancel)
        {
            try { return await call.ResponseStream.MoveNext(cancel) ? call.ResponseStream.Current : null; }
            catch (RpcException error) when (error.StatusCode == StatusCode.Cancelled && cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
            catch (RpcException error) { throw fail(CodeOf(error), error); }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { call.Dispose(); } catch (Exception error) { Log.Debug(tag, "Closing the call: " + error.Message); }
            line.Leave();
        }

        /// <summary>
        /// What a failed call means: the server's status codes that mean something to the player; the
        /// rest is the connection.
        /// </summary>
        static string CodeOf(RpcException error)
        {
            switch (error.StatusCode)
            {
                case StatusCode.Unauthenticated: return "AUTH_REQUIRED";
                case StatusCode.PermissionDenied: return "BANNED";
                case StatusCode.ResourceExhausted: return "TOO_MANY_MESSAGES";
                case StatusCode.Unimplemented: return "NOT_AVAILABLE";
                case StatusCode.Unavailable when error.Status.Detail == "AUTH_UNAVAILABLE": return "AUTH_UNAVAILABLE";
                default: return "CONNECTION_LOST";
            }
        }
    }
}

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
    /// <summary>
    /// One bidirectional gRPC call to a server of the site, on a channel of its own and signed in with
    /// a game session as its bearer token: what マルチ演奏 (MultiTransport) and remote two-player play
    /// (RemoteTransport) both connect with. There are no generated clients, the method is declared
    /// here from its two message types. gRPC needs HTTP/2, which Unity's own HttpClient (and so
    /// OurTaikoHttpClient) does not speak, so the handler is YetAnotherHttpHandler (native, every
    /// platform the game builds for), under the game's User-Agent.
    /// </summary>
    public class GrpcStream<TSend, TReceive> : IDisposable
        where TSend : class, IMessage<TSend>, new() where TReceive : class, IMessage<TReceive>, new()
    {
        static readonly Marshaller<TSend> SendMarshaller = Marshallers.Create(message => message.ToByteArray(), new MessageParser<TSend>(() => new TSend()).ParseFrom);
        static readonly Marshaller<TReceive> ReceiveMarshaller = Marshallers.Create(message => message.ToByteArray(), new MessageParser<TReceive>(() => new TReceive()).ParseFrom);

        readonly string tag;
        readonly Func<string, Exception, Exception> fail;
        readonly GrpcChannel channel;
        readonly AsyncDuplexStreamingCall<TSend, TReceive> call;

        /// <param name="service">The service's full name ("ourtaiko.multiplay.v1.MultiEnso"); its method is Connect.</param>
        /// <param name="tag">What the log says the stream is of.</param>
        /// <param name="fail">The exception for a failed call, by its code (CodeOf).</param>
        protected GrpcStream(string service, string address, string session, string tag, Func<string, Exception, Exception> fail, CancellationToken cancel,
            int maxSendBytes = 64 * 1024)
        {
            this.tag = tag;
            this.fail = fail;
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
            var method = new Method<TSend, TReceive>(MethodType.DuplexStreaming, service, "Connect", SendMarshaller, ReceiveMarshaller);
            var headers = new Metadata { { "authorization", "Bearer " + session } };
            call = channel.CreateCallInvoker().AsyncDuplexStreamingCall(method, null, new CallOptions(headers, cancellationToken: cancel));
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
            try { call.Dispose(); } catch (Exception error) { Log.Debug(tag, "Closing the call: " + error.Message); }
            try { channel.Dispose(); } catch (Exception error) { Log.Debug(tag, "Closing the channel: " + error.Message); }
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

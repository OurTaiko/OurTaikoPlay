using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Remote
{
    /// <summary>
    /// One stream to the server, worked by threads of its own: a message is written as soon as it is given,
    /// arrivals are stamped where they arrive and not in the frame that looks at them, and the clock is
    /// measured, even while the main thread is busy loading a song. The session gives and takes messages on
    /// the main thread; opening and closing, which can block, happen on the workers too.
    /// </summary>
    sealed class RemoteConnection : IDisposable
    {
        const double FastPingSeconds = 0.2, PingSeconds = 1;
        const int FastPings = 8;
        /// <summary>
        /// With a ping every second a line that is silent this long is dead. HTTP/2's own keep-alive would
        /// take up to 30 s to say so, twice as long as the server keeps a place.
        /// </summary>
        const double SilenceSeconds = 6;
        const int TickMs = 100;

        readonly ConcurrentQueue<(ServerMessage Message, double At)> inbox = new ConcurrentQueue<(ServerMessage, double)>();
        readonly ConcurrentQueue<ClientMessage> outbox = new ConcurrentQueue<ClientMessage>();
        readonly SemaphoreSlim written = new SemaphoreSlim(0);
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        readonly RemoteClock clock;
        readonly Func<double> now;
        volatile bool answered, ended;
        int heard;
        Exception failure;

        /// <summary>Opens the stream and sends `first`, which must be the join.</summary>
        public RemoteConnection(Func<CancellationToken, IRemoteStream> open, ClientMessage first, RemoteClock clock, Func<double> now)
        {
            this.clock = clock;
            this.now = now;
            Send(first);
            _ = Task.Run(() => RunAsync(open));
        }

        /// <summary>Queues a message; they are written one at a time, in order.</summary>
        public void Send(ClientMessage message)
        {
            outbox.Enqueue(message);
            written.Release();
        }

        /// <summary>The next message that has arrived and when it did (GameTimeline.AudioNow).</summary>
        public bool TryTake(out ServerMessage message, out double at)
        {
            bool any = inbox.TryDequeue(out var item);
            (message, at) = item;
            return any;
        }

        /// <summary>The stream is over and everything that came over it has been taken.</summary>
        public bool HasEnded => ended && inbox.IsEmpty;
        /// <summary>Why it ended; null when the server ended it.</summary>
        public Exception Failure => failure;

        public void Dispose()
        {
            cancel.Cancel();
        }

        async Task RunAsync(Func<CancellationToken, IRemoteStream> open)
        {
            IRemoteStream stream = null;
            try
            {
                stream = open(cancel.Token);
                _ = WriteAsync(stream);
                _ = PingAsync();
                while (true)
                {
                    var message = await stream.ReceiveAsync(cancel.Token);
                    double at = now();
                    if (message == null) break;
                    Interlocked.Increment(ref heard);
                    answered = true;
                    if (message.KindCase == ServerMessage.KindOneofCase.Clock) clock.Answered(message.Clock.Id, message.Clock.ServerMs, at);
                    else inbox.Enqueue((message, at));
                }
            }
            // A line found silent, or closed by the session, was cancelled: the reason is there already.
            catch (Exception error) { Interlocked.CompareExchange(ref failure, error, null); }
            finally
            {
                ended = true;
                cancel.Cancel();
                stream?.Dispose();
            }
        }

        async Task WriteAsync(IRemoteStream stream)
        {
            try
            {
                while (true)
                {
                    await written.WaitAsync(cancel.Token);
                    if (!outbox.TryDequeue(out var message)) continue;
                    if (message.KindCase == ClientMessage.KindOneofCase.Clock) clock.Sent(message.Clock.Id, now());
                    await stream.SendAsync(message);
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            // The stream is broken: reading it says why, or its silence ends it.
            catch (Exception error) { if (!cancel.IsCancellationRequested) Log.Warn("Remote", "Send failed: " + error.Message); }
        }

        /// <summary>Pings from the server's first answer on (nothing may come before the join), and listens for silence.</summary>
        async Task PingAsync()
        {
            try
            {
                int pings = 0, lastHeard = 0;
                double silent = 0, sincePing = double.PositiveInfinity, last = now();
                while (true)
                {
                    await Task.Delay(TickMs, cancel.Token);
                    double at = now(), passed = at - last;
                    last = at;
                    if (!answered) continue;
                    sincePing += passed;
                    if (sincePing >= (pings < FastPings ? FastPingSeconds : PingSeconds))
                    {
                        sincePing = 0;
                        pings++;
                        Send(new ClientMessage { Clock = new ClockPing { Id = clock.NextId() } });
                    }
                    // A tick that took long was the whole game standing still (a phone put it away), not the line.
                    silent = heard != lastHeard ? 0 : silent + Math.Min(passed, TickMs * 5 / 1000.0);
                    lastHeard = heard;
                    if (silent < SilenceSeconds) continue;
                    Interlocked.CompareExchange(ref failure, new RemoteException("CONNECTION_LOST", new TimeoutException("Nothing heard for " + SilenceSeconds + " s")), null);
                    cancel.Cancel();
                    return;
                }
            }
            catch (OperationCanceledException) { }
        }
    }
}

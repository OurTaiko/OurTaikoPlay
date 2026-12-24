using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;

namespace OurTaiko.Remote
{
    /// <summary>What a LiveConnection's kind of messages is like, and how often it says something.</summary>
    abstract class LiveMessages<TSend, TReceive>
    {
        /// <summary>What the log says the connection is of.</summary>
        public abstract string Tag { get; }
        /// <summary>The clock is asked this often, and the first times (as many as FastPings) every FastPingSeconds.</summary>
        public abstract double PingSeconds { get; }
        public virtual int FastPings => 0;
        public const double FastPingSeconds = 0.2;
        /// <summary>A line that is silent this long is dead: several times PingSeconds.</summary>
        public abstract double SilenceSeconds { get; }
        /// <summary>The server takes nothing before its answer to the first message.</summary>
        public virtual bool PingsAfterFirstAnswer => true;

        public abstract TSend Ping(uint id);
        /// <summary>Whether a message is a ping, or the answer to one.</summary>
        public abstract bool IsPing(TSend message, out uint id);
        public abstract bool IsPong(TReceive message, out uint id, out double serverMs);
        /// <summary>The exception for a line found silent.</summary>
        public abstract Exception Lost(Exception inner);
    }

    /// <summary>
    /// One stream to a server, worked by threads of its own: a message is written as soon as it is given,
    /// arrivals are stamped where they arrive and not in the frame that looks at them, and the clock is
    /// measured, even while the main thread is busy loading a song. The session gives and takes messages on
    /// the main thread; opening and closing, which can block, happen on the workers too.
    /// </summary>
    sealed class LiveConnection<TSend, TReceive> : IDisposable where TSend : class where TReceive : class
    {
        const int TickMs = 100;

        readonly ConcurrentQueue<(TReceive Message, double At)> inbox = new ConcurrentQueue<(TReceive, double)>();
        readonly ConcurrentQueue<TSend> outbox = new ConcurrentQueue<TSend>();
        readonly SemaphoreSlim written = new SemaphoreSlim(0);
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        readonly LiveMessages<TSend, TReceive> kind;
        readonly RemoteClock clock;
        readonly Func<double> now;
        volatile bool answered, ended;
        volatile ILiveStream<TSend, TReceive> stream;
        int heard;
        Exception failure;

        /// <summary>Opens the stream and sends `first`.</summary>
        public LiveConnection(LiveMessages<TSend, TReceive> kind, Func<CancellationToken, ILiveStream<TSend, TReceive>> open, TSend first, RemoteClock clock, Func<double> now)
        {
            this.kind = kind;
            answered = !kind.PingsAfterFirstAnswer;
            this.clock = clock;
            this.now = now;
            Send(first);
            _ = Task.Run(() => RunAsync(open));
        }

        /// <summary>Queues a message; they are written one at a time, in order.</summary>
        public void Send(TSend message)
        {
            outbox.Enqueue(message);
            written.Release();
        }

        /// <summary>The next message that has arrived and when it did (GameTimeline.AudioNow).</summary>
        public bool TryTake(out TReceive message, out double at)
        {
            bool any = inbox.TryDequeue(out var item);
            (message, at) = item;
            return any;
        }

        /// <summary>The stream is over and everything that came over it has been taken.</summary>
        public bool HasEnded => ended && inbox.IsEmpty;
        /// <summary>Why it ended; null when the server ended it.</summary>
        public Exception Failure => failure;
        /// <summary>The stream itself, to name it by; null while it is not open.</summary>
        public IDisposable Stream => stream;

        public void Dispose()
        {
            cancel.Cancel();
        }

        async Task RunAsync(Func<CancellationToken, ILiveStream<TSend, TReceive>> open)
        {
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
                    if (kind.IsPong(message, out uint id, out double serverMs)) clock.Answered(id, serverMs, at);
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

        async Task WriteAsync(ILiveStream<TSend, TReceive> stream)
        {
            try
            {
                while (true)
                {
                    await written.WaitAsync(cancel.Token);
                    if (!outbox.TryDequeue(out var message)) continue;
                    if (kind.IsPing(message, out uint id)) clock.Sent(id, now());
                    await stream.SendAsync(message);
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            // The stream is broken: reading it says why, or its silence ends it.
            catch (Exception error) { if (!cancel.IsCancellationRequested) Log.Warn(kind.Tag, "Send failed: " + error.Message); }
        }

        /// <summary>Pings, from the server's first answer on where nothing may come before it, and listens for silence.</summary>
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
                    if (sincePing >= (pings < kind.FastPings ? LiveMessages<TSend, TReceive>.FastPingSeconds : kind.PingSeconds))
                    {
                        sincePing = 0;
                        pings++;
                        Send(kind.Ping(clock.NextId()));
                    }
                    // A tick that took long was the whole game standing still (a phone put it away), not the line.
                    silent = heard != lastHeard ? 0 : silent + Math.Min(passed, TickMs * 5 / 1000.0);
                    lastHeard = heard;
                    if (silent < kind.SilenceSeconds) continue;
                    Interlocked.CompareExchange(ref failure, kind.Lost(new TimeoutException("Nothing heard for " + kind.SilenceSeconds + " s")), null);
                    cancel.Cancel();
                    return;
                }
            }
            catch (OperationCanceledException) { }
        }
    }
}

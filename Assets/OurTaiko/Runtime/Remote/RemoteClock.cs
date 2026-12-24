using System;
using System.Collections.Generic;
using System.Linq;

namespace OurTaiko.Remote
{
    /// <summary>
    /// How far the server's clock is ahead of this machine's (GameTimeline.AudioNow), from ClockPing's
    /// round trips. The answer's time is taken to be the middle of the trip, which is wrong by at most half
    /// of it, so only the fastest of the recent trips count. Written by the connection's threads, which
    /// take both times where the message leaves and arrives, and read by any.
    /// </summary>
    public sealed class RemoteClock
    {
        /// <summary>How many of the fastest trips count.</summary>
        const int Fastest = 4;
        /// <summary>From this many trips on the difference is used.</summary>
        const int Enough = 5;

        readonly object sync = new object();
        readonly Dictionary<uint, double> sent = new Dictionary<uint, double>();
        readonly Queue<(double RoundTripMs, double OffsetMs)> trips = new Queue<(double, double)>();
        readonly int kept;
        uint lastId;
        int count;
        double offsetMs, roundTripMs;

        /// <param name="kept">
        /// The trips kept: few enough that the two clocks' drift over them does not show. 32 are half a minute of
        /// a ping every second.
        /// </param>
        public RemoteClock(int kept = 32) => this.kept = kept;

        /// <summary>The id of a new ping; ids are never used twice, over every connection of a session.</summary>
        public uint NextId() { lock (sync) return ++lastId; }
        /// <summary>The ping leaves now.</summary>
        public void Sent(uint id, double now) { lock (sync) sent[id] = now; }
        /// <summary>A connection ended: its pings are not answered any more.</summary>
        public void Forget() { lock (sync) sent.Clear(); }

        /// <summary>The answer to a ping came in; one this clock is not waiting for changes nothing.</summary>
        public void Answered(uint id, double serverMs, double now)
        {
            lock (sync)
            {
                if (!sent.Remove(id, out double at) || double.IsNaN(serverMs) || double.IsInfinity(serverMs)) return;
                trips.Enqueue(((now - at) * 1000, serverMs - (at + now) * 500));
                if (trips.Count > kept) trips.Dequeue();
                count++;
                // Here and not where they are read, which is on every frame.
                offsetMs = trips.OrderBy(trip => trip.RoundTripMs).Take(Fastest).Average(trip => trip.OffsetMs);
                roundTripMs = trips.Min(trip => trip.RoundTripMs);
            }
        }

        /// <summary>There is one trip at least: OffsetMs is right by half of it.</summary>
        public bool IsMeasured { get { lock (sync) return count > 0; } }
        public bool IsReady { get { lock (sync) return count >= Enough; } }
        /// <summary>The server's clock minus this one, in ms.</summary>
        public double OffsetMs { get { lock (sync) return offsetMs; } }
        /// <summary>The shortest recent round trip to the server.</summary>
        public double RoundTripMs { get { lock (sync) return roundTripMs; } }
        /// <summary>A time of the server's clock (ms) on this machine's (seconds).</summary>
        public double ToLocal(double serverMs) => (serverMs - OffsetMs) / 1000;
    }
}

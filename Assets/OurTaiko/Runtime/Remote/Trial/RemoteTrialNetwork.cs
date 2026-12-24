#if UNITY_EDITOR || DEBUG
using System;
using System.Collections.Generic;
using System.Linq;

namespace OurTaiko.Remote
{
    /// <summary>
    /// The made-up connection of a trial: a record cut into the batches its player's game would have sent, each
    /// with the time it arrives. All times are the partner's chart time in ms, which runs with the song.
    /// </summary>
    public sealed class RemoteTrialNetwork
    {
        /// <summary>How long a lost player's place is kept, and how long a lost batch takes to be sent again.</summary>
        public const double KeepSeatMs = 15000, ResendMs = 250;

        readonly struct Arrival
        {
            public readonly double At;
            public readonly uint Batch;
            public readonly List<(double, int)> Items;
            public readonly double Progress;
            public Arrival(double at, uint batch, List<(double, int)> items, double progress) { At = at; Batch = batch; Items = items; Progress = progress; }
        }

        readonly List<Arrival> arrivals = new List<Arrival>();
        readonly double finalMs, endAt, lostFrom = double.PositiveInfinity, lostTo;
        readonly uint lastBatch;
        readonly bool leaves;
        int next;

        public RemoteInputs Inputs { get; } = new RemoteInputs();
        public RemotePartnerState State { get; private set; }

        public RemoteTrialNetwork(IReadOnlyList<(double Ms, int Type)> inputs, double startMs, double finalMs, RemoteTrialOptions options)
        {
            this.finalMs = finalMs;
            var random = new Random(options.seed);
            if (options.dropSeconds > 0)
            {
                lostFrom = options.dropAt * 1000;
                leaves = options.dropSeconds * 1000 >= KeepSeatMs;
                lostTo = lostFrom + (leaves ? KeepSeatMs : options.dropSeconds * 1000);
            }
            int taken = 0;
            double step = Math.Max(1, options.batchMs), sent = startMs, latest = 0;
            while (sent < finalMs)
            {
                sent = Math.Min(finalMs, sent + step);
                var items = new List<(double, int)>();
                // The record's order is the order it was judged in: one behind the rest goes with them.
                while (taken < inputs.Count && inputs[taken].Ms <= sent) items.Add(inputs[taken++]);
                lastBatch++;
                double at = Held(sent + options.latencyMs + random.NextDouble() * options.jitterMs, options);
                if (random.Next(100) < options.lossPercent) at = Held(at + ResendMs, options);
                arrivals.Add(new Arrival(at, lastBatch, items, sent));
                if (random.Next(100) < options.duplicatePercent) arrivals.Add(new Arrival(at + 40, lastBatch, items, sent));
                latest = Math.Max(latest, at);
            }
            endAt = latest;
            arrivals = arrivals.OrderBy(a => a.At).ToList();
        }

        double Held(double at, RemoteTrialOptions options)
        {
            double stalled = options.stallAt * 1000, until = stalled + options.stallSeconds * 1000;
            if (at >= stalled && at < until) at = until;
            if (at >= lostFrom && at < lostTo) at = lostTo;
            return at;
        }

        /// <summary>Whether everything has arrived: the partner's end with it.</summary>
        public bool IsOver => State == RemotePartnerState.Finished;

        /// <summary>Hands over what has arrived by now.</summary>
        public void Run(double nowMs)
        {
            if (State == RemotePartnerState.Left) return;
            State = nowMs >= lostFrom && nowMs < lostTo ? RemotePartnerState.Reconnecting : RemotePartnerState.Playing;
            if (leaves && nowMs >= lostTo) { State = RemotePartnerState.Left; return; }
            for (; next < arrivals.Count && arrivals[next].At <= nowMs; next++)
                Inputs.Add(arrivals[next].Batch, arrivals[next].Items, arrivals[next].Progress);
            if (nowMs < endAt) return;
            Inputs.End(lastBatch, finalMs);
            State = RemotePartnerState.Finished;
        }
    }
}
#endif

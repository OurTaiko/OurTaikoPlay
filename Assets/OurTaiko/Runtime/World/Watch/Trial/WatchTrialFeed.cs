#if UNITY_EDITOR || DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World.Proto;

namespace OurTaiko.World.Trial
{
    /// <summary>
    /// A play to watch without a server: made-up players (RemoteTrialPartner), each with the connection their options
    /// describe, and between them and the watcher what the site does (internal/world/sync.go): whole batches go out up to the
    /// least that is promised by all, without a seat nothing came of for StallMs. All times are ms of the server's clock.
    /// </summary>
    public sealed class WatchTrialFeed
    {
        public const double StallMs = 2000, FrameMs = 100;
        /// <summary>The messages a frame of the game takes while the watcher is told what went before.</summary>
        const int CatchUpMessages = 40;

        sealed class Lane
        {
            public RemoteTrialNetwork Network;
            public TaikoChart Chart;
            public List<(double Ms, int Type)> Strikes;
            public double FinalMs, GrewAt;
            public readonly List<(List<(double, int)> Items, double Progress)> Batches = new List<(List<(double, int)>, double)>();
            public int Released, Taken;
            public SeatStatus.Types.State State = SeatStatus.Types.State.Live;
            public bool Stalled => State == SeatStatus.Types.State.Stalled || State == SeatStatus.Types.State.Left;
            public bool Done => State == SeatStatus.Types.State.Finished;
            public double Covered(int count) => Done && count == Batches.Count ? double.PositiveInfinity : count == 0 ? double.NegativeInfinity : Batches[count - 1].Progress;
            public int UpTo(double ms) => Math.Max(Released, Batches.FindLastIndex(batch => batch.Progress <= ms) + 1);
        }

        public WatchedPlay Play { get; }
        readonly Lane[] lanes = new Lane[2];
        readonly double lagMs, joinMs;
        readonly Queue<(double At, Action Take)> messages = new Queue<(double, Action)>();
        double now, sync = double.NegativeInfinity, ticked;
        bool ended;

        /// <param name="charts">The chart of each seat with its options applied; null for a seat nobody plays.</param>
        /// <param name="lines">How each player's connection behaves (its delayMs is not used).</param>
        /// <param name="lagMs">How long what the server says is on its way to the watcher.</param>
        /// <param name="joinMs">When the watcher comes; before it nothing reaches them.</param>
        public WatchTrialFeed(Room room, TaikoChart[] charts, RemoteTrialOptions[] lines, double startMs, double delayMs = 1000, double lagMs = 40,
            double joinMs = double.NegativeInfinity)
        {
            this.lagMs = lagMs; this.joinMs = joinMs;
            now = ticked = startMs - 4000;
            Play = new WatchedPlay(() => now) { Room = room, MatchId = room.MatchId, StartServerMs = startMs, DelayMs = delayMs, Rules = RemoteSession.Rules };
            for (int i = 0; i < 2; i++)
            {
                if (charts[i] == null) continue;
                var strikes = RemoteTrialPartner.Play(charts[i], lines[i].seed);
                double final = SongEnd.Of(charts[i]) * 1000;
                lanes[i] = new Lane { Chart = charts[i], Strikes = strikes, FinalMs = final, GrewAt = now, Network = new RemoteTrialNetwork(strikes, -2500, final, lines[i]) };
                Play.Digests[i] = ChartDigest.Of(charts[i]);
                Play.Inputs[i] = new RemoteInputs();
                Play.Seats[i] = SeatStatus.Types.State.Live;
            }
        }

        /// <summary>What a seat's own game counts.</summary>
        public RemoteStats Expected(int seat) => RemoteTrialPartner.Count(lanes[seat].Chart, lanes[seat].Strikes, lanes[seat].FinalMs);

        /// <summary>The server's clock comes to `ms`, and what has reached the watcher by then is in Play.</summary>
        public void Run(double ms)
        {
            for (; ticked + FrameMs <= ms; ticked += FrameMs) { now = ticked + FrameMs; Tick(); }
            now = ms;
            Play.CatchingUp = false;
            for (int taken = 0; now >= joinMs && messages.Count > 0 && messages.Peek().At <= now; taken++)
            {
                if (messages.Peek().At < joinMs && taken == CatchUpMessages) { Play.CatchingUp = true; return; }
                messages.Dequeue().Take();
            }
        }

        void Say(Action take) => messages.Enqueue((now + lagMs, take));

        void Tick()
        {
            if (ended) return;
            for (int i = 0; i < 2; i++)
            {
                var lane = lanes[i];
                if (lane == null || lane.State == SeatStatus.Types.State.Left || lane.Done) continue;
                var here = lane.Network.Inputs;
                double before = lane.Batches.Count == 0 ? double.NegativeInfinity : lane.Batches[^1].Progress;
                lane.Network.Run(now - Play.StartServerMs);
                if (here.CompleteMs > before)
                {
                    lane.Batches.Add((here.Inputs.Skip(lane.Taken).ToList(), here.CompleteMs));
                    lane.Taken = here.Inputs.Count;
                    lane.GrewAt = now;
                }
                if (lane.Network.State == RemotePartnerState.Left) Become(i, SeatStatus.Types.State.Left);
                else if (here.IsWhole && lane.State == SeatStatus.Types.State.Live) Become(i, SeatStatus.Types.State.Finished);
                else if (lane.State == SeatStatus.Types.State.Live && lane.Released == lane.Batches.Count && now - lane.GrewAt > StallMs) Become(i, SeatStatus.Types.State.Stalled);
            }
            Release();
            if (lanes.All(lane => lane == null || lane.State == SeatStatus.Types.State.Left || lane.Done && lane.Released == lane.Batches.Count)) End();
        }

        void Become(int seat, SeatStatus.Types.State state)
        {
            lanes[seat].State = state;
            Say(() => Play.Seats[seat] = state);
        }

        void Release()
        {
            var counted = lanes.Where(lane => lane != null && !lane.Stalled).ToList();
            // A stalled seat counts again once what is shown with it is no less than what was shown without.
            for (int i = 0; i < 2; i++)
            {
                var lane = lanes[i];
                if (lane?.State != SeatStatus.Types.State.Stalled || lane.Released == lane.Batches.Count) continue;
                counted.Add(lane);
                if (Shown(counted).Covers < sync) { counted.Remove(lane); continue; }
                lane.GrewAt = now;
                Become(i, SeatStatus.Types.State.Live);
            }
            if (counted.Count == 0) return;
            var (release, covers) = Shown(counted);
            if (double.IsPositiveInfinity(covers)) covers = counted.Max(lane => lane.FinalMs);
            sync = Math.Max(sync, covers);
            double to = sync;
            var sent = new List<(int Seat, uint Batch, List<(double, int)> Items, double Progress)>();
            foreach (var (lane, count) in release)
            {
                int seat = Array.IndexOf(lanes, lane);
                for (; lane.Released < count; lane.Released++)
                    sent.Add((seat, (uint)lane.Released + 1, lane.Batches[lane.Released].Items, lane.Batches[lane.Released].Progress));
            }
            Say(() =>
            {
                foreach (var (seat, batch, items, progress) in sent) Play.Inputs[seat].Add(batch, items, progress);
                Play.SyncMs = to;
            });
        }

        static (List<(Lane, int)> Release, double Covers) Shown(List<Lane> counted)
        {
            double point = counted.Min(lane => lane.Covered(lane.Batches.Count));
            var release = counted.Select(lane => (lane, lane.UpTo(point))).ToList();
            return (release, release.Min(r => r.lane.Covered(r.Item2)));
        }

        void End()
        {
            ended = true;
            Say(() =>
            {
                for (int i = 0; i < 2; i++)
                    if (lanes[i]?.Done == true) Play.Stats[i] = new SeatStats { Seat = i == 0 ? Remote.Proto.Seat._1P : Remote.Proto.Seat._2P, Stats = Carried(Expected(i)) };
                Play.Ended = true;
            });
        }

        static PlayStats Carried(RemoteStats stats) => new PlayStats
        {
            Score = stats.Score, Good = stats.Good, Ok = stats.Ok, Bad = stats.Bad, MaxCombo = stats.MaxCombo, Rolls = stats.Rolls,
            AdLibGood = stats.AdLibGood, AdLibOk = stats.AdLibOk, Mines = stats.Mines, Gauge = stats.GaugePoints, Cleared = stats.IsClear, Crown = (int)stats.Crown,
        };
    }
}
#endif

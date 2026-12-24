using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World.Proto;

namespace OurTaiko.World
{
    /// <summary>
    /// One play at a cabinet as it is watched: what is played, and the strikes of its seats, which the server
    /// gives out in step. It may be shown up to SyncMs; whoever shows it does so DelayMs behind the players:
    /// min(ServerMsNow - StartServerMs - DelayMs, SyncMs). It is filled by WorldWatch and changes on the main thread.
    /// </summary>
    public sealed class WatchedPlay
    {
        readonly Func<double> serverMsNow;

        /// <param name="serverMsNow">The server's clock (WorldSession.ServerMsNow).</param>
        internal WatchedPlay(Func<double> serverMsNow, WatchBegin begin)
        {
            this.serverMsNow = serverMsNow;
            CabinetId = begin.CabinetId;
            MatchId = begin.Room.MatchId;
            foreach (var member in begin.Room.Members) Inputs[SeatIndex(member.Seat)] = new RemoteInputs();
            Take(begin);
        }

        public uint CabinetId { get; }
        public string MatchId { get; }
        /// <summary>Who plays what: the members' setups with the notes ランダム flipped, and the song with its chart.</summary>
        public Room Room { get; private set; }
        /// <summary>The server's clock at song time 0, and how much later everybody watches.</summary>
        public double StartServerMs { get; private set; }
        public double DelayMs { get; private set; }
        /// <summary>The rules the seats are judged by (RemoteSession.Rules).</summary>
        public int Rules { get; private set; }
        /// <summary>By seat, the digest of the chart it plays; empty for a seat nobody plays.</summary>
        public string[] Digests { get; } = { "", "" };
        /// <summary>By seat (0 is 1P); null for one nobody plays.</summary>
        public RemoteInputs[] Inputs { get; } = new RemoteInputs[2];
        /// <summary>By seat. A seat that is not Live does not hold SyncMs back: one that is Stalled may yet get strikes from before it.</summary>
        public SeatStatus.Types.State[] Seats { get; } = new SeatStatus.Types.State[2];
        /// <summary>By seat, what its player's own game counted, once the play has ended; null for one that did not finish.</summary>
        public SeatStats[] Stats { get; } = new SeatStats[2];
        /// <summary>The song time in ms up to which every strike of the seats that count is here. It never goes back.</summary>
        public double SyncMs { get; private set; } = double.NegativeInfinity;
        /// <summary>What was played before this was watched is still coming.</summary>
        public bool CatchingUp { get; private set; }
        /// <summary>Nothing more will come.</summary>
        public bool Ended { get; private set; }
        /// <summary>How often the server broke its word about the order of things (logged as well). Never, that is.</summary>
        public int Faults { get; private set; }

        /// <summary>The server's clock now.</summary>
        public double ServerMsNow => serverMsNow();

        internal void Take(WatchBegin begin)
        {
            Room = begin.Room;
            StartServerMs = begin.StartServerMs;
            DelayMs = begin.DelayMs;
            Rules = begin.Rules;
            Digests[0] = begin.Digest1P;
            Digests[1] = begin.Digest2P;
            // A seat that is something else is told of after this, also when the play is taken up again.
            for (int seat = 0; seat < Seats.Length; seat++)
                if (Inputs[seat] != null) Seats[seat] = SeatStatus.Types.State.Live;
        }

        internal void Take(WatchFrame frame)
        {
            foreach (var part in frame.Batches)
            {
                int seat = SeatIndex(part.Seat);
                var inputs = RemoteLink.InputsOf(part.Batch);
                if (Inputs[seat] == null || inputs == null) { Fault("a batch of a seat nobody plays, or none at all"); continue; }
                Inputs[seat].Add(part.Batch.Batch, inputs, part.Batch.ProgressMs);
                if (part.Batch.Batch > Inputs[seat].LastBatch)
                    Fault((seat + 1) + "P's batch " + part.Batch.Batch + " came after " + Inputs[seat].LastBatch);
            }
            // While catching up, the frames count only what they bring; what a stalled seat owed may be among it.
            if (frame.SyncMs < SyncMs && !frame.CatchingUp) Fault("sync went back from " + SyncMs + " to " + frame.SyncMs);
            SyncMs = Math.Max(SyncMs, frame.SyncMs);
            CatchingUp = frame.CatchingUp;
        }

        internal void Take(SeatStatus status) => Seats[SeatIndex(status.Seat)] = status.State;

        /// <param name="end">null: it broke off.</param>
        internal void End(WatchEnd end)
        {
            Ended = true;
            CatchingUp = false;
            if (end == null) return;
            foreach (var stats in end.Stats) Stats[SeatIndex(stats.Seat)] = stats;
            // A seat that left stays where it was: it is not whole.
            for (int seat = 0; seat < Seats.Length; seat++)
                if (Seats[seat] == SeatStatus.Types.State.Finished) Inputs[seat]?.End(Inputs[seat].LastBatch, SyncMs);
        }

        void Fault(string what)
        {
            Faults++;
            Log.Warn("World", "Watching " + MatchId + " at cabinet " + CabinetId + ": " + what);
        }

        static int SeatIndex(Seat seat) => seat == Seat._2P ? 1 : 0;
    }

    /// <summary>
    /// The cabinets the player watches, over a stream of its own that is there while any is. A lost stream is
    /// made again by itself, and goes on where it was. Main thread only.
    /// </summary>
    public sealed class WorldWatch
    {
        static readonly double[] RetrySeconds = { 0.5, 1, 2, 5 };
        /// <summary>How long the stream stays without a cabinet: another is often watched a few steps on.</summary>
        const double IdleSeconds = 10;

        readonly WorldSession session;
        readonly WorldServices services;
        /// <summary>By cabinet, the play that is on; null between two.</summary>
        readonly SortedDictionary<uint, WatchedPlay> watched = new SortedDictionary<uint, WatchedPlay>();
        LiveConnection<WatchRequest, WatchEvent> connection;
        IWorldLine line;
        Task<string> signingIn;
        /// <summary>The next sign-in asks for a new session; it did already.</summary>
        bool renew, renewed;
        double retryAt = double.NegativeInfinity, idleAt = double.PositiveInfinity;
        int tries;

        internal WorldWatch(WorldSession session, WorldServices services) { this.session = session; this.services = services; }

        /// <summary>A play has begun at a watched cabinet, or was on when it began to be watched.</summary>
        public event Action<WatchedPlay> Began;
        /// <summary>It is over (Ended), or broke off without Stats.</summary>
        public event Action<WatchedPlay> Ended;
        /// <summary>
        /// A cabinet is not watched after all, and why: TOO_MANY_CABINETS, NO_SUCH_CABINET, RULES_MISMATCH (those
        /// there play by rules of another version of the game).
        /// </summary>
        public event Action<uint, string> Refused;

        /// <summary>The most cabinets that can be watched at a time.</summary>
        public int Most => session.Limits != null && session.Limits.WatchCabinets > 0 ? (int)session.Limits.WatchCabinets : 3;
        /// <summary>The cabinets watched now.</summary>
        public IReadOnlyCollection<uint> Cabinets => watched.Keys;
        /// <summary>The play on at a watched cabinet, or the last one there until the next begins; null when none is known.</summary>
        public WatchedPlay PlayAt(uint cabinet) => watched.TryGetValue(cabinet, out var play) ? play : null;

        /// <summary>Watches a cabinet, now and through every play there, until Unsubscribe. More than Most are refused.</summary>
        /// <returns>PlayAt; null until something is known, which Began says.</returns>
        public WatchedPlay Subscribe(uint cabinet)
        {
            if (watched.TryGetValue(cabinet, out var play)) return play;
            if (watched.Count >= Most) { Refused?.Invoke(cabinet, "TOO_MANY_CABINETS"); return null; }
            watched.Add(cabinet, null);
            connection?.Send(AskFor(cabinet));
            return null;
        }

        /// <summary>Watches it no longer, and lets go of its play.</summary>
        public void Unsubscribe(uint cabinet)
        {
            if (!watched.Remove(cabinet)) return;
            connection?.Send(new WatchRequest { Unsubscribe = new Unsubscribe { CabinetId = cabinet } });
            idleAt = session.Now + IdleSeconds;
        }

        /// <summary>What is held of the play there goes with it, so that only the rest comes.</summary>
        WatchRequest AskFor(uint cabinet)
        {
            var subscribe = new Subscribe { CabinetId = cabinet };
            var play = watched[cabinet];
            if (play != null && !play.Ended)
            {
                subscribe.MatchId = play.MatchId;
                subscribe.Have.AddRange(play.Inputs.Select(inputs => inputs?.LastBatch ?? 0));
            }
            return new WatchRequest { Subscribe = subscribe };
        }

        /// <param name="to">The way to the server while the player is in the hall; null while they are not, when no stream can be had.</param>
        internal void Update(IWorldLine to)
        {
            if (connection == null)
            {
                if (to == null || watched.Count == 0 || session.Now < retryAt) return;
                signingIn ??= WorldSession.Begin(() => services.GameSession(renew, default));
                if (!signingIn.IsCompleted) return;
                Open(to);
                return;
            }
            var reading = connection;
            while (reading == connection && reading.TryTake(out var message, out _)) Take(message);
            if (reading != connection) return;
            if (reading.HasEnded) Lost(reading.Failure);
            else if (watched.Count == 0 && session.Now >= idleAt) Drop();
        }

        void Open(IWorldLine to)
        {
            var signed = signingIn;
            signingIn = null;
            string token = signed.Status == TaskStatus.RanToCompletion ? signed.Result : null;
            if (string.IsNullOrEmpty(token)) { Lost(signed.Exception?.GetBaseException()); return; }
            line = to;
            connection = new LiveConnection<WatchRequest, WatchEvent>(WatchMessages.Shared, cancel => to.Watch(token, cancel), AskFor(watched.Keys.First()),
                new RemoteClock(), services.Now);
            foreach (uint cabinet in watched.Keys.Skip(1)) connection.Send(AskFor(cabinet));
        }

        void Lost(Exception failure)
        {
            string code = WorldException.CodeOf(failure);
            Log.Warn("World", "Watching was interrupted (" + code + "): " + (failure?.Message ?? "the server ended the stream"));
            if (code == "CONNECTION_LOST" && failure != null) line?.Renew(connection?.Stream);
            Drop();
            renew = code == "AUTH_REQUIRED" && !renewed;
            renewed |= renew;
            retryAt = session.Now + (renew ? 0 : RetrySeconds[Math.Min(tries, RetrySeconds.Length - 1)]);
            tries++;
        }

        void Drop()
        {
            connection?.Dispose();
            connection = null;
        }

        /// <summary>The hall is another one: the plays of before have nobody to tell how they went on.</summary>
        internal void Forget()
        {
            Drop();
            signingIn = null;
            (retryAt, tries, renew, renewed) = (double.NegativeInfinity, 0, false, false);
            foreach (var play in watched.Values.ToList()) if (play is { Ended: false }) End(play, null);
        }

        /// <summary>The session is over.</summary>
        internal void Stop()
        {
            Forget();
            watched.Clear();
        }

        void End(WatchedPlay play, WatchEnd end)
        {
            play.End(end);
            Ended?.Invoke(play);
        }

        /// <summary>The play a message is of; null for one no longer watched, or of before.</summary>
        WatchedPlay Of(uint cabinet, string matchId) => PlayAt(cabinet) is { Ended: false } play && play.MatchId == matchId ? play : null;

        void Take(WatchEvent message)
        {
            tries = 0;
            renewed = false;
            switch (message.KindCase)
            {
                case WatchEvent.KindOneofCase.Begin:
                    var begin = message.Begin;
                    if (begin.Room == null || !watched.TryGetValue(begin.CabinetId, out var before)) break;
                    if (before is { Ended: false })
                    {
                        if (before.MatchId == begin.Room.MatchId) { before.Take(begin); break; }
                        End(before, null);
                    }
                    // Also the one that broke off here and is still on there (Forget): it comes from its beginning.
                    var play = new WatchedPlay(() => session.ServerMsNow, begin);
                    watched[begin.CabinetId] = play;
                    Began?.Invoke(play);
                    break;
                case WatchEvent.KindOneofCase.Frame: Of(message.Frame.CabinetId, message.Frame.MatchId)?.Take(message.Frame); break;
                case WatchEvent.KindOneofCase.Seat: Of(message.Seat.CabinetId, message.Seat.MatchId)?.Take(message.Seat); break;
                case WatchEvent.KindOneofCase.End:
                    if (Of(message.End.CabinetId, message.End.MatchId) is { } over) End(over, message.End);
                    break;
                case WatchEvent.KindOneofCase.Refused:
                    var refused = message.Refused;
                    Log.Info("World", "Cabinet " + refused.CabinetId + " is not watched, " + refused.Code + ": " + refused.Message);
                    if (watched.Remove(refused.CabinetId)) Refused?.Invoke(refused.CabinetId, refused.Code);
                    break;
            }
        }
    }
}

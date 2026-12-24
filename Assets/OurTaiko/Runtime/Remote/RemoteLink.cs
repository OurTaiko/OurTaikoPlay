using System;
using System.Collections.Generic;
using System.Linq;
using Google.Protobuf;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Remote
{
    /// <summary>
    /// One round's side of the session for the play (IRemoteLink), from the song's loading to the partner's
    /// last word. What the play says is kept until the server has it: a lost connection only delays it, and
    /// the session tells the link when to send again. A link outlives its room; once the round is over or
    /// the session closed it sends nothing more and keeps what it knows.
    /// </summary>
    public sealed class RemoteLink : IRemoteLink
    {
        /// <summary>The protocol's most inputs in a batch.</summary>
        const int BatchInputs = 256;
        /// <summary>Without inputs the progress alone goes this often: every sixth frame at 60 Hz, 100 ms.</summary>
        const double ProgressSeconds = 0.095;
        const double FinishAgainSeconds = 2;

        readonly RemoteSession session;
        readonly RemoteMatch match;
        string matchId;
        /// <summary>Both agreed to the start (PLAYING): the match is real, whatever becomes of the connection.</summary>
        bool agreed;
        /// <summary>This machine will not play the round (GiveUp): a start that still comes is answered with no.</summary>
        bool givenUp;
        /// <summary>Nothing goes out any more: the round or the session is over.</summary>
        bool over;
        double startedAt = double.NaN;

        ClientMessage prepared, loaded, answer;
        bool loadedSent;

        // The own drum: what is not in a batch yet, and the batches the server has not said it holds.
        readonly Queue<(double Ms, int Type)> waiting = new Queue<(double, int)>();
        readonly Queue<InputBatch> unacknowledged = new Queue<InputBatch>();
        int reported;
        double progress = double.NegativeInfinity, reportedAt, sentProgress = double.NegativeInfinity, sentAt = double.NegativeInfinity;
        uint lastBatch;
        PlayStats finalStats;
        double finalMs, finishSentAt = double.NegativeInfinity;
        bool finishAcknowledged, left;

        readonly RemoteDelay delay;
        bool partnerFinished, partnerLeft, partnerAway;
        /// <summary>
        /// The own play's progress when both connections were last known to be back; infinite while one is
        /// lost. What the partner played before that was held back by the loss, and does not measure the line.
        /// </summary>
        double lineSince = double.NegativeInfinity;

        internal RemoteLink(RemoteSession session, int round, RemoteMatch match, double[] measured)
        {
            this.session = session;
            this.match = match;
            Round = round;
            delay = new RemoteDelay(measured);
        }

        /// <summary>The room's round this is of.</summary>
        public int Round { get; }
        /// <summary>What was measured of the partner's drum on the way here, for the log and the next play.</summary>
        public RemoteDelay Delay => delay;
        /// <summary>The own play's end has reached the server.</summary>
        public bool IsFinishAcknowledged => finishAcknowledged;

        // ---------------------------------------------------------------- the play's side

        /// <remarks>
        /// From the own yes to the start on. When the connection is lost for good before the partner's yes is seen,
        /// nobody here can know whether the match came about, and the play of it goes on: its score names the match,
        /// and the server that takes the scores knows whether there was one.
        /// </remarks>
        public string MatchId => agreed || answer?.StartAnswer.Ok == true && !Voided ? matchId : null;
        public IReadOnlyList<int> PartnerFlipped { get; private set; }
        public double? SongZeroAt { get; private set; }
        public bool Abandoned { get; private set; }
        public bool Voided { get; private set; }
        public RemoteInputs Partner { get; } = new RemoteInputs();
        public RemoteStats PartnerStats { get; private set; }

        public RemotePartnerState PartnerState => partnerFinished ? RemotePartnerState.Finished : partnerLeft ? RemotePartnerState.Left
            : partnerAway ? RemotePartnerState.Reconnecting : RemotePartnerState.Playing;

        public RemoteLine Line => session.Status == RemoteStatus.Reconnecting ? RemoteLine.Reconnecting
            : session.Status == RemoteStatus.Closed && !partnerLeft ? RemoteLine.Lost : RemoteLine.Up;

        /// <summary>Follows the lead-in's measurements and stays as it is from song time 0 on (RemoteDelay).</summary>
        public double FeedbackDelay
        {
            get
            {
                if (SongZeroAt is double zero && session.Now >= zero) delay.Fix();
                return delay.Ms / 1000;
            }
        }

        public void Prepared(string audioHash, IReadOnlyList<int> flipped)
        {
            if (over || prepared != null) return;
            var message = new Prepared { Round = Round, Ok = true, AudioHash = audioHash ?? "" };
            message.Flipped.AddRange(flipped);
            SetFlipped(match.LocalSeat, flipped);
            session.Send(prepared = new ClientMessage { Prepared = message });
        }

        public void Loaded(string digest1P, string digest2P, double leadSeconds)
        {
            if (over || loaded != null) return;
            loaded = new ClientMessage { Loaded = new Loaded { Round = Round, Ok = true, Digest1P = digest1P ?? "", Digest2P = digest2P ?? "", LeadMs = (int)Math.Ceiling(Math.Max(0, leadSeconds) * 1000) } };
            Flush();
        }

        public void LoadFailed(string error) => GiveUp(error ?? "");

        /// <summary>
        /// Says that this machine will not play the round, at whatever step of the loading it is: having loaded
        /// is taken back too while no start has come, and one that comes then is answered with no (Started).
        /// </summary>
        void GiveUp(string error)
        {
            if (over || agreed) return;
            givenUp = true;
            if (matchId != null) AnswerStart(false);
            else if (prepared == null) session.Send(prepared = new ClientMessage { Prepared = new Prepared { Round = Round, Error = error } });
            else if (prepared.Prepared.Ok && (!loadedSent || loaded.Loaded.Ok))
            {
                loadedSent = true;
                session.Send(loaded = new ClientMessage { Loaded = new Loaded { Round = Round, Error = error } });
            }
        }

        public void AnswerStart(bool ok)
        {
            if (over || matchId == null || answer != null) return;
            session.Send(answer = new ClientMessage { StartAnswer = new StartAnswer { Round = Round, MatchId = matchId, Ok = ok } });
        }

        public void Report(List<(double Ms, int Type)> inputs, double progressMs)
        {
            if (left || finalStats != null) return;
            for (; reported < inputs.Count; reported++) waiting.Enqueue(inputs[reported]);
            if (double.IsNaN(progressMs) || double.IsInfinity(progressMs)) return;
            progress = Math.Max(progress, progressMs);
            reportedAt = session.Now;
            Flush();
        }

        public void Finish(PlayResult result, double finalMs)
        {
            if (left || finalStats != null) return;
            this.finalMs = finalMs;
            progress = Math.Max(progress, finalMs);
            finalStats = new PlayStats
            {
                Score = result.Score, Good = result.Good, Ok = result.Ok, Bad = result.Bad, MaxCombo = result.MaxCombo, Rolls = result.Rolls,
                AdLibGood = result.AdLibGood, AdLibOk = result.AdLibOk, Mines = result.Mines,
                Gauge = result.GaugePoints, Cleared = result.IsClear, Crown = (int)result.StoredCrown,
            };
            Log.Info("Remote", "Finished " + (MatchId ?? "a match never agreed") + ": " + delay);
            Flush();
        }

        public void Leave()
        {
            if (left || finalStats != null) return;
            if (!agreed) { GiveUp("LEFT"); Abandoned = true; }
            left = true;
            waiting.Clear();
            unacknowledged.Clear();
            Log.Info("Remote", "Left " + (MatchId ?? "before the start") + ": " + delay);
            SendLeave();
        }

        void SendLeave()
        {
            if (left && agreed && !over) session.Send(new ClientMessage { Abandon = new AbandonPlay { MatchId = matchId } });
        }

        // ---------------------------------------------------------------- the session's side

        /// <summary>Sends what is due: the finished loading, new inputs or the progress, the play's end.</summary>
        internal void Flush()
        {
            if (over || !session.IsOnline) return;
            // The start is given in the server's time, which means nothing here before the clock is measured.
            if (loaded != null && !loadedSent && session.Clock.IsReady) { loadedSent = true; session.Send(loaded); }
            if (!agreed || left) return;
            double now = session.Now;
            while (waiting.Count > 0) SendBatch(now);
            bool ended = finalStats != null;
            if (progress > sentProgress && (ended || now - sentAt >= ProgressSeconds)) SendBatch(now);
            if (!ended || finishAcknowledged || now - finishSentAt < FinishAgainSeconds) return;
            finishSentAt = now;
            session.Send(new ClientMessage { Finish = new FinishPlay { MatchId = matchId, LastBatch = lastBatch, FinalMs = finalMs, Stats = finalStats } });
        }

        void SendBatch(double now)
        {
            var batch = new InputBatch { MatchId = matchId, Batch = ++lastBatch };
            var types = new List<byte>();
            while (waiting.Count > 0 && types.Count < BatchInputs)
            {
                var (ms, type) = waiting.Dequeue();
                batch.TimesMs.Add(ms);
                types.Add((byte)type);
            }
            batch.Types_ = ByteString.CopyFrom(types.ToArray());
            // What is left for the next batch was judged before the progress: this one ends short of it.
            double until = waiting.Count == 0 ? progress : Math.Min(progress, waiting.Min(input => input.Ms));
            batch.ProgressMs = sentProgress = Math.Max(sentProgress, until);
            sentAt = now;
            unacknowledged.Enqueue(batch);
            session.Send(new ClientMessage { Inputs = batch });
        }

        /// <summary>The room's newest snapshot, of this link's round.</summary>
        internal void Follow(Room room, Member partner, double at)
        {
            if (!agreed && matchId != null && room.MatchId == matchId && (room.Phase == Phase.Playing || room.Phase == Phase.Result))
            {
                agreed = true;
                delay.SetStartTrip((at - startedAt) * 1000, session.Clock.RoundTripMs);
                Log.Info("Remote", "Match " + matchId + " as " + (match.LocalSeat + 1) + "P, song time 0 in " + ((SongZeroAt.Value - session.Now) * 1000).ToString("0") + " ms, " + delay);
                // Left between the answer and the agreement: the server only now has a play to leave.
                SendLeave();
            }
            if (partner == null) partnerLeft = true;
            else
            {
                partnerAway = !partner.Connected;
                if (partnerAway) lineSince = double.PositiveInfinity;
                else if (double.IsPositiveInfinity(lineSince)) lineSince = OwnAt(at);
                partnerLeft = partner.LeftPlay;
                if (PartnerFlipped == null && partner.Prepared) SetFlipped(match.PartnerSeat, PartnerFlipped = partner.Flipped.ToArray());
            }
            Flush();
        }

        /// <summary>The notes flipped of a seat, also in what the play prepares the seat's chart with.</summary>
        void SetFlipped(int seat, IReadOnlyList<int> flipped)
        {
            // The loading hands over the seat's own list.
            var notes = flipped.ToArray();
            var kept = match.Seats[seat].Options.Flipped;
            kept.Clear();
            kept.AddRange(notes);
        }

        internal void Started(StartPlay start, double at)
        {
            if (matchId != null) return;
            matchId = start.MatchId;
            startedAt = at;
            // Once: the clock goes on being measured, the start is not moved after the play has been told.
            SongZeroAt = session.Clock.ToLocal(start.StartServerMs);
            if (givenUp) AnswerStart(false);
        }

        /// <summary>How far the own play had got at a time: the last frame's progress, and the time since.</summary>
        double OwnAt(double at) => progress + (at - reportedAt) * 1000;

        /// <summary>The own connection is lost; the first snapshot after it (Follow) says that it is back.</summary>
        internal void Disconnected() => lineSince = double.PositiveInfinity;

        /// <summary>What a batch holds as RemoteInputs takes it; null (and logged) for one that is none.</summary>
        internal static (double Ms, int Type)[] InputsOf(InputBatch batch)
        {
            if (batch.TimesMs.Count != batch.Types_.Length || batch.Types_.Any(type => type > 3) || double.IsNaN(batch.ProgressMs))
            {
                Log.Warn("Remote", "Batch " + batch.Batch + " is not one");
                return null;
            }
            var inputs = new (double Ms, int Type)[batch.TimesMs.Count];
            for (int i = 0; i < inputs.Length; i++) inputs[i] = (batch.TimesMs[i], batch.Types_[i]);
            return inputs;
        }

        /// <summary>A batch of the partner's; one that is already here changes nothing.</summary>
        internal void Received(InputBatch batch, double at)
        {
            if (batch.MatchId != matchId) return;
            var inputs = InputsOf(batch);
            if (inputs == null) return;
            bool news = batch.Batch > Partner.LastBatch;
            Partner.Add(batch.Batch, inputs, batch.ProgressMs);
            if (!news || double.IsNegativeInfinity(progress)) return;
            double own = OwnAt(at);
            if (SongZeroAt is double zero && at >= zero) delay.Fix();
            if (batch.ProgressMs >= lineSince) delay.BatchArrived(own - batch.ProgressMs);
            foreach (var input in inputs) delay.InputArrived(own - input.Ms);
        }

        internal void Acknowledged(string id, uint batch)
        {
            if (id != matchId) return;
            while (unacknowledged.Count > 0 && unacknowledged.Peek().Batch <= batch) unacknowledged.Dequeue();
        }

        internal void PartnerFinished(PartnerFinish finish)
        {
            if (finish.MatchId != matchId || partnerFinished) return;
            partnerFinished = true;
            Partner.End(finish.LastBatch, finish.FinalMs);
            var stats = finish.Stats ?? new PlayStats();
            PartnerStats = new RemoteStats
            {
                Score = stats.Score, Good = stats.Good, Ok = stats.Ok, Bad = stats.Bad, MaxCombo = stats.MaxCombo, Rolls = stats.Rolls,
                AdLibGood = stats.AdLibGood, AdLibOk = stats.AdLibOk, Mines = stats.Mines,
                GaugePoints = stats.Gauge, IsClear = stats.Cleared, Crown = (Crown)stats.Crown,
            };
        }

        internal void FinishAcknowledged(string id) { if (id == matchId) finishAcknowledged = true; }

        /// <summary>What the join after a lost connection says of the match.</summary>
        internal void Describe(Resume resume)
        {
            if (matchId == null) return;
            resume.MatchId = matchId;
            resume.HaveBatch = Partner.LastBatch;
        }

        /// <summary>
        /// Back in the room: what the server does not have is sent again, in order. The first snapshot after
        /// the join says which of the loading's messages were lost with the old connection.
        /// </summary>
        internal void Resumed(Room room, Member me, uint acknowledged)
        {
            if (over || me == null) return;
            if (room.Phase == Phase.Loading)
            {
                if (prepared != null && !me.Prepared) session.Send(prepared);
                // A no is said again always: the room does not show whether it had one.
                if (loadedSent && (!me.Loaded || !loaded.Loaded.Ok)) session.Send(loaded);
            }
            if (room.Phase == Phase.Starting && room.MatchId == matchId && answer != null) session.Send(answer);
            if (room.MatchId != matchId || matchId == null) return;
            if (left) { if (!me.LeftPlay) SendLeave(); return; }
            Acknowledged(matchId, acknowledged);
            foreach (var batch in unacknowledged) session.Send(new ClientMessage { Inputs = batch });
            finishSentAt = double.NegativeInfinity;
        }

        /// <summary>The room went on to another round, or the session ended.</summary>
        /// <param name="partnerGone">It ended because the partner left; a connection of the own that is lost says nothing of them.</param>
        /// <param name="told">The server said so itself, with everything before it seen: a start not agreed by then never will be.</param>
        internal void End(bool partnerGone, bool told)
        {
            if (over) return;
            over = true;
            Voided = told && !agreed;
            if (!agreed) Abandoned = true;
            if (partnerGone) partnerLeft = true;
            // Nothing more will be heard of a partner who was cut off.
            partnerAway = false;
            waiting.Clear();
            unacknowledged.Clear();
        }
    }
}

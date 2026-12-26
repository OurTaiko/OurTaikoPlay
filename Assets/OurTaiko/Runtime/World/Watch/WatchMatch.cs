using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World.Proto;

namespace OurTaiko.World
{
    /// <summary>How a seat of a watched play is shown: with the play, or standing where its drum stopped.</summary>
    public enum WatchSeatState { Playing, Reconnecting, Left }

    /// <summary>
    /// A seat of a watched play, judged again here from its strikes: its chart as its player plays it, its session, and
    /// how far it is shown (RemotePlayout without a delay of its own: WatchClock has the watchers').
    /// </summary>
    public sealed class WatchSeat
    {
        public int Seat { get; }
        public Member Member { get; }
        public RemoteSeat Agreed { get; }
        public PlaySession Session { get; }
        public RemotePlayout Playout { get; }
        readonly WatchedPlay play;
        RemoteInputs Inputs => play.Inputs[Seat];
        /// <summary>The seat played to the song's end: past its last strike there is nothing to wait for.</summary>
        bool IsThrough => Inputs.IsWhole || play.Seats[Seat] == SeatStatus.Types.State.Finished;

        internal WatchSeat(WatchedPlay play, Member member, RemoteSeat agreed, TaikoChart chart)
        {
            this.play = play;
            Member = member;
            Seat = member.Seat == Remote.Proto.Seat._2P ? 1 : 0;
            Agreed = agreed;
            Session = new PlaySession(chart);
            // As the players' own games do: each pops a kusudama as a balloon of their own.
            Kusudama.Separate(Session);
            Playout = new RemotePlayout(Inputs, 0);
        }

        /// <summary>
        /// The chart time the seat is shown at in a frame of the view: one whose strikes stopped coming (the others go on
        /// without it) stands where they did, and before its first at the song's start.
        /// </summary>
        public double TimeAt(double view) => IsThrough ? view : Math.Min(view, Math.Max(0, Inputs.CompleteMs / 1000));

        /// <summary>
        /// Whether the seat stands still, and why. The server says so of the players' time and the view is behind that:
        /// until it has come to the place the seat plays on.
        /// </summary>
        public WatchSeatState StateAt(double view)
            => TimeAt(view) >= view ? WatchSeatState.Playing
                : play.Seats[Seat] == SeatStatus.Types.State.Left ? WatchSeatState.Left : WatchSeatState.Reconnecting;

        /// <summary>Their own count, null until it is known; and the one made here, null until all of it is judged.</summary>
        public RemoteStats Stats => play.Stats[Seat]?.Stats is PlayStats stats ? RemoteStats.Of(stats) : null;
        public RemoteStats Recounted => IsJudged ? RemoteOutcome.StatsOf(PlayResult.From(Session, "", false)) : null;
        /// <summary>The seat played to the song's end, and all of it has been judged here.</summary>
        public bool IsJudged => Inputs.IsWhole && Playout.HasReached(Inputs.FinalMs / 1000);
    }

    /// <summary>
    /// A cabinet's play judged again by somebody who watches it (WatchedPlay): the charts its players agreed on, and
    /// where the view of them stands. It draws nothing.
    /// </summary>
    public sealed class WatchMatch
    {
        readonly WatchedPlay play;
        /// <summary>The seats somebody plays, 1P first.</summary>
        public IReadOnlyList<WatchSeat> Seats { get; }
        public WatchClock Clock { get; } = new WatchClock();
        bool compared;

        WatchMatch(WatchedPlay play, IReadOnlyList<WatchSeat> seats) { this.play = play; Seats = seats; }

        /// <summary>Whether this game judges as the players' do; a play by other rules is not shown.</summary>
        public static bool KnowsRules(WatchedPlay play) => play.Rules == RemoteSession.Rules;

        /// <summary>Makes the charts the players play and checks that they are the same ones.</summary>
        /// <param name="parse">The song's chart of a course and side, before the options.</param>
        /// <returns>Null, with the reason, for a play that would not come out here as it does there.</returns>
        public static WatchMatch Of(WatchedPlay play, Func<string, string, TaikoChart> parse, out string refusal)
        {
            refusal = null;
            if (!KnowsRules(play)) { refusal = "rules " + play.Rules + ", not " + RemoteSession.Rules; return null; }
            var seats = new List<WatchSeat>();
            foreach (var member in play.Room.Members.OrderBy(member => member.Seat))
            {
                var agreed = RemoteSeat.Of(member);
                var chart = parse(agreed.Course, agreed.Side);
                ChartModifiers.Apply(chart, agreed.Options);
                var seat = new WatchSeat(play, member, agreed, chart);
                string made = ChartDigest.Of(chart), theirs = play.Digests[seat.Seat];
                if (made != theirs) { refusal = $"{seat.Seat + 1}P's chart is {made} here and {theirs} there"; return null; }
                seats.Add(seat);
            }
            if (seats.Count == 0) { refusal = "nobody plays"; return null; }
            return new WatchMatch(play, seats);
        }

        /// <summary>The server's song time less the watchers' delay, in seconds: where the view should be.</summary>
        public double LiveTime => (play.ServerMsNow - play.StartServerMs - play.DelayMs) / 1000;

        /// <summary>Moves the view on by a frame. The seats are judged up to their TimeAt by whoever draws them.</summary>
        public double Advance()
        {
            double sync = play.CatchingUp && !Clock.Started ? double.NegativeInfinity : play.Ended ? double.PositiveInfinity : play.SyncMs / 1000;
            Clock.Advance(LiveTime, sync);
            if (play.Ended && !compared && Seats.All(seat => play.Stats[seat.Seat] == null || seat.Recounted != null)) Compare();
            return Clock.Time;
        }

        /// <summary>
        /// Once the play has ended, the chart time it is over at: the song's end if anybody played to it, else as far as it
        /// came (all left, or it broke off).
        /// </summary>
        public double EndsAt
        {
            get
            {
                var through = Seats.Where(seat => play.Seats[seat.Seat] == SeatStatus.Types.State.Finished).ToList();
                return through.Count > 0 ? through.Max(seat => SongEnd.Of(seat.Session.Chart)) : play.SyncMs / 1000;
            }
        }

        /// <summary>The view has come to where the play ended, with all that is to be judged of it.</summary>
        public bool IsOver
        {
            get
            {
                if (!play.Ended || !(Clock.Time >= EndsAt)) return false;
                foreach (var seat in Seats)
                    if (play.Seats[seat.Seat] == SeatStatus.Types.State.Finished && !seat.IsJudged) return false;
                return true;
            }
        }

        /// <summary>The players' own counts are what is shown; one that comes out differently here is a fault to look into.</summary>
        void Compare()
        {
            compared = true;
            foreach (var seat in Seats)
                foreach (string difference in RemoteStats.Differences(seat.Stats, seat.Recounted))
                    Log.Warn("World", $"{play.MatchId}: {seat.Seat + 1}P's own count differs from the one made here: {difference}");
        }
    }
}

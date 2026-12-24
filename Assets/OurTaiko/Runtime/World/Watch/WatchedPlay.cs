using System;
using OurTaiko.Remote.Proto;
using OurTaiko.World.Proto;

namespace OurTaiko.World
{
    /// <summary>
    /// A cabinet's play as somebody who watches it is told of it (the Watch stream): filled as the messages come,
    /// read every frame by the screen that shows it. The arrays are by seat, 1P first; a seat nobody plays has
    /// neither inputs nor stats.
    /// </summary>
    public sealed class WatchedPlay
    {
        public Room Room;
        public string MatchId = "";
        /// <summary>The server's clock at song time 0, how far behind the players the play is watched, and how far it may be shown.</summary>
        public double StartServerMs, DelayMs, SyncMs = double.NegativeInfinity;
        public int Rules;
        public string[] Digests = { "", "" };
        public readonly RemoteInputs[] Inputs = new RemoteInputs[2];
        public readonly SeatStatus.Types.State[] Seats = new SeatStatus.Types.State[2];
        /// <summary>What each seat's own game counted; known once Ended.</summary>
        public readonly SeatStats[] Stats = new SeatStats[2];
        /// <summary>Everything of the play has come; and: what went before the watcher came is still coming.</summary>
        public bool Ended, CatchingUp;

        readonly Func<double> serverMs;
        public WatchedPlay(Func<double> serverMs) => this.serverMs = serverMs;
        /// <summary>The server's clock (ClockPong's) now.</summary>
        public double ServerMsNow => serverMs();
    }
}

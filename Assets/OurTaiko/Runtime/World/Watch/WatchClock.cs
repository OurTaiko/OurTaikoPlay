using System;

namespace OurTaiko.World
{
    /// <summary>
    /// The chart time a watched play is shown at: the server's song time less the watchers' delay, no further than
    /// the strikes are here (sync), and only forward. Where the sync point stands still so does the view, like a
    /// video that buffers. Behind by up to JumpSeconds it runs on at CatchUpRate until it is level; behind by more, and
    /// at the start, it is there at once. All in seconds of chart time.
    /// </summary>
    public sealed class WatchClock
    {
        public const double CatchUpRate = 1.5, JumpSeconds = 2;

        /// <summary>The chart time shown; NaN before the first.</summary>
        public double Time { get; private set; } = double.NaN;
        public bool Started => !double.IsNaN(Time);
        /// <summary>How fast the view moves: 1 live, CatchUpRate behind, 0 while it buffers.</summary>
        public double Rate { get; private set; }
        /// <summary>The last frame went to its time at once, not through what is between.</summary>
        public bool Jumped { get; private set; }
        double live = double.NaN;

        /// <summary>A frame.</summary>
        /// <param name="liveTime">The server's song time less the delay: where the view should be.</param>
        /// <param name="syncTime">How far the play may be shown; minus infinity: not at all yet.</param>
        public double Advance(double liveTime, double syncTime)
        {
            double step = double.IsNaN(live) ? 0 : Math.Max(0, liveTime - live);
            live = liveTime;
            double target = Math.Min(liveTime, syncTime);
            Jumped = false;
            if (double.IsNegativeInfinity(target)) return Time;
            if (!Started || target - Time > JumpSeconds)
            {
                Time = target;
                Jumped = true;
                Rate = target < liveTime ? 0 : 1;
                return Time;
            }
            double reach = Time + step * CatchUpRate;
            Rate = target > reach ? CatchUpRate : target < liveTime && target <= Time ? 0 : 1;
            Time = Math.Max(Time, Math.Min(target, reach));
            return Time;
        }
    }
}

using System;

namespace OurTaiko.World
{
    /// <summary>
    /// The chart time a watched play is shown at: the server's song time less the watchers' delay, no further than
    /// the strikes are here (sync), and only forward. Where the sync point stands still so does the view, like a
    /// video that buffers; once it moves on the view is at its time at once, without what is between. All in seconds
    /// of chart time.
    /// </summary>
    public sealed class WatchClock
    {
        /// <summary>The chart time shown; NaN before the first.</summary>
        public double Time { get; private set; } = double.NaN;
        public bool Started => !double.IsNaN(Time);
        /// <summary>How fast the view moves: 1, or 0 while it buffers.</summary>
        public double Rate { get; private set; }

        /// <summary>A frame.</summary>
        /// <param name="liveTime">The server's song time less the delay: where the view should be.</param>
        /// <param name="syncTime">How far the play may be shown; minus infinity: not at all yet.</param>
        public double Advance(double liveTime, double syncTime)
        {
            double target = Math.Min(liveTime, syncTime);
            if (double.IsNegativeInfinity(target)) return Time;
            Rate = target < liveTime && (!Started || target <= Time) ? 0 : 1;
            Time = Started ? Math.Max(Time, target) : target;
            return Time;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace OurTaiko
{
    /// <summary>
    /// Practice's cursor over the chart's measures, the lane's scroll to it and the playback speed.
    /// Uses parsed measure times, including hidden barlines, BPM changes, delays and branches.
    /// </summary>
    public sealed class PracticeProgress
    {
        public const double ScrollSeconds = 0.2;
        public const double PreparationSeconds = 2;
        /// <summary>
        /// Where playback starts for an attempt from the cursor: PreparationSeconds before it.
        /// The cursor remains on the requested bar. Only playback rewinds, so skipped
        /// notes stay resolved. Scale by Speed to retain two real seconds at any rate.
        /// </summary>
        public double PlaybackStart(double audioOffset, double visualOffset, double judgeOffset)
            => Target + audioOffset + visualOffset - PreparationSeconds * Speed
                + Math.Min(0, judgeOffset - visualOffset);
        /// <summary>Scrolls the lane back to where playback starts, like a measure skip; the cursor stays.</summary>
        public void Rewind(double position, double now)
        {
            Update(now);
            from = Position; to = position; began = now; Scrolling = true;
        }
        public bool Scrolling { get; private set; }
        public int SpeedTenths { get; private set; } = 10;
        public double Speed => SpeedTenths / 10.0;
        public double Position { get; private set; }
        public double Target { get; private set; }
        public int Measure { get; private set; }
        public int Count => bars.Length;
        /// <summary>The route's measure times: distinct, ascending, never empty.</summary>
        public IReadOnlyList<double> Bars => bars;
        double[] bars = Array.Empty<double>();
        double from, to, began;
        public void SetBars(IEnumerable<double> times)
        {
            bars = times.Distinct().OrderBy(x => x).ToArray();
            if (bars.Length == 0) bars = new[] { 0.0 };
        }
        /// <summary>Puts the cursor and the lane on a position at once, in the measure it lies in.</summary>
        public void PauseAt(double position, double now)
        {
            Position = Target = from = to = position; began = now; Scrolling = false;
            Measure = MeasureAt(position);
        }
        public double First => bars[0];
        /// <summary>The start of the measure a position lies in; before the first bar, the first.</summary>
        public double SnapToMeasure(double position) => bars[MeasureAt(position)];
        /// <summary>The index of the measure a position lies in (0 before the first bar).</summary>
        public int MeasureOf(double position) => MeasureAt(position);
        /// <summary>How far through the song a position is, 0 at the first bar and 1 at `end` (the chart's end).</summary>
        public double Fraction(double position, double end) =>
            end <= First ? 0 : Math.Max(0, Math.Min(1, (position - First) / (end - First)));
        int MeasureAt(double position) => MeasureAt(bars, position);
        internal static int MeasureAt(double[] bars, double position)
            => Math.Max(0, Array.FindLastIndex(bars, x => x <= position + PracticeRange.Tolerance));
        /// <summary>
        /// Moves the cursor to the next bar (direction > 0) or the one before, the lane scrolling there
        /// over ScrollSeconds; at either end it stays.
        /// </summary>
        public void Move(int direction, double now)
        {
            Update(now);
            int next = direction > 0 ? Array.FindIndex(bars, x => x > Target + 1e-7)
                : Array.FindLastIndex(bars, x => x < Target - 1e-7);
            if (next >= 0) ScrollTo(bars[next], now);
        }
        /// <summary>
        /// Puts the cursor on a position while the lane still stands at `lane`, wherever it was browsed or
        /// played to: an attempt starts from a range's start, and Rewind scrolls there from here.
        /// </summary>
        public void AimAt(double position, double lane, double now)
        {
            PauseAt(lane, now);
            Target = position;
            Measure = MeasureAt(position);
        }
        /// <summary>Moves the cursor to a position, in a measure or on its bar, the lane scrolling there over ScrollSeconds.</summary>
        public void ScrollTo(double position, double now)
        {
            from = Position; Target = to = position; began = now; Measure = MeasureAt(position); Scrolling = true;
        }
        /// <summary>
        /// Moves the cursor and the lane along the song by hand, to anywhere in a measure. It stops at the
        /// first bar and at `end` (the chart's end, or the last bar if that is later); a cursor that
        /// already stands outside them (paused in the lead-in, or after the last note) can only come back.
        /// </summary>
        public void Drag(double seconds, double end, double now)
        {
            Update(now);
            double low = Math.Min(Position, First), high = Math.Max(Position, Math.Max(end, bars[bars.Length - 1]));
            PauseAt(Math.Max(low, Math.Min(high, Position + seconds)), now);
        }
        /// <summary>
        /// A drag let go: the cursor goes to the nearest bar or one of `notes` (their times) no further
        /// than `reach` seconds away, so that a note put on the judge circle by eye is played and not
        /// skipped as already past. With none that near it stays.
        /// </summary>
        public void Settle(IEnumerable<double> notes, double reach, double now)
        {
            double? nearest = null;
            foreach (double time in bars.Concat(notes))
                if (Math.Abs(time - Target) <= reach && (nearest == null || Math.Abs(time - Target) < Math.Abs(nearest.Value - Target)))
                    nearest = time;
            if (nearest.HasValue && nearest.Value != Target) ScrollTo(nearest.Value, now);
        }
        public void Update(double now)
        {
            double t = Math.Max(0, Math.Min(1, (now - began) / ScrollSeconds));
            Position = t < 1 ? from + (to - from) * t : to;
            Scrolling = t < 1;
        }
        /// <summary>
        /// Steps the speed by tenths, within x0.1 to x3.0. Unity AudioSource supports positive pitch up
        /// to 3; keep the same range on every backend.
        /// </summary>
        public void ChangeSpeed(int direction) => SpeedTenths = Math.Max(1, Math.Min(30, SpeedTenths + direction));
    }
}

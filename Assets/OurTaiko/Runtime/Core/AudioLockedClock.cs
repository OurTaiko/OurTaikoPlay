using System;

namespace OurTaiko
{
    /// <summary>
    /// A clock that runs at the rate of the audio being heard. Port of MajdataPlay's
    /// AudioLockedGameClock (TeamMajdata, GPL-3.0), without its silent pre-roll.
    /// The time is the integral of a rate near one, so it never steps and never runs backwards. The
    /// rate is the slope of the heard position over the last seconds plus a small, bounded correction
    /// of the filtered difference to it; a difference found when the clock is first set on the audio
    /// is taken out by a temporary rate instead. All times are real seconds: a track played at another
    /// speed is followed as position ÷ speed (SongClock).
    /// </summary>
    public sealed class AudioLockedClock
    {
        /// <summary>How far the rate may be from one, and how far the slope taken from the window may be.</summary>
        const double MaxRateDeviation = 0.005, SlopeLimit = 0.002;
        /// <summary>The most the correction adds to the rate: while the difference is over LockThreshold, and under it.</summary>
        const double AcquireTrimLimit = 0.002, LockedTrimLimit = 0.0002, LockThreshold = 0.003;
        const double ErrorFilterSeconds = 0.2;
        /// <summary>The slope is a line through a sample every 100 ms over four seconds.</summary>
        const double SampleIntervalSeconds = 0.1, WindowSeconds = 4;
        const int MaxSamples = 64, MinSamples = 8;
        const double MinWindowSeconds = 2;
        const double RateSlewPerSecond = 0.003;
        /// <summary>The temporary rate for a first difference, which is believed up to a quarter second.</summary>
        const double MaxCatchUpDeviation = 0.05, MaxCatchUpDifference = 0.25;
        /// <summary>A first difference this small, in seconds, is not worth a temporary rate: the lock's own trim takes it out.</summary>
        const double MinCatchUpDifference = 0.0002;
        /// <summary>The heard position moved this far from where it should be: a seek, or the output restarted.</summary>
        const double DiscontinuitySeconds = 1.0;

        readonly double[] sampleReal = new double[MaxSamples], sampleHeard = new double[MaxSamples];
        int sampleCount, sampleHead;
        double lastReal, filtered, integral, lastHeard, sampleElapsed, slope = 1, catchUpLeft;
        double? lastHeardReal;
        bool heardLastTick;

        public bool IsSet { get; private set; }
        public double Time { get; private set; }
        public double Rate { get; private set; } = 1;
        /// <summary>Heard position − Time at the last tick that had a position.</summary>
        public double Difference { get; private set; }

        public void Clear()
        {
            Time = 0; Rate = 1; Difference = 0;
            lastReal = filtered = integral = lastHeard = sampleElapsed = catchUpLeft = 0;
            slope = 1; lastHeardReal = null; heardLastTick = false;
            sampleCount = sampleHead = 0;
            IsSet = false;
        }

        /// <summary>
        /// Sets the clock on the audio: it reads `time` at `real` while `heard` is being heard. With
        /// `catchUp` the difference between the two is taken out over at least that long.
        /// </summary>
        public void Set(double real, double time, double heard, double catchUp = 0)
        {
            Time = time; lastReal = real;
            Difference = filtered = heard - time;
            integral = 0;
            lastHeard = heard; lastHeardReal = real; heardLastTick = true;
            sampleElapsed = 0; slope = 1;
            StartCatchUp(catchUp);
            sampleCount = sampleHead = 0;
            IsSet = true;
        }

        /// <summary>
        /// Advances to `real` and returns the time. Without a heard position the clock runs on and its
        /// rate returns to one.
        /// </summary>
        /// <param name="heard">
        /// The position heard now, or null when there is none (the track ended, nothing is playing).
        /// </param>
        public double Tick(double real, double? heard)
        {
            if (!IsSet) throw new InvalidOperationException("The clock has not been set on the audio");
            double delta = real - lastReal;
            // The real clock went backwards: keep the time and measure from here.
            if (delta < 0) { lastReal = real; return Time; }
            bool had = heardLastTick;
            bool jumped = heard.HasValue && lastHeardReal.HasValue
                && Math.Abs(heard.Value - lastHeard - Math.Max(0, real - lastHeardReal.Value) * slope) > DiscontinuitySeconds;
            lastReal = real; heardLastTick = heard.HasValue;

            double caughtUp = 0;
            if (catchUpLeft > 0)
            {
                // The temporary rate counts only across an interval with a position at both ends, and ends on time.
                bool can = heard.HasValue && had && !jumped;
                caughtUp = can ? Math.Min(delta, catchUpLeft) : 0;
                catchUpLeft -= caughtUp;
                Time += delta + caughtUp * (Rate - 1);
                if (!can || catchUpLeft == 0) Rate = 1;
            }
            else Time += delta * Rate;

            if (!heard.HasValue)
            {
                Rate = MoveTowards(Rate, 1, RateSlewPerSecond * delta);
                return Time;
            }
            if (jumped) { Set(real, Time, heard.Value); return Time; }

            lastHeard = heard.Value; lastHeardReal = real;
            Difference = heard.Value - Time;
            filtered += (Difference - filtered) * (1 - Math.Exp(-delta / ErrorFilterSeconds));
            // Counted over frames: one frame is shorter than the interval at any frame rate.
            sampleElapsed += delta;
            if (sampleElapsed >= SampleIntervalSeconds)
            {
                AddSample(real, heard.Value);
                sampleElapsed %= SampleIntervalSeconds;
            }
            slope = Slope(real);

            if (!had && catchUpLeft > 0) StartCatchUp(catchUpLeft);
            if (catchUpLeft > 0) return Time;

            double trimmed = delta - caughtUp;
            double limit = Math.Abs(filtered) > LockThreshold ? AcquireTrimLimit : LockedTrimLimit;
            integral = Clamp(integral + filtered * trimmed * 0.05, -limit, limit);
            double trim = Clamp(0.25 * filtered + integral, -limit, limit);
            Rate = MoveTowards(Rate, Clamp(slope + trim, 1 - MaxRateDeviation, 1 + MaxRateDeviation), RateSlewPerSecond * trimmed);
            return Time;
        }

        /// <summary>
        /// Takes the current Difference out by a temporary rate over at least `atLeast` seconds. Not
        /// for a difference within MinCatchUpDifference, nor for one of MaxCatchUpDifference or more.
        /// </summary>
        void StartCatchUp(double atLeast)
        {
            double size = Math.Abs(Difference);
            if (atLeast > 0 && size > MinCatchUpDifference && size < MaxCatchUpDifference)
            {
                catchUpLeft = Math.Max(atLeast, size / MaxCatchUpDeviation);
                Rate = 1 + Difference / catchUpLeft;
            }
            else { catchUpLeft = 0; Rate = 1; }
        }

        void AddSample(double real, double heard)
        {
            int index;
            if (sampleCount < MaxSamples) index = (sampleHead + sampleCount++) % MaxSamples;
            else { index = sampleHead; sampleHead = (sampleHead + 1) % MaxSamples; }
            sampleReal[index] = real; sampleHeard[index] = heard;
        }

        /// <summary>Least squares over the samples of the window; one until it holds enough of them.</summary>
        double Slope(double real)
        {
            if (sampleCount < MinSamples) return 1;
            double cutoff = real - WindowSeconds, oldest = double.MaxValue, newest = double.MinValue;
            double sumX = 0, sumY = 0, sumXX = 0, sumXY = 0;
            int count = 0;
            for (int i = 0; i < sampleCount; i++)
            {
                int index = (sampleHead + i) % MaxSamples;
                // Measured from the cutoff: the sums of large times would lose the slope.
                double x = sampleReal[index] - cutoff, y = sampleHeard[index];
                if (x < 0) continue;
                count++; sumX += x; sumY += y; sumXX += x * x; sumXY += x * y;
                oldest = Math.Min(oldest, x); newest = Math.Max(newest, x);
            }
            if (count < MinSamples || newest - oldest < MinWindowSeconds) return 1;
            double denominator = count * sumXX - sumX * sumX;
            if (Math.Abs(denominator) < 1e-9) return 1;
            return Clamp((count * sumXY - sumX * sumY) / denominator, 1 - SlopeLimit, 1 + SlopeLimit);
        }

        static double MoveTowards(double current, double target, double step)
        {
            if (step <= 0) return current;
            return Math.Abs(target - current) <= step ? target : current + Math.Sign(target - current) * step;
        }

        static double Clamp(double value, double low, double high) => Math.Max(low, Math.Min(high, value));
    }
}

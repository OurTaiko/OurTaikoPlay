using System;

namespace OurTaiko
{
    /// <summary>
    /// Keeps the background movie on the song clock. MajdataPlay starts its video once and leaves it
    /// on its own clock, and OpenTaiko starts it when the chart reaches its chip; here every frame
    /// compares the movie with where the song is: a small drift is pulled in by playing the movie a
    /// little faster or slower (as SongClock pulls in the audio), a large one (a pause, a stall, the
    /// start) seeks. The movie is shown from its first frame at MOVIEOFFSET and keeps its last frame
    /// after it ends; before it starts the screen stays black.
    /// </summary>
    public static class MovieSync
    {
        /// <summary>Seek beyond this drift (in movie seconds at rate 1); below it the rate catches up.</summary>
        public const double SeekDrift = 0.25;
        /// <summary>Drift ignored, about a frame at 60 fps.</summary>
        public const double Deadband = 0.012;
        /// <summary>A drift is pulled in over this long, at most MaxNudge faster or slower.</summary>
        public const double CatchUpSeconds = 1, MaxNudge = 0.1;
        /// <summary>Playback rates are set in these steps, so a steady drift does not re-anchor every frame.</summary>
        public const double RateStep = 0.01;

        /// <summary>What the video player reports this frame; positions in movie seconds.</summary>
        public struct Player
        {
            public bool Prepared, Seeking, Playing, Ended;
            public double Position, Length;
        }

        /// <summary>What Decide asks of the video player this frame.</summary>
        public struct Plan
        {
            /// <summary>Whether a frame of the movie is on screen (false: black).</summary>
            public bool Visible;
            /// <summary>Seek here first (playback resumes after it when Play is true).</summary>
            public double? SeekTo;
            public bool Play, Pause;
            public double Rate;
        }

        /// <summary>What the video player must do this frame to stay on the song clock.</summary>
        /// <param name="target">The movie position the song is at (the heard song time - MOVIEOFFSET).</param>
        /// <param name="rate">The song's playback rate.</param>
        /// <param name="running">Whether the song clock is moving.</param>
        public static Plan Decide(double target, double rate, bool running, Player player)
        {
            if (double.IsNaN(target) || double.IsInfinity(target)) throw new ArgumentOutOfRangeException(nameof(target));
            if (double.IsNaN(rate) || rate <= 0) throw new ArgumentOutOfRangeException(nameof(rate));
            var plan = new Plan { Visible = player.Prepared && target >= 0, Rate = rate };
            if (!player.Prepared || player.Seeking) return plan;
            bool hasLength = player.Length > 0;
            double wanted = Math.Max(0, hasLength ? Math.Min(target, player.Length) : target);
            double drift = player.Position - wanted;
            bool far = Math.Abs(drift) > SeekDrift * rate;
            bool playing = running && target >= 0 && (!hasLength || target < player.Length);
            if (playing)
            {
                // Ended has rewound nothing: the song went back over the end (a seek) or the movie ran ahead.
                if (far || player.Ended) { plan.SeekTo = wanted; plan.Play = true; return plan; }
                if (!player.Playing) plan.Play = true;
                plan.Rate = Nudge(drift, rate);
                return plan;
            }
            // Past the end the movie plays out by itself and keeps its last frame.
            if (running && hasLength && target >= player.Length) return plan;
            if (player.Playing) plan.Pause = true;
            // Before it starts the first frame waits; a stopped song keeps the movie where it is
            // unless the song was moved (SongClock.Seek).
            if (far && !player.Ended) plan.SeekTo = wanted;
            else if (player.Ended && target < player.Length) plan.SeekTo = wanted;
            return plan;
        }

        /// <summary>The rate that removes drift (movie ahead: positive) over CatchUpSeconds.</summary>
        public static double Nudge(double drift, double rate)
        {
            if (Math.Abs(drift) <= Deadband * rate) return rate;
            double factor = 1 - Math.Max(-MaxNudge, Math.Min(MaxNudge, drift / (CatchUpSeconds * rate)));
            return Math.Round(rate * factor / RateStep) * RateStep;
        }
    }
}

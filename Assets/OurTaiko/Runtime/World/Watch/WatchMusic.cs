using System;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// The music of a play that is watched closely, on the view's clock (WatchClock): silent while the view buffers, at
    /// the view's own speed (the pitch stays) while it catches up. The audio device keeps its own time, so a music that
    /// has drifted off is put in its place again.
    /// </summary>
    public sealed class WatchMusic
    {
        /// <summary>The music may be this far from the view before it is set right: less is not heard, and doing so is.</summary>
        const double Tolerance = 0.08;
        /// <summary>The view holds a speed this long before the music takes it up: a view at the edge of what has come starts and stops.</summary>
        const double Settle = 0.15;
        /// <summary>The share of a new reading in the measured error: a position is read in the output's steps.</summary>
        const double Smoothing = 0.1;

        readonly AudioSource source;
        /// <summary>What the chart's time 0 is behind the music's, in seconds.</summary>
        readonly double offset;
        double speed, wanted, wantedSince, error;

        /// <param name="song">With its audio prepared, or its file's path.</param>
        public WatchMusic(AudioSource source, SongDefinition song, double offset)
        {
            this.source = source;
            this.offset = offset;
            source.loop = false;
            source.SetAudioSong(song);
        }

        /// <summary>The music's speed; 0 while it is silent.</summary>
        public double Speed => speed;
        /// <summary>How far the music is ahead of the view, in seconds, while it plays.</summary>
        public double Error => error;
        /// <summary>How often it was put in its place while it played.</summary>
        public int Corrections { get; private set; }

        /// <summary>A frame of the view.</summary>
        /// <param name="time">The chart time shown.</param>
        /// <param name="rate">How fast it moves (WatchClock.Rate).</param>
        public void Follow(double time, double rate, float fade)
        {
            double now = GameTimeline.FrameTime, target = time + offset;
            if (rate != wanted) { wanted = rate; wantedSince = now; }
            source.SetAudioFade(fade);
            // Drums are sent to the output as they are shown, so the music is where it is sent, not where it is heard.
            double? at = source.AudioClockPosition(speed);
            if (speed > 0 && at.HasValue)
            {
                double read = at.Value + AudioEngine.EnsureInstance().Timing.SoundLead * speed - target;
                error += (read - error) * Smoothing;
            }
            bool settled = now - wantedSince >= Settle;
            // Before the music's start and after its end there is none to play.
            if (speed == 0 && (target < 0 || target >= source.AudioLength())) return;
            if (settled && wanted != speed) Play(target, wanted);
            else if (speed > 0 && Math.Abs(error) > Tolerance)
            {
                // Ahead of a view that has stopped meanwhile, it waits; else it goes where the view is.
                Corrections++;
                Play(target, settled ? wanted : 0);
            }
        }

        void Play(double target, double rate)
        {
            source.StopAudio();
            error = 0;
            speed = rate;
            if (speed == 0) return;
            source.pitch = (float)speed;
            source.SeekAudio(target);
            source.PlayAudio();
        }

        /// <summary>Silence, and the decoded song is let go of.</summary>
        public void Stop() => source.ReleaseAudio();
    }
}

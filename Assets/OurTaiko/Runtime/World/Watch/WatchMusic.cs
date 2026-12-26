using System;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// The music of a watched play that is heard, on the view's clock (WatchClock): silent while the view buffers,
    /// and from where the view is once it goes on, or once what is to be heard there has been downloaded. The audio
    /// device keeps its own time, so a music that has drifted off (MusicDrift) is put in its place again.
    /// </summary>
    public sealed class WatchMusic
    {
        /// <summary>The view holds a speed this long before the music takes it up: a view at the edge of what has come starts and stops.</summary>
        const double Settle = 0.15;

        readonly AudioSource source;
        /// <summary>What the chart's time 0 is behind the music's, in seconds.</summary>
        readonly double offset;
        readonly MusicDrift drift = new MusicDrift();
        double speed, wanted, wantedSince;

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
        public double Error => drift.Error;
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
            bool settled = now - wantedSince >= Settle, isOff = false;
            // Drums are sent to the output as they are shown, so the music is where it is sent, not where it is heard.
            if (speed > 0 && source.AudioClockPosition(speed) is double at)
                isOff = drift.Read(at, AudioEngine.EnsureInstance().Timing.SoundLead, target, speed, now, settled && wanted == speed);
            // Before the music's start and after its end there is none to play.
            if (speed == 0 && (target < 0 || target >= source.AudioLength())) return;
            if (settled && wanted != speed) Play(target, wanted, false);
            else if (isOff)
            {
                // Ahead of a view that has stopped meanwhile, it waits; else it goes where the view is.
                Corrections++;
                Play(target, settled ? wanted : 0, true);
            }
        }

        void Play(double target, double rate, bool again)
        {
            if (speed != 0) source.StopAudio();
            // Not here yet: silent, and tried again on the next frame, where the view is by then.
            speed = rate != 0 && source.IsAudioReady(target) ? rate : 0;
            if (speed == 0) return;
            drift.Start(target, GameTimeline.FrameTime, again);
            source.pitch = (float)speed;
            source.SeekAudio(target);
            source.PlayAudio();
        }

        /// <summary>Silence, and the decoded song is let go of.</summary>
        public void Stop() => source.ReleaseAudio();
    }

    /// <summary>
    /// How far a playing music is from its view, by the positions its output gives. What an output says of itself is
    /// not taken for more than it is: a position stands still until the first of the music is heard (0.2 s and more on
    /// a wireless headphone), and it may be read some constant time off. Neither is the music's doing, and to start it
    /// anew for them would be to start it for ever.
    /// </summary>
    public sealed class MusicDrift
    {
        /// <summary>The music may be this far from the view before it is set right: less is not heard, and doing so is.</summary>
        public const double Tolerance = 0.08;
        /// <summary>The share of a new reading in the measured error: a position is read in the output's steps.</summary>
        const double Smoothing = 0.1;
        /// <summary>Off again so soon after it was set right, it is the reading that is off: no device's clock runs away that fast.</summary>
        const double Soon = 5;
        /// <summary>A position is this much past the start before the music counts as heard; a seek is exact to the sample only.</summary>
        const double Moved = 0.001;

        double from, startedAt, readLate;
        bool isHeard, isAgain;

        /// <summary>How far the music is ahead of the view, in seconds.</summary>
        public double Error { get; private set; }

        /// <summary>The music is started at a position.</summary>
        /// <param name="again">To set it right, not because the view changed its speed.</param>
        public void Start(double from, double now, bool again)
        {
            this.from = Math.Max(0, from);
            startedAt = now;
            isAgain = again;
            isHeard = false;
            Error = 0;
        }

        /// <summary>A frame's reading while the music plays.</summary>
        /// <param name="at">The position the output gives.</param>
        /// <param name="lead">How long the output says it takes from there to what it is sent, in real seconds.</param>
        /// <param name="target">Where the view has the music.</param>
        /// <param name="isSteady">The view moves at the music's speed.</param>
        /// <returns>The music has to be put in its place.</returns>
        public bool Read(double at, double lead, double target, double speed, double now, bool isSteady)
        {
            if (!isHeard && at <= from + Moved) return false;
            isHeard = true;
            Error += (at + (lead + readLate) * speed - target - Error) * Smoothing;
            if (Math.Abs(Error) <= Tolerance) return false;
            if (!isAgain || !isSteady || now - startedAt > Soon) return true;
            readLate -= Error / speed;
            Error = 0;
            return false;
        }
    }
}

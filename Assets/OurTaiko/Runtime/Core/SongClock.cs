using System;

namespace OurTaiko
{
    /// <summary>
    /// Song progress shares one origin with the audio clock. Only Update advances Time, so every
    /// judgment and effect in a frame sees the same value.
    /// Like MajdataPlay's GamePlayManager, the track starts once the clock reaches it and the clock
    /// restarts from that moment. From the first position the track is heard at, the clock is locked
    /// to it for as long as it plays (AudioLockedClock): what it differs by at the start goes over
    /// SyncSeconds at least, and it then keeps the audio's own rate, so a long song does not drift.
    /// Without a heard position (no audio, an output that gives none) it runs on the real clock.
    /// </summary>
    public sealed class SongClock
    {
        /// <summary>The least time the difference found at the track's start takes to go.</summary>
        public const double SyncSeconds = 2;
        readonly AudioLockedClock locked = new AudioLockedClock();
        /// <summary>
        /// The least time the difference found when the track is first heard takes to go: SyncSeconds,
        /// less when the track leads in with silence that ends sooner.
        /// </summary>
        double settle = SyncSeconds;
        double origin, runningSince, trackPosition, trackStart = double.NaN;
        bool paused, trackWaiting;
        public bool Started { get; private set; }
        public double Time { get; private set; } = -2;
        public double Rate { get; private set; } = 1;

        /// <summary>Starts the clock `countdown` seconds before the song's zero; the track waits for its start.</summary>
        public void Start(double now, double countdown)
        {
            Started = true;
            Rate = 1;
            paused = false;
            runningSince = now;
            origin = now + countdown;
            Time = -countdown;
            WaitForTrack(0);
        }

        /// <summary>
        /// How far the clock is from the heard position (heard − clock, song seconds), and the rate it
        /// runs at against the real clock; zero and one while it is not locked.
        /// </summary>
        public double AudioDifference => locked.IsSet ? locked.Difference * Rate : 0;
        public double LockRate => locked.IsSet ? locked.Rate : 1;

        /// <summary>
        /// Advances Time to `now`. `playbackPosition` is where the track is heard; once it has moved from
        /// where the track was started, the clock locks to it.
        /// </summary>
        public void Update(double now, double? playbackPosition = null)
        {
            // Start/resume can happen after this frame was sampled.
            if (!Started || paused || now < runningSince) return;
            if (locked.IsSet)
            {
                Time = locked.Tick(now, playbackPosition / Rate) * Rate;
                return;
            }
            Time = (now - origin) * Rate;
            // The track is heard once its position has moved from where it was started. This frame keeps
            // the real clock's time, so the lock shows from the next one and nothing steps.
            if (playbackPosition.HasValue && playbackPosition.Value > trackStart)
                locked.Set(now, Time / Rate, playbackPosition.Value / Rate, settle);
        }

        public void Pause() { paused = true; trackWaiting = false; locked.Clear(); }

        /// <summary>
        /// Puts the clock on a position at a rate and leaves it paused. Seeking is deliberately paused;
        /// publishing a new position must never judge skipped notes.
        /// </summary>
        public void Seek(double position, double rate = 1)
        {
            if (double.IsNaN(position) || double.IsInfinity(position)) throw new ArgumentOutOfRangeException(nameof(position));
            if (double.IsNaN(rate) || double.IsInfinity(rate) || rate <= 0) throw new ArgumentOutOfRangeException(nameof(rate));
            Started = true; paused = true; trackWaiting = false; Time = position; Rate = rate;
            locked.Clear();
        }

        /// <summary>Runs on from where the clock was paused; the track waits to be started at that position.</summary>
        public void Resume(double now)
        {
            if (!Started || !paused) return;
            runningSince = now;
            origin = now - Time / Rate;
            paused = false;
            WaitForTrack(Math.Max(0, Time));
        }

        /// <summary>The track position to play now, once the clock has reached it.</summary>
        public double? TrackDue(double now)
        {
            if (!Started || paused || !trackWaiting || (now - origin) * Rate < trackPosition) return null;
            return trackPosition;
        }

        /// <summary>
        /// The track was started at the position TrackDue gave: the clock restarts from this moment.
        /// MajdataPlay: _audioStartTime = timer - _audioTrackStartAt right after Play().
        /// </summary>
        /// <param name="heardAfter">
        /// Real seconds until what was just started is heard. The clock is set back by it, so
        /// it reads the heard position instead of the sent one (ClockTiming.StartDelay).
        /// </param>
        public void TrackStarted(double now, double heardAfter = 0)
        {
            if (TrackDue(now) == null) return;
            trackWaiting = false;
            trackStart = trackPosition;
            origin = now + heardAfter - trackPosition / Rate;
            locked.Clear();
        }

        /// <summary>
        /// The track was started with `silence` real seconds before it (AudioBus.PlayAfter), to reach
        /// the position the clock waits for when the clock does: its position is heard from now, before
        /// the music, so the clock is set on the audio during the countdown and stands on it when the
        /// music comes. What they differ by goes within half of the silence.
        /// </summary>
        public void TrackLeadsIn(double now, double silence)
        {
            if (!Started || paused || !trackWaiting || silence <= 0 || (now - origin) * Rate >= trackPosition) return;
            trackWaiting = false;
            trackStart = trackPosition - silence * Rate;
            settle = Math.Min(SyncSeconds, silence / 2);
            locked.Clear();
        }

        /// <summary>Nothing is left to play (no audio, or the position is past its end): the clock runs on alone.</summary>
        public void SkipTrack() { trackWaiting = false; trackStart = double.NaN; locked.Clear(); }

        void WaitForTrack(double position)
        {
            trackWaiting = true;
            trackPosition = position;
            trackStart = double.NaN;
            settle = SyncSeconds;
            locked.Clear();
        }
    }
}

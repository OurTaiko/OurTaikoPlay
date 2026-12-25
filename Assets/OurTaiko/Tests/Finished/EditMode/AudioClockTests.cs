using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>AudioOptions.clock chooses what the song clock reads; ClockTiming is how each output carries it out.</summary>
    public sealed class AudioClockTests
    {
        const double L = 0.026;

        static ClockTiming Timing(AudioClock clock, AudioBackend backend)
            => new ClockTiming(new AudioOptions { clock = clock }.HeardClock(backend), backend, L);

        static (double, double, double) Parts(ClockTiming t) => (t.SoundLead, t.PositionLead, t.StartDelay);

        [Test] public void AutomaticAndTheMatchingChoiceKeepEachBackendAsItWas()
        {
            // BassSimple: the clock is pulled to the stream position as it is; autoplay sounds lead by the latency.
            Assert.That(Parts(Timing(AudioClock.Automatic, AudioBackend.BassSimple)), Is.EqualTo((L, 0.0, 0.0)));
            Assert.That(Parts(Timing(AudioClock.Heard, AudioBackend.BassSimple)), Is.EqualTo((L, 0.0, 0.0)));
            // BassWASAPI, BassASIO: a stopwatch from Play(), nothing moved.
            foreach (var backend in new[] { AudioBackend.BassWASAPI, AudioBackend.BassASIO })
            {
                Assert.That(Parts(Timing(AudioClock.Automatic, backend)), Is.EqualTo((0.0, 0.0, 0.0)));
                Assert.That(Parts(Timing(AudioClock.Sent, backend)), Is.EqualTo((0.0, 0.0, 0.0)));
            }
        }

        /// <summary>What is timed on the music itself (the movie, the lyrics) is shown with the music heard on either clock.</summary>
        [Test] public void TheMusicIsHeardALatencyBehindASentClockOnly()
        {
            foreach (var backend in new[] { AudioBackend.BassSimple, AudioBackend.BassWASAPI, AudioBackend.BassASIO })
            {
                Assert.That(Timing(AudioClock.Heard, backend).HeardLag, Is.EqualTo(0));
                Assert.That(Timing(AudioClock.Sent, backend).HeardLag, Is.EqualTo(L));
            }
            Assert.That(Timing(AudioClock.Automatic, AudioBackend.BassSimple).HeardLag, Is.EqualTo(0));
            Assert.That(Timing(AudioClock.Automatic, AudioBackend.BassWASAPI).HeardLag, Is.EqualTo(L));
        }

        [Test] public void TheOtherChoiceMovesTheClockByTheLatency()
        {
            Assert.That(Parts(Timing(AudioClock.Sent, AudioBackend.BassSimple)), Is.EqualTo((0.0, L, 0.0)));
            foreach (var backend in new[] { AudioBackend.BassWASAPI, AudioBackend.BassASIO })
                Assert.That(Parts(Timing(AudioClock.Heard, backend)), Is.EqualTo((L, 0.0, L)));
        }

        [Test] public void AHeardClockStartsBehindTheTrackByTheDelay()
        {
            var sent = new SongClock(); var heard = new SongClock();
            foreach (var clock in new[] { sent, heard }) { clock.Start(8, 2); clock.Update(10.01); }
            sent.TrackStarted(10.02);
            heard.TrackStarted(10.02, L);
            sent.Update(10.5); heard.Update(10.5);
            Assert.That(sent.Time, Is.EqualTo(0.48).Within(1e-9));
            Assert.That(heard.Time, Is.EqualTo(0.48 - L).Within(1e-9));
            // Practice speed: the delay is real time.
            var half = new SongClock();
            half.Seek(4, 0.5); half.Resume(20);
            half.TrackStarted(20, L);
            half.Update(21);
            Assert.That(half.Time, Is.EqualTo(4 + (1 - L) * 0.5).Within(1e-9));
        }
    }
}

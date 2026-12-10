using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class SongClockTests
    {
        [Test]
        public void CountdownStartsTheTrackAndTheClockRestartsThere()
        {
            var clock = new SongClock();
            Assert.That(clock.Started, Is.False);
            Assert.That(clock.Time, Is.EqualTo(-2));
            Assert.That(clock.TrackDue(0), Is.Null);
            clock.Start(100, 3);
            clock.Update(99.999); // The frame began before Start.
            Assert.That(clock.Time, Is.EqualTo(-3));
            Assert.That(clock.TrackDue(102.999), Is.Null);
            // The frame passes the countdown; the track starts a little later, from its beginning.
            clock.Update(103.01);
            Assert.That(clock.Time, Is.EqualTo(0.01).Within(1e-9));
            Assert.That(clock.TrackDue(103.02), Is.EqualTo(0));
            clock.TrackStarted(103.02);
            Assert.That(clock.TrackDue(103.03), Is.Null);
            Assert.That(clock.Time, Is.EqualTo(0.01).Within(1e-9)); // This frame's time stays published.
            clock.Update(103.05);
            Assert.That(clock.Time, Is.EqualTo(0.03).Within(1e-9));
        }

        /// <summary>Runs the clock through frames at `fps` from `from` for `seconds`; it must move on at each.</summary>
        /// <param name="heard">heard(now) is the track position heard at a frame's time.</param>
        static void Run(SongClock clock, double from, double seconds, System.Func<double, double?> heard, double fps = 60,
            System.Action<double> eachFrame = null)
        {
            int frames = (int)System.Math.Round(seconds * fps);
            for (int i = 1; i <= frames; i++)
            {
                double now = from + i / fps, before = clock.Time;
                clock.Update(now, heard(now));
                Assert.That(clock.Time, Is.GreaterThan(before), "the clock never stops or runs backwards");
                eachFrame?.Invoke(now);
            }
        }

        [Test]
        public void TheDifferenceAtTheTrackStartGoesWithoutAStep()
        {
            var clock = new SongClock();
            clock.Start(8, 2);
            clock.Update(9, 0.5); // No track yet: a position means nothing.
            Assert.That(clock.Time, Is.EqualTo(-1));
            clock.TrackStarted(10);
            // Started but not heard to move yet: the real clock.
            clock.Update(10.05, 0);
            Assert.That(clock.Time, Is.EqualTo(0.05).Within(1e-9));
            Assert.That(clock.LockRate, Is.EqualTo(1));
            // The track is heard 20 ms behind the real clock. The frame that finds out keeps its time.
            double Heard(double now) => now - 10 - 0.02;
            clock.Update(10.1, Heard(10.1));
            Assert.That(clock.Time, Is.EqualTo(0.1).Within(1e-9));
            Assert.That(clock.LockRate, Is.LessThan(1).And.GreaterThan(0.95));
            // Half of it is left after half of SyncSeconds, none after all of it.
            Run(clock, 10.1, SongClock.SyncSeconds / 2, now => Heard(now));
            Assert.That(clock.Time - Heard(10.1 + SongClock.SyncSeconds / 2), Is.EqualTo(0.01).Within(1e-6));
            Run(clock, 10.1 + SongClock.SyncSeconds / 2, SongClock.SyncSeconds / 2 + 1, now => Heard(now));
            Assert.That(clock.Time, Is.EqualTo(Heard(13.1)).Within(0.0005));
            Assert.That(clock.AudioDifference, Is.EqualTo(0).Within(0.0005));
        }

        /// <summary>
        /// The output's clock is not the computer's: 500 parts in a million apart is 60 ms after two
        /// minutes on the real clock.
        /// </summary>
        [TestCase(1.0005)]
        [TestCase(0.9995)]
        public void ALongSongStaysOnTheAudio(double audioRate)
        {
            var clock = new SongClock();
            clock.Start(8, 2);
            clock.TrackStarted(10);
            double Heard(double now) => (now - 10) * audioRate;
            double worst = 0;
            Run(clock, 10, 120, now => Heard(now), 60, now => { if (now > 20) worst = System.Math.Max(worst, System.Math.Abs(clock.Time - Heard(now))); });
            Assert.That(worst, Is.LessThan(0.002));
            Assert.That(clock.LockRate, Is.EqualTo(audioRate).Within(0.0001));
        }

        /// <summary>BASS reports the position in steps of the device period.</summary>
        [TestCase(60, 0.008)]
        [TestCase(120, 0.008)]
        [TestCase(144, 0.016)]
        public void APositionInStepsIsFollowedSmoothly(double fps, double step)
        {
            var clock = new SongClock();
            clock.Start(8, 2);
            clock.TrackStarted(10);
            double Stepped(double now) => System.Math.Floor((now - 10) / step) * step;
            double last = double.NaN, worstFrame = 0;
            Run(clock, 10, 30, now => Stepped(now), fps, now =>
            {
                // Every frame is as long as a real one to within half a percent, whatever the steps do.
                if (!double.IsNaN(last) && now > 13) worstFrame = System.Math.Max(worstFrame, System.Math.Abs((clock.Time - last) * fps - 1));
                last = clock.Time;
            });
            Assert.That(worstFrame, Is.LessThan(0.0051));
            // On the middle of the steps: the position reads half a step late on average.
            Assert.That(clock.Time, Is.EqualTo(30 - step / 2).Within(0.002));
        }

        [Test]
        public void PracticeRateIsFollowedInTrackSeconds()
        {
            var clock = new SongClock();
            clock.Seek(10, 0.5);
            clock.Resume(100);
            Assert.That(clock.TrackDue(100), Is.EqualTo(10));
            clock.TrackStarted(100);
            // Two real seconds are one track second; the track is heard 10 ms of itself behind.
            double Heard(double now) => 10 + (now - 100) * 0.5 - 0.01;
            Run(clock, 100, 6, now => Heard(now));
            Assert.That(clock.Rate, Is.EqualTo(0.5));
            Assert.That(clock.Time, Is.EqualTo(Heard(106)).Within(0.0005));
        }

        /// <summary>
        /// The music starts behind silence as the countdown does: its position is heard from then on,
        /// and the clock stands on the audio by the time the music comes.
        /// </summary>
        [Test]
        public void ATrackThatLeadsInHasTheClockOnItBeforeTheMusic()
        {
            var clock = new SongClock();
            clock.Start(100, 3);
            clock.TrackLeadsIn(100.001, 3);
            Assert.That(clock.TrackDue(103.5), Is.Null, "It is already playing: nothing is started at zero.");
            // Heard 20 ms behind the real clock, from three seconds before the music.
            double Heard(double now) => System.Math.Max(-3, now - 103 - 0.02);
            clock.Update(100.01, Heard(100.01));
            Assert.That(clock.LockRate, Is.EqualTo(1), "Not heard to move yet.");
            clock.Update(100.03, Heard(100.03));
            Assert.That(clock.Time, Is.EqualTo(-2.97).Within(1e-9));
            Assert.That(clock.LockRate, Is.LessThan(1), "Set on the audio in the silence.");
            // Gone within half of the silence, not SyncSeconds.
            Run(clock, 100.03, 1.6, now => Heard(now));
            Assert.That(clock.Time, Is.LessThan(-1.3));
            Assert.That(clock.Time, Is.EqualTo(Heard(101.63)).Within(0.0005));
            Run(clock, 101.63, 1.5, now => Heard(now));
            Assert.That(clock.Time, Is.EqualTo(Heard(103.13)).Within(0.0005), "At the music: on the audio.");
            Assert.That(clock.AudioDifference, Is.EqualTo(0).Within(0.0005));
        }

        [Test]
        public void LeadingInIsOnlyForATrackTheClockStillWaitsFor()
        {
            // Past the track's start: it is started the usual way.
            var clock = new SongClock();
            clock.Start(100, 3);
            clock.Update(103.01);
            clock.TrackLeadsIn(103.01, 3);
            Assert.That(clock.TrackDue(103.02), Is.EqualTo(0));
            // After a pause the track starts where the clock stopped, and the difference takes SyncSeconds again.
            clock = new SongClock();
            clock.Start(100, 3);
            clock.TrackLeadsIn(100, 3);
            clock.Update(101, -2.01);
            clock.Pause();
            clock.Resume(110);
            Assert.That(clock.TrackDue(111.99), Is.Null);
            Assert.That(clock.TrackDue(112), Is.EqualTo(0));
            clock.TrackStarted(112);
            clock.Update(112.1, 0.09);
            Assert.That(clock.LockRate, Is.EqualTo(1 - 0.01 / SongClock.SyncSeconds).Within(1e-9));
        }

        [Test]
        public void TheClockRunsOnWhenTheTrackEnds()
        {
            var clock = new SongClock();
            clock.Start(8, 2);
            clock.TrackStarted(10);
            double Heard(double now) => (now - 10) * 1.0005;
            Run(clock, 10, 30, now => Heard(now));
            double at = clock.Time;
            // Nothing is heard any more: no step, and the rate comes back to the real clock's.
            Run(clock, 40, 5, now => null);
            Assert.That(clock.Time - at, Is.EqualTo(5).Within(0.003));
            Assert.That(clock.LockRate, Is.EqualTo(1));
        }

        [Test]
        public void ResumeRestartsTheTrackWhereTheClockStopped()
        {
            var clock = new SongClock();
            clock.Start(100, 3);
            clock.Update(103);
            clock.TrackStarted(103);
            clock.Update(104);
            clock.Pause();
            Assert.That(clock.TrackDue(110), Is.Null);
            clock.Update(110, 8);
            Assert.That(clock.Time, Is.EqualTo(1));
            clock.Resume(120);
            clock.Update(119.999);
            Assert.That(clock.Time, Is.EqualTo(1));
            Assert.That(clock.TrackDue(120), Is.EqualTo(1));
            clock.TrackStarted(120.01);
            clock.Update(121.01, 1.9);
            Assert.That(clock.Time, Is.EqualTo(2).Within(1e-9));
            // The difference goes only between two frames that both heard the track.
            clock.Update(121.11);
            Assert.That(clock.Time, Is.EqualTo(2.1).Within(1e-9));
            clock.Update(121.21, 2.1);
            clock.Update(121.31, 2.2);
            Assert.That(clock.Time, Is.LessThan(2.3).And.GreaterThan(2.29));
        }

        [Test]
        public void ResumeDuringCountdownWaitsForTheTrackStart()
        {
            var clock = new SongClock();
            clock.Start(10, 2);
            clock.Update(11);
            clock.Pause();
            clock.Resume(20);
            Assert.That(clock.Time, Is.EqualTo(-1));
            Assert.That(clock.TrackDue(20.999), Is.Null);
            Assert.That(clock.TrackDue(21), Is.EqualTo(0));
        }

        [Test]
        public void SkippedTrackLeavesTheClockRunningUncorrected()
        {
            var clock = new SongClock();
            clock.Start(10, 2);
            clock.Update(12);
            clock.SkipTrack();
            Assert.That(clock.TrackDue(12), Is.Null);
            clock.Update(12.5, 9);
            clock.Update(13);
            Assert.That(clock.Time, Is.EqualTo(1));
        }
    }
}

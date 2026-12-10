using System;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class AudioLockedClockTests
    {
        [Test]
        public void ItMustBeSetBeforeItTicks()
        {
            var clock = new AudioLockedClock();
            Assert.That(clock.IsSet, Is.False);
            Assert.Throws<InvalidOperationException>(() => clock.Tick(1, 0));
            clock.Set(1, 5, 5);
            Assert.That(clock.IsSet, Is.True);
            Assert.That(clock.Tick(1.5, 5.5), Is.EqualTo(5.5).Within(1e-9));
            clock.Clear();
            Assert.That(clock.IsSet, Is.False);
            Assert.That(clock.Rate, Is.EqualTo(1));
        }

        /// <summary>
        /// A first difference is believed as the output's delay up to a quarter second and taken out by a
        /// rate of at most five percent; a larger one is left to the slow correction.
        /// </summary>
        [TestCase(0.02, 2.0)]
        [TestCase(-0.02, 2.0)]
        [TestCase(0.2, 4.0)]
        public void AFirstDifferenceGoesAtATemporaryRate(double difference, double seconds)
        {
            var clock = new AudioLockedClock();
            clock.Set(0, 0, difference, 2);
            Assert.That(clock.Rate, Is.EqualTo(1 + difference / seconds).Within(1e-9));
            for (int i = 1; i <= (int)Math.Round(seconds * 100); i++) clock.Tick(i / 100.0, i / 100.0 + difference);
            Assert.That(clock.Time, Is.EqualTo(seconds + difference).Within(1e-6));
            // The temporary rate is over; what follows is the ordinary small correction.
            double end = Math.Round(seconds * 100) / 100.0 + 0.01;
            clock.Tick(end, end + difference);
            Assert.That(clock.Rate, Is.EqualTo(1).Within(0.001));
        }

        [Test]
        public void ALargeFirstDifferenceIsNotChased()
        {
            var clock = new AudioLockedClock();
            clock.Set(0, 0, 0.4, 2);
            Assert.That(clock.Rate, Is.EqualTo(1));
            for (int i = 1; i <= 200; i++) clock.Tick(i / 100.0, i / 100.0 + 0.4);
            Assert.That(clock.Rate, Is.LessThanOrEqualTo(1.005));
            Assert.That(clock.Time, Is.LessThan(2.01));
        }

        [Test]
        public void ASeekOfTheTrackSetsTheClockAgainWithoutAStep()
        {
            var clock = new AudioLockedClock();
            clock.Set(0, 0, 0);
            for (int i = 1; i <= 300; i++) clock.Tick(i / 100.0, i / 100.0);
            double before = clock.Time;
            // The position is suddenly 30 s on.
            clock.Tick(3.01, 33.01);
            Assert.That(clock.Time, Is.EqualTo(before + 0.01).Within(1e-6));
            Assert.That(clock.Difference, Is.EqualTo(30).Within(1e-3));
            Assert.That(clock.Rate, Is.EqualTo(1));
        }

        [Test]
        public void TheRealClockGoingBackwardsDoesNotMoveTheTime()
        {
            var clock = new AudioLockedClock();
            clock.Set(10, 0, 0);
            clock.Tick(11, 1);
            Assert.That(clock.Tick(10.5, 1), Is.EqualTo(1).Within(1e-9));
            Assert.That(clock.Tick(10.6, 1.1), Is.EqualTo(1.1).Within(1e-3));
        }

        /// <summary>The slope is measured the same an hour into a session as at its start.</summary>
        [TestCase(0.0)]
        [TestCase(36000.0)]
        public void TheRateFollowsTheAudioWhereverTheRealClockStands(double startedAt)
        {
            var clock = new AudioLockedClock();
            clock.Set(startedAt, 0, 0);
            for (int i = 1; i <= 60 * 60; i++) clock.Tick(startedAt + i / 60.0, i / 60.0 * 1.001);
            Assert.That(clock.Rate, Is.EqualTo(1.001).Within(0.0001));
            Assert.That(clock.Difference, Is.EqualTo(0).Within(0.001));
        }
    }
}

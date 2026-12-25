using System;
using NUnit.Framework;
using OurTaiko.World;

namespace OurTaiko.Tests
{
    /// <summary>When a watched play's music is put in its place again (MusicDrift).</summary>
    public sealed class WatchMusicTests
    {
        /// <summary>Thirty seconds of music whose output takes `latency` and says it takes `said`; how often it is started anew, and how far off it is at last.</summary>
        static (int Corrections, double Off) Play(double latency, double said, double fps, double late = 0, double rate = 1)
        {
            var drift = new MusicDrift();
            int corrections = 0;
            double from = 10, startedAt = late;
            drift.Start(from, 0, false);
            for (double now = 0; now < 30; now += 1 / fps)
            {
                double at = from + Math.Max(0, now - startedAt - latency) * rate;
                if (!drift.Read(at, said, 10 + now, 1, now, true)) continue;
                corrections++;
                (from, startedAt) = (10 + now, now);
                drift.Start(from, now, true);
            }
            return (corrections, from + (30 - startedAt) * rate - 40);
        }

        [Test] public void AMusicInItsPlaceIsLeftAloneHoweverLateItIsHeard([Values(0.026, 0.5)] double latency)
            => Assert.That(Play(latency, latency, 60), Is.EqualTo((0, 0.0)).Within(1e-6));

        [TestCase(0.3, 0), TestCase(0.026, 0.3)]
        public void AnOutputThatIsWrongAboutItselfDoesNotStartItOverAndOver(double latency, double said)
        {
            var (corrections, off) = Play(latency, said, 120);
            Assert.That(corrections, Is.LessThanOrEqualTo(1));
            Assert.That(off, Is.EqualTo(0).Within(1e-6));
        }

        [Test] public void AMusicThatIsOffIsSetRight()
        {
            var (corrections, off) = Play(0.03, 0.03, 60, late: 0.2);
            Assert.That(corrections, Is.EqualTo(1));
            Assert.That(off, Is.EqualTo(0).Within(1e-6));
            (corrections, off) = Play(0.03, 0.03, 60, rate: 1.01);
            Assert.That(corrections, Is.InRange(2, 4), "A device's clock that runs a hundredth too fast.");
            Assert.That(off, Is.EqualTo(0).Within(MusicDrift.Tolerance + 0.03));
        }
    }
}

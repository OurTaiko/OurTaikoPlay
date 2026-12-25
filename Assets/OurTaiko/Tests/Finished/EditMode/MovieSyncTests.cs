using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class MovieSyncTests
    {
        static MovieSync.Player Ready(double position, bool playing = false, double length = 60)
            => new MovieSync.Player { Prepared = true, Playing = playing, Position = position, Length = length };

        [Test]
        public void StartsFromItsFirstFrameWhenTheSongReachesIt()
        {
            var plan = MovieSync.Decide(0.004, 1, true, Ready(0));
            Assert.That(plan.Visible, Is.True);
            Assert.That(plan.Play, Is.True);
            Assert.That(plan.SeekTo, Is.Null);
            Assert.That(plan.Rate, Is.EqualTo(1));
        }

        [Test]
        public void SmallDriftChangesTheRateLargeDriftSeeks()
        {
            Assert.That(MovieSync.Decide(10, 1, true, Ready(10.005, true)).Rate, Is.EqualTo(1), "within the deadband");
            var behind = MovieSync.Decide(10, 1, true, Ready(9.9, true));
            Assert.That(behind.SeekTo, Is.Null);
            Assert.That(behind.Play, Is.False, "already playing");
            Assert.That(behind.Rate, Is.EqualTo(1.1).Within(1e-9));
            Assert.That(MovieSync.Decide(10, 1, true, Ready(10.05, true)).Rate, Is.EqualTo(0.95).Within(1e-9));
            Assert.That(MovieSync.Decide(10, 1, true, Ready(10.2, true)).Rate, Is.EqualTo(0.9).Within(1e-9), "at most 10 %");
            var far = MovieSync.Decide(10, 1, true, Ready(9.5, true));
            Assert.That(far.SeekTo, Is.EqualTo(10));
            Assert.That(far.Play, Is.True);
        }

        [Test]
        public void PausesWithTheSongAndWaitsForASeekToFinish()
        {
            var plan = MovieSync.Decide(10, 1, false, Ready(10, true));
            Assert.That(plan.Pause, Is.True);
            Assert.That(plan.SeekTo, Is.Null);
            Assert.That(plan.Visible, Is.True, "a paused song keeps its frame");
            // The song was moved while stopped: the movie follows, still paused.
            plan = MovieSync.Decide(30, 1, false, Ready(10));
            Assert.That(plan.SeekTo, Is.EqualTo(30));
            Assert.That(plan.Play, Is.False);
            var seeking = new MovieSync.Player { Prepared = true, Seeking = true, Position = 3, Length = 60 };
            plan = MovieSync.Decide(10, 1, true, seeking);
            Assert.That(plan.Play || plan.Pause || plan.SeekTo.HasValue, Is.False);
        }
    }
}

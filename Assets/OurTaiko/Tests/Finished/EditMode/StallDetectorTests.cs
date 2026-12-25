using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class StallDetectorTests
    {
        [Test]
        public void NoFrameForTwoSecondsIsReportedWithWhereItStopped()
        {
            var detector = new StallDetector();
            Assert.That(detector.Check(100), Is.Null, "Nothing to say before the first frame.");
            detector.Beat(10, 500, "Play.Single");
            detector.Doing("play: starting a drum sound");
            Assert.That(detector.Check(11.9), Is.Null);
            string report = detector.Check(12.1);
            Assert.That(report, Does.Contain("No frame for 2.1 s"));
            Assert.That(report, Does.Contain("frame 500"));
            Assert.That(report, Does.Contain("Play.Single"));
            Assert.That(report, Does.Contain("in: play: starting a drum sound"));
            // Said again only every ten seconds while it lasts.
            Assert.That(detector.Check(15), Is.Null);
            Assert.That(detector.Check(22.2), Does.Contain("No frame for 12.2 s"));
        }

        [Test]
        public void AGameTheSystemPausedIsNotStalled()
        {
            var detector = new StallDetector();
            detector.Beat(0, 1, "Play.Single");
            detector.Paused(true, 0.1);
            Assert.That(detector.Check(600), Is.Null);
            // Back: the time away does not count, the next stall does.
            detector.Paused(false, 600);
            Assert.That(detector.Check(601.9), Is.Null);
            Assert.That(detector.Check(602.5), Does.Contain("No frame for 2.5 s"));
        }
    }
}

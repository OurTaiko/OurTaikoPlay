using System.IO;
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
        public void FramesComingAgainIsSaidOnceAfterAReportedStall()
        {
            var detector = new StallDetector();
            Assert.That(detector.Beat(0, 1, "Entry"), Is.Null);
            Assert.That(detector.Beat(0.016, 2, "Entry"), Is.Null);
            // A long frame that was never reported is not worth a line.
            Assert.That(detector.Beat(1.5, 3, "Entry"), Is.Null);
            detector.Doing("input: asking the keyboard source");
            Assert.That(detector.Check(4), Is.Not.Null);
            string again = detector.Beat(7.5, 4, "Entry");
            Assert.That(again, Does.Contain("Frames again after 6.0 s"));
            Assert.That(again, Does.Contain("in: input: asking the keyboard source"));
            Assert.That(detector.Beat(7.516, 5, "Entry"), Is.Null);
            Assert.That(detector.Check(8), Is.Null);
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

        [Test]
        public void TheNewestSystemDiagnosticsAreKept()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ourtaiko-diagnostics-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                for (int i = 0; i < 13; i++) File.WriteAllText(Path.Combine(folder, $"metrickit-202612{i + 10}-000000-0.json"), "{}");
                File.WriteAllText(Path.Combine(folder, "ourtaiko-20261206-000000.log"), "");
                Assert.That(SystemDiagnostics.Prune(folder, SystemDiagnostics.KeptFiles), Is.EqualTo(10));
                var left = Directory.GetFiles(folder, SystemDiagnostics.Pattern);
                Assert.That(left.Length, Is.EqualTo(10));
                Assert.That(File.Exists(Path.Combine(folder, "metrickit-20261210-000000-0.json")), Is.False, "The oldest go.");
                Assert.That(File.Exists(Path.Combine(folder, "metrickit-20261222-000000-0.json")), Is.True);
                Assert.That(File.Exists(Path.Combine(folder, "ourtaiko-20261206-000000.log")), Is.True, "Log files are not its to remove.");
            }
            finally { Directory.Delete(folder, true); }
        }
    }
}

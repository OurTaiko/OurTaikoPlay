using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class PressTimeMapTests
    {
        [Test]
        public void APressIsPlacedBetweenTheLastTwoFrames()
        {
            var map = new PressTimeMap();
            map.Frame(10, 1, 100);
            Assert.That(map.At(9.99), Is.EqualTo(1), "One frame has no line yet.");
            map.Frame(10.016, 1.016, 101);
            Assert.That(map.At(10.004), Is.EqualTo(1.004).Within(1e-9));
            Assert.That(map.At(10.016), Is.EqualTo(1.016).Within(1e-9));
            // From before the frame before, and from after this frame's time was taken.
            Assert.That(map.At(9), Is.EqualTo(1).Within(1e-9));
            Assert.That(map.At(10.02), Is.EqualTo(1.016).Within(1e-9));
        }

        /// <summary>
        /// Three presses inside one frame were all judged at its time; the same press 10 ms late was
        /// 10 ms to a frame more late, by where the note fell between frames.
        /// </summary>
        [TestCase(60)]
        [TestCase(120)]
        [TestCase(144)]
        public void PressesInsideOneFrameAreToldApart(double fps)
        {
            var map = new PressTimeMap();
            map.Frame(5, 2, 1);
            map.Frame(5 + 1 / fps, 2 + 1 / fps, 2);
            Assert.That(map.At(5.000), Is.EqualTo(2.000).Within(1e-9));
            Assert.That(map.At(5.002), Is.EqualTo(2.002).Within(1e-9));
            Assert.That(map.At(5.005), Is.EqualTo(2.005).Within(1e-9));
        }

        [Test]
        public void TheChartsOwnRateIsFollowed()
        {
            // Practice at half speed, and a clock running a little fast on the audio.
            var map = new PressTimeMap();
            map.Frame(0, 10, 1);
            map.Frame(0.02, 10.01, 2);
            Assert.That(map.At(0.01), Is.EqualTo(10.005).Within(1e-9));
            map.Frame(0.04, 10.02002, 3);
            Assert.That(map.At(0.03), Is.EqualTo(10.01501).Within(1e-9));
        }

        [Test]
        public void AFrameThatDoesNotFollowHasNoLine()
        {
            var map = new PressTimeMap();
            map.Frame(0, 1, 1);
            map.Frame(0.016, 1.016, 2);
            // A frame was skipped.
            map.Frame(0.05, 1.05, 4);
            Assert.That(map.At(0.04), Is.EqualTo(1.05));
            map.Frame(0.066, 1.066, 5);
            Assert.That(map.At(0.058), Is.EqualTo(1.058).Within(1e-9));
            // Paused: the chart stands still.
            map.Frame(0.082, 1.066, 6);
            Assert.That(map.At(0.07), Is.EqualTo(1.066));
            // A seek back, a seek far on, a stall.
            map.Frame(0.098, 0.5, 7);
            Assert.That(map.At(0.09), Is.EqualTo(0.5));
            map.Frame(0.114, 30, 8);
            Assert.That(map.At(0.1), Is.EqualTo(30));
            map.Frame(1.2, 31.086, 9);
            Assert.That(map.At(1), Is.EqualTo(31.086));
        }

        [Test]
        public void ASecondLookInTheSameFrameKeepsTheLine()
        {
            var map = new PressTimeMap();
            map.Frame(0, 1, 1);
            map.Frame(0.016, 1.016, 2);
            map.Frame(0.016, 1.016, 2);
            Assert.That(map.At(0.008), Is.EqualTo(1.008).Within(1e-9));
        }
    }
}

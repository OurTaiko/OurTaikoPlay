using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class TimingOffsetTextTests
    {
        /// <summary>A sub-millisecond offset rounds to zero but keeps its raw sign.</summary>
        [TestCase(-8.0, "-8")]
        [TestCase(-0.2, "-0")]
        [TestCase(0.0, "+0")]
        [TestCase(0.2, "+0")]
        [TestCase(12.0, "+12")]
        public void TheSignFollowsTheRawOffsetEvenWhenRoundedToZero(double offsetMs, string expected) =>
            Assert.That(TimingOffsetText.Format(offsetMs), Is.EqualTo(expected));
    }
}

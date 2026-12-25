using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The judge counter's 良率: (良 + 可 / 2) / (良 + 可 + 不可) in tenths of a percent, cut, not rounded;
    /// and each judgement's share (the practice panel's column), cut the same way.
    /// </summary>
    public sealed class JudgeCounterRateTests
    {
        [TestCase(10, 1, 1, 875, "87.5", TestName = "10 良 1 可 1 不可 reads 87.5")]
        [TestCase(1999, 0, 1, 999, "99.9", TestName = "One 不可 in 2000 is not 100.0")]
        public void RateWeightsOkAsHalfOfGood(int good, int ok, int bad, int tenths, string text)
        {
            Assert.That(JudgeCounterView.RateTenths(good, ok, bad), Is.EqualTo(tenths));
            Assert.That(JudgeCounterView.RateString(tenths), Is.EqualTo(text));
        }

        [TestCase(1, 2, 1, 0, 333, "33.3", TestName = "One of three cuts 33.33 to 33.3")]
        public void ShareIsCountOverJudgedNotes(int count, int good, int ok, int bad, int tenths, string text)
        {
            Assert.That(JudgeCounterView.ShareTenths(count, good, ok, bad), Is.EqualTo(tenths));
            Assert.That(JudgeCounterView.RateString(tenths), Is.EqualTo(text));
        }
    }
}

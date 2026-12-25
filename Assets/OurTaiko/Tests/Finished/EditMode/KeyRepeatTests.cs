using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class KeyRepeatTests
    {
        [Test]
        public void FiresAtOnceThenAfter200MsThenEvery30Ms()
        {
            var repeat = new KeyRepeat();
            Assert.That(repeat.Tick(true, 0), Is.True, "The press itself.");
            Assert.That(repeat.Tick(true, 100), Is.False);
            Assert.That(repeat.Tick(true, 200), Is.False, "KeyIntervalFunc needs more than 200 ms.");
            Assert.That(repeat.Tick(true, 201), Is.True);
            Assert.That(repeat.Tick(true, 231), Is.False);
            Assert.That(repeat.Tick(true, 232), Is.True);
            Assert.That(repeat.Tick(true, 262), Is.False);
            Assert.That(repeat.Tick(true, 263), Is.True);
        }

        [Test]
        public void ReleaseRestartsFromTheFirstPress()
        {
            var repeat = new KeyRepeat();
            repeat.Tick(true, 0); repeat.Tick(true, 300);
            Assert.That(repeat.Tick(false, 310), Is.False);
            Assert.That(repeat.Tick(true, 320), Is.True, "A new press fires at once.");
            Assert.That(repeat.Tick(true, 400), Is.False, "...and waits 200 ms again.");
            repeat.Reset();
            Assert.That(repeat.Tick(true, 401), Is.True);
        }
    }
}

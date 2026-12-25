using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A play ends two seconds after its last note, whatever #END and the music say, and the music
    /// fades out linearly under the ending. 120 BPM: a measure is 2 s.
    /// </summary>
    public sealed class SongEndTests
    {
        static TaikoChart Chart(string body) => TjaParser.Parse("TITLE:Test\nBPM:120\nCOURSE:Oni\n#START\n" + body + "\n#END");

        [Test] public void ItEndsTwoSecondsAfterTheLastNote()
        {
            var chart = Chart("1000,\n1000,\n0000,\n0000,");
            Assert.That(chart.Duration, Is.EqualTo(8).Within(1e-9));
            Assert.That(SongEnd.Of(chart), Is.EqualTo(4).Within(1e-9));
        }

        [Test] public void ARollCountsUntilItsEnd()
        {
            Assert.That(SongEnd.Of(Chart("5000,\n0008,\n0000,\n0000,")), Is.EqualTo(5.5).Within(1e-9));
        }

        [Test] public void ALateJudgeOffsetMovesIt()
        {
            var chart = Chart("1000,\n1000,\n0000,\n0000,");
            Assert.That(SongEnd.Of(chart, 0.1), Is.EqualTo(4.1).Within(1e-9));
            Assert.That(SongEnd.Of(chart, -0.1), Is.EqualTo(4).Within(1e-9));
        }
    }
}

using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// 手つなぎ (OpenTaiko's A and B): a seat's partner note holds hands with the other seat's partner
    /// notes at the same time, as YataiDON's Player::linked; it plays as the big note it is.
    /// </summary>
    public sealed class PartnerNotesTests
    {
        /// <summary>An Oni chart of the body. At BPM 120 a measure is 2 s.</summary>
        static TaikoChart Parse(string body) => TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:8\n#START\n" + body + "\n#END");

        static bool[] Hands(PlaySession session) => Enumerable.Range(0, session.Chart.Notes.Count).Select(session.HoldsHands).ToArray();

        [Test]
        public void PartnersAtTheSameTimeHoldHandsWhateverTheirColour()
        {
            var first = new PlaySession(Parse("A0B0A000,"));
            var second = new PlaySession(Parse("B0003000,"));
            PartnerNotes.Link(first, second);
            Assert.That(Hands(first), Is.EqualTo(new[] { true, false, false }), "B at 0.5 s and A at 1 s have no partner across.");
            Assert.That(Hands(second), Is.EqualTo(new[] { true, false }), "a plain 3 never holds hands");
        }
    }
}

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

        [Test]
        public void ALoneSeatDrawsPlainBigNotes()
        {
            var session = new PlaySession(Parse("A0B0,"));
            Assert.That(Hands(session), Is.EqualTo(new[] { false, false }));
            Assert.That(session.Chart.Notes.Select(n => n.Kind), Is.EqualTo(new[] { NoteKind.BigDon, NoteKind.BigKa }));
        }

        [Test]
        public void APartnerNoteIsJudgedAsTheBigNoteItIs()
        {
            var partner = new PlaySession(Parse("A000,"));
            var big = new PlaySession(Parse("3000,"));
            PartnerNotes.Link(partner, new PlaySession(Parse("A000,")));
            foreach (var session in new[] { partner, big })
            {
                Assert.That(session.Hit(false, 0), Is.EqualTo(Judgment.Good));
                Assert.That(session.Good, Is.EqualTo(1));
            }
            Assert.That(partner.Score, Is.EqualTo(big.Score));
        }

        /// <summary>The other seat's partner note counts only while that seat shows its route.</summary>
        [Test]
        public void APartnerOnARouteNotShownDoesNotHoldHands()
        {
            const string branched = "1000,\n#BRANCHSTART p,0,0\n#N\n1000,\n#E\n1000,\n#M\nA000,\n#BRANCHEND\n";
            var first = new PlaySession(Parse("1000,\nA000,"));
            PartnerNotes.Link(first, new PlaySession(Parse(branched)));
            Assert.That(first.HoldsHands(1), Is.False, "the other seat plays Normal so far");
            var onMaster = new PlaySession(Parse("1000,\nA000,"));
            PartnerNotes.Link(onMaster, new PlaySession(Parse(branched), forcedBranch: BranchRoute.Master));
            Assert.That(onMaster.HoldsHands(1), Is.True);
        }
    }
}

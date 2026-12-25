using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// r branches: hits on every roll (drumroll, balloon, kusudama) since the last #SECTION. At BPM 120 a branch after three
    /// lead measures starts at 6 s and decides at the bar line before it (4 s), or when a
    /// drumroll ending in that measure ends.
    /// </summary>
    public sealed class DrumrollBranchTests
    {
        static TaikoChart Parse(string body, string metadata = "") => TjaParser.Parse(
            "TITLE:Drumroll Branch\nBPM:120\nCOURSE:Oni\n" + metadata + "\n#START\n" + body + "\n#END");
        const string Routes = "\n#N\n1000,\n#E\n2200,\n#M\n3434,\n#BRANCHEND\n";
        static PlaySession Session(string condition, string lead, string metadata = "") =>
            new PlaySession(Parse(lead + "\n#BRANCHSTART " + condition + Routes, metadata));
        static void Decide(PlaySession session) => session.Advance(session.Chart.Branches[0].DecisionTime, false);

        /// <summary>Drumroll from 0 to 1.5 s.</summary>
        const string Roll = "5008,\n0000,\n0000,";

        [TestCase(3, BranchRoute.Expert)]   // equal to the expert threshold
        public void ThresholdsAreInclusive(int hits, BranchRoute expected)
        {
            var session = Session("r,3,5", Roll);
            for (int i = 0; i < hits; i++) session.Hit(false, 0.1 + i * 0.1);
            Decide(session);
            Assert.That(session.LastBranchValue, Is.EqualTo(hits));
            Assert.That(session.CurrentBranch, Is.EqualTo(expected));
        }

        [Test] public void ADrumrollEndingInTheLastMeasureDelaysTheDecision()
        {
            // Drumroll 0–7.5 s across #SECTION at 2 s: the decision waits from the bar line at
            // 6 s for its end. Two hits before the reset do not count; five after it do.
            var session = Session("r,3,5", "5000,\n#SECTION\n0000,\n0000,\n0008,");
            Assert.That(session.Chart.Branches[0].DecisionTime, Is.EqualTo(7.5));
            session.Hit(false, 0.1); session.Hit(false, 0.2);
            session.Hit(false, 3); session.Hit(false, 3.1);
            for (int i = 0; i < 3; i++) session.Hit(false, 7 + i * 0.1);
            Decide(session);
            Assert.That(session.LastBranchValue, Is.EqualTo(5));
            Assert.That(session.CurrentBranch, Is.EqualTo(BranchRoute.Master));
        }
    }
}

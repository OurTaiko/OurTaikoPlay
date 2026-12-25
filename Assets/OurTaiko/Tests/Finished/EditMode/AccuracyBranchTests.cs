using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// p branches: truncated percentage of normal notes judged since the last #SECTION,
    /// 良 = 1, 可 = 0.5, 不可 and misses = 0. At BPM 120 the branch below starts at 6 s and is
    /// decided at the bar line before it (4 s), after every lead note is settled.
    /// </summary>
    public sealed class AccuracyBranchTests
    {
        static TaikoChart Parse(string body, string metadata = "") => TjaParser.Parse(
            "TITLE:Accuracy Branch\nBPM:120\nCOURSE:Oni\n" + metadata + "\n#START\n" + body + "\n#END");
        const string Routes = "\n#N\n1000,\n#E\n2200,\n#M\n3434,\n#BRANCHEND\n";
        static PlaySession Session(string condition, string lead, string metadata = "") =>
            new PlaySession(Parse(lead + "\n#BRANCHSTART " + condition + Routes, metadata));
        static void Decide(PlaySession session) => session.Advance(session.Chart.Branches[0].DecisionTime, false);

        /// <summary>
        /// Lead notes at 0, 0.5, 1 and 1.5 s: the first `good` are hit on time, the next `ok`
        /// 50 ms late, and the rest are left to time out.
        /// </summary>
        static void Play(PlaySession session, int good, int ok)
        {
            for (int i = 0; i < good + ok; i++) session.Hit(false, i * 0.5 + (i >= good ? 0.05 : 0));
        }

        [TestCase(2, 1, 62, BranchRoute.Expert)]
        [TestCase(3, 0, 75, BranchRoute.Master)]   // equal to the master threshold
        public void ThresholdsAreInclusiveAndThePercentageIsTruncated(int good, int ok, int value, BranchRoute expected)
        {
            var session = Session("p,50,75", "1111,\n0000,\n0000,");
            Play(session, good, ok);
            Decide(session);
            Assert.That(session.LastBranchValue, Is.EqualTo(value));
            Assert.That(session.CurrentBranch, Is.EqualTo(expected));
        }

        [Test] public void BadHitsAndTimeoutsBothCountAsZero()
        {
            var bad = Session("p,50,75", "1111,\n0000,\n0000,");
            bad.Hit(false, 0); bad.Hit(false, 0.5); bad.Hit(false, 1.09); bad.Hit(false, 1.59);
            Decide(bad);
            Assert.That(bad.Bad, Is.EqualTo(2));
            var missed = Session("p,50,75", "1111,\n0000,\n0000,");
            Play(missed, 2, 0);
            Decide(missed);
            Assert.That(missed.Bad, Is.EqualTo(2));
            Assert.That(bad.LastBranchValue, Is.EqualTo(50));
            Assert.That(missed.LastBranchValue, Is.EqualTo(50));
        }

        [Test] public void NoNotesIsZeroPercent()
        {
            var zeroExpert = Session("p,0,75", "0000,\n0000,\n0000,");
            Decide(zeroExpert);
            Assert.That(zeroExpert.LastBranchValue, Is.Zero);
            Assert.That(zeroExpert.CurrentBranch, Is.EqualTo(BranchRoute.Expert), "0 reaches a threshold of 0");
            var positive = Session("p,1,75", "0000,\n0000,\n0000,");
            Decide(positive);
            Assert.That(positive.CurrentBranch, Is.EqualTo(BranchRoute.Normal));
        }
    }
}

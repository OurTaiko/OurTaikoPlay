using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class NoteExpressionTests
    {
        static TaikoChart Parse(string body, double offset = 0) => TjaParser.Parse(
            "BPM:120\nOFFSET:" + offset.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "\nCOURSE:Oni\nLEVEL:1\n#START\n" + body + "\n#END");

        static PlaySession ReachCombo(string body, int combo, double hitOffset = 0)
        {
            var session = new PlaySession(Parse(body));
            for (int i = 0; i < combo; i++)
                Assert.That(session.Hit(false, session.Chart.Notes[i].Time + hitOffset), Is.EqualTo(Judgment.Good));
            return session;
        }

        [Test]
        public void AngryTierWaitsForWholeBeatAndMissResetsEveryTier()
        {
            var session = ReachCombo(new string('1', 99) + ",\n01000000,\n1,", 100);
            Assert.That(session.NoteExpressionFrame(2.0), Is.EqualTo(NoteExpression.Open), "Keep opening the mouth on sixteenths before beat 5.");
            Assert.That(session.NoteExpressionFrame(2.375), Is.EqualTo(NoteExpression.Closed));
            Assert.That(session.NoteExpressionFrame(2.5), Is.EqualTo(NoteExpression.Angry));
            Assert.That(session.NoteExpressionFrame(2.625), Is.EqualTo(NoteExpression.Closed));
            Assert.That(session.NoteExpressionFrame(2.75), Is.EqualTo(NoteExpression.Angry));
            session.Advance(4.2, false);
            Assert.That(session.Combo, Is.Zero);
            Assert.That(session.NoteExpressionFrame(4.5), Is.EqualTo(NoteExpression.Rest));
            Assert.That(PlaySession.PracticeAt(session.Chart, 2, session).NoteExpressionFrame(2.5), Is.EqualTo(NoteExpression.Rest));
        }

        [Test]
        public void BeatPhaseUsesOffsetTempoAndDelay()
        {
            // Tempo anchors sit on whole milliseconds, so each beat may be off by up to 1 ms of beats.
            const double Ms = 0.004;
            var session = new PlaySession(Parse("100\n#BPMCHANGE 180\n1,\n#DELAY 0.3\n1,", 0.37));
            Assert.That(session.BeatAt(-0.37), Is.EqualTo(0).Within(Ms));
            Assert.That(session.BeatAt(1.13), Is.EqualTo(3).Within(Ms));
            double end = 1.13 + 1.0 / 3;
            Assert.That(session.BeatAt(end + 0.1), Is.EqualTo(4).Within(Ms));
            Assert.That(session.BeatAt(end + 0.3), Is.EqualTo(4).Within(Ms));
            Assert.That(session.BeatAt(end + 0.3 + 1.0 / 6), Is.EqualTo(4.5).Within(Ms));
            Assert.That(session.BeatAt(-0.12), Is.EqualTo(0.5).Within(Ms));
        }

        [Test]
        public void SilentTempoCommandsUseTheirExactTimeAndSupportBackwardSeeking()
        {
            var session = new PlaySession(Parse("0,\n#BPMCHANGE 240\n#DELAY 1\n0001,", 0.5));
            Assert.That(session.BpmAt(1.499), Is.EqualTo(120));
            Assert.That(session.BpmAt(1.5), Is.EqualTo(240));
            Assert.That(session.BpmAt(2.4), Is.EqualTo(240), "No note or bar is needed to apply BPMCHANGE.");
            Assert.That(session.BpmAt(-1), Is.EqualTo(120), "A backward seek must restore the earlier tempo.");
        }

        [TestCase(BranchRoute.Master, 240)]
        public void TempoFollowsOnlyTheSelectedRouteIncludingPracticePreview(BranchRoute route, double bpm)
        {
            var chart = Parse("1,\n#BRANCHSTART p,50,80\n#N\n0,\n#E\n#BPMCHANGE 180\n0,\n#M\n#BPMCHANGE 240\n0,\n#BRANCHEND\n#BPMCHANGE 150\n0,");
            var session = new PlaySession(chart, 0, route);
            Assert.That(session.BpmAt(2.1, preview: true), Is.EqualTo(bpm));
            Assert.That(session.BeatAt(2.1, preview: true), Is.EqualTo(4 + 0.1 * bpm / 60).Within(1e-8));
            session.Advance(2.1, true);
            Assert.That(session.BpmAt(2.1), Is.EqualTo(bpm));
            Assert.That(session.BpmAt(1.9), Is.EqualTo(120));
            Assert.That(session.BpmAt(3), Is.EqualTo(150));
        }
    }
}

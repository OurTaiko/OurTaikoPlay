using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class ShinuchiTests
    {
        static TaikoChart Parse(string body, string metadata = "") => TjaParser.Parse(
            "BPM:120\nCOURSE:Oni\nLEVEL:8\n" + metadata + "\n#START\n" + body + "\n#END");

        [Test]
        public void OrdinaryJudgmentsUseTenPointRoundingWithoutComboOrGogoMultipliers()
        {
            var chart = Parse("#GOGOSTART\n1340,");
            var session = new PlaySession(chart);
            Assert.That(session.BaseScore, Is.EqualTo(333340));
            Assert.That(session.Hit(false, 0), Is.EqualTo(Judgment.Good));
            Assert.That(session.Hit(false, 0.56), Is.EqualTo(Judgment.Ok));
            session.Advance(1.2, false);
            Assert.That(session.Score, Is.EqualTo(500010));
            Assert.That(new[] { session.Good, session.Ok, session.Bad }, Is.EqualTo(new[] { 1, 1, 1 }));
            var allGood = new PlaySession(chart);
            allGood.Advance(3, true);
            Assert.That(allGood.Score, Is.EqualTo(1000020), "Rounding can exceed one million; do not cap the final score.");
        }

        [Test]
        public void LongNoteBudgetAndActualHitsFollowShinuchi()
        {
            var chart = Parse("#GOGOSTART\n1234,\n5008,\n7008,\n9008,", "BALLOON:150,2");
            var session = new PlaySession(chart);
            Assert.That(session.BaseScore, Is.EqualTo(248700), "A 1.5-second balloon enters the budget with at most the 25 hits a roll of its length reserves.");
            session.Hit(false, 0); session.Hit(true, 0.56);
            session.Hit(false, 1); session.Hit(true, 1.5);
            Assert.That(session.Score, Is.EqualTo(870450));
            double gauge = session.GaugePoints;
            session.Hit(false, 2.1); session.Hit(true, 2.1);
            Assert.That(session.Hit(true, 4.1), Is.EqualTo(Judgment.None));
            for (int i = 0; i < 150; i++) session.Hit(false, 4.1);
            Assert.That(session.Resolved[5], Is.True);
            Assert.That(session.Hit(false, 4.1), Is.EqualTo(Judgment.None));
            session.Hit(false, 6.1); session.Hit(false, 6.1);
            Assert.That(session.Resolved[6], Is.True);
            Assert.That(session.Rolls, Is.EqualTo(154));
            Assert.That(session.Score, Is.EqualTo(885850), "Every long-note hit adds 100, past the budgeted ones too, without a pop bonus.");
            Assert.That(session.GaugePoints, Is.EqualTo(gauge), "Long notes never change the soul gauge.");
        }

        [Test]
        public void CommonAndMasterTotalsStayFixedWhenNormalIsSelected()
        {
            var chart = Parse("1000,\n0000,\n0000,\n#BRANCHSTART p,101,102\n#N\n1111,\n#E\n7008,\n#M\n1100,\n6000,\n0080,\n7008,\n#BRANCHEND\n1000,", "BALLOONMAS:3");
            var statistics = ShinuchiScoring.Of(chart);
            Assert.That(statistics.JudgeableNotes, Is.EqualTo(4));
            Assert.That(statistics.BalloonHits, Is.EqualTo(3));
            Assert.That(statistics.RollMicroseconds, Is.EqualTo((TjaFraction)3000000));
            var session = new PlaySession(chart);
            Assert.That(session.BaseScore, Is.EqualTo(248650));
            session.Advance(20, true);
            Assert.That(session.CurrentBranch, Is.EqualTo(BranchRoute.Normal));
            Assert.That(session.Good, Is.EqualTo(6));
            Assert.That(session.Rolls, Is.Zero, "Unselected Master balloons and rolls enter only the fixed budget.");
            Assert.That(session.Score, Is.EqualTo(1491900));
            Assert.That(session.GaugePoints, Is.EqualTo(10000));
        }

        [Test]
        public void AdLibAddsBonusOutsideTheCeilingAndMineStillOnlyPenalizes()
        {
            var chart = Parse("1FC0,\n5008,");
            var session = new PlaySession(chart);
            Assert.That(ShinuchiScoring.Of(chart).JudgeableNotes, Is.EqualTo(1));
            Assert.That(session.BaseScore, Is.EqualTo(997500));
            session.Hit(false, 0);
            double gauge = session.GaugePoints;
            session.Hit(false, .5);
            Assert.That(session.Score, Is.EqualTo(1995000));
            Assert.That(session.Score, Is.GreaterThan(session.KiwamiThreshold));
            Assert.That(new[] { session.Good, session.Ok, session.Bad }, Is.EqualTo(new[] { 1, 0, 0 }));
            Assert.That(session.AdLibGood, Is.EqualTo(1));
            Assert.That(session.Combo, Is.EqualTo(2));
            Assert.That(session.GaugePoints, Is.GreaterThanOrEqualTo(gauge));
            session.Hit(false, 1);
            Assert.That(session.Score, Is.EqualTo(1995000));
            Assert.That(session.Combo, Is.Zero);
            Assert.That(session.MinesHit, Is.EqualTo(1));
            Assert.That(session.GaugePoints, Is.LessThan(gauge));
        }
    }
}

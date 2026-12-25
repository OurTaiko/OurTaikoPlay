using System;
using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Parsing is identical for every mode; PlaySession decides whether a branch is evaluated
    /// (normal play) or fixed to one route (practice).
    /// </summary>
    public sealed class BranchRouteTests
    {
        static TaikoChart Parse(string body) => TjaParser.Parse("BPM:240\nCOURSE:Oni\nLEVEL:10\n#START\n1111,\n" + body + "\n1111,\n#END");
        const string NoMaster = "#BRANCHSTART p,50,80\n#N\n1000,\n#E\n2020,\n#BRANCHEND";
        const string Master = "#BRANCHSTART p,-1,0\n#N\n1000,\n#E\n2000,\n#M\n3000,\n#BRANCHEND";

        [TestCase(true)]
        public void CommonSectionsDisplayNormalWithoutChangingSelectedNotes(bool auto)
        {
            var chart = Parse(Master + "\n1111,\n" + Master.Replace("p,-1,0", "p,0,101"));
            var session = new PlaySession(chart);
            var first = chart.Branches[0];
            var second = chart.Branches[1];
            session.Advance(first.DecisionTime, auto);
            Assert.That(session.SelectedRoute(0), Is.EqualTo(BranchRoute.Master));
            Assert.That(session.DisplayBranchAt(first.Time - 1e-6), Is.EqualTo(BranchRoute.Normal),
                "An early branch decision must not recolour the preceding common measures.");
            session.Advance(second.DecisionTime, auto);
            Assert.That(session.DisplayBranchAt(first.Time), Is.EqualTo(BranchRoute.Master));
            Assert.That(session.DisplayBranchAt(first.EndTime - 1e-6), Is.EqualTo(BranchRoute.Master));
            Assert.That(session.DisplayBranchAt(first.EndTime), Is.EqualTo(BranchRoute.Normal));
            Assert.That(session.DisplayBranchAt(second.Time - 1e-6), Is.EqualTo(BranchRoute.Normal));
            Assert.That(session.DisplayBranchAt(second.Time), Is.EqualTo(BranchRoute.Expert));
            Assert.That(session.DisplayBranchAt(second.EndTime), Is.EqualTo(BranchRoute.Normal));
            Assert.That(session.IsActive(chart.Notes.First(n => n.BranchId == 0 && n.Route == BranchRoute.Master)), Is.True,
                "Changing the lane label must preserve the previous route's remaining notes and judgments.");
            Assert.That(session.BranchHistory, Is.EqualTo(new[] { BranchRoute.Master, BranchRoute.Expert }));
        }

        [Test]
        public void UndecidedBranchesShowTheRoutePlayedSoFar()
        {
            // OpenTaiko draws the current route until the judgement swaps it; such notes cannot be hit.
            var chart = Parse(Master + "\n1111,\n" + Master.Replace("p,-1,0", "p,0,101"));
            var session = new PlaySession(chart);
            bool Shown(int branch, BranchRoute route) => chart.Notes.Where(n => n.BranchId == branch).All(n => session.IsShown(n) == (n.Route == route));
            Assert.That(Shown(0, BranchRoute.Normal) && Shown(1, BranchRoute.Normal), Is.True);
            Assert.That(session.IsActive(chart.Notes.First(n => n.BranchId == 0)), Is.False);
            session.Advance(chart.Branches[0].DecisionTime, true);
            Assert.That(Shown(0, BranchRoute.Master) && Shown(1, BranchRoute.Master), Is.True);
            session.Advance(chart.Branches[1].DecisionTime, true);
            Assert.That(Shown(1, BranchRoute.Expert), Is.True);
        }

        [TestCase(BranchRoute.Master)]
        public void PracticeDisplayFollowsTheSectionWhenSeekingBothWays(BranchRoute route)
        {
            var chart = Parse(Master);
            var branch = chart.Branches[0];
            var session = PlaySession.PracticeAt(chart, branch.EndTime, forcedBranch: route);
            Assert.That(session.DisplayBranchAt(branch.EndTime), Is.EqualTo(BranchRoute.Normal));
            session = PlaySession.PracticeAt(chart, branch.Time, session, route);
            Assert.That(session.DisplayBranchAt(branch.Time), Is.EqualTo(route));
            session = PlaySession.PracticeAt(chart, branch.Time - 1e-6, session, route);
            Assert.That(session.DisplayBranchAt(branch.Time - 1e-6), Is.EqualTo(BranchRoute.Normal));
        }

        [TestCase(NoMaster)]
        public void NormalPlayRefusesWhatItCannotEvaluate(string body)
        {
            var chart = Parse(body);
            Assert.Throws<NotSupportedException>(() => new PlaySession(chart));
            Assert.Throws<NotSupportedException>(() => PlaySession.PracticeAt(chart, 0));
            Assert.DoesNotThrow(() => new PlaySession(chart, 0, BranchRoute.Master));
        }

        [TestCase(BranchRoute.Master, BranchRoute.Expert)]
        public void FixedRouteDrawsTheRouteStandingIn(BranchRoute requested, BranchRoute drawn)
        {
            var chart = Parse(NoMaster);
            var session = new PlaySession(chart, 0, requested);
            Assert.That(chart.Notes.Where(n => n.BranchId >= 0).All(n => session.IsPracticePreviewActive(n) == (n.Route == drawn)), Is.True);
            for (double t = 0; t < 4; t += 1 / 120.0) session.Advance(t, true);
            Assert.That(session.BranchHistory, Is.EqualTo(new[] { drawn }));
            Assert.That(session.Good, Is.EqualTo(8 + chart.Notes.Count(n => n.BranchId >= 0 && n.Route == drawn)));
        }
    }
}

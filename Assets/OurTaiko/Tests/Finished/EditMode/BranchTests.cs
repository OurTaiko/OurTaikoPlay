using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class BranchTests
    {
        static TaikoChart Parse(string body, string metadata = "") => TjaParser.Parse(
            "TITLE:Branch Test\nBPM:120\nCOURSE:Oni\n" + metadata + "\n#START\n" + body + "\n#END");
        const string Routes = "\n#N\n1000,\n#E\n2200,\n#M\n3434,\n#BRANCHEND\n";
        static TaikoChart Accuracy(string condition = "p,50,80", string lead = "1111,\n0000,\n0000,", string metadata = "") =>
            Parse(lead + "\n#BRANCHSTART " + condition + Routes, metadata);

        [Test] public void RoutesShareStartAndRestoreTiming()
        {
            var chart = Parse("7008,\n#BRANCHSTART p,50,80\n#N\n#BPMCHANGE 240\n#SCROLL 2\n#MEASURE 3/4\n#DELAY 0.25\n#BARLINEOFF\n7008,\n#E\n7008,\n#M\n7008,\n#BRANCHEND\n7008,", "BALLOON:2,3,4");
            var n = chart.Notes.Single(x => x.BranchId == 0 && x.Route == BranchRoute.Normal);
            var e = chart.Notes.Single(x => x.BranchId == 0 && x.Route == BranchRoute.Expert);
            var m = chart.Notes.Single(x => x.BranchId == 0 && x.Route == BranchRoute.Master);
            Assert.That(n.Time, Is.EqualTo(2.25)); Assert.That(n.Bpm, Is.EqualTo(240));
            Assert.That(n.ScrollX, Is.EqualTo(2));
            Assert.That(e.Time, Is.EqualTo(2)); Assert.That(e.Bpm, Is.EqualTo(120));
            Assert.That(e.ScrollX, Is.EqualTo(1));
            Assert.That(m.Time, Is.EqualTo(2));
            // BALLOON is the Normal list only; 玄人 and 達人 have none and take the default 5.
            Assert.That(new[] { n.BalloonHits, e.BalloonHits, m.BalloonHits }, Is.EqualTo(new[] { 3, 5, 5 }));
            Assert.That(chart.Notes.Last().Time, Is.EqualTo(4)); Assert.That(chart.Notes.Last().BalloonHits, Is.EqualTo(4));
            Assert.That(chart.Duration, Is.EqualTo(6));
            Assert.That(chart.Bars.Single(x => x.BranchId == 0 && x.Route == BranchRoute.Normal).Display, Is.False);
            Assert.That(chart.Bars.Single(x => x.BranchId == 0 && x.Route == BranchRoute.Expert).Display, Is.True);
        }

        /// <summary>
        /// OpenTaiko #LEVELHOLD: in a route, choosing that route keeps it for every later branch;
        /// elsewhere, the route being played is kept from its time. Branch 2 (p,101,102) would
        /// otherwise always fall to 普通.
        /// </summary>
        [TestCase(BranchRoute.Master, BranchRoute.Master, BranchRoute.Master)]
        [TestCase(BranchRoute.Normal, BranchRoute.Master, BranchRoute.Normal)]
        public void LevelHoldInARouteKeepsItOnceChosen(BranchRoute holding, BranchRoute first, BranchRoute second)
        {
            string routes = Routes.Replace("#" + holding.ToString()[0] + "\n", "#" + holding.ToString()[0] + "\n#LEVELHOLD\n");
            var chart = Parse("1111,\n0000,\n0000,\n#BRANCHSTART p,50,80" + routes + "0000,\n0000,\n#BRANCHSTART p,101,102" + Routes);
            Assert.That(chart.Branches[0].HoldRoutes[(int)holding], Is.True);
            var session = new PlaySession(chart);
            session.Advance(chart.Duration + 1, true);
            Assert.That(session.BranchHistory, Is.EqualTo(new[] { first, second }));
            Assert.That(session.IsLevelHeld, Is.EqualTo(holding == first));
        }

        [Test] public void LevelHoldOutsideARouteKeepsTheRouteBeingPlayed()
        {
            // Before the first judgement (4 s): 普通 is kept although every note is 良.
            var early = Parse("1111,\n#LEVELHOLD\n0000,\n0000,\n#BRANCHSTART p,50,80" + Routes);
            Assert.That(early.LevelHolds, Is.EqualTo(new[] { 2.0 }));
            var session = new PlaySession(early);
            session.Advance(early.Duration + 1, true);
            Assert.That(session.BranchHistory, Is.EqualTo(new[] { BranchRoute.Normal }));
            // At the judgement's own time it still comes first, as in OpenTaiko's chip order.
            var same = new PlaySession(Parse("1111,\n0000,\n#LEVELHOLD\n0000,\n#BRANCHSTART p,50,80" + Routes));
            same.Advance(same.Chart.Duration + 1, true);
            Assert.That(same.BranchHistory, Is.EqualTo(new[] { BranchRoute.Normal }));
            // Between #BRANCHSTART and #N it holds from there: the branch it follows is already judged.
            var after = Parse("1111,\n0000,\n0000,\n#BRANCHSTART p,50,80\n#LEVELHOLD" + Routes + "0000,\n0000,\n#BRANCHSTART p,101,102" + Routes);
            var held = new PlaySession(after);
            held.Advance(after.Duration + 1, true);
            Assert.That(held.BranchHistory, Is.EqualTo(new[] { BranchRoute.Master, BranchRoute.Master }));
            // A fixed route (practice) is not held.
            var practice = new PlaySession(early, 0, BranchRoute.Expert);
            practice.Advance(early.Duration + 1, true);
            Assert.That(practice.BranchHistory, Is.EqualTo(new[] { BranchRoute.Expert }));
        }

        [Test] public void DecisionIsAtTheLastBarLineBeforeTheBranch()
        {
            // OpenTaiko: the bar line of the measure before #BRANCHSTART, hidden or not.
            var chart = Parse("0000,\n0000,\n#BARLINEOFF\n0000,\n#BRANCHSTART p,50,80\n#N\n1000,\n#E\n2000,\n#M\n#BARLINEOFF\n#SCROLL 2\n,\n#BRANCHEND");
            var branch = chart.Branches.Single();
            Assert.That(branch.Time, Is.EqualTo(6));
            Assert.That(branch.DecisionTime, Is.EqualTo(4));
            Assert.That(branch.FirstEntries[2].Display, Is.False);
        }

        /// <summary>
        /// fumen keeps a threshold pair per route being played (TJA writes one pair into every row):
        /// the second branch sends a 達人 player to 普通 and a 玄人 player to 達人 with the same play.
        /// </summary>
        [TestCase("p,-1,0", BranchRoute.Master, BranchRoute.Normal)]
        public void TheThresholdsOfTheRouteBeingPlayedDecide(string first, BranchRoute firstRoute, BranchRoute secondRoute)
        {
            var chart = Parse("1111,\n0000,\n0000,\n#BRANCHSTART " + first + Routes + "0000,\n#BRANCHSTART p,-1,0" + Routes);
            chart.Branches[1].SetThresholds(BranchRoute.Master, 101, 102);
            var session = new PlaySession(chart);
            var routes = new List<BranchRoute>();
            session.BranchSelected += (branch, route) => routes.Add(route);
            for (double t = 0; t <= chart.Duration + 1; t += 1 / 60.0) session.Advance(t, true);
            Assert.That(routes, Is.EqualTo(new[] { firstRoute, secondRoute }));
        }

        /// <summary>BRAINIAC MANIAC (MZ72): `p,-1,101` forces 玄人 and `p,101,102` forces 普通, whatever the play.</summary>
        [TestCase(false)]
        public void UnreachableThresholdsForceARoute(bool auto)
        {
            var chart = Parse("1111,\n0000,\n0000,\n#BRANCHSTART p,-1,101" + Routes + "0000,\n#BRANCHSTART p,101,102" + Routes);
            var session = new PlaySession(chart);
            var routes = new List<BranchRoute>();
            session.BranchSelected += (branch, route) => routes.Add(route);
            for (double t = 0; t <= chart.Duration + 1; t += 1 / 60.0) session.Advance(t, auto);
            Assert.That(routes, Is.EqualTo(new[] { BranchRoute.Expert, BranchRoute.Normal }));
        }

        [Test] public void UnselectedNotesCannotConsumeInputMissOrInflateScore()
        {
            var chart = Accuracy(); var session = new PlaySession(chart);
            session.Advance(4, false); // All misses -> Normal.
            Assert.That(session.Hit(true, 6), Is.EqualTo(Judgment.None));
            Assert.That(session.Hit(false, 6), Is.EqualTo(Judgment.Good));
            int score = session.Score; session.Advance(10, false);
            Assert.That(session.Good, Is.EqualTo(1)); Assert.That(session.Bad, Is.EqualTo(4));
            Assert.That(session.Score, Is.EqualTo(score)); Assert.That(score, Is.EqualTo(125000));
            Assert.That(chart.Notes.Select((n, i) => n.BranchId < 0 || n.Route == BranchRoute.Normal || !session.Resolved[i]).All(x => x), Is.True);
        }

        [Test] public void ConsecutiveBranchesAndCoarseAutoplayMatchSmallSteps()
        {
            string block = "\n#N\n1000,\n1000,\n#E\n2000,\n2000,\n#M\n1100,\n0000,";
            var chart = Parse("1111,\n0000,\n0000,\n#BRANCHSTART p,50,80" + block + "\n#BRANCHSTART p,50,80" + block);
            var coarse = new PlaySession(chart); coarse.Advance(chart.Duration + 1, true);
            var fine = new PlaySession(chart);
            for (double t = -2; t < chart.Duration + 1; t += 1.0 / 120) fine.Advance(t, true);
            Assert.That(coarse.BranchHistory, Is.EqualTo(new[] { BranchRoute.Master, BranchRoute.Master }));
            Assert.That(coarse.BranchHistory, Is.EqualTo(fine.BranchHistory));
            Assert.That(coarse.Score, Is.EqualTo(fine.Score)); Assert.That(coarse.Bad, Is.Zero);
            Assert.That(coarse.Good, Is.EqualTo(chart.Notes.Count(n => !n.IsLong && coarse.IsActive(n))));
        }

        [Test] public void DecisionsKeepCountingAndASectionOnAnyRouteResets()
        {
            // OpenTaiko: counts carry over a decision; #SECTION resets them even on an unplayed route.
            var kept = new PlaySession(Parse("1111,\n0000,\n0000,\n#BRANCHSTART p,50,80\n#N\n0000,\n#E\n0000,\n#M\n0000,\n#BRANCHEND\n0000,\n0000,\n#BRANCHSTART p,50,80" + Routes));
            kept.Advance(kept.Chart.Duration + 1, true);
            Assert.That(kept.BranchHistory, Is.EqualTo(new[] { BranchRoute.Master, BranchRoute.Master }));
            var chart = Parse("1111,\n0000,\n0000,\n#BRANCHSTART p,50,80\n#N\n#SECTION\n0000,\n#E\n0000,\n#M\n1000,\n#BRANCHEND\n0000,\n0000,\n#BRANCHSTART p,50,80" + Routes);
            var reset = new PlaySession(chart); reset.Advance(chart.Duration + 1, true);
            Assert.That(reset.BranchHistory, Is.EqualTo(new[] { BranchRoute.Master, BranchRoute.Normal }),
                "The 達人 note at the #SECTION time counts first, then the 普通 #SECTION clears it.");
        }
    }
}

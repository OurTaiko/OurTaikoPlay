using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// #LANE_ALPHA as the play session reads it: the common commands always, a route's once its
    /// branch is decided (and in a practice preview, the route it would show).
    /// </summary>
    public sealed class LaneAlphaTests
    {
        /// <summary>
        /// A chart with a common #LANE_ALPHA and one on the 普通 and 達人 routes of its branch. BPM 240:
        /// a measure is a second; the branch starts at 1 s and is decided at 0 s.
        /// </summary>
        const string Branching = "BPM:240\nCOURSE:Oni\n#START\n#LANE_ALPHA 50\n0,\n#BRANCHSTART p,50,80\n"
            + "#N\n#LANE_ALPHA 10\n0,\n#E\n0,\n#M\n#LANE_ALPHA 80\n0,\n#BRANCHEND\n0,\n#END";

        [TestCase(BranchRoute.Master, 0.8)]
        public void ARouteCountsOnceItIsChosen(BranchRoute route, double alpha)
        {
            var session = new PlaySession(TjaParser.Parse(Branching), 0, route);
            Assert.That(session.LaneAlphaAt(1.5), Is.EqualTo(0.5), "Undecided: only the common command.");
            Assert.That(session.LaneAlphaAt(1.5, preview: true), Is.EqualTo(alpha).Within(1e-9));
            session.Advance(1.5, true);
            Assert.That(session.LaneAlphaAt(1.5), Is.EqualTo(alpha).Within(1e-9));
        }
    }
}

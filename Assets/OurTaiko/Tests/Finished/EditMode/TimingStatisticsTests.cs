using System;
using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class TimingStatisticsTests
    {
        static PlaySession Session(params NoteKind[] kinds)
        {
            var chart = new TaikoChart();
            for (int i = 0; i < kinds.Length; i++) chart.Notes.Add(new ChartNote
                { Kind = kinds[i], Time = i + 1, EndTime = i + 1.8, Bpm = 120, BalloonHits = 3 });
            return new PlaySession(chart, .03);
        }
        [Test]
        public void SignedTimesUseActualTargetAndJudgeOffsetIncludingHitBad()
        {
            var session = Session(NoteKind.Don, NoteKind.Ka, NoteKind.BigDon, NoteKind.BigKa);
            double? observed = null;
            session.Judged += (index, judgment) => observed = session.TimingOffsetMs(index);
            Assert.That(session.Hit(false, 1.01), Is.EqualTo(Judgment.Good));
            Assert.That(observed, Is.EqualTo(-20).Within(1e-8));
            Assert.That(session.Hit(true, 2.08), Is.EqualTo(Judgment.Ok));
            Assert.That(session.Hit(false, 3.12), Is.EqualTo(Judgment.Bad));
            Assert.That(session.Hit(true, 4.03), Is.EqualTo(Judgment.Good));
            Assert.That(session.HitTimings.Select(t => t.OffsetMs), Is.EqualTo(new[] { -20.0, 50, 90, 0 }).Within(1e-8));
            Assert.That(session.HitTimings.Select(t => t.NoteIndex), Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(session.Hit(false, 4.04), Is.EqualTo(Judgment.None));
            Assert.That(session.HitTimings.Count, Is.EqualTo(4));
        }
        [Test]
        public void MissesRollsBalloonsEmptyHitsAndAutoPlayHaveNoSample()
        {
            var session = Session(NoteKind.Don, NoteKind.Roll, NoteKind.Balloon, NoteKind.Ka);
            session.Hit(true, .5);
            session.Advance(1.5, false);
            session.Hit(false, 2.1); session.Hit(true, 2.2);
            session.Hit(false, 3.1);
            session.Advance(4.1, true);
            var stats = TimingStatistics.From(session);
            Assert.That(stats.Count, Is.Zero);
            Assert.That(stats.Misses, Is.EqualTo(1));
            Assert.That(stats.MeanMs, Is.Null);
            Assert.That(stats.StandardDeviationMs, Is.Null);
            Assert.That(stats.Bins.Sum(), Is.Zero);
        }
        [Test]
        public void MeanDoesNotHideSpreadAndAbsoluteError()
        {
            var stats = Stats(-20, 20);
            Assert.That(stats.MeanMs, Is.Zero);
            Assert.That(stats.StandardDeviationMs, Is.EqualTo(20));
            Assert.That(stats.MeanAbsoluteMs, Is.EqualTo(20));
            Assert.That((stats.Early, stats.Late, stats.Exact), Is.EqualTo((1, 1, 0)));
            stats = Stats(20, 20);
            Assert.That(stats.MeanMs, Is.EqualTo(20));
            Assert.That(stats.StandardDeviationMs, Is.Zero);
        }
        static TimingStatistics Stats(params double[] values) => new TimingStatistics(values.Select((value, i) =>
            new HitTiming(i, value, Judgment.Good)), 0, 25.025, 75.075, 108.442);

        /// <summary>Custom windows go up to JudgeWindowMaxMs, so a judged hit can lie far past the standard ones.</summary>
        [Test]
        public void WideCustomWindowsKeepEveryJudgedHitInTheHistogram()
        {
            var chart = new TaikoChart { Course = "Oni" };
            chart.Notes.Add(new ChartNote { Kind = NoteKind.Don, Time = 1, Bpm = 120 });
            chart.Notes.Add(new ChartNote { Kind = NoteKind.Ka, Time = 2, Bpm = 120 });
            var session = new PlaySession(chart, judgeWindows: JudgeWindows.FromMs(25, 75, PlaySettings.JudgeWindowMaxMs));
            Assert.That(session.Hit(false, .71), Is.EqualTo(Judgment.Bad));
            Assert.That(session.Hit(true, 2.29), Is.EqualTo(Judgment.Bad));
            PlayResult result = null;
            Assert.DoesNotThrow(() => result = PlayResult.From(session, "wide", false));
            var stats = result.Timing;
            Assert.That(stats.Count, Is.EqualTo(2));
            Assert.That(stats.Bins.Sum(), Is.EqualTo(2), "Every judged hit lands in a column.");
            Assert.That(stats.MaximumMs, Is.GreaterThan(stats.BadWindowMs), "The axis holds the whole 不可 window.");
            Assert.That(stats.MinimumMs, Is.EqualTo(-stats.MaximumMs));
            Assert.That(stats.Bins.Count, Is.EqualTo((int)Math.Round((stats.MaximumMs - stats.MinimumMs) / TimingStatistics.BinWidthMs)));
            Assert.That(stats.Bins[stats.Bins.Count / 2 + (int)Math.Round(290 / TimingStatistics.BinWidthMs)], Is.EqualTo(1),
                "Columns stay 5 ms wide and centred on zero.");
        }
        [Test]
        public void LaneRetargetingRecordsTheActuallyJudgedNote()
        {
            var chart = new TaikoChart();
            chart.Notes.Add(new ChartNote { Kind = NoteKind.Don, Time = 1, Bpm = 120 });
            chart.Notes.Add(new ChartNote { Kind = NoteKind.Don, Time = 1.1, Bpm = 120 });
            var session = new PlaySession(chart);
            session.Hit(false, 1.09);
            Assert.That(session.HitTimings.Single().NoteIndex, Is.EqualTo(1));
            Assert.That(session.HitTimings.Single().OffsetMs, Is.EqualTo(-10).Within(1e-8));
            session.Advance(1.2, false);
            Assert.That(TimingStatistics.From(session).Misses, Is.EqualTo(1));
        }
        [Test]
        public void UnplayedBranchRoutesDoNotProduceSamplesOrMisses()
        {
            var chart = new TaikoChart();
            chart.Branches.Add(new ChartBranch { Id = 0, Time = 1, EndTime = 2 });
            for (int i = 0; i < 3; i++) chart.Notes.Add(new ChartNote
                { Kind = NoteKind.Don, Time = 1, Bpm = 120, BranchId = 0, Route = (BranchRoute)i });
            var session = new PlaySession(chart, 0, BranchRoute.Expert);
            session.Hit(false, 1);
            session.Advance(2, false);
            Assert.That(session.HitTimings.Single().NoteIndex, Is.EqualTo(1));
            Assert.That(TimingStatistics.From(session).Misses, Is.Zero);
        }
    }
}

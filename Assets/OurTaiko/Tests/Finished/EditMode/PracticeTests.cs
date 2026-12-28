using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class PracticeTests
    {
        [TestCase(0.1, -0.3)]
        [TestCase(3.0, 0.4)]
        public void PreparationKeepsTwoRealSecondsAndTargetBoundary(double rate, double judgeOffset)
        {
            var progress = new PracticeProgress(); progress.SetBars(new[] { 0.0, 10.0 });
            progress.PauseAt(10, 0);
            while (progress.Speed < rate) progress.ChangeSpeed(1);
            while (progress.Speed > rate) progress.ChangeSpeed(-1);
            var clock = new SongClock();
            double start = progress.PlaybackStart(0.2, 0, judgeOffset);
            clock.Seek(start, rate); clock.Resume(100); clock.Update(102);
            Assert.That(progress.Target, Is.EqualTo(10));
            Assert.That(clock.Time, Is.EqualTo(10.2 + System.Math.Min(0, judgeOffset)).Within(1e-8));
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n1111,\n1111,\n#END");
            var session = PlaySession.PracticeAt(chart, 2);
            session.Advance(0, true); session.Advance(1.9, true);
            Assert.That(session.Good + session.Bad, Is.Zero);
            Assert.That(session.Skipped, Is.EqualTo(new[] { true, true, true, true, false, false, false, false }));
            Assert.That(session.Hit(false, 2), Is.EqualTo(Judgment.Good));
        }
        /// <summary>At any practice speed the windows stay the same real milliseconds: chart time runs at the rate.</summary>
        [TestCase(0.5)]
        public void JudgeWindowsKeepRealMilliseconds(double rate)
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n1000,\n#END");
            Judgment HitAt(double realSeconds) => PlaySession.PracticeAt(chart, 0, null, null, rate).Hit(false, realSeconds * rate);
            Assert.That(HitAt(PlaySession.GoodWindow - .001), Is.EqualTo(Judgment.Good));
            Assert.That(HitAt(PlaySession.GoodWindow + .001), Is.EqualTo(Judgment.Ok));
            Assert.That(HitAt(PlaySession.OkWindow + .001), Is.EqualTo(Judgment.Bad));
            Assert.That(HitAt(PlaySession.BadWindow + .001), Is.EqualTo(Judgment.None));
            var session = PlaySession.PracticeAt(chart, 0, null, null, rate);
            Assert.That(session.Rate, Is.EqualTo(rate));
            Assert.That(PlaySession.PracticeAt(chart, 0, session).Rate, Is.EqualTo(rate));
            Assert.That(session.GoodWindowMs, Is.EqualTo(PlaySession.GoodWindow * 1000 * rate).Within(1e-8));
        }
        /// <summary>Custom judge windows are real milliseconds at any practice speed, and later attempts keep them.</summary>
        [TestCase(0.5)]
        public void CustomWindowsKeepRealMilliseconds(double rate)
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Easy\n#START\n1000,\n#END", "Easy");
            var windows = JudgeWindows.FromMs(40, 90, 150);
            Judgment HitAt(double realSeconds) => PlaySession.PracticeAt(chart, 0, null, null, rate, windows).Hit(false, realSeconds * rate);
            Assert.That(HitAt(.039), Is.EqualTo(Judgment.Good));
            Assert.That(HitAt(.041), Is.EqualTo(Judgment.Ok));
            Assert.That(HitAt(.091), Is.EqualTo(Judgment.Bad));
            Assert.That(HitAt(.151), Is.EqualTo(Judgment.None));
            var session = PlaySession.PracticeAt(chart, 0, null, null, rate, windows);
            Assert.That(session.BadWindowMs, Is.EqualTo(150 * rate).Within(1e-8), "Custom windows replace かんたん's own too.");
            Assert.That(PlaySession.PracticeAt(chart, 0, session).CustomJudge, Is.True);
            Assert.That(PlaySession.PracticeAt(chart, 0).CustomJudge, Is.False);
        }
        /// <summary>The judge offset is real seconds too: 30 ms late input stays centred at any speed.</summary>
        [TestCase(0.5)]
        public void JudgeOffsetKeepsRealMilliseconds(double rate)
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n0000,\n1000,\n#END");
            var first = PlaySession.PracticeAt(chart, 0, new PlaySession(chart, .03), null, rate);
            Assert.That(first.JudgeOffset, Is.EqualTo(.03 * rate).Within(1e-12));
            var again = PlaySession.PracticeAt(chart, 0, first, null, 1);
            Assert.That(again.JudgeOffset, Is.EqualTo(.03).Within(1e-12));
            double note = chart.Notes[0].Time;
            Assert.That(first.Hit(false, note + (.03 + PlaySession.GoodWindow - .001) * rate), Is.EqualTo(Judgment.Good));
            Assert.That(PlaySession.PracticeAt(chart, 0, first).Hit(false, note + (.03 + PlaySession.GoodWindow + .001) * rate),
                Is.EqualTo(Judgment.Ok));
        }
        [Test]
        public void PreparationInsideLongNoteDoesNotCountEarlyHits()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n5000,\n0000,\n0008,\n#END");
            var session = PlaySession.PracticeAt(chart, 4);
            session.Advance(2, true);
            Assert.That(session.Hit(false, 3.9), Is.EqualTo(Judgment.None));
            Assert.That(session.Rolls, Is.Zero);
            session.Advance(4, true);
            Assert.That(session.Rolls, Is.EqualTo(1));
        }
        /// <summary>
        /// A range from 2 s to 4 s with a note at its start, in its last 16 ms and on the next bar line: only
        /// the first two are judged, the last one's late hits too, and those do not go to the note after it.
        /// </summary>
        [Test]
        public void OnlyTheRangesOwnNotesAreJudged([Values(-0.05, 0, 0.05)] double offset, [Values(0.5, 1, 2)] double rate)
        {
            string empty = new string('0', 126);
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n" + empty + "01,\n1" + empty + "1,\n1000,\n#END");
            PlaySession Attempt() => PlaySession.PracticeAt(chart, 2, null, null, rate, judgeOffset: offset, end: 4);
            var session = Attempt();
            Assert.That(session.Skipped, Is.EqualTo(new[] { true, false, false, true }));
            Assert.That(session.Missed[3], Is.False, "A missed note would scroll on.");
            Assert.That(session.Hit(false, 2 + offset * rate), Is.EqualTo(Judgment.Good));
            double late = chart.Notes[2].Time + (offset + PlaySession.OkWindow - .001) * rate;
            Assert.That(late - offset * rate, Is.GreaterThan(4));
            Assert.That(session.Hit(false, late), Is.EqualTo(Judgment.Ok));
            Assert.That(session.Hit(false, late), Is.EqualTo(Judgment.None));
            session.Advance(10, false);
            Assert.That((session.Good, session.Ok, session.Bad), Is.EqualTo((1, 1, 0)));

            var missed = Attempt(); missed.Advance(10, false);
            Assert.That((missed.Bad, TimingStatistics.From(missed).Misses), Is.EqualTo((2, 2)));
            var auto = Attempt(); auto.Advance(10, true);
            Assert.That((auto.Good, auto.Combo), Is.EqualTo((2, 2)));
        }
        [TestCase('2')] [TestCase('5')] [TestCase('7')] [TestCase('9')] [TestCase('C')] [TestCase('F')] [TestCase('G')]
        public void NothingOnTheRangesEndTakesAHit(char note)
        {
            var chart = TjaParser.Parse("BPM:120\nBALLOON:5\nCOURSE:Oni\n#START\n1000,\n" + note + "008,\n#END");
            foreach (bool auto in new[] { false, true })
            {
                var session = PlaySession.PracticeAt(chart, 0, end: 2);
                session.Hit(false, 0);
                int events = 0;
                session.Judged += (i, result) => events++;
                if (!auto)
                {
                    Assert.That(session.Hit(false, 2), Is.EqualTo(Judgment.None));
                    Assert.That(session.Hit(true, 2.01), Is.EqualTo(Judgment.None));
                }
                Assert.That(session.AutoLongHitsBy(1, 3), Is.Zero);
                session.Advance(5, auto);
                Assert.That(events, Is.Zero);
            }
        }
        /// <summary>
        /// A long note from 0 s to 5.5 s in a range that ends at 2 s takes hits until then, autoplay's at the
        /// pace of the whole note, and is no miss unfinished.
        /// </summary>
        [TestCase('5', 61)]
        [TestCase('7', 3)]
        [TestCase('9', 3)]
        public void ALongNoteIsCutAtTheRangesEnd(char note, int autoHits)
        {
            const double offset = 0.2;
            var chart = TjaParser.Parse("BPM:120\nBALLOON:9\nCOURSE:Oni\n#START\n" + note + "000,\n0000,\n0008,\n#END");
            Assert.That(chart.Notes[0].EndTime, Is.EqualTo(5.5).Within(1e-6));
            var session = PlaySession.PracticeAt(chart, 0, judgeOffset: offset, end: 2);
            Assert.That(session.Hit(false, 1.999 + offset), Is.EqualTo(Judgment.Roll));
            Assert.That(session.Resolved[0], Is.False);
            Assert.That(session.Hit(false, 2.001 + offset), Is.EqualTo(Judgment.None));
            Assert.That((session.Resolved[0], session.Bad, session.Rolls), Is.EqualTo((true, 0, 1)));

            var auto = PlaySession.PracticeAt(chart, 0, end: 2);
            for (double t = -0.5; t < 6; t += 1 / 120.0)
            {
                int ahead = auto.AutoLongHitsBy(0, t);
                auto.Advance(t, true);
                Assert.That(auto.LongHits[0], Is.EqualTo(ahead), "at " + t);
            }
            Assert.That((auto.Resolved[0], auto.Bad, auto.Rolls), Is.EqualTo((true, 0, autoHits)));
        }
        [Test]
        public void ClockRateChangesChartSecondsAndScheduledAudioTogether()
        {
            var clock = new SongClock();
            clock.Seek(10, 0.8); clock.Resume(100);
            Assert.That(clock.TrackDue(100), Is.EqualTo(10));
            clock.TrackStarted(100);
            clock.Update(105);
            Assert.That(clock.Time, Is.EqualTo(14).Within(1e-8));
            clock.Pause(); clock.Update(200);
            Assert.That(clock.Time, Is.EqualTo(14).Within(1e-8));
            clock.Seek(-1, 0.5); clock.Resume(210);
            Assert.That(clock.TrackDue(211.999), Is.Null);
            Assert.That(clock.TrackDue(212), Is.EqualTo(0));
            clock.Update(213);
            Assert.That(clock.Time, Is.EqualTo(0.5).Within(1e-8));
        }
        [Test]
        public void CursorUsesRealBars()
        {
            var chart = TjaParser.Parse("BPM:120\nOFFSET:0.5\nCOURSE:Oni\n#START\n1000,\n#BARLINEOFF\n#MEASURE 3/4\n#BPMCHANGE 180\n#DELAY 0.25\n100,\n100,\n#END");
            var progress = new PracticeProgress();
            progress.SetBars(chart.Bars.Select(b => b.Time));
            Assert.That(progress.Count, Is.EqualTo(3));
            progress.PauseAt(-0.5, 0); progress.Move(1, 0);
            Assert.That(progress.Target, Is.EqualTo(1.75).Within(1e-8));
        }
        [Test]
        public void ADraggedCursorStandsInsideAMeasureAndSettlesOnANoteLeftNearTheJudge()
        {
            var progress = new PracticeProgress();
            progress.SetBars(new[] { 0.0, 2, 4 });
            var notes = new[] { 0.0, 0.5, 1, 1.5 };
            progress.PauseAt(0, 0);
            progress.Drag(2.7, 6, 1);
            Assert.That((progress.Target, progress.Position, progress.Measure, progress.Scrolling), Is.EqualTo((2.7, 2.7, 1, false)));
            progress.Settle(notes, 0.1, 1);
            Assert.That(progress.Target, Is.EqualTo(2.7), "Nothing is that near: it stays where it was let go.");
            progress.Move(-1, 1);
            Assert.That(progress.Target, Is.EqualTo(2), "Back from inside a measure is its own start.");

            progress.PauseAt(1.03, 2);
            progress.Settle(notes, 0.1, 2);
            Assert.That((progress.Target, progress.Scrolling), Is.EqualTo((1.0, true)));
            progress.Update(3);
            progress.Drag(0.93, 6, 3);
            progress.Settle(notes, 0.1, 3);
            Assert.That((progress.Target, progress.Measure), Is.EqualTo((2.0, 1)), "A bar line counts too.");

            progress.PauseAt(1, 4);
            progress.Drag(-5, 6, 4);
            Assert.That(progress.Target, Is.Zero);
            progress.Drag(50, 6, 4);
            Assert.That(progress.Target, Is.EqualTo(6));
            progress.PauseAt(-1.5, 5);
            progress.Drag(-1, 6, 5);
            Assert.That(progress.Target, Is.EqualTo(-1.5), "Paused in the lead-in, it goes no further back, and does not jump.");
            progress.Drag(0.5, 6, 5);
            Assert.That(progress.Target, Is.EqualTo(-1));
        }
        [Test]
        public void SeekingDoesNotJudgeSkippedNotesAndRewindRestoresThem()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n1111,\n1111,\n#END");
            var session = PlaySession.PracticeAt(chart, 2);
            session.Advance(2, false);
            Assert.That(session.Bad, Is.Zero);
            Assert.That(session.Score, Is.Zero);
            Assert.That(session.Hit(false, 2), Is.EqualTo(Judgment.Good));
            var rewind = PlaySession.PracticeAt(chart, 0, session);
            Assert.That(rewind.Good, Is.Zero);
            Assert.That(rewind.Hit(false, 0), Is.EqualTo(Judgment.Good));
        }
        [Test]
        public void SeekIntoLongNoteDoesNotAutoplayAllEarlierRollHits()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n5000,\n0000,\n0008,\n#END");
            var session = PlaySession.PracticeAt(chart, 4);
            session.Advance(4, true);
            Assert.That(session.Rolls, Is.EqualTo(1));
            session.Advance(4.2, true);
            // 0.2 s at 30 a second after the hit on the practice start.
            Assert.That(session.Rolls, Is.InRange(6, 7));
        }
        [Test]
        public void SeekKeepsPastBranchesWithoutReplayingScoresAndRewindClearsFutureChoices()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n1111,\n#BRANCHSTART p,50,80\n#N\n1000,\n#E\n1100,\n#M\n1111,\n#BRANCHEND\n1000,\n#END");
            var original = new PlaySession(chart); original.Advance(3, true);
            var sought = PlaySession.PracticeAt(chart, 3, original);
            Assert.That(sought.SelectedRoute(0), Is.EqualTo(original.SelectedRoute(0)));
            Assert.That(sought.Good + sought.Bad + sought.Rolls, Is.Zero);
            var rewind = PlaySession.PracticeAt(chart, -5, sought);
            Assert.That(rewind.SelectedRoute(0), Is.Null);
        }
        /// <summary>
        /// Practice fixes every branch to the menu's route: misses that would select 普通 and a perfect
        /// run that would select 達人 both keep the chosen route.
        /// </summary>
        [TestCase(BranchRoute.Expert, true)]
        [TestCase(BranchRoute.Master, false)]
        public void PracticeForcesTheChosenBranch(BranchRoute route, bool perfect)
        {
            var chart = TjaParser.Parse("BPM:240\nCOURSE:Oni\n#START\n1111,\n#BRANCHSTART p,10,20\n#N\n1111,\n#E\n2222,\n#M\n3333,\n#BRANCHEND\n#BRANCHSTART r,1,2\n#N\n1000,\n#E\n2000,\n#M\n3000,\n#BRANCHEND\n#END");
            var session = PlaySession.PracticeAt(chart, 0, null, route);
            for (double t = 0; t < 4; t += 1 / 120.0)
            {
                session.Advance(t, perfect);
            }
            Assert.That(session.BranchHistory, Is.EqualTo(new[] { route, route }));
            Assert.That(chart.Notes.Where(n => n.BranchId >= 0).All(n => session.IsPracticePreviewActive(n) == (n.Route == route)), Is.True);
            Assert.That(chart.Notes.Where(n => n.BranchId >= 0 && n.Route != route).All(n => !session.Resolved[chart.Notes.IndexOf(n)]), Is.True,
                "Notes of the other routes are never judged.");
        }
    }
}

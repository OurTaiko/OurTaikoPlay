using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class OffsetSettingsTests
    {
        [Test]
        public void CustomJudgeWindowsKeepTheirOrder()
        {
            var saved = new GameSettings().play;
            saved.SetJudgeMs(0, 85);
            Assert.That((saved.judgeGoodMs, saved.judgeOkMs, saved.judgeBadMs), Is.EqualTo((85, 85, 108)), "GOOD past OK pushes OK along.");
            saved.SetJudgeMs(2, 50);
            Assert.That((saved.judgeGoodMs, saved.judgeOkMs, saved.judgeBadMs), Is.EqualTo((50, 50, 50)), "BAD below them pulls both down.");
            saved.SetJudgeMs(1, 1000);
            Assert.That((saved.judgeGoodMs, saved.judgeOkMs, saved.judgeBadMs), Is.EqualTo((50, PlaySettings.JudgeWindowMaxMs, PlaySettings.JudgeWindowMaxMs)));
            var edited = GameSettings.FromJson("{\"play\":{\"customJudgeWindow\":true,\"judgeGoodMs\":90,\"judgeOkMs\":40,\"judgeBadMs\":5000}}").play;
            var windows = edited.CustomJudgeWindows.Value;
            Assert.That((windows.Good, windows.Ok, windows.Bad), Is.EqualTo((.04, .04, .3)), "A hand-edited file is clamped and ordered.");
        }

        /// <summary>Custom windows mark the result, and it is neither saved, uploaded nor celebrated.</summary>
        [Test]
        public void CustomJudgeWindowResultIsNotRecordable()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1000,\n#END");
            var standard = PlayResult.From(new PlaySession(chart), "test", false);
            Assert.That(standard.CustomJudge, Is.False);
            Assert.That(standard.IsRecordable, Is.True);
            var custom = PlayResult.From(new PlaySession(chart, judgeWindows: JudgeWindows.FromMs(25, 75, 108)), "test", false);
            Assert.That(custom.CustomJudge, Is.True, "Even the standard values count as custom while the setting is on.");
            Assert.That(custom.IsRecordable, Is.False);
            Assert.That(custom.Timing.BadWindowMs, Is.EqualTo(108).Within(1e-8));
            Assert.That(new DanPlayResult { CustomJudge = true }.IsRecordable, Is.False);
        }

        [TestCase(0.2)]
        public void BMovesJudgmentAndMissWindowButAutoplayStaysOnTheChart(double offset)
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n0010,\n#END");
            var play = new PlaySession(chart, offset);
            Assert.That(play.Hit(false, 1 + offset), Is.EqualTo(Judgment.Good));
            play = new PlaySession(chart, offset);
            play.Advance(1 + offset + PlaySession.BadWindow - .001, false);
            Assert.That(play.Bad, Is.Zero);
            play.Advance(1 + offset + PlaySession.BadWindow + .001, false);
            Assert.That(play.Bad, Is.EqualTo(1));
            play = new PlaySession(chart, offset);
            play.Advance(.999, true);
            Assert.That(play.Good, Is.Zero);
            play.Advance(1, true);
            Assert.That(play.Good, Is.EqualTo(1));
        }

        /// <summary>Practice switches オート between attempts: the offset is the presses' alone, so each attempt is given its own.</summary>
        [Test]
        public void APracticeAttemptCanTakeAnotherJudgeOffsetThanTheLast()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n1010,\n#END");
            var auto = PlaySession.PracticeAt(chart, 0, new PlaySession(chart, -.05), judgeOffset: 0);
            Assert.That(auto.JudgeOffset, Is.Zero);
            auto.Advance(1, true);
            Assert.That(auto.Good, Is.EqualTo(2));
            Assert.That(new[] { auto.TimingOffsetMs(0), auto.TimingOffsetMs(1) }, Is.EqualTo(new double?[] { 0, 0 }), "An autoplay strike is on its note.");
            Assert.That(auto.HitTimings, Is.Empty, "The statistics have the player's hits only.");
            Assert.That(PlaySession.PracticeAt(chart, 0, auto, judgeOffset: .05).JudgeOffset, Is.EqualTo(.05));
        }

        /// <summary>The bar an attempt starts on is a place in the chart: the judge offset moves the presses, not which notes come before it.</summary>
        [TestCase(-0.03)] [TestCase(0.03)]
        public void PracticeStartsOnTheChosenBarWhateverTheJudgeOffset(double offset)
        {
            // The second measure starts at 2 s; the last note before it is 15.625 ms away.
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n" + new string('0', 127) + "1,\n1000,\n#END");
            Assert.That(chart.Notes[1].Time, Is.EqualTo(2).Within(1e-9));
            Assert.That(chart.Notes[0].Time, Is.EqualTo(2 - 2 / 128.0).Within(1e-9));
            var play = PlaySession.PracticeAt(chart, chart.Notes[1].Time, new PlaySession(chart, offset));
            Assert.That(play.Skipped[0], Is.True, "The measure before is not played.");
            Assert.That(play.Skipped[1], Is.False, "The bar's own note is.");
            Assert.That(play.Hit(false, 2 + offset), Is.EqualTo(Judgment.Good));
            play.Advance(3, false);
            Assert.That(play.Bad, Is.Zero);
        }

        [TestCase(0.2)]
        public void PracticePreservesBAndLongNotesUseTheShiftedWindow(double offset)
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\nLEVEL:1\nBALLOON:10\n#START\n0078,\n0010,\n#END");
            var play = PlaySession.PracticeAt(chart, 1, new PlaySession(chart, offset));
            Assert.That(play.JudgeOffset, Is.EqualTo(offset));
            Assert.That(play.Hit(false, 1 + offset - .001), Is.EqualTo(Judgment.None));
            Assert.That(play.Hit(false, 1 + offset), Is.EqualTo(Judgment.Roll));
            Assert.That(play.Hit(false, 1.5 + offset), Is.EqualTo(Judgment.Roll));
            Assert.That(play.Hit(false, 1.5 + offset + .001), Is.EqualTo(Judgment.None));
            Assert.That(play.Hit(false, 3 + offset), Is.EqualTo(Judgment.Good));
        }
    }
}

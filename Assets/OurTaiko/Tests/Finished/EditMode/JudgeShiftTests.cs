using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// #JPOSSCROLL as OpenTaiko reads and plays it (plan: OurTaikoLogs OurTaikoPlay/Documentation/
    /// 2026-10-14-bmscroll-plan.md, "追加计划：#JPOSSCROLL"), but for a move the next one interrupts:
    /// it keeps its whole distance (TJAParser 0.19, issue #190).
    /// </summary>
    public sealed class JudgeShiftTests
    {
        static TaikoChart Parse(string body) => TjaParser.Parse("TITLE:Jpos\nBPM:120\nCOURSE:Oni\n#START\n" + body + "\n#END");
        static (double, double, double, double) Move(ChartJudgeMove m) => (m.Time, m.Duration, m.MoveX, m.MoveY);

        /// <summary>J1 of the plan.</summary>
        [Test] public void MovesReadTheirTimeDurationAndDirection()
        {
            Assert.That(Move(Parse("#JPOSSCROLL 1 100\n1,").JudgeMoves.Single()), Is.EqualTo((0.0, 1000.0, -100.0, 0.0)), "Direction 0 turns it around.");
            Assert.That(Move(Parse("#JPOSSCROLL 0.05 -10+16i 1\n1,").JudgeMoves.Single()), Is.EqualTo((0.0, 50.0, -10.0, 16.0)));
            Assert.That(Parse("#JPOSSCROLL -1 50 1\n1,").JudgeMoves.Single().Duration, Is.Zero);
            Assert.That(Parse("0\n#JPOSSCROLL 0.4 350 1\n0,").JudgeMoves.Single().Time, Is.EqualTo(1), "At its place in the measure.");
            foreach (string bad in new[] { "#JPOSSCROLL 1", "#JPOSSCROLL x 5", "#JPOSSCROLL 1 5 a" })
            {
                var chart = Parse(bad + "\n1,");
                Assert.That(chart.JudgeMoves, Is.Empty, bad);
                Assert.That(chart.Warnings, Has.Member(bad + " (line 5)"));
            }
        }

        /// <summary>J2 of the plan.</summary>
        [Test] public void EachMoveStartsWhereTheLastEndedAndAnUnfinishedOneArrivesByThen()
        {
            // 1 s to the right by 100, then at 0.5 s 0.5 s back by 20.
            var moves = Parse("#JPOSSCROLL 1 100+40i 1\n1\n#JPOSSCROLL 0.5 -20 1\n000,").JudgeMoves;
            Assert.That(Move(moves[0]), Is.EqualTo((0.0, 500.0, 100.0, 40.0)), "Its time is cut to the half it had, its distance is not.");
            Assert.That((moves[1].FromX, moves[1].FromY), Is.EqualTo((100.0, 40.0)));
        }

        /// <summary>J3 of the plan.</summary>
        [Test] public void TheShiftRunsLinearlyInWholeMillisecondsAndStays()
        {
            var moves = Parse("#JPOSSCROLL 1 100+40i 1\n1\n#JPOSSCROLL 0.5 -20 1\n000,").JudgeMoves;
            Assert.That(JudgeShift.At(moves, -1), Is.EqualTo((0.0, 0.0)), "Nothing before the first.");
            Assert.That(JudgeShift.At(moves, 0.25), Is.EqualTo((75.0, 30.0)), "50 and 20, ×1.5.");
            Assert.That(JudgeShift.At(moves, 0.251), Is.EqualTo((75.0, 30.0)), "50.2 and 20.08, ×1.5, cut.");
            Assert.That(JudgeShift.At(moves, 0.2504), Is.EqualTo(JudgeShift.At(moves, 0.25)), "Whole milliseconds.");
            Assert.That(JudgeShift.At(moves, 0.5), Is.EqualTo((150.0, 60.0)));
            Assert.That(JudgeShift.At(moves, 0.75), Is.EqualTo((135.0, 60.0)));
            Assert.That(JudgeShift.At(moves, 5), Is.EqualTo((120.0, 60.0)), "It stays at the end.");
            Assert.That(JudgeShift.MaxAcross(moves), Is.EqualTo(150));
        }
    }
}

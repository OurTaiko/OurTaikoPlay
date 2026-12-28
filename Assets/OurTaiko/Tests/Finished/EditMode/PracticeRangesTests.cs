using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>Which measures practice repeats (PracticeRanges), when it stops by itself (PracticeRest) and the passes it counts.</summary>
    public sealed class PracticeRangesTests
    {
        static double[] Bars(int count, double seconds = 2) => Enumerable.Range(0, count).Select(i => i * seconds).ToArray();
        static (double, double) Hit(double time) => (time, time);

        static PracticeRanges Of(double[] bars, double end, params (double, double)[] notes)
        {
            var ranges = new PracticeRanges();
            ranges.SetChart(bars, notes, end);
            return ranges;
        }

        /// <summary>The plan's example: 80 measures of 2 s with notes in the first and the last.</summary>
        static PracticeRanges Example() => Of(Bars(80), 160, Hit(158), Hit(0));

        /// <summary>1-based, as the player reads them.</summary>
        static string Text(PracticeRange? range) => range == null ? "none" : (range.Value.First + 1) + "-" + (range.Value.Last + 1);
        static string Text(PracticeRanges ranges) => ranges.Scope + " " + Text(ranges.Selected);

        static IEnumerable<TestCaseData> Charts()
        {
            TestCaseData Case(string name, double[] bars, double end, (double, double)[] notes, string sections, double sectionsEnd)
                => new TestCaseData(bars, end, notes, sections, sectionsEnd).SetName("{m}(" + name + ")");
            yield return Case("five from 90 s", Bars(45), 90, new[] { Hit(0), Hit(89) }, "1-9 10-18 19-27 28-36 37-45", 90);
            yield return Case("three below, at the nearest bars", Bars(44), 88, new[] { Hit(0), Hit(87) }, "1-15 16-29 30-44", 88);
            yield return Case("lead-in and tail without notes", Bars(20), 40, new[] { Hit(8.5), Hit(31) }, "5-8 9-12 13-16", 32);
            yield return Case("roll ending on a bar line", Bars(10), 20, new[] { Hit(0), (5.0, 8.0) }, "1-1 2-3 4-4", 8);
            yield return Case("note on that bar line", Bars(10), 20, new[] { Hit(0), Hit(8) }, "1-2 3-3 4-5", 10);
            yield return Case("two bars as near", new[] { 0, 2, 4, 5.5, 7 }, 9, new[] { Hit(0), Hit(8) }, "1-1 2-3 4-5", 9);
            yield return Case("a long measure first", new[] { 0.0, 80, 81, 82 }, 83, new[] { Hit(0), Hit(82) }, "1-1 2-2 3-4", 83);
            yield return Case("a long measure last", new[] { 0.0, 1, 2, 3 }, 83, new[] { Hit(0), Hit(3) }, "1-2 3-3 4-4", 83);
            yield return Case("two measures", Bars(10), 20, new[] { Hit(4), Hit(7) }, "3-3 4-4", 8);
            yield return Case("one measure", Bars(10), 20, new[] { Hit(4) }, "3-3", 6);
            yield return Case("roll past the chart's end", Bars(3), 6, new[] { Hit(0), (5.0, 9.0) }, "1-1 2-2 3-3", 9);
            yield return Case("no notes", Bars(10), 20, new (double, double)[0], "", 0);
        }

        [TestCaseSource(nameof(Charts))]
        public void SectionsShareTheNotesTimeInWholeMeasures(double[] bars, double end, (double, double)[] notes, string sections, double sectionsEnd)
        {
            var ranges = Of(bars, end, notes);
            Assert.That(string.Join(" ", ranges.Sections.Select(s => Text(s))), Is.EqualTo(sections));
            for (int i = 0; i < ranges.Sections.Count; i++)
            {
                var section = ranges.Sections[i];
                Assert.That(section.Start, Is.EqualTo(bars[section.First]));
                Assert.That(section.End, Is.EqualTo(i + 1 < ranges.Sections.Count ? ranges.Sections[i + 1].Start : sectionsEnd));
            }
        }

        /// <summary>Measures of other lengths and tempos, one of them under a hidden bar line and after a delay.</summary>
        [Test]
        public void SectionsFollowTheChartsOwnMeasures()
        {
            var chart = TjaParser.Parse("BPM:120\nOFFSET:0.5\nCOURSE:Oni\n#START\n1000,\n#BARLINEOFF\n#MEASURE 3/4\n#BPMCHANGE 180\n#DELAY 0.25\n100,\n100,\n#END");
            var progress = new PracticeProgress(); progress.SetBars(chart.Bars.Select(b => b.Time));
            var ranges = Of(progress.Bars.ToArray(), chart.Duration, chart.Notes.Select(n => (n.Time, n.IsLong ? n.EndTime : n.Time)).ToArray());
            Assert.That(ranges.Sections.SelectMany(s => new[] { s.Start, s.End }), Is.EqualTo(new[] { -0.5, 1.75, 1.75, 2.75, 2.75, 3.75 }).Within(1e-6));
        }

        [Test]
        public void ScopesGoRoundAndKeepWhatWasChosenInThem()
        {
            var ranges = Example();
            const double cursor = 84.5;
            Assert.That(Text(ranges), Is.EqualTo("Free none"));
            Assert.That(ranges.StepSection(1) || ranges.StepFirst(1) || ranges.StepLast(1), Is.False, "Free has no range to move.");
            Assert.That(ranges.StepScope(1, cursor), Is.True);
            Assert.That((Text(ranges), ranges.Section, ranges.Selected.Value.Start, ranges.Selected.Value.End), Is.EqualTo(("Preset 33-48", 2, 64.0, 96.0)));

            ranges.StepScope(1, cursor);
            Assert.That(Text(ranges), Is.EqualTo("Custom 33-48"), "It starts as the section.");
            for (int i = 0; i < 8; i++) ranges.StepFirst(1);
            for (int i = 0; i < 4; i++) ranges.StepLast(-1);
            Assert.That(Text(ranges), Is.EqualTo("Custom 41-44"));
            ranges.StepScope(-1, 0);
            Assert.That(Text(ranges), Is.EqualTo("Preset 33-48"), "The section as it was, not the cursor's.");
            ranges.StepScope(1, 0);
            Assert.That(Text(ranges), Is.EqualTo("Custom 41-44"), "No other section was chosen since.");

            ranges.StepScope(-1, 0);
            Assert.That(ranges.StepSection(1), Is.True);
            ranges.StepScope(1, 0);
            Assert.That(Text(ranges), Is.EqualTo("Custom 49-64"));
            ranges.StepLast(-1);
            ranges.StepScope(1, 0);
            Assert.That(Text(ranges), Is.EqualTo("Free none"));
            ranges.StepScope(-1, 0);
            Assert.That(Text(ranges), Is.EqualTo("Custom 49-63"), "From Free it keeps its measures.");

            ranges.StepScope(-1, 0);
            Assert.That(ranges.StepSection(1), Is.True);
            Assert.That(ranges.StepSection(1), Is.False, "There is no sixth.");
            Assert.That(Text(ranges), Is.EqualTo("Preset 65-80"));
        }

        [TestCase(0, "1-4")]
        [TestCase(21.9, "11-14")]
        [TestCase(156, "79-80")]
        public void CustomFromFreeIsFourMeasuresFromTheCursor(double cursor, string expected)
        {
            var ranges = Example();
            ranges.StepScope(-1, cursor);
            Assert.That(Text(ranges), Is.EqualTo("Custom " + expected));

            // Nobody has moved it: the section shown next is what the player goes on from.
            ranges.StepScope(-1, cursor);
            string section = Text(ranges);
            ranges.StepScope(1, cursor);
            Assert.That(Text(ranges), Is.EqualTo(section.Replace("Preset", "Custom")));
        }

        [TestCase(-3, "5-8")]
        [TestCase(16, "9-12", Description = "On the bar line between two, the later.")]
        [TestCase(39, "13-16")]
        public void PresetFirstTakesTheSectionNearestToTheCursor(double cursor, string expected)
        {
            var ranges = Of(Bars(20), 40, Hit(8.5), Hit(31));
            ranges.StepScope(1, cursor);
            Assert.That(Text(ranges), Is.EqualTo("Preset " + expected));
        }

        [Test]
        public void CustomEndsTakeEachOtherAlongAndStopAtTheSongs()
        {
            var ranges = Of(Bars(6), 12);
            Assert.That(ranges.StepScope(1, 0), Is.True);
            Assert.That(Text(ranges), Is.EqualTo("Custom 1-4"), "Without notes there is no Preset.");
            Assert.That(ranges.StepFirst(-1), Is.False);
            for (int i = 0; i < 3; i++) ranges.StepLast(-1);
            Assert.That((Text(ranges), ranges.Selected.Value.End), Is.EqualTo(("Custom 1-1", 2.0)));
            Assert.That(ranges.StepLast(-1), Is.False);
            ranges.StepFirst(1);
            Assert.That(Text(ranges), Is.EqualTo("Custom 2-2"));
            for (int i = 0; i < 4; i++) Assert.That(ranges.StepLast(1), Is.True);
            Assert.That((Text(ranges), ranges.Selected.Value.End), Is.EqualTo(("Custom 2-6", 12.0)));
            Assert.That(ranges.StepLast(1), Is.False);
            for (int i = 0; i < 4; i++) ranges.StepFirst(1);
            Assert.That(ranges.StepFirst(1), Is.False);
            ranges.StepLast(-1);
            Assert.That(Text(ranges), Is.EqualTo("Custom 5-5"));
            ranges.StepScope(1, 0);
            Assert.That(ranges.Scope, Is.EqualTo(PracticeScope.Free));
        }

        /// <summary>A route with other measures: the choice is found by its time, and is the same again back on the first route.</summary>
        [Test]
        public void AnotherRouteFindsTheChoiceByItsTime()
        {
            var notes = new[] { Hit(0), Hit(23) };
            var other = new[] { 0.0, 10, 20 };
            var ranges = Of(Bars(12), 24, notes);
            ranges.StepScope(1, 9);
            Assert.That(Text(ranges), Is.EqualTo("Preset 5-8"));
            ranges.SetChart(other, notes, 24);
            Assert.That(Text(ranges), Is.EqualTo("Preset 1-1"), "It holds the old section's start, 8 s.");
            ranges.SetChart(other, new (double, double)[0], 24);
            Assert.That((Text(ranges), ranges.Section), Is.EqualTo(("Free none", -1)), "A route without notes has no sections.");
            ranges.SetChart(Bars(12), notes, 24);
            ranges.StepScope(1, 0);
            Assert.That(Text(ranges), Is.EqualTo("Preset 5-8"));

            ranges.StepScope(1, 0);
            ranges.StepLast(-1);
            Assert.That(Text(ranges), Is.EqualTo("Custom 5-7"), "8 s to 14 s.");
            ranges.SetChart(other, notes, 24);
            Assert.That((Text(ranges), ranges.Selected.Value.Start, ranges.Selected.Value.End), Is.EqualTo(("Custom 1-2", 0.0, 20.0)));
            ranges.SetChart(Bars(12), notes, 24);
            Assert.That(Text(ranges), Is.EqualTo("Custom 5-7"));
            ranges.SetChart(Bars(6, 7), notes, 42);
            Assert.That(Text(ranges), Is.EqualTo("Custom 2-2"), "14 s is this route's bar line: the measure after it is not taken.");
        }

        [Test]
        public void RestorePutsEverythingChosenBack([Values] bool chartFirst)
        {
            var notes = new[] { Hit(0), Hit(23) };
            var ranges = Of(Bars(12), 24, notes);
            ranges.StepScope(1, 9);
            ranges.StepScope(1, 9);
            ranges.StepLast(-1);
            ranges.StepScope(-1, 9);
            var kept = ranges.Copy();
            ranges.StepSection(1);
            ranges.ToggleRepeats();
            ranges.SetChart(new[] { 0.0, 10, 20 }, notes, 24);
            ranges.StepScope(1, 0);
            ranges.StepFirst(-1);
            ranges.StepScope(-1, 0);
            Assert.That(ranges.StepSection(1), Is.True);

            if (chartFirst) ranges.SetChart(Bars(12), notes, 24);
            ranges.Restore(kept);
            if (!chartFirst) ranges.SetChart(Bars(12), notes, 24);
            Assert.That((Text(ranges), ranges.Repeats, ranges.Sections.Count), Is.EqualTo(("Preset 5-8", false, 3)));
            ranges.StepScope(1, 0);
            Assert.That(Text(ranges), Is.EqualTo("Custom 5-7"), "Nor was another section chosen.");
        }

        [TestCase(4.9, 20, false)]
        [TestCase(60, 7, false)]
        [TestCase(5, 8, true)]
        public void RestNeedsBothTheSecondsAndTheMisses(double seconds, int missed, bool stops)
        {
            var rest = new PracticeRest();
            rest.BeginPass();
            rest.Strike();
            Assert.That(rest.Play(seconds, 0), Is.False);
            Assert.That(rest.Play(0, missed), Is.EqualTo(stops));
        }

        [Test]
        public void RestCountsOnAcrossPassesUntilAStrike()
        {
            var rest = new PracticeRest();
            rest.BeginPass();
            rest.Strike();
            Assert.That(rest.Play(3, 4), Is.False);
            Assert.That(rest.EndPass(), Is.False);
            rest.BeginPass();
            Assert.That(rest.Play(1.9, 4), Is.False);
            Assert.That(rest.Play(0.2, 0), Is.True);

            rest.Strike();
            Assert.That(rest.Play(4.9, 8), Is.False, "One strike starts it over.");
            rest.Reset();
            Assert.That(rest.Play(4.9, 8), Is.False, "So does starting again.");
        }

        [Test]
        public void APassWithoutAStrikeStopsAtItsEnd()
        {
            var rest = new PracticeRest();
            rest.Reset();
            rest.BeginPass();
            rest.Strike();
            Assert.That(rest.EndPass(), Is.False, "A strike in the lead-in is one.");
            rest.BeginPass();
            Assert.That(rest.EndPass(), Is.True, "The last pass's strike is not this one's, and no note need be missed.");
        }

        [Test]
        public void PassesKeepTheirCountAndTheLastOne()
        {
            var chart = TjaParser.Parse("BPM:120\nCOURSE:Oni\n#START\n1000,\n#END");
            PlaySession first = PlaySession.PracticeAt(chart, 0), second = PlaySession.PracticeAt(chart, 0, first);
            var passes = new PracticePasses();
            passes.Complete(first); passes.Complete(second);
            var kept = passes.Copy();
            passes.Clear();
            Assert.That((passes.Completed, passes.Last), Is.EqualTo((0, (PlaySession)null)));
            Assert.That((kept.Completed, kept.Last), Is.EqualTo((2, second)));
        }
    }
}

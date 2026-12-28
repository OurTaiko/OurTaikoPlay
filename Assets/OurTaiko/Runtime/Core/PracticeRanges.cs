using System;
using System.Collections.Generic;

namespace OurTaiko
{
    /// <summary>What a practice attempt covers: the song from the cursor, one of its sections, or measures the player set.</summary>
    public enum PracticeScope { Free, Preset, Custom }

    /// <summary>
    /// Whole measures of a chart, First to Last (0-based, both included), and the chart time they take:
    /// from Start up to but not at End, the next measure's bar line.
    /// </summary>
    public readonly struct PracticeRange : IEquatable<PracticeRange>
    {
        public readonly int First, Last;
        public readonly double Start, End;
        public PracticeRange(int first, int last, double start, double end) { First = first; Last = last; Start = start; End = end; }
        public bool Equals(PracticeRange other) => First == other.First && Last == other.Last && Start == other.Start && End == other.End;
        public override bool Equals(object other) => other is PracticeRange range && Equals(range);
        public override int GetHashCode() => (First, Last, Start, End).GetHashCode();
    }

    /// <summary>
    /// The part of the song practice repeats: the chart's preset sections, the measures the player set,
    /// and which of them is chosen. Apart from PracticeProgress, whose cursor only looks: browsing the
    /// lane never changes the range.
    /// </summary>
    public sealed class PracticeRanges
    {
        public PracticeScope Scope { get; private set; }
        /// <summary>Whether an attempt that ends begins again by itself.</summary>
        public bool Repeats { get; private set; }
        /// <summary>The preset sections; empty for a chart without notes, which has no Preset scope.</summary>
        public IReadOnlyList<PracticeRange> Sections { get; private set; } = Array.Empty<PracticeRange>();
        /// <summary>The chosen section's index in Sections; -1 until Preset is first chosen.</summary>
        public int Section { get; private set; } = -1;
        /// <summary>The range attempts cover; null in Free.</summary>
        public PracticeRange? Selected => null;

        /// <summary>The route's measures and notes: the sections are made again and what was chosen is found in them.</summary>
        /// <param name="bars">PracticeProgress.Bars: distinct, ascending.</param>
        /// <param name="notes">The route's notes, start and end (equal unless long), in any order.</param>
        /// <param name="chartEnd">TaikoChart.Duration.</param>
        public void SetChart(IReadOnlyList<double> bars, IEnumerable<(double start, double end)> notes, double chartEnd) { }

        /// <summary>To the next scope either way, round (Preset is passed over without sections); `position` is the cursor. False: nothing changed.</summary>
        public bool StepScope(int direction, double position) => false;
        /// <summary>To the section before or after; stops at either end.</summary>
        public bool StepSection(int direction) => false;
        /// <summary>Moves the custom range's first / last measure; one that would pass the other takes it along.</summary>
        public bool StepFirst(int direction) => false;
        public bool StepLast(int direction) => false;
        public bool ToggleRepeats() { Repeats = !Repeats; return true; }

        /// <summary>Everything chosen, for the drawer to put back when a change is given up (Restore, on the same chart or after SetChart).</summary>
        public PracticeRanges Copy() => (PracticeRanges)MemberwiseClone();
        public void Restore(PracticeRanges kept) { }
    }
}

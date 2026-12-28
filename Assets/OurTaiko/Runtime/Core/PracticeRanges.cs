using System;
using System.Collections.Generic;
using System.Linq;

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
        /// <summary>Chart times this near are the same: a note this little before End is on that bar line, and not in the range.</summary>
        public const double Tolerance = 1e-7;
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
        /// <summary>A chart whose notes span this many seconds is cut in LongSections, a shorter one in ShortSections.</summary>
        const double LongSeconds = 90;
        const int ShortSections = 3, LongSections = 5;
        /// <summary>How many measures the custom range first has when it is not made from a section.</summary>
        const int CustomMeasures = 4;

        public PracticeScope Scope { get; private set; }
        /// <summary>Whether an attempt that ends begins again by itself.</summary>
        public bool Repeats { get; private set; }
        /// <summary>The preset sections; empty for a chart without notes, which has no Preset scope.</summary>
        public IReadOnlyList<PracticeRange> Sections { get; private set; } = Array.Empty<PracticeRange>();
        /// <summary>The chosen section's index in Sections; -1 until Preset is first chosen.</summary>
        public int Section { get; private set; } = -1;
        /// <summary>The range attempts cover; null in Free.</summary>
        public PracticeRange? Selected => Scope == PracticeScope.Preset ? Sections[Section] : Scope == PracticeScope.Custom ? custom : null;

        double[] bars = Array.Empty<double>();
        /// <summary>Where the last measure ends, which has no bar line after it.</summary>
        double end;
        /// <summary>The custom range in this chart's measures; null until Custom is first chosen.</summary>
        PracticeRange? custom;
        /// <summary>
        /// The section's start and the custom range as the player chose them, on whatever route that was.
        /// Another route's measures are found from these and not from the last route's, so that going
        /// through the routes and back does not move or widen the choice.
        /// </summary>
        double? chosenSection;
        PracticeRange? chosenCustom;
        /// <summary>Another section was chosen since Custom was last entered, which copies it then.</summary>
        bool sectionStepped;
        /// <summary>The player moved an end of the custom range since it was last made from the section or the cursor.</summary>
        bool customMoved;

        /// <summary>The route's measures and notes: the sections are made again and what was chosen is found in them.</summary>
        /// <param name="bars">PracticeProgress.Bars: distinct, ascending.</param>
        /// <param name="notes">The route's notes, start and end (equal unless long), in any order.</param>
        /// <param name="chartEnd">TaikoChart.Duration.</param>
        public void SetChart(IReadOnlyList<double> bars, IEnumerable<(double start, double end)> notes, double chartEnd)
        {
            this.bars = bars.ToArray();
            end = Math.Max(chartEnd, bars[bars.Count - 1]);
            int first = int.MaxValue, last = -1;
            foreach (var note in notes)
            {
                bool isLong = note.end > note.start;
                first = Math.Min(first, MeasureOf(note.start));
                last = Math.Max(last, isLong ? MeasureBefore(note.end) : MeasureOf(note.start));
                // A range does not have the note at its end, so the song ends just after a last hit note.
                end = Math.Max(end, isLong ? note.end : note.start + 2 * PracticeRange.Tolerance);
            }
            Sections = last < 0 ? Array.Empty<PracticeRange>() : Split(first, last);
            Section = Sections.Count > 0 && chosenSection.HasValue ? SectionOf(chosenSection.Value) : -1;
            if (Scope == PracticeScope.Preset && Section < 0) Scope = PracticeScope.Free;
            if (chosenCustom.HasValue)
            {
                int from = MeasureOf(chosenCustom.Value.Start);
                custom = Measures(from, Math.Max(from, MeasureBefore(chosenCustom.Value.End)));
            }
        }

        /// <summary>
        /// Measures first to last in sections of about the same seconds: each cut is the bar line nearest
        /// to its share of the time, the earlier of two as near, and every section has a measure at least.
        /// </summary>
        PracticeRange[] Split(int first, int last)
        {
            var whole = Measures(first, last);
            double seconds = whole.End - whole.Start;
            var sections = new PracticeRange[Math.Min(seconds < LongSeconds - PracticeRange.Tolerance ? ShortSections : LongSections, last - first + 1)];
            int from = first;
            for (int k = 1; k <= sections.Length; k++)
            {
                double cut = whole.Start + seconds * k / sections.Length;
                // The sections after this one need a measure each.
                int limit = last + 1 - (sections.Length - k), next = k == sections.Length ? limit : from + 1;
                for (int i = next + 1; i <= limit; i++)
                    if (Math.Abs(bars[i] - cut) < Math.Abs(bars[next] - cut) - PracticeRange.Tolerance) next = i;
                sections[k - 1] = Measures(from, next - 1);
                from = next;
            }
            return sections;
        }

        PracticeRange Measures(int first, int last) => new PracticeRange(first, last, bars[first], last + 1 < bars.Length ? bars[last + 1] : end);
        int MeasureOf(double position) => PracticeProgress.MeasureAt(bars, position);
        /// <summary>The measure that something ending at a position ends in: on a bar line, the one before it.</summary>
        int MeasureBefore(double position) => MeasureOf(position - 2 * PracticeRange.Tolerance);

        /// <summary>The section a position lies in; outside them all, the nearest.</summary>
        int SectionOf(double position)
        {
            int section = 0;
            while (section + 1 < Sections.Count && Sections[section + 1].Start <= position + PracticeRange.Tolerance) section++;
            return section;
        }

        /// <summary>To the next scope either way, round (Preset is passed over without sections); `position` is the cursor. False: nothing changed.</summary>
        public bool StepScope(int direction, double position)
        {
            if (direction == 0 || bars.Length == 0) return false;
            var from = Scope;
            Scope = Next(from, direction);
            if (Scope == PracticeScope.Preset && Sections.Count == 0) Scope = Next(Scope, direction);
            if (Scope == PracticeScope.Preset && Section < 0) ChooseSection(SectionOf(position));
            if (Scope == PracticeScope.Custom)
            {
                if (from == PracticeScope.Preset && (!customMoved || sectionStepped))
                {
                    ChooseCustom(Sections[Section].First, Sections[Section].Last);
                    customMoved = false;
                }
                else if (custom == null)
                {
                    int measure = MeasureOf(position);
                    ChooseCustom(measure, Math.Min(measure + CustomMeasures, bars.Length) - 1);
                }
                sectionStepped = false;
            }
            return true;
        }

        static PracticeScope Next(PracticeScope scope, int direction) => (PracticeScope)(((int)scope + (direction > 0 ? 1 : 2)) % 3);

        void ChooseSection(int section) { Section = section; chosenSection = Sections[section].Start; }
        void ChooseCustom(int first, int last) => custom = chosenCustom = Measures(first, last);

        /// <summary>To the section before or after; stops at either end.</summary>
        public bool StepSection(int direction)
        {
            int section = Section + Math.Sign(direction);
            if (Scope != PracticeScope.Preset || section == Section || section < 0 || section >= Sections.Count) return false;
            ChooseSection(section);
            return sectionStepped = true;
        }

        /// <summary>Moves the custom range's first / last measure; one that would pass the other takes it along.</summary>
        public bool StepFirst(int direction) => StepEnd(direction, true);
        public bool StepLast(int direction) => StepEnd(direction, false);
        bool StepEnd(int direction, bool first)
        {
            if (Scope != PracticeScope.Custom || direction == 0) return false;
            var range = custom.Value;
            int measure = (first ? range.First : range.Last) + Math.Sign(direction);
            if (measure < 0 || measure >= bars.Length) return false;
            if (first) ChooseCustom(measure, Math.Max(measure, range.Last));
            else ChooseCustom(Math.Min(range.First, measure), measure);
            return customMoved = true;
        }

        public bool ToggleRepeats() { Repeats = !Repeats; return true; }

        /// <summary>Everything chosen, for the drawer to put back when a change is given up (Restore, on the same chart or after SetChart).</summary>
        public PracticeRanges Copy() => (PracticeRanges)MemberwiseClone();
        /// <summary>
        /// Puts back what a Copy kept, its chart's measures and sections with it: when the chart was
        /// changed since, it is put back too.
        /// </summary>
        public void Restore(PracticeRanges kept)
        {
            Scope = kept.Scope; Repeats = kept.Repeats; Sections = kept.Sections; Section = kept.Section;
            bars = kept.bars; end = kept.end; custom = kept.custom;
            chosenSection = kept.chosenSection; chosenCustom = kept.chosenCustom; sectionStepped = kept.sectionStepped; customMoved = kept.customMoved;
        }
    }
}

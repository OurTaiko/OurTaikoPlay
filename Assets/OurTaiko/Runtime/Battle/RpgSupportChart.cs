using System;
using System.Collections.Generic;
using System.Linq;

namespace OurTaiko.Battle
{
    /// <summary>
    /// Simplifies a chart for a battle's support level.
    /// YataiDON tja.cpp support levels. Each authored route is simplified independently.
    /// </summary>
    public static class RpgSupportChart
    {
        static readonly int[] Gaps = { 1, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48 };
        /// <summary>
        /// Simplifies `chart` in place for `level` (2-4, 6-8 or 10-12, as RpgSupportPicker sets it; any
        /// other leaves the chart as it is): runs of up to 8 evenly spaced notes are thinned and, at
        /// some levels, made all don or all ka, then the notes' syllables are assigned again.
        /// </summary>
        public static void Apply(TaikoChart chart, int level)
        {
            var rule = level switch
            {
                2 => (3, 0, 0, 3, 0, 0),
                3 => (6, 3, 2, 0, 0, 0),
                4 => (6, 0, 0, 6, 0, 0),
                6 => (12, 6, 2, 6, 0, 0),
                7 => (12, 6, 4, 0, 0, 0),
                8 => (12, 0, 0, 0, 0, 0),
                10 => (12, 0, 0, 12, 0, 0),
                11 => (24, 12, 2, 12, 16, 0),
                12 => (24, 12, 4, 12, 16, 3),
                _ => default
            };
            if (rule.Item1 == 0) return;
            var removed = new HashSet<ChartNote>();
            foreach (var list in chart.NoteLists)
            {
                var positions = new Dictionary<ChartNote, double>();
                double? bar = null;
                foreach (var entry in list)
                {
                    if (entry.IsBar) bar = entry.Time;
                    if (!entry.IsTail) positions[entry.Note] = entry.Time - (bar ?? entry.Time);
                }
                var notes = list.Where(entry => !entry.IsBar && !entry.IsTail).Select(entry => entry.Note).ToArray();
                var group = new List<ChartNote>();
                int gap = 0;
                for (int i = 0; i + 1 < notes.Length; i++)
                {
                    var note = notes[i];
                    double whole = 240 / note.Bpm;
                    int nextGap = note.IsLong ? 0 : Gaps.FirstOrDefault(value => Near(whole / value - (notes[i + 1].Time - note.Time), whole));
                    if (gap != nextGap || group.Count >= 8)
                    {
                        Simplify(group, gap);
                        group.Clear();
                        gap = nextGap;
                    }
                    if (!note.IsLong) group.Add(note);
                }
                Simplify(group, gap);

                void Simplify(List<ChartNote> run, int spacing)
                {
                    if (run.Count == 0) return;
                    Thin(rule.Item1, 0);
                    Thin(rule.Item2, rule.Item3);
                    if (rule.Item4 == 0 || spacing < rule.Item4 || rule.Item5 != 0 && spacing > rule.Item5 || run.Count < rule.Item6) return;
                    int don = run.Count(n => n.Kind is NoteKind.Don or NoteKind.BigDon);
                    int ka = run.Count(n => n.IsKa);
                    foreach (var note in run)
                    {
                        if (note.Kind is NoteKind.Don or NoteKind.Ka) note.Kind = don >= ka ? NoteKind.Don : NoteKind.Ka;
                        else if (note.IsBigNote) note.Kind = don >= ka ? NoteKind.BigDon : NoteKind.BigKa;
                    }

                    void Thin(int from, int minimum)
                    {
                        if (from == 0 || spacing < from || run.Count < minimum) return;
                        double whole = 240 / run[0].Bpm;
                        double position = positions[run[0]] % whole;
                        int slot = -1;
                        if (spacing >= 4)
                            for (int candidate = 0; candidate <= spacing; candidate++)
                                if (Near(candidate * whole / spacing - position, whole)) { slot = candidate % spacing; break; }
                        for (int index = 0; index < run.Count; index++)
                        {
                            int p = slot + index;
                            bool drop = (spacing & (spacing - 1)) == 0
                                ? p % 2 == 1 && index >= Math.Min(run.Count / 2, 2)
                                : spacing is 6 or 12
                                    ? run.Count >= 3 ? index > 0 && p % 3 == 1 : (run.Count == 1 || index > 0) && p % 3 != 0
                                    : p % 3 != 0;
                            if (slot < 0 || drop) removed.Add(run[index]);
                        }
                    }
                }
            }
            chart.Notes.RemoveAll(removed.Contains);
            foreach (var list in chart.NoteLists) list.RemoveAll(entry => removed.Contains(entry.Note));
            NoteMoji.Assign(chart);
        }

        /// <summary>Whether `offset` is within a 64th of the bar `whole`.</summary>
        static bool Near(double offset, double whole) => offset >= -whole / 64 && offset < whole / 64;
    }
}

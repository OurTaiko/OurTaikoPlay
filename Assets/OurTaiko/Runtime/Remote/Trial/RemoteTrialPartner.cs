#if UNITY_EDITOR || DEBUG
using System;
using System.Collections.Generic;

namespace OurTaiko.Remote
{
    /// <summary>
    /// The partner of a trial: a play of the chart made up from a seed, with every kind of thing a drum does.
    /// Mostly 良 and 可, now and then a pressed 不可, a note left alone or an empty strike; rolls struck to
    /// their very tail, balloons popped and every third one not.
    /// </summary>
    public static class RemoteTrialPartner
    {
        public static List<(double Ms, int Type)> Play(TaikoChart chart, int seed)
        {
            var random = new Random(seed);
            var strikes = new List<(double Ms, int Type)>();
            double Spread(double width) => (random.NextDouble() * 2 - 1) * width;
            void Strike(double seconds, bool ka) => strikes.Add((Math.Round(seconds * 1000), Online.PlayRecord.TypeOf(ka, strikes.Count % 2 == 0)));
            int balloons = 0;
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var note = chart.Notes[i];
                if (note.IsDrumroll)
                {
                    for (double t = note.Time + 0.03; t < note.EndTime - 0.02; t += 0.06 + random.NextDouble() * 0.015) Strike(t, false);
                    Strike(note.EndTime - 0.004, false);
                    continue;
                }
                if (note.IsBalloon)
                {
                    int hits = ++balloons % 3 == 0 ? Math.Max(1, note.BalloonHits / 2) : note.BalloonHits;
                    double each = (note.EndTime - note.Time) * 0.85 / Math.Max(1, hits);
                    for (int k = 0; k < hits; k++) Strike(note.Time + 0.02 + each * k, false);
                    continue;
                }
                if (note.IsMine) continue;
                double luck = random.NextDouble();
                double off = luck < 0.72 ? Spread(0.018) : luck < 0.9 ? 0.05 * (random.Next(2) * 2 - 1) + Spread(0.01) : luck < 0.95 ? 0.09 : double.NaN;
                if (double.IsNaN(off)) continue; // left alone
                Strike(note.Time + off, note.IsKa);
                if (note.IsKadon) Strike(note.Time + off + 0.004, true);
                // Where there is room, a strike at nothing.
                if (i + 1 < chart.Notes.Count && chart.Notes[i + 1].Time - note.Time > 0.45 && random.Next(3) == 0) Strike(note.Time + 0.22, random.Next(2) == 0);
            }
            strikes.Sort((a, b) => a.Ms.CompareTo(b.Ms));
            return strikes;
        }

        /// <summary>The play as the partner's own game counted it.</summary>
        public static RemoteStats Count(TaikoChart chart, IReadOnlyList<(double Ms, int Type)> strikes, double finalMs)
        {
            var record = new Online.PlayRecord();
            record.Inputs.AddRange(strikes);
            return RemoteOutcome.StatsOf(PlayResult.From(new ReplayFeed(record).SessionAt(chart, finalMs / 1000), "", false));
        }
    }
}
#endif

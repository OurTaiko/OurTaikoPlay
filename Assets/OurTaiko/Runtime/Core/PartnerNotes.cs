using System;
using System.Collections.Generic;

namespace OurTaiko
{
    /// <summary>
    /// OpenTaiko's A and B (ChartNote.Partner, 手つなぎ): in two-player play, a seat's partner note is drawn
    /// holding hands with the other seat's partner notes at the same time (YataiDON Player::linked). They
    /// play and score as the big notes they are; only the look changes, so a lone seat draws plain big notes.
    /// </summary>
    public static class PartnerNotes
    {
        /// <summary>
        /// How far apart in time two seats' partner notes may be and still hold hands.
        /// Both seats play one file, so the same beat has the same time to the parser's 0.001 ms; YataiDON
        /// compares rounded milliseconds. Don and ka meet alike, on any route (each is checked when drawn).
        /// </summary>
        public const double MatchWindow = 0.001;

        /// <summary>
        /// Gives each partner note of either session the other session's partner notes at the same time
        /// (PlaySession.SetHandPartners).
        /// </summary>
        public static void Link(PlaySession first, PlaySession second)
        {
            if (first == null || second == null) throw new ArgumentNullException(first == null ? nameof(first) : nameof(second));
            Pair(first, second);
            Pair(second, first);
        }

        static void Pair(PlaySession own, PlaySession other)
        {
            var times = new List<(double Time, int Index)>();
            var theirs = other.Chart.Notes;
            for (int j = 0; j < theirs.Count; j++)
                if (theirs[j].Partner) times.Add((theirs[j].Time, j));
            if (times.Count == 0) return;
            times.Sort((a, b) => a.Time.CompareTo(b.Time));
            var notes = own.Chart.Notes;
            var matches = new List<int>();
            for (int i = 0; i < notes.Count; i++)
            {
                if (!notes[i].Partner) continue;
                double time = notes[i].Time;
                int lo = 0, hi = times.Count;
                while (lo < hi)
                {
                    int mid = (lo + hi) / 2;
                    if (times[mid].Time <= time - MatchWindow) lo = mid + 1; else hi = mid;
                }
                matches.Clear();
                for (int k = lo; k < times.Count && times[k].Time < time + MatchWindow; k++) matches.Add(times[k].Index);
                if (matches.Count > 0) own.SetHandPartners(i, other, matches.ToArray());
            }
        }
    }
}

using System.Globalization;
using System.Text;

namespace OurTaiko
{
    /// <summary>
    /// What both machines of a remote two-player play must agree on for a seat's chart before it starts:
    /// the chart as it will be judged, its options applied (speed, あべこべ, ドロン, the notes ランダム
    /// flipped). ChartHash's canonical text covers the notes, their movement, the bars and the branches;
    /// the windows, the soul gauge and the long notes' share of the score also come from the course, the
    /// level and ScoreDuration, which it leaves out. Compared between two games of the same rules only,
    /// never stored.
    /// </summary>
    public static class ChartDigest
    {
        public const string Prefix = "d1:";

        public static string Of(TaikoChart chart)
        {
            var text = new StringBuilder(ChartCanonical.Write(chart));
            text.Append("course ").Append(chart.Course).Append(' ').Append(chart.Level.ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (var note in chart.Notes)
                if (note.IsLong) text.Append("d ").Append(note.ScoreDuration).Append('\n');
            return Prefix + ChartHash.OfCanonical(text.ToString()).Substring(ChartHash.Prefix.Length);
        }
    }
}

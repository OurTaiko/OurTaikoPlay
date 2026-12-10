using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OurTaiko.Online;

namespace OurTaiko
{
    /// <summary>
    /// How a search orders the songs it finds. In the dialog's order. Each but Default puts the songs
    /// still lacking something first.
    /// </summary>
    public enum SongSearchOrder { Default, UnCleared, UnFullCombo, UnPerfect }

    /// <summary>
    /// A song search: a keyword, a difficulty, a level and an order. Immutable snapshot: edits in the
    /// dialog cannot change an in-flight request.
    /// </summary>
    public sealed class SongSearchQuery
    {
        public readonly string Keyword;
        public readonly Difficulty? Difficulty;
        public readonly int Level;
        public readonly SongSearchOrder Order;
        /// <summary>
        /// The side that confirmed the search (0 1P, 1 2P): its account's plays decide the 未クリア /
        /// 未フルコンボ / 未ドンダフル order.
        /// </summary>
        public readonly int Seat;
        readonly Regex keywordPattern;
        /// <summary>The crown the order looks for: a song with a matching course below it goes first. None: no order.</summary>
        public Crown Wanted => Order == SongSearchOrder.UnCleared ? Crown.Clear : Order == SongSearchOrder.UnFullCombo ? Crown.FullCombo
            : Order == SongSearchOrder.UnPerfect ? Crown.DonderfulCombo : Crown.None;
        public SongSearchQuery(string keyword = "", Difficulty? difficulty = null, int level = 0, SongSearchOrder order = SongSearchOrder.Default, int seat = 0)
        {
            Keyword = (keyword ?? "").Trim(); Difficulty = difficulty; Level = level; Order = order; Seat = seat == 1 ? 1 : 0;
            if (Encoding.UTF8.GetByteCount(Keyword) > 200) throw new ArgumentException("Keyword must be at most 200 UTF-8 bytes.");
            if (difficulty.HasValue && ((int)difficulty < 0 || (int)difficulty > 4) || level < 0 || level > 10 || !Enum.IsDefined(typeof(SongSearchOrder), order))
                throw new ArgumentOutOfRangeException(nameof(difficulty));
            keywordPattern = CreatePattern();
        }
        /// <summary>Whether a course has the difficulty and the level asked for (none, or level 0: any).</summary>
        public bool Matches(TjaBlock course) => (!Difficulty.HasValue || course.Difficulty == Difficulty) && (Level == 0 || course.Level == Level);
        public bool Matches(SongInfo info) => info.Courses().Any(Matches);

        /// <summary>
        /// Whether a text holds the keyword. Match the API's ILIKE substring semantics, including % and _
        /// wildcards and backslash escapes.
        /// </summary>
        public bool MatchesText(string text) => keywordPattern.IsMatch(text ?? "");
        Regex CreatePattern()
        {
            var pattern = new StringBuilder(@"\A");
            string like = "%" + Keyword + "%";
            for (int i = 0; i < like.Length; i++)
            {
                char c = like[i];
                if (c == '\\' && i + 1 < like.Length) pattern.Append(Regex.Escape(like[++i].ToString()));
                else pattern.Append(c == '%' ? ".*" : c == '_' ? "." : Regex.Escape(c.ToString()));
            }
            return new Regex(pattern.Append(@"\z").ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromMilliseconds(100));
        }
        /// <summary>
        /// Whether the search finds a song of the local library, by its TJA: the courses are the same in
        /// every language.
        /// </summary>
        public bool MatchesLocal(SongDefinition song)
        {
            if (!Matches(song.ReadInfo())) return false;
            if (Keyword.Length == 0) return true;
            return TjaLines.Read(song.chart.text).Any(line => line.Kind == TjaLineKind.Header
                && (line.Key.StartsWith("TITLE") || line.Key.StartsWith("SUBTITLE") || line.Key == "MAKER") && MatchesText(line.Value));
        }

        /// <summary>
        /// Whether the search finds
        /// a server's song, by what the server described it with (its TJA is not at hand before it is
        /// prepared). The same songs the site's own search (OurTaikoNet gameSearch) finds: titles and
        /// subtitles in every language, the makers, the official id, and a whole number as the song's
        /// number or Nijiiro number.
        /// </summary>
        public bool MatchesOnline(OnlineChart chart)
        {
            if (chart == null || !Matches(chart.ToSongInfo(null))) return false;
            if (Keyword.Length == 0) return true;
            if (long.TryParse(Keyword, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number) && number > 0
                && (chart.NumberId == number || chart.NijiiroId == number)) return true;
            return MatchesText(chart.Title) || MatchesText(chart.Subtitle) || MatchesText(chart.Maker) || MatchesText(chart.OfficialId)
                || chart.Titles.Values.Any(MatchesText) || chart.Subtitles.Values.Any(MatchesText) || chart.Blocks.Any(b => MatchesText(b.Maker));
        }
    }
}

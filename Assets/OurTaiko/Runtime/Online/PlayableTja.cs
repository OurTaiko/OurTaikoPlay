using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OurTaiko.Online
{
    /// <summary>
    /// fanmade.cpp playable_tja/to_utf8: the downloaded original stays byte-for-byte intact for the hash
    /// check; the playable copy is UTF-8 and takes its titles and offset from the API. Every block the
    /// API lists must be in the file (matched by COURSE and the #START player: plain single, P1, P2);
    /// the copy keeps exactly those blocks with their #START player, so TjaParser and SongInfo pick
    /// the seat's block by the same ChartSide rule OnlineChart.Block gives the score's block id by.
    /// </summary>
    public static class PlayableTja
    {
        /// <summary>The file's text; TJA_ENCODING_INVALID when its bytes are not UTF-8.</summary>
        public static string ToUtf8(byte[] bytes)
        {
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException error) { throw new OnlineException("TJA_ENCODING_INVALID", error); }
        }

        /// <summary>
        /// The playable copy of a downloaded TJA: the API's titles, WAVE (the cached audio's name)
        /// and OFFSET, then each block the API lists with its COURSE, LEVEL and the file's other
        /// headers (KeptHeader). TJA_BLOCK_MISMATCH when a listed block is not in the file, is there
        /// twice, or the file ends inside a block.
        /// </summary>
        public static string Build(string utf8, OnlineChart chart)
        {
            var output = new StringBuilder(chart.TitleHeaders() + "WAVE:" + chart.CachedAudioName + "\n");
            output.Append("OFFSET:").Append(chart.Offset.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            var globals = new List<string>();
            var headers = new List<string>();
            var body = new StringBuilder();
            bool inBlock = false, seenCourse = false;
            int block = -1;
            string course = "Oni";
            var wanted = new SortedDictionary<int, OnlineDifficulty>();
            var found = new HashSet<int>();
            foreach (var tja in TjaLines.Read(utf8))
            {
                string line = tja.Text;
                if (tja.Kind == TjaLineKind.Start)
                {
                    inBlock = true; block++; body.Clear();
                    string side = ChartSide.OfStart(tja.Value);
                    var d = chart.Blocks.Find(x => x.Course == course && x.Side == side);
                    if (d != null)
                    {
                        if (wanted.ContainsValue(d)) throw new OnlineException("TJA_BLOCK_MISMATCH");
                        wanted[block] = d;
                    }
                    continue;
                }
                if (tja.Kind == TjaLineKind.End)
                {
                    if (inBlock && wanted.TryGetValue(block, out var d))
                    {
                        found.Add(block);
                        output.Append("COURSE:").Append(d.Course).Append("\nLEVEL:").Append(d.Level).Append('\n');
                        foreach (string h in globals) if (KeptHeader(h)) output.Append(h).Append('\n');
                        foreach (string h in headers) if (KeptHeader(h)) output.Append(h).Append('\n');
                        output.Append(d.Side == "p1" ? "#START P1\n" : d.Side == "p2" ? "#START P2\n" : "#START\n").Append(body).Append("#END\n");
                    }
                    inBlock = false;
                    continue;
                }
                if (inBlock) { body.Append(line).Append('\n'); continue; }
                if (tja.Key == "COURSE")
                {
                    var difficulty = SongInfo.DifficultyOf(tja.Value);
                    course = difficulty.HasValue ? SongInfo.CourseNames[(int)difficulty.Value] : tja.Value;
                    seenCourse = true; headers.Clear(); continue;
                }
                (seenCourse ? headers : globals).Add(line);
            }
            if (found.Count != chart.Blocks.Count || inBlock) throw new OnlineException("TJA_BLOCK_MISMATCH");
            return output.ToString();
        }

        static string Key(string line)
        {
            int colon = line.IndexOf(':');
            return (colon >= 0 ? line.Substring(0, colon) : line).Trim().ToUpperInvariant();
        }

        /// <summary>
        /// Whether a header line of the original goes into the playable copy. API metadata replaces
        /// these headers; retain no original OFFSET, even inside course headers.
        /// </summary>
        static bool KeptHeader(string line)
        {
            string key = Key(line);
            return !key.StartsWith("TITLE", StringComparison.Ordinal) && !key.StartsWith("SUBTITLE", StringComparison.Ordinal)
                && key != "OFFSET" && key != "MAKER" && key != "WAVE" && key != "BGMOVIE" && key != "PREIMAGE" && key != "COURSE" && key != "LEVEL" && key != "STYLE";
        }
    }
}

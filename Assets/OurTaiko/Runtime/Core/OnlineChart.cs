using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// Thrown with OurTaikoPlayer's error codes (API_*, NETWORK_*, HTTP_&lt;status>, DOWNLOAD_*), which
    /// the login and loading screens show as they are.
    /// </summary>
    public class OnlineException : Exception
    {
        public OnlineException(string code, Exception inner = null) : base(code, inner) { }
    }

    /// <summary>
    /// One chart block: a course (Easy..Edit) on one side, as the arcade keeps a single, a 1P and a
    /// 2P chart per course. The side is the block's #START: plain single, #START P1 p1, #START P2 p2.
    /// </summary>
    public sealed class OnlineDifficulty
    {
        public string Course = "", Side = "single", Maker = "";
        /// <summary>The block's id (chartSlotVersion 1).</summary>
        public long Id;
        public int Level;
        /// <summary>The block has #BRANCHSTART (Fanmade migration 031).</summary>
        public bool Branching;
        /// <summary>
        /// The server's content hash of the block as played ("v1:" + 64 hex, TJAParser): the block's
        /// identity for local records and queued scores. Empty while the server has not computed it.
        /// </summary>
        public string ChartHash = "";
        /// <summary>The key of the block's scores: Oni, Oni_1p, Oni_2p.</summary>
        public string Name => Course + (Side == "p1" ? "_1p" : Side == "p2" ? "_2p" : "");
    }

    /// <summary>
    /// A published chart as /api/v2/game/catalog and /api/v2/charts/{id} return it.
    /// Only fields both versions of the API share are read: charts kept from version 1 (the offline
    /// store keeps the JSON as received) and those in an online room's snapshot (which the room
    /// service still sends in version 1's shape: uploader, coverUrl, ...) read as version 2's do.
    /// </summary>
    public sealed class OnlineChart
    {
        public string Server = "", Id = "", Title = "", Subtitle = "", Maker = "";
        /// <summary>
        /// The site's other names for the song, which a search finds it by too: its number, its Nijiiro
        /// number (0: none) and its official id ("": none). Optional: an older cached chart has none.
        /// </summary>
        public long NumberId, NijiiroId;
        public string OfficialId = "";
        /// <summary>The audio file's hash (the download check); the chart itself is identified by its blocks.</summary>
        public string AudioHash = "", AudioName = "";
        public string Category = "", Genre = "";
        public readonly Dictionary<string, string> Titles = new Dictionary<string, string>(), Subtitles = new Dictionary<string, string>();
        public double Bpm = 120, DemoStart, Offset;
        /// <summary>The end of the part song select plays, and the audio's length, in seconds; 0 when the server does not say.</summary>
        public double DemoEnd, Duration;
        /// <summary>
        /// MOVIEOFFSET in seconds (0 without one), and the cached background movie once PrepareAsync
        /// has downloaded it (null when the chart has none, or it was not wanted or failed).
        /// </summary>
        public double MovieOffset;
        public string MoviePath;
        /// <summary>The cached lyric file once PrepareAsync has downloaded it (null as MoviePath is).</summary>
        public LyricSource Lyrics;
        /// <summary>The cached background picture (BGIMAGE, a WebP) once PrepareAsync has downloaded it (null as MoviePath is).</summary>
        public string BackgroundImagePath;
        /// <summary>
        /// What the server measured, once PrepareAsync has asked it: the whole audio's level (Unmeasured
        /// when it has not given one), and the milliseconds the chart is moved by to sit on its audio, in the
        /// sense of SongDefinition.audioOffsetMs (0 unless the server is sure). The game measures neither itself.
        /// </summary>
        public AudioLevel Level = AudioLevel.Unmeasured;
        public float MeasuredOffsetMs;
        /// <summary>The block the 1P seat reads for each of Easy..Edit; Block gives either seat's.</summary>
        public OnlineDifficulty[] Difficulties = new OnlineDifficulty[5];
        public readonly List<OnlineDifficulty> Blocks = new List<OnlineDifficulty>();

        public bool IsPlayable => Difficulties.Any(d => d != null);
        /// <summary>
        /// Every block with its content hash: the same text for the same playable chart, whatever
        /// the file or its headers (replaces the TJA file hash as the cache identity).
        /// </summary>
        public string BlocksKey => string.Join(",", Blocks.Select(b => b.Course + "/" + b.Side + "=" + b.ChartHash));

        /// <summary>
        /// The chart in a server's JSON; throws OnlineException (API_*) when a field it needs is missing
        /// or invalid. Blocks of courses not playable here (Tower/Dan) are left out.
        /// </summary>
        public static OnlineChart From(JToken v, string server)
        {
            var c = new OnlineChart
            {
                Server = server,
                Id = Json.Id(v, "id"), Title = Json.Str(v, "title"),
                Subtitle = Json.Str(v, "subtitle"), Maker = Json.Str(v, "maker"),
                AudioHash = Json.Str(v, "audioHash"), AudioName = Json.Str(v, "audioName"),
            };
            if (!Json.ChartId(c.Id) || !Json.HexId(c.AudioHash, 64))
                throw new OnlineException("API_ID_INVALID");
            foreach (var (key, target) in new[] { ("titleTranslations", c.Titles), ("subtitleTranslations", c.Subtitles) })
            {
                if (!(v[key] is JObject translations)) throw new OnlineException("API_TRANSLATIONS_INVALID");
                foreach (var pair in translations)
                    if (pair.Value.Type == JTokenType.String) target[pair.Key] = (string)pair.Value;
            }
            if (!Json.IsNumber(v["bpm"]) || !Json.IsNumber(v["demoStart"]) || !Json.IsNumber(v["offset"]))
                throw new OnlineException("API_METADATA_INVALID");
            c.Bpm = (double)v["bpm"]; c.DemoStart = (double)v["demoStart"]; c.Offset = (double)v["offset"];
            if (double.IsNaN(c.Offset) || double.IsInfinity(c.Offset)) throw new OnlineException("API_METADATA_INVALID");
            if (Json.IsNumber(v["demoEnd"])) c.DemoEnd = (double)v["demoEnd"];
            if (Json.IsNumber(v["duration"])) c.Duration = (double)v["duration"];
            if (Json.IsNumber(v["numberId"])) c.NumberId = (long)v["numberId"];
            if (Json.IsNumber(v["nijiiroId"])) c.NijiiroId = (long)v["nijiiroId"];
            if (v["officialId"]?.Type == JTokenType.String) c.OfficialId = (string)v["officialId"];
            // Optional: servers without background movies leave it out.
            if (Json.IsNumber(v["movieOffset"])) c.MovieOffset = (double)v["movieOffset"];
            if (double.IsNaN(c.MovieOffset) || double.IsInfinity(c.MovieOffset)) c.MovieOffset = 0;
            if (!(v["difficulties"] is JArray difficulties)) throw new OnlineException("API_DIFFICULTIES_INVALID");
            foreach (var d in difficulties)
            {
                string name = Json.Str(d, "course"), side = Json.Str(d, "side");
                long id = Json.Number(d, "id");
                if (Array.IndexOf(ChartSide.All, side) < 0 || id <= 0) throw new OnlineException("API_DIFFICULTY_INVALID");
                int slot = SongInfo.CourseNames.IndexOf(name);
                if (slot < 0) continue;  // Tower/Dan are not playable here.
                long level = Json.Number(d, "level");
                if (level > 100 || d["branching"]?.Type != JTokenType.Boolean) throw new OnlineException("API_DIFFICULTY_INVALID");
                string chartHash = Json.Str(d, "chartHash");
                if (chartHash.Length > 0 && !ChartHashPattern.IsMatch(chartHash)) throw new OnlineException("API_DIFFICULTY_INVALID");
                var difficulty = new OnlineDifficulty
                {
                    Id = id, Course = name, Side = side, Level = (int)level,
                    Maker = Json.Str(d, "maker"), Branching = (bool)d["branching"], ChartHash = chartHash,
                };
                if (c.Blocks.Any(x => x.Course == name && x.Side == side)) throw new OnlineException("API_DIFFICULTY_INVALID");
                c.Blocks.Add(difficulty);
            }
            for (int i = 0; i < c.Difficulties.Length; i++) c.Difficulties[i] = c.Block(i);
            return c;
        }

        /// <summary>Whether a text is a chart id: 32 hex digits on Fanmade, a positive whole number on OurTaiko Database.</summary>
        public static bool ValidId(string id) => Json.ChartId(id);
        static readonly System.Text.RegularExpressions.Regex ChartHashPattern = new System.Text.RegularExpressions.Regex("^v[0-9]+:[0-9a-f]{64}$");

        /// <summary>The block on one side of a course; null when the course has none there.</summary>
        public OnlineDifficulty BlockOn(int course, string side)
            => Blocks.Find(x => x.Course == SongInfo.CourseNames[course] && x.Side == side);

        /// <summary>
        /// The block a seat ("p1" or "p2") plays on a course (0..4 for Easy..Edit), alone or with
        /// two playing together (SeatBlocks); null when it has none.
        /// </summary>
        public OnlineDifficulty Block(int course, string seat = "p1", bool together = false)
        {
            foreach (string side in SeatBlocks.Reads(seat, together))
            {
                var block = Blocks.Find(x => x.Course == SongInfo.CourseNames[course] && x.Side == side);
                if (block != null) return block;
            }
            return null;
        }

        /// <summary>
        /// Song-select metadata straight from the API; the chart itself is only downloaded to play.
        /// Names use the chosen language's translation, else the chart's original title/subtitle.
        /// </summary>
        public SongInfo ToSongInfo(string language)
        {
            language = language == "zh-Hans" ? "zh" : language ?? "en";
            // The server hands over the whole title dictionaries; the game picks by language (SongInfo).
            var info = new SongInfo { Language = language, Genre = Genre, Bpm = Bpm, DemoStart = DemoStart, Maker = (Maker ?? "").Trim() };
            info.Titles["origin"] = Title;
            info.Subtitles["origin"] = Subtitle;
            foreach (var pair in Titles) if (!string.IsNullOrWhiteSpace(pair.Value)) info.Titles[pair.Key] = pair.Value;
            foreach (var pair in Subtitles) if (!string.IsNullOrWhiteSpace(pair.Value)) info.Subtitles[pair.Key] = pair.Value;
            for (int i = 0; i < Difficulties.Length; i++)
                if (Difficulties[i] != null)
                {
                    var block = new TjaBlock
                    {
                        Difficulty = (Difficulty)i, Course = Difficulties[i].Course, Level = Difficulties[i].Level,
                        IsBranching = Difficulties[i].Branching, Maker = (Difficulties[i].Maker ?? "").Trim(),
                    };
                    info.Blocks.Add(block);
                }
            return info;
        }

        /// <summary>
        /// The audio's file name in the cache (audio.mp3 or audio.ogg). The verified audio keeps its real
        /// container in the cache name; anything else is refused.
        /// </summary>
        public string CachedAudioName
        {
            get
            {
                string extension = System.IO.Path.GetExtension(AudioName).ToUpperInvariant();
                if (extension == ".MP3") return "audio.mp3";
                if (extension == ".OGG") return "audio.ogg";
                throw new OnlineException("API_AUDIO_FORMAT_UNSUPPORTED");
            }
        }

        /// <summary>MAKER and the TITLE/SUBTITLE translations the playable copy uses.</summary>
        public string TitleHeaders()
        {
            var output = new System.Text.StringBuilder("MAKER:" + LineText(Maker) + "\n");
            output.Append("TITLE:").Append(LineText(Title)).Append("\nSUBTITLE:").Append(LineText(Subtitle)).Append("\n");
            foreach (var (key, values) in new[] { ("TITLE", Titles), ("SUBTITLE", Subtitles) })
                foreach (var pair in values.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (pair.Key != "en" && pair.Key != "ja" && pair.Key != "zh" && pair.Key != "ko") continue;
                    output.Append(key).Append(pair.Key.ToUpperInvariant()).Append(':').Append(LineText(pair.Value)).Append('\n');
                }
            return output.ToString();
        }

        /// <summary>A text fit for one header line: line breaks and NULs become spaces, null is empty.</summary>
        internal static string LineText(string s) => (s ?? "").Replace('\n', ' ').Replace('\r', ' ').Replace('\0', ' ');
    }
}

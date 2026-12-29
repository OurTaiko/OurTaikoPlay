using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// One song of the song list: its TJA text and music, as an authored asset, a chart on disk or a
    /// server's (onlineChart), with what the play needs to find its other files.
    /// </summary>
    [CreateAssetMenu(menuName = "OurTaiko/Song")]
    public sealed class SongDefinition : ScriptableObject
    {
        public TextAsset chart;
        public AudioClip music;
        [System.NonSerialized] public string audioPath;
        /// <summary>
        /// The background movie (BGMOVIE) on disk: beside a local TJA, or the downloaded copy of an
        /// online one. null when the chart has none.
        /// </summary>
        [System.NonSerialized] public string moviePath;
        /// <summary>
        /// The lyric files LyricFile reads when the play starts: the LYRICS files beside a local TJA,
        /// or the downloaded copy of an online chart's. Empty when the chart has none.
        /// </summary>
        [System.NonSerialized] public LyricSource[] lyrics = System.Array.Empty<LyricSource>();
        /// <summary>
        /// The jacket picture (PREIMAGE) beside a local TJA; null when the chart names none or it is
        /// not there. An online chart's comes from its server (SongJackets).
        /// </summary>
        [System.NonSerialized] public string jacketPath;
        /// <summary>
        /// The background picture (BGIMAGE) on disk: beside a local TJA, or the downloaded copy of an
        /// online one (a WebP). Shown behind the play in place of the stage's headers and scene
        /// unless the movie plays (ChartBackdropView); null when the chart names none or it is not
        /// there. 段位 courses show none (DanPlayScene).
        /// </summary>
        [System.NonSerialized] public string backgroundImagePath;
        [System.NonSerialized] public string localChartSha256;
        /// <summary>
        /// The key the song's scores are kept under.
        /// Online charts and authored assets keep their existing identity. Disk charts
        /// use their raw file hash; name remains the entry identity for navigation/audio.
        /// </summary>
        public string ScoreKey => string.IsNullOrEmpty(localChartSha256) ? name : localChartSha256;
        IPreparedAudio preparedAudio;
        public bool HasPreparedAudio => preparedAudio != null && !preparedAudio.IsDisposed;
        public void SetPreparedAudio(IPreparedAudio audio) { preparedAudio?.Dispose(); preparedAudio = audio; }
        /// <summary>Hands the prepared audio over to the caller, who then owns it; null when none is ready.</summary>
        public IPreparedAudio TakePreparedAudio() { var audio = preparedAudio; preparedAudio = null; return audio?.IsDisposed == true ? null : audio; }
        void OnDisable() { preparedAudio?.Dispose(); preparedAudio = null; }
        public string course = "Oni";
        [Tooltip("Positive values delay judgments relative to the music, in milliseconds.")]
        public float audioOffsetMs;
        public float visualOffsetMs;
        /// <summary>
        /// How far this song's chart is moved to sit on its audio, in the sense of audioOffsetMs: what
        /// the server measured of its own song (OnlineChart.MeasuredOffsetMs), or the loading scene of a
        /// local one (AutoOffset). 0 when the setting is off or the measurement was not sure.
        /// </summary>
        [System.NonSerialized] public float measuredOffsetMs;
        [Tooltip("Song-select board colour: the Nijiiro genre frame (0 default ... 9).")]
        [Range(0, 9)] public int genre;
        [System.NonSerialized] public Online.OnlineChart onlineChart;
        /// <summary>
        /// The level a server gives for its song, which is then not measured here (Unmeasured when it
        /// gives none); null for a local song, which its decode measures.
        /// </summary>
        public AudioLevel? ServedLevel => onlineChart?.Level;
        TextAsset rankChart;
        readonly System.Collections.Generic.Dictionary<string, int> rankThresholds = new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>The kiwami line of a difficulty's chart, parsed once per chart text; null while there is no chart.</summary>
        public int? RankThreshold(Difficulty difficulty)
        {
            if (chart == null) return null;
            if (rankChart != chart) { rankThresholds.Clear(); rankChart = chart; }
            string requested = SongInfo.CourseName(difficulty);
            if (!rankThresholds.TryGetValue(requested, out int threshold))
            {
                threshold = ScoreRankUtil.KiwamiThreshold(Parse(requested));
                rankThresholds[requested] = threshold;
            }
            return threshold;
        }
        /// <summary>
        /// The block a seat plays on a course (ChartSide): its COURSE as written and its side, from
        /// the server's block list online and from the file's own blocks offline. A course the
        /// song list does not know is asked for as written, on the single side.
        /// </summary>
        (string course, string side) ResolveBlock(string requested, string seat, bool together)
        {
            var difficulty = SongInfo.DifficultyOf(requested);
            if (!difficulty.HasValue) return (requested, "single");
            if (onlineChart != null)
            {
                var online = onlineChart.Block((int)difficulty.Value, seat, together);
                return online != null ? (online.Course, online.Side) : (requested, SeatBlocks.Reads(seat, together)[0]);
            }
            var block = SongInfo.Read(chart.text).PlayedBlock(difficulty.Value, seat, together);
            return block != null ? (block.Course, block.Side) : (requested, SeatBlocks.Reads(seat, together)[0]);
        }
        public TaikoChart Parse() => Parse(course);
        /// <summary>The parsed chart of the block a seat plays on a course; an empty course is the song's own.</summary>
        /// <param name="seat">The player's position (SeatBlocks.Seats).</param>
        /// <param name="together">
        /// Whether two play: alone reads single first, together reads the seat's own side first.
        /// </param>
        public TaikoChart Parse(string requestedCourse, string seat = "p1", bool together = false)
        {
            var (blockCourse, side) = ResolveBlock(string.IsNullOrEmpty(requestedCourse) ? course : requestedCourse, seat, together);
            return TjaParser.Parse(chart.text, blockCourse, side);
        }
        /// <summary>
        /// The side a seat plays on a course (SeatBlocks), decided once before the play: the play
        /// parses that block and the result uploads to it. A chart that cannot be read gets the
        /// seat's first choice; the play scene reports the error.
        /// </summary>
        public string PlayedSide(string requestedCourse, string seat, bool together)
        {
            if (onlineChart == null && chart == null) return SeatBlocks.Reads(seat, together)[0];
            try { return ResolveBlock(string.IsNullOrEmpty(requestedCourse) ? course : requestedCourse, seat, together).side; }
            catch (System.FormatException) { return SeatBlocks.Reads(seat, together)[0]; }
        }
        /// <summary>
        /// A block named outright (course and side): the side decided before the play, or the one
        /// a 段位 course pins. No seat choice is made here; an empty course is the song's own.
        /// </summary>
        public TaikoChart ParseBlock(string blockCourse, string side)
            => TjaParser.Parse(chart.text, string.IsNullOrEmpty(blockCourse) ? course : blockCourse, side);
        public SongInfo ReadInfo() => SongInfo.Read(chart.text);
        /// <summary>
        /// MOVIEOFFSET: how many seconds after the music starts the movie does (negative: before).
        /// Online charts lose their headers when they are made playable; the server keeps it.
        /// </summary>
        public double MovieOffset() => onlineChart != null ? onlineChart.MovieOffset : chart != null ? ReadInfo().MovieOffset : 0;
        /// <summary>
        /// What the screens show of the song.
        /// Display metadata is separate from the parsed chart and score identity. Online songs take it
        /// from the server's metadata: their chart is only set once SongLoadingScene downloads it.
        /// </summary>
        /// <param name="language">
        /// Picks the titles ("origin" the original ones); the screens call the overload
        /// without one, which reads the player's (SongDisplay.ReadDisplayInfo).
        /// </param>
        public SongInfo ReadDisplayInfo(string language)
            => onlineChart != null ? onlineChart.ToSongInfo(language) : SongInfo.Read(chart.text, language);
    }
}

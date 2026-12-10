namespace OurTaiko
{
    /// <summary>
    /// One go at a 段位 course: the course, and its charts as SongLoadingScene parsed them (with the
    /// play options applied) for Play.Dan to take. A chart left null is parsed by the play scene.
    /// </summary>
    public sealed class DanRun
    {
        public DanCourseEntry Entry { get; }
        public TaikoChart[] Charts { get; }
        /// <summary>Each song's decoded audio, one per entry (a song played twice is decoded twice).</summary>
        public NativeAudioSample[] Audio { get; }
        public int Count => Entry.Songs.Count;

        public DanRun(DanCourseEntry entry)
        {
            Entry = entry;
            Charts = new TaikoChart[entry.Songs.Count];
            Audio = new NativeAudioSample[entry.Songs.Count];
        }

        /// <summary>
        /// Hands a song's decoded audio over to the caller, once; null when none was decoded or it
        /// has been disposed.
        /// </summary>
        public NativeAudioSample TakeAudio(int index)
        {
            var audio = Audio[index];
            Audio[index] = null;
            return audio?.IsDisposed == true ? null : audio;
        }

        /// <summary>Frees what was decoded for songs never reached (back or a fail-out mid-course).</summary>
        public void Release()
        {
            for (int i = 0; i < Audio.Length; i++) { Audio[i]?.Dispose(); Audio[i] = null; }
        }

        public SongDefinition Song(int index) => Entry.Songs[index].Song;
        public string Course(int index) => Entry.Songs[index].Course;
        public DanResolvedSong Resolved(int index) => Entry.Songs[index];
    }
}

namespace OurTaiko
{
    /// <summary>
    /// What a finished (or failed-out) course hands to the dan result: the exams as they ended, the
    /// verdict, and each song played as a normal result (for the per-song scores).
    /// </summary>
    public sealed class DanPlayResult
    {
        public DanRun Run;
        public DanProgress Progress;
        public int Verdict;
        public PlayResult[] Songs;
        /// <summary>Each played song's drum inputs, for its online score.</summary>
        public Online.PlayRecord[] Records;
        public int Score, MaxCombo;
        public double GaugePoints;
        public bool AutoPlay;
        /// <summary>Played with the player's own judge windows (PlaySettings.customJudgeWindow): not recorded.</summary>
        public bool CustomJudge;
        public bool IsRecordable => !AutoPlay && !CustomJudge;
        /// <summary>
        /// Set once Result.Dan has recorded it, so showing it again saves nothing twice; the best
        /// before this attempt is kept for the celebration and the best-score pill.
        /// </summary>
        public bool Saved;
        public DanRecordStore.Best? PreviousBest;
        /// <summary>
        /// The server course's attempt upload (OnlineClient queue key), so showing the result again
        /// does not upload it twice.
        /// </summary>
        public string Upload;
    }
}

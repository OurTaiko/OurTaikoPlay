using System;

namespace OurTaiko.Online
{
    /// <summary>
    /// The level (AudioLevel) of each prepared server song's full audio, by the audio's content hash:
    /// the server's own (OnlineResources.Level), kept for the plays and previews without the server. The
    /// rows a game before 2026-12-25 left are what it measured itself, by the same measurement. One row
    /// (AudioLevelRecord) per audio in the scores database; a row of another version of the
    /// measurement (AudioLevel.MeterVersion) is treated as missing.
    /// </summary>
    public sealed class AudioLevelStore
    {
        readonly GameDatabase database;
        readonly object sync = new object();

        public AudioLevelStore(string path) : this(new GameDatabase(path)) { }
        public AudioLevelStore(GameDatabase database) => this.database = database;

        public void Save(string hash, AudioLevel level)
        {
            if (!Json.HexId(hash ?? "", 64)) return;
            var entry = new AudioLevelRecord
            {
                Hash = hash, Meter = AudioLevel.MeterVersion, Peak = level.Peak,
                Loudness = double.IsNaN(level.Loudness) ? (double?)null : level.Loudness, Measured = DateTime.UtcNow.Ticks,
            };
            lock (sync) { using var db = database.Open(); db.InsertOrReplace(entry); }
        }

        public bool TryGet(string hash, out AudioLevel level)
        {
            level = AudioLevel.Unmeasured;
            if (!Json.HexId(hash ?? "", 64)) return false;
            AudioLevelRecord entry;
            lock (sync) { using var db = database.Open(); entry = db.Find<AudioLevelRecord>(hash); }
            if (entry == null || entry.Meter != AudioLevel.MeterVersion) return false;
            level = new AudioLevel(entry.Peak, entry.Loudness ?? double.NaN);
            return true;
        }
    }
}

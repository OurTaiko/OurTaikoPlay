using System;
using System.Threading;
using System.Threading.Tasks;

namespace OurTaiko.Online
{
    /// <summary>
    /// A song's audio to listen to without playing its chart: the file where it is on the disk, else its download
    /// (Coming), which is whoever's asked for it. With what its server measured of it (OnlineChart).
    /// </summary>
    public sealed class SongAudio : IDisposable
    {
        public string Path;
        public RangedDownload Coming;
        public AudioLevel Level = AudioLevel.Unmeasured;
        public float MeasuredOffsetMs;

        /// <summary>Opens it on the engine's output, off the main thread.</summary>
        public BackgroundAudioDecode Open(AudioEngine engine)
        {
            if (Coming != null) return new BackgroundAudioDecode(Coming, engine, Level);
            string path = Path;
            return new BackgroundAudioDecode(() => System.IO.File.ReadAllBytes(path), engine, false, level: Level);
        }

        public void Dispose() => Coming?.Dispose();
    }

    public sealed partial class OnlineClient
    {
        /// <summary>
        /// The audio of a chart, to be heard from a place in seconds: song select's preview and the plays watched in
        /// world mode. A song in the object cache is played from there; another is downloaded as it is listened
        /// to, and cached if all of it came. The resource manifest is asked for each time; without the server
        /// only a cached chart's audio is there (SERVER_NOT_CONNECTED, CACHE_FILE_MISSING).
        /// Never construct a URL from the catalog's bucket key or forward API credentials.
        /// </summary>
        public async Task<SongAudio> OpenAudioAsync(OnlineChart selected, double from, CancellationToken cancel = default)
        {
            var endpoint = ConnectedEndpoint(selected.Server);
            if (endpoint == null)
            {
                var cached = Offline.Get(selected.Server, selected.Id) ?? throw new OnlineException("SERVER_NOT_CONNECTED");
                string kept = await CachedObjectAsync(cached.AudioHash, cached.AudioSize, cancel, new FileProgress(), () => { });
                return new SongAudio { Path = kept, Level = await CacheWork(() => StoredLevel(cached.AudioHash), cancel), MeasuredOffsetMs = cached.MeasuredOffsetMs };
            }
            OnlineResources manifest;
            await endpoint.Transport.WaitAsync(cancel);
            try { manifest = await endpoint.ResourcesAsync(selected.Id, cancel); }
            finally { endpoint.Transport.Release(); }
            var resource = manifest.Audio;
            string file = ObjectPath(resource.Hash);
            var audio = new SongAudio
            {
                Level = manifest.Level ?? await CacheWork(() => StoredLevel(resource.Hash), cancel),
                MeasuredOffsetMs = manifest.MeasuredOffsetMs,
            };
            if (await CacheWork(() => Matches(file, resource), cancel)) { audio.Path = file; return audio; }
            var address = (await endpoint.FilesAsync(cancel)).Locate(resource.Path);
            cancel.ThrowIfCancellationRequested();
            audio.Coming = new RangedDownload(address, resource, selected.Duration > 0 ? from / selected.Duration : 0, bytes => StoreObject(file, bytes, resource));
            return audio;
        }
    }
}

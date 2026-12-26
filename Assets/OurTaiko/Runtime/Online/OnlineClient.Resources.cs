using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    public sealed partial class OnlineClient
    {
        /// <summary>
        /// Refreshes the chart's details (the author may have replaced its files), then makes sure
        /// the TJA and audio from the resource URLs are cached with matching size and
        /// SHA-256.
        /// A chart whose server is not connected plays from the offline cache when it was prepared
        /// before (PrepareOfflineAsync); otherwise SERVER_NOT_CONNECTED.
        /// </summary>
        /// <param name="progress">Runs on worker threads.</param>
        /// <param name="movie">
        /// The background movie is cached too (Chart.MoviePath); the chart still plays when that fails.
        /// </param>
        /// <param name="lyrics">
        /// The lyric file is cached too (Chart.Lyrics); the chart still plays when that fails.
        /// </param>
        /// <param name="backgroundImage">
        /// The background picture is cached too (Chart.BackgroundImagePath); the chart still plays when that fails.
        /// </param>
        /// <param name="audio">False: the chart is only looked at, and its music stays where it is.</param>
        /// <returns>
        /// The playable TJA (built from the API metadata, kept in memory only) and the audio
        /// object's path (null when it was not asked for).
        /// </returns>
        public async Task<(string Tja, string AudioPath, OnlineChart Chart)> PrepareAsync(OnlineChart selected, CancellationToken cancel = default,
            Action<DownloadProgress> progress = null, bool movie = false, bool lyrics = false, bool backgroundImage = false, bool audio = true)
        {
            var e = ConnectedEndpoint(selected.Server);
            if (e == null)
            {
                var cached = Offline.Get(selected.Server, selected.Id);
                if (cached == null) throw new OnlineException("SERVER_NOT_CONNECTED");
                return await PrepareOfflineAsync(selected, cached, cancel, progress, movie, lyrics, backgroundImage, audio);
            }
            var state = new DownloadProgress();
            void Publish() { cancel.ThrowIfCancellationRequested(); progress?.Invoke(state.Clone()); }
            Publish();
            await e.Transport.WaitAsync(cancel);
            try
            {
                // One shared restart budget: mismatch, 403/404 and transient failure.
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    cancel.ThrowIfCancellationRequested();
                    string described = await e.AuthorizedAsync("/api/v2/charts/" + selected.Id + "?by=id", cancel: cancel);
                    var c = OnlineChart.From(Json.Parse(described), e.Id);
                    if (c.Id != selected.Id) throw new OnlineException("RESOURCE_CHART_MISMATCH");
                    c.Category = selected.Category; c.Genre = selected.Genre;
                    var manifest = await e.ResourcesAsync(c.Id, cancel);
                    // The server's current chart is prepared (the catalog entry follows it); the
                    // manifest must name that chart's audio, and the TJA is checked on download.
                    if (c.AudioHash != manifest.Audio.Hash)
                    { if (attempt == 0) continue; throw new OnlineException("CHART_UPDATING"); }
                    if (!c.IsPlayable) throw new OnlineException("CHART_NO_PLAYABLE_COURSE");
                    c.AudioName = manifest.Audio.ContentType == "audio/ogg" ? "audio.ogg" : "audio.mp3";
                    c.MeasuredOffsetMs = manifest.MeasuredOffsetMs;
                    try
                    {
                        state.Step = DownloadProgress.Stage.Files; Publish();
                        string original = await EnsureObjectAsync(e, manifest.Tja, cancel, state.Chart, Publish);
                        string audioPath = audio ? await EnsureObjectAsync(e, manifest.Audio, cancel, state.Audio, Publish) : null;
                        if (movie && manifest.Movie != null)
                        {
                            state.Movie = new FileProgress();
                            try { c.MoviePath = await EnsureObjectAsync(e, manifest.Movie, cancel, state.Movie, Publish); }
                            catch (Exception error) when (!cancel.IsCancellationRequested)
                            { Log.Warn("Online", "Background movie download failed: " + error.Message); }
                        }
                        // A small text file: no line of its own on the download card.
                        if (lyrics && manifest.Lyrics != null)
                        {
                            try { c.Lyrics = new LyricSource(await EnsureObjectAsync(e, manifest.Lyrics, cancel), manifest.Lyrics.Format); }
                            catch (Exception error) when (!cancel.IsCancellationRequested)
                            { Log.Warn("Online", "Lyric file download failed: " + error.Message); }
                        }
                        // A picture of at most a few hundred KB: no line of its own either.
                        if (backgroundImage && manifest.BgImage != null)
                        {
                            try { c.BackgroundImagePath = await EnsureObjectAsync(e, manifest.BgImage, cancel); }
                            catch (Exception error) when (!cancel.IsCancellationRequested)
                            { Log.Warn("Online", "Background picture download failed: " + error.Message); }
                        }
                        state.Step = DownloadProgress.Stage.Preparing; Publish();
                        // Rebuilt on every preparation: it depends on the API metadata, not only on the files.
                        string text = await CacheWork(() =>
                        {
                            cancel.ThrowIfCancellationRequested();
                            string built = PlayableTja.Build(PlayableTja.ToUtf8(File.ReadAllBytes(original)), c);
                            c.Level = manifest.Level ?? StoredLevel(c.AudioHash);
                            // Both files are verified and the TJA reads: the chart plays offline from now on.
                            if (audio) Remember(e, c, described, manifest);
                            return built;
                        }, cancel);
                        lock (sync)
                        {
                            if (charts.TryGetValue(c.Server, out var list))
                            { int index = list.FindIndex(x => x.Id == c.Id); if (index >= 0) list[index] = c; }
                        }
                        Interlocked.Increment(ref revision);
                        state.Step = DownloadProgress.Stage.Ready; Publish(); SetStatus(e.Config.DisplayName + ": ready");
                        return (text, audioPath, c);
                    }
                    catch (HttpStatusException error) when (attempt == 0 && (error.Status == 403 || error.Status == 404 || error.Status >= 500)) { }
                    catch (OnlineException error) when (attempt == 0 && error.Message == "NETWORK_TIMEOUT") { }
                }
                throw new OnlineException("RESOURCE_UNAVAILABLE");
            }
            finally { e.Transport.Release(); }
        }

        /// <summary>
        /// Records a prepared chart in the offline store with the categories the catalog lists it
        /// under (none for a chart found by search only). A failure here never stops the play.
        /// </summary>
        void Remember(OnlineEndpoint e, OnlineChart c, string described, OnlineResources manifest)
        {
            try
            {
                var categories = new JArray();
                lock (sync)
                {
                    if (categoryLists.TryGetValue(e.Id, out var list))
                        foreach (var category in list.Where(x => x.ChartIds.Contains(c.Id)))
                        {
                            var listed = new JObject { ["id"] = category.Id, ["title"] = category.Title, ["genre"] = category.Genre };
                            if (category.Name.IsTranslated) listed["titleTranslations"] = category.Name.Translations;
                            categories.Add(listed);
                        }
                }
                Offline.Save(new CachedChart
                {
                    Server = e.Id, ServerUrl = e.Config.baseUrl, ServerName = e.Config.DisplayName, ServerGenre = e.GenreFrame, ChartId = c.Id,
                    ChartJson = described, Categories = categories.ToString(Newtonsoft.Json.Formatting.None),
                    TjaHash = manifest.Tja.Hash, TjaSize = manifest.Tja.Size,
                    AudioHash = manifest.Audio.Hash, AudioSize = manifest.Audio.Size, AudioType = manifest.Audio.ContentType,
                    MovieHash = manifest.Movie?.Hash, MovieSize = manifest.Movie?.Size ?? 0,
                    PreviewHash = manifest.Preview?.Hash, PreviewSize = manifest.Preview?.Size ?? 0,
                    LyricsHash = manifest.Lyrics?.Hash, LyricsSize = manifest.Lyrics?.Size ?? 0, LyricsFormat = manifest.Lyrics?.Format,
                    BgImageHash = manifest.BgImage?.Hash, BgImageSize = manifest.BgImage?.Size ?? 0,
                    MeasuredOffsetMs = manifest.MeasuredOffsetMs,
                    Cached = DateTime.UtcNow.Ticks,
                });
                if (manifest.Level is AudioLevel level) AudioLevels.Save(manifest.Audio.Hash, level);
            }
            catch (Exception error) { Log.Warn("Online", "Could not record the cached chart: " + error.Message); }
        }

        /// <summary>The level kept for a server song's audio, for when the server is not there to give it; Unmeasured without one.</summary>
        AudioLevel StoredLevel(string audioHash)
        {
            try { return AudioLevels.TryGet(audioHash, out var level) ? level : AudioLevel.Unmeasured; }
            catch (SQLite.SQLiteException error) { Log.Warn("Online", "Audio level not read: " + error.Message); return AudioLevel.Unmeasured; }
        }

        /// <summary>
        /// The offline counterpart of PrepareAsync: the chart as the server last described it, its
        /// TJA and audio from the object cache, each checked against its recorded size and SHA-256 as
        /// a download would be. The server is never contacted; a damaged or missing file refuses the play.
        /// </summary>
        async Task<(string Tja, string AudioPath, OnlineChart Chart)> PrepareOfflineAsync(OnlineChart selected, CachedChart cached,
            CancellationToken cancel, Action<DownloadProgress> progress, bool movie, bool lyrics, bool backgroundImage, bool audio)
        {
            var state = new DownloadProgress();
            void Publish() { cancel.ThrowIfCancellationRequested(); progress?.Invoke(state.Clone()); }
            Publish();
            var c = cached.ToChart();
            if (c.Id != selected.Id) throw new OnlineException("RESOURCE_CHART_MISMATCH");
            c.Category = selected.Category; c.Genre = selected.Genre;
            if (!c.IsPlayable) throw new OnlineException("CHART_NO_PLAYABLE_COURSE");
            state.Step = DownloadProgress.Stage.Files; Publish();
            string original = await CachedObjectAsync(cached.TjaHash, cached.TjaSize, cancel, state.Chart, Publish);
            string audioPath = !audio ? null : await CachedObjectAsync(cached.AudioHash, cached.AudioSize, cancel, state.Audio, Publish);
            if (movie && cached.MovieHash != null)
            {
                state.Movie = new FileProgress();
                try { c.MoviePath = await CachedObjectAsync(cached.MovieHash, cached.MovieSize, cancel, state.Movie, Publish); }
                catch (Exception error) when (!cancel.IsCancellationRequested)
                { Log.Warn("Online", "Cached background movie unavailable: " + error.Message); }
            }
            if (lyrics && cached.LyricsHash != null && LyricFile.FormatExtension(cached.LyricsFormat) != null)
            {
                try { c.Lyrics = new LyricSource(await CachedObjectAsync(cached.LyricsHash, cached.LyricsSize, cancel, new FileProgress(), Publish), cached.LyricsFormat); }
                catch (Exception error) when (!cancel.IsCancellationRequested)
                { Log.Warn("Online", "Cached lyric file unavailable: " + error.Message); }
            }
            if (backgroundImage && cached.BgImageHash != null)
            {
                try { c.BackgroundImagePath = await CachedObjectAsync(cached.BgImageHash, cached.BgImageSize, cancel, new FileProgress(), Publish); }
                catch (Exception error) when (!cancel.IsCancellationRequested)
                { Log.Warn("Online", "Cached background picture unavailable: " + error.Message); }
            }
            state.Step = DownloadProgress.Stage.Preparing; Publish();
            string text = await CacheWork(() =>
            {
                cancel.ThrowIfCancellationRequested();
                c.Level = StoredLevel(c.AudioHash);
                return PlayableTja.Build(PlayableTja.ToUtf8(File.ReadAllBytes(original)), c);
            }, cancel);
            state.Step = DownloadProgress.Stage.Ready; Publish(); SetStatus(cached.ServerName + ": ready (offline cache)");
            return (text, audioPath, c);
        }

        /// <summary>A cached object that still matches the size and hash recorded for it; CACHE_FILE_MISSING otherwise.</summary>
        async Task<string> CachedObjectAsync(string hash, long size, CancellationToken cancel, FileProgress transfer, Action publish)
        {
            if (!Json.HexId(hash ?? "", 64)) throw new OnlineException("CACHE_FILE_MISSING");
            string file = ObjectPath(hash);
            transfer.Status = FileProgress.State.Verifying; publish();
            var resource = new OnlineResource { Hash = hash, Size = size };
            if (!await CacheWork(() => Matches(file, resource), cancel)) throw new OnlineException("CACHE_FILE_MISSING");
            transfer.Received = transfer.Total = size;
            transfer.Status = FileProgress.State.Cached; publish();
            return file;
        }

        /// <summary>
        /// A playlist's folder cover from the object cache, downloading it first when it is not
        /// cached with the announced size and SHA-256.
        /// </summary>
        public async Task<byte[]> PlaylistCoverAsync(OnlinePlaylist playlist, CancellationToken cancel = default)
        {
            var e = Endpoint(playlist.Server) ?? throw new OnlineException("SERVER_NOT_CONNECTED");
            var resource = playlist.Cover ?? throw new OnlineException("RESOURCE_MISSING");
            string file = await EnsureObjectAsync(e, resource, cancel);
            return await CacheWork(() => File.ReadAllBytes(file), cancel);
        }

        /// <summary>
        /// A chart's jacket (its cover picture, a WebP) from the object cache, downloading it first
        /// when it is not cached with the size and SHA-256 its resource manifest gives; null when
        /// the chart has none. The manifest is the server's, so there is no jacket without it.
        /// </summary>
        public async Task<byte[]> SongCoverAsync(OnlineChart chart, CancellationToken cancel = default)
        {
            var e = ConnectedEndpoint(chart.Server) ?? throw new OnlineException("SERVER_NOT_CONNECTED");
            string file;
            await e.Transport.WaitAsync(cancel);
            try
            {
                var cover = (await e.ResourcesAsync(chart.Id, cancel)).Cover;
                if (cover == null) return null;
                file = await EnsureObjectAsync(e, cover, cancel);
            }
            finally { e.Transport.Release(); }
            return await CacheWork(() => File.ReadAllBytes(file), cancel);
        }
    }
}

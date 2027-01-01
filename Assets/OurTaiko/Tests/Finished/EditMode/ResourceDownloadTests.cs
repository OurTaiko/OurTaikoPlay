using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    public sealed class ResourceDownloadTests
    {
        OnlineFixture api, origin;
        OnlineFixture.Chart chart;
        OnlineClient client;
        OnlineEndpoint endpoint;
        string cache;
        int manifests, tjaGets, audioGets, movieGets, lyricsGets, coverGets, mirrorGets, forbidden;
        /// <summary>What the mirror root answers instead of the file (0: the file), and whether it sends other bytes.</summary>
        int MirrorStatus;
        bool corruptMirror;
        /// <summary>The chart's background movie, lyric file, jacket and background picture (BGIMAGE) in the manifest (null: none).</summary>
        byte[] movie, lyrics, cover, bgimage;
        int bgimageGets;
        public int ResourceStatus;
        bool corrupt, corruptMovie;
        /// <summary>Run when a file is asked for, by its path, before it is answered (null: nothing).</summary>
        Action<string> asked;
        static void Run(Func<Task> action) => Task.Run(action).GetAwaiter().GetResult();
        static T Run<T>(Func<Task<T>> action) => Task.Run(action).GetAwaiter().GetResult();
        [SetUp] public void Setup()
        {
            manifests = tjaGets = audioGets = movieGets = lyricsGets = coverGets = mirrorGets = forbidden = ResourceStatus = MirrorStatus = 0;
            corruptMirror = false;
            movie = lyrics = cover = bgimage = null;
            bgimageGets = 0;
            corrupt = corruptMovie = false;
            asked = null;
            api = new OnlineFixture();
            origin = new OnlineFixture();
            chart = new OnlineFixture.Chart { Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja()), Audio = new byte[] { 1, 2, 3 } };
            api.Charts.Add(chart);
            api.Manifest = c =>
            {
                manifests++;
                JObject Resource(string kind, byte[] bytes, string type) => new JObject
                {
                    ["path"] = kind, ["sha256"] = OnlineFixture.Sha(bytes), ["size"] = bytes.Length, ["contentType"] = type,
                };
                var resources = new JObject { ["tja"] = Resource("tja", c.Tja, "application/octet-stream"),
                    ["audio"] = Resource("audio", c.Audio, "audio/ogg") };
                if (movie != null) resources["movie"] = Resource("movie", movie, "video/mp4");
                if (lyrics != null)
                {
                    resources["lyrics"] = Resource("lyrics", lyrics, "text/plain; charset=utf-8");
                    resources["lyrics"]["format"] = "lrc";
                }
                if (cover != null) resources["cover"] = Resource("cover", cover, "image/webp");
                if (bgimage != null) resources["bgimage"] = Resource("bgimage", bgimage, "image/webp");
                return new JObject { ["chartId"] = OnlineFixture.IdToken(c.Id), ["resources"] = resources };
            };
            // The files are asked for side by side, so this runs on several threads.
            origin.CustomRequest = context =>
            {
                if (context.Request.Headers["Authorization"] != null || context.Request.Headers["Cookie"] != null || context.Request.Headers["Idempotency-Key"] != null) Interlocked.Increment(ref forbidden);
                // A file's address is the root and its path, nothing more.
                if (context.Request.RawUrl != context.Request.Url.AbsolutePath) Interlocked.Increment(ref forbidden);
                string path = context.Request.Url.AbsolutePath;
                // The player's root ("/mirror/...") when the site names one, else the canonical one ("/").
                bool mirror = path.StartsWith("/mirror/", StringComparison.Ordinal);
                if (mirror) { Interlocked.Increment(ref mirrorGets); path = path.Substring("/mirror".Length); }
                bool audio = path == "/audio", video = path == "/movie", text = path == "/lyrics", picture = path == "/cover", backdrop = path == "/bgimage";
                ref int gets = ref tjaGets;
                if (audio) gets = ref audioGets; else if (video) gets = ref movieGets; else if (text) gets = ref lyricsGets; else if (picture) gets = ref coverGets; else if (backdrop) gets = ref bgimageGets;
                Interlocked.Increment(ref gets);
                asked?.Invoke(path);
                context.Response.StatusCode = mirror && MirrorStatus != 0 ? MirrorStatus : ResourceStatus == 0 ? 200 : ResourceStatus;
                byte[] bytes = audio ? chart.Audio : video ? movie : text ? lyrics : picture ? cover : backdrop ? bgimage : chart.Tja;
                if (corrupt || (video && corruptMovie) || (mirror && corruptMirror)) bytes = bytes.Select(b => (byte)(b ^ 1)).ToArray();
                context.Response.ContentLength64 = bytes.Length;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.Close(); return true;
            };
            // The files are the origin fixture's; the API's site names it as the root.
            api.FilesRoot = api.CanonicalRoot = origin.BaseUrl + "/";
            cache = Path.Combine(Path.GetTempPath(), "ourtaiko-resources-" + Guid.NewGuid().ToString("N"));
            client = new OnlineClient(cache);
            endpoint = client.Add(api.Server());
            Run(() => api.ConnectAsync(client, endpoint, "don"));
        }
        [TearDown] public void Cleanup() { client.Dispose(); api.Dispose(); origin.Dispose(); Directory.Delete(cache, true); }
        [Test]
        public void Utf8DownloadIgnoresEncodingMetadataAndAcceptsBom()
        {
            chart.Encoding = "shift-jis";
            chart.Tja = Encoding.UTF8.GetBytes("\uFEFF" + OnlineFixture.SimpleTja());
            Run(() => client.LoadCatalogAsync(endpoint));
            var prepared = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(prepared.Tja, Does.Contain("TITLE:" + chart.Title));
            Assert.That(prepared.Tja.IndexOf('\uFEFF'), Is.EqualTo(-1));
            Assert.That(prepared.Tja, Does.Contain("#START"));
            Assert.That(tjaGets, Is.EqualTo(1));
            Assert.That(forbidden, Is.Zero);
        }
        [Test]
        public void InvalidManifestIsRejectedBeforeDownload()
        {
            var original = api.Manifest;
            api.Manifest = c =>
            {
                var v = original(c);
                v["resources"]["tja"]["path"] = "../tja";
                return v;
            };
            Assert.Throws<OnlineException>(() => Run(() => client.PrepareAsync(client.Charts[0])));
            Assert.That(tjaGets + audioGets, Is.Zero);
        }
        [Test] public void DirectDownloadCacheRepairAndIndependentHashUpdates()
        {
            var first = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(File.Exists(first.AudioPath), Is.True);
            Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That((tjaGets, audioGets, manifests, forbidden, api.Downloads), Is.EqualTo((1, 1, 2, 0, 0)));
            File.WriteAllBytes(first.AudioPath, new byte[] { 9, 9, 9 });
            Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(audioGets, Is.EqualTo(2));
            chart.Audio = new byte[] { 4, 5, 6 };
            var updated = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That((tjaGets, audioGets), Is.EqualTo((1, 3)));
            Assert.That(updated.AudioPath, Is.Not.EqualTo(first.AudioPath));
            Assert.That(File.ReadAllBytes(updated.AudioPath), Is.EqualTo(new byte[] { 4, 5, 6 }));
            Assert.That(File.ReadAllBytes(first.AudioPath), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }
        [Test] public void CancelAfterTjaPublicationLeavesReusableObjectAndNoTemporaryFiles()
        {
            using var cancel = new CancellationTokenSource();
            // The audio is not answered before the cancellation.
            asked = path => { if (path == "/audio") cancel.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10)); };
            // Where the audio's download was when it was stopped decides which of the two it is.
            var error = Assert.Catch(() => Run(() => client.PrepareAsync(client.Charts[0], cancel.Token,
                progress => { if (progress.Chart.Status == FileProgress.State.Complete) cancel.Cancel(); })));
            Assert.That(error is OperationCanceledException || error is OnlineException && error.Message == "DOWNLOAD_CANCELLED", Is.True, error.ToString());
            Assert.That(Directory.GetFiles(cache, "*.part", SearchOption.AllDirectories), Is.Empty);
            asked = null;
            Assert.That(File.Exists(Run(() => client.PrepareAsync(client.Charts[0])).AudioPath), Is.True);
            Assert.That(tjaGets, Is.EqualTo(1), "The chart file that came is not downloaded again.");
        }

        /// <summary>
        /// Neither file waits for the other: each is answered only once both were asked for. When one
        /// fails, the other is stopped and the failure is the one reported.
        /// </summary>
        [Test]
        public void TheChartFileAndTheAudioAreDownloadedSideBySide()
        {
            using var both = new Barrier(2);
            int alone = 0;
            asked = _ => { if (!both.SignalAndWait(TimeSpan.FromSeconds(10))) Interlocked.Increment(ref alone); };
            var prepared = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(File.ReadAllBytes(prepared.AudioPath), Is.EqualTo(chart.Audio));
            Assert.That((alone, tjaGets, audioGets), Is.EqualTo((0, 1, 1)));

            chart.Audio = new byte[] { 4, 5, 6 };
            chart.Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja("Oni", 2));
            corrupt = true;
            using var failed = new ManualResetEventSlim();
            asked = path => { if (path == "/audio") failed.Wait(TimeSpan.FromSeconds(10)); };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var error = Assert.Throws<OnlineException>(() => Run(() => client.PrepareAsync(client.Charts[0])));
            failed.Set();
            Assert.That(error.Message, Is.EqualTo("DOWNLOAD_INTEGRITY_FAILED"));
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(8)), "The audio's download was stopped, not waited for.");
        }

        /// <summary>
        /// A play goes on from the download made ahead of it, which asks the server and downloads each file once;
        /// the movie is only fetched for the play. One that was dropped, or failed, is not played from.
        /// </summary>
        [Test]
        public void APlayGoesOnFromTheDownloadMadeAhead()
        {
            movie = new byte[] { 1, 2, 3, 4 };
            var ahead = new AheadDownload();
            var song = client.Charts[0];
            using var decided = new ManualResetEventSlim();
            asked = path => { if (path == "/audio") decided.Wait(TimeSpan.FromSeconds(10)); };
            ahead.Start(client, song, false, false);
            var download = ahead.Take(client, song, true, false, false);
            Assert.That(download.Task.IsCompleted, Is.False);
            Assert.That(movieGets, Is.Zero);
            decided.Set();
            var prepared = Run(() => download.Task);
            Assert.That(File.ReadAllBytes(prepared.AudioPath), Is.EqualTo(chart.Audio));
            Assert.That(File.ReadAllBytes(prepared.Chart.MoviePath), Is.EqualTo(movie));
            Assert.That((tjaGets, audioGets, movieGets), Is.EqualTo((1, 1, 1)));

            movie = null; manifests = 0;
            ahead.Start(client, song, false, false);
            download = ahead.Take(client, song, true, false, false);
            Run(() => download.Task);
            Assert.That(manifests, Is.EqualTo(1), "Without a movie nothing is asked again.");
            Assert.That(ahead.Take(client, song, true, false, false), Is.Not.SameAs(download), "It is played from once.");

            chart.Audio = new byte[] { 4, 5, 6 };
            using var left = new ManualResetEventSlim();
            asked = path => { if (path == "/audio") left.Wait(TimeSpan.FromSeconds(10)); };
            ahead.Start(client, song, false, false);
            Assert.That(SpinWait.SpinUntil(() => audioGets == 2, 10000), Is.True);
            ahead.Drop();
            left.Set(); asked = null;
            Assert.That(File.ReadAllBytes(Run(() => ahead.Take(client, song, false, false, false).Task).AudioPath), Is.EqualTo(chart.Audio));

            chart.Audio = new byte[] { 7, 8, 9 };
            ResourceStatus = 404;
            ahead.Start(client, song, false, false);
            Assert.That(SpinWait.SpinUntil(() => !ahead.IsUnderWay, 10000), Is.True);
            ResourceStatus = 0;
            Assert.That(File.ReadAllBytes(Run(() => ahead.Take(client, song, false, false, false).Task).AudioPath), Is.EqualTo(chart.Audio));
        }

        [Test]
        public void ConcurrentServersPublishTheSameObjects()
        {
            var first = Run(() => client.PrepareAsync(client.Charts[0]));
            File.WriteAllBytes(first.AudioPath, new byte[] { 9, 9, 9 });
            using var otherApi = new OnlineFixture();
            otherApi.Charts.Add(new OnlineFixture.Chart { Tja = chart.Tja, Audio = chart.Audio });
            var other = client.Add(otherApi.Server());
            Run(() => client.LoadCatalogAsync(other));
            var selected = client.Charts.ToArray();
            // Both requests finish verifying the same damaged object before either publishes.
            using var ready = new Barrier(2);
            Action<DownloadProgress> Progress()
            {
                // Once a download: the chart file, side by side with the audio, reports while the audio still waits to begin.
                bool met = false;
                return p =>
                {
                    if (met || p.Audio.Status != FileProgress.State.Downloading || p.Audio.Received != 0) return;
                    met = true;
                    if (!ready.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Download barrier");
                };
            }
            var results = Run(() => Task.WhenAll(selected.Select(c => client.PrepareAsync(c, progress: Progress()))));
            Assert.That(results[0].AudioPath, Is.EqualTo(results[1].AudioPath));
            Assert.That(File.ReadAllBytes(results[0].AudioPath), Is.EqualTo(chart.Audio));
            Assert.That(Directory.GetFiles(cache, "*.part", SearchOption.AllDirectories), Is.Empty);
        }

        [Test]
        public void ResourceErrorsAreBoundedAndNeverLoginOrProxy()
        {
            ResourceStatus = 403;
            Assert.Throws<HttpStatusException>(() => Run(() => client.PrepareAsync(client.Charts[0])));
            Assert.That(manifests, Is.EqualTo(2));
            // Whichever file is refused first stops the other, which may not have been asked for yet.
            Assert.That(Math.Max(tjaGets, audioGets), Is.InRange(1, 2)); Assert.That(tjaGets + audioGets, Is.GreaterThanOrEqualTo(2));
            Assert.That(api.Requests.Count(x => x.Contains("/game/tokens")), Is.EqualTo(1)); Assert.That(api.Downloads, Is.Zero);
        }
        [Test] public void NumericChartIdsDownloadAndUploadLikeHexOnes()
        {
            chart.Id = "1617";
            Run(() => client.LoadCatalogAsync(endpoint));
            Assert.That(client.Charts.Single().Id, Is.EqualTo("1617"));
            var result = Run(() => client.PrepareAsync(client.Charts.Single()));
            Assert.That(TjaParser.Parse(result.Tja, "Oni").Level, Is.EqualTo(8));
            client.Submit(result.Chart, 3, new OnlineScore { Good = 1, MaxCombo = 1 }); Run(() => client.WaitForUploadsAsync());
            Assert.That(api.AcceptedScores.TryDequeue(out var body), Is.True);
            Assert.That((long)body["difficultyId"], Is.EqualTo(chart.BlockId("Oni")));
            // One 良 of four notes, as the server scored it.
            Assert.That(client.Best(client.Charts.Single(), 3).Score, Is.EqualTo(250000));
        }
        [Test] public void ChangedFilesStopOldUploads()
        {
            var c = client.Charts[0]; api.ScoreFailures.Enqueue(503);
            client.Submit(c, 3, new OnlineScore { Score = 99, ClearStatus = 1 }); Run(() => client.WaitForUploadsAsync());
            var queued = client.UploadQueue.Pending(endpoint.AccountId).Single();
            Assert.That(JObject.Parse(queued.Body).ContainsKey("versionId"), Is.False);
            Assert.That(queued.ChartHash, Is.EqualTo(c.Difficulties[3].ChartHash));
            chart.Audio = new byte[] { 10 }; client.RetryNow(); Run(() => client.WaitForUploadsAsync());
            Assert.That(client.PendingCount(endpoint), Is.Zero); Assert.That(client.UploadQueue.RejectedCount(endpoint.AccountId), Is.EqualTo(1));
            Assert.That(api.AcceptedScores, Is.Empty);
        }
        [Test] public void QueuedScoresWithoutFileHashesAreKeptAsRejected()
        {
            client.UploadQueue.Enqueue(endpoint.AccountId, new string('c', 64), "{\"songId\":\"" + chart.Id + "\"}");
            client.RetryNow(); Run(() => client.WaitForUploadsAsync());
            Assert.That(client.UploadQueue.RejectedCount(endpoint.AccountId), Is.EqualTo(1)); Assert.That(api.AcceptedScores, Is.Empty);
        }
        [Test] public void CoursesMatchStartPlayerInsteadOfArrayPosition()
        {
            chart.Difficulties.Clear(); chart.Difficulties.Add(("Oni", 9, "P2")); chart.Difficulties.Add(("Oni", 8, "P1"));
            chart.Tja = Encoding.UTF8.GetBytes("BPM:120\nCOURSE:Oni\n#START P1\n1,\n#END\n#START P2\n2,\n#END\n");
            Run(() => client.LoadCatalogAsync(endpoint));
            var result = Run(() => client.PrepareAsync(client.Charts[0]));
            string text = result.Tja;
            // The copy keeps both blocks with their player; the parser reads the side asked for.
            Assert.That(TjaParser.Parse(text, "Oni", "p1").Level, Is.EqualTo(8));
            Assert.That(text, Does.Contain("LEVEL:8\nBPM:120\n#START P1\n1,\n#END")); Assert.That(text, Does.Contain("LEVEL:9\nBPM:120\n#START P2\n2,\n#END"));
            Assert.That(TjaParser.Parse(text, "Oni", "p2").Level, Is.EqualTo(9));
            client.Submit(result.Chart, 3, new OnlineScore { Score = 123 }); Run(() => client.WaitForUploadsAsync());
            Assert.That(api.AcceptedScores.TryDequeue(out var body), Is.True);
            Assert.That((long)body["difficultyId"], Is.EqualTo(chart.BlockId("Oni", "P1"))); Assert.That(body.ContainsKey("versionId"), Is.False);
        }

        [Test]
        public void MovieIsCachedOnlyWhenAskedFor()
        {
            movie = new byte[] { 0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p' };
            chart.MovieOffset = -1.5;
            Run(() => client.LoadCatalogAsync(endpoint));
            var plain = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(plain.Chart.MoviePath, Is.Null);
            Assert.That(plain.Chart.MovieOffset, Is.EqualTo(-1.5));
            Assert.That(movieGets, Is.Zero);
            DownloadProgress last = null;
            var prepared = Run(() => client.PrepareAsync(client.Charts[0], progress: p => last = p, movie: true));
            Assert.That(File.ReadAllBytes(prepared.Chart.MoviePath), Is.EqualTo(movie));
            Assert.That(last.Movie.Status, Is.EqualTo(FileProgress.State.Complete));
            Run(() => client.PrepareAsync(client.Charts[0], movie: true));
            Assert.That(movieGets, Is.EqualTo(1), "the second preparation plays the cached copy");
            Assert.That(forbidden, Is.Zero);
        }

        [Test]
        public void ChartPlaysWithoutAMovieThatFails()
        {
            movie = new byte[] { 1, 2, 3, 4 };
            corruptMovie = true;
            var prepared = Run(() => client.PrepareAsync(client.Charts[0], movie: true));
            Assert.That(prepared.AudioPath, Is.Not.Null);
            Assert.That(prepared.Chart.MoviePath, Is.Null);
        }

        /// <summary>
        /// The lyric file is cached under its hash, without an extension: the manifest's format is
        /// what it is read in, online and from the offline store.
        /// </summary>
        [Test]
        public void LyricsAreCachedWithTheirFormatWhenAskedFor()
        {
            lyrics = Encoding.UTF8.GetBytes("[00:01.00]かな\n[00:02.00]うた\n");
            var plain = Run(() => client.PrepareAsync(client.Charts[0], movie: true));
            Assert.That(plain.Chart.Lyrics, Is.Null);
            Assert.That(lyricsGets, Is.Zero);
            var prepared = Run(() => client.PrepareAsync(client.Charts[0], lyrics: true));
            Assert.That(prepared.Chart.Lyrics.Extension, Is.EqualTo(".lrc"));
            Assert.That(Path.GetExtension(prepared.Chart.Lyrics.Path), Is.Empty);
            Assert.That(File.ReadAllBytes(prepared.Chart.Lyrics.Path), Is.EqualTo(lyrics));
            Assert.That(LyricFile.Load(new[] { prepared.Chart.Lyrics })?.IsEmpty, Is.False);
            Run(() => client.PrepareAsync(client.Charts[0], lyrics: true));
            Assert.That(lyricsGets, Is.EqualTo(1), "the second preparation reads the cached copy");

            client.Reset();
            var cached = client.Offline.Get(endpoint.Id, chart.Id).ToChart();
            var offline = Run(() => client.PrepareAsync(cached, lyrics: true));
            Assert.That((offline.Chart.Lyrics?.Path, offline.Chart.Lyrics?.Extension), Is.EqualTo((prepared.Chart.Lyrics.Path, ".lrc")));
            Assert.That(Run(() => client.PrepareAsync(cached)).Chart.Lyrics, Is.Null);
            Assert.That(forbidden, Is.Zero);
        }

        /// <summary>
        /// A song's jacket is named by its resource manifest and kept in the object cache like its
        /// other files: asked for again, it is read from there.
        /// </summary>
        [Test]
        public void AJacketIsReadThroughTheManifestAndKept()
        {
            cover = File.ReadAllBytes("Assets/OurTaiko/Tests/Fixtures/playlist-cover.webp");
            Run(() => client.LoadCatalogAsync(endpoint));
            Assert.That(Run(() => client.SongCoverAsync(client.Charts[0])), Is.EqualTo(cover));
            Assert.That(Run(() => client.SongCoverAsync(client.Charts[0])), Is.EqualTo(cover));
            Assert.That(coverGets, Is.EqualTo(1), "the second time it is the cached copy");
            Assert.That(tjaGets + audioGets, Is.Zero, "a jacket fetches nothing else of the chart");
            Assert.That(forbidden, Is.Zero);
        }

        /// <summary>
        /// The background picture (BGIMAGE) is named by the manifest as the movie is, cached under its
        /// hash when asked for, kept for offline play, and not fetched when not asked for (a 段位 course).
        /// </summary>
        [Test]
        public void ABackgroundPictureIsCachedWhenAskedForAndPlaysOffline()
        {
            bgimage = File.ReadAllBytes("Assets/OurTaiko/Tests/Fixtures/playlist-cover.webp");
            Run(() => client.LoadCatalogAsync(endpoint));
            var plain = Run(() => client.PrepareAsync(client.Charts[0], movie: true, lyrics: true));
            Assert.That(plain.Chart.BackgroundImagePath, Is.Null);
            Assert.That(bgimageGets, Is.Zero);
            var prepared = Run(() => client.PrepareAsync(client.Charts[0], backgroundImage: true));
            Assert.That(File.ReadAllBytes(prepared.Chart.BackgroundImagePath), Is.EqualTo(bgimage));
            Run(() => client.PrepareAsync(client.Charts[0], backgroundImage: true));
            Assert.That(bgimageGets, Is.EqualTo(1), "the second preparation reads the cached copy");
            Assert.That(client.Offline.Get(endpoint.Id, chart.Id).BgImageHash, Is.EqualTo(OnlineFixture.Sha(bgimage)));

            client.Reset();
            var cached = client.Offline.Get(endpoint.Id, chart.Id).ToChart();
            Assert.That(Run(() => client.PrepareAsync(cached, backgroundImage: true)).Chart.BackgroundImagePath, Is.EqualTo(prepared.Chart.BackgroundImagePath));
            Assert.That(Run(() => client.PrepareAsync(cached)).Chart.BackgroundImagePath, Is.Null);
            Assert.That(forbidden, Is.Zero);
        }

        /// <summary>
        /// The site names a mirror as this player's root: files come from it, and a file it fails
        /// to give (an error, or other bytes than the manifest's) once more from the canonical root.
        /// </summary>
        void UseMirror() { api.FilesRoot = origin.BaseUrl + "/mirror/"; api.Mirror = true; Distribution.Forget(); }

        [Test]
        public void FilesComeFromTheMirrorTheSiteNames()
        {
            UseMirror();
            var result = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(File.ReadAllBytes(result.AudioPath), Is.EqualTo(chart.Audio));
            Assert.That((mirrorGets, tjaGets, audioGets, manifests, forbidden), Is.EqualTo((2, 1, 1, 1, 0)), "Nothing from the canonical root.");
            Assert.That(api.Requests.Count(r => r == "GET /api/v2/distribution/source"), Is.EqualTo(1));
            Run(() => client.PrepareAsync(client.Charts[0], movie: true));
            Assert.That(api.Requests.Count(r => r == "GET /api/v2/distribution/source"), Is.EqualTo(1), "The root is asked once.");
        }

        [Test]
        public void AFileTheMirrorRefusesComesFromTheCanonicalRoot()
        {
            UseMirror();
            MirrorStatus = 503;
            var result = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(File.ReadAllBytes(result.AudioPath), Is.EqualTo(chart.Audio));
            Assert.That((mirrorGets, tjaGets, audioGets, manifests, forbidden), Is.EqualTo((2, 2, 2, 1, 0)), "Each file once from each root.");
        }

        [Test]
        public void AFileNeitherRootGivesIsNotKept()
        {
            UseMirror();
            corruptMirror = true; corrupt = true;
            Assert.That(Assert.Throws<OnlineException>(() => Run(() => client.PrepareAsync(client.Charts[0]))).Message, Is.EqualTo("DOWNLOAD_INTEGRITY_FAILED"));
            // Whichever file fails first stops the other, wherever that one was.
            Assert.That(manifests, Is.EqualTo(1));
            Assert.That(Math.Max(tjaGets, audioGets), Is.EqualTo(2), "The canonical root is tried once, not again and again.");
            string objects = Path.Combine(cache, "objects");
            Assert.That(Directory.Exists(objects) ? Directory.GetFiles(objects, "*", SearchOption.AllDirectories) : new string[0], Is.Empty);
        }
    }
}

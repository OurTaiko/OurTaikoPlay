using System;
using System.IO;
using System.Linq;
using System.Text;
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
        /// <summary>The chart's background movie in the manifest (null: none), with its content type.</summary>
        byte[] movie;
        string movieType;
        /// <summary>The chart's lyric file in the manifest (null: none), with the format the entry names.</summary>
        byte[] lyrics;
        string lyricsFormat;
        /// <summary>
        /// The chart's jacket in the manifest (null: none), with its content type and, when not
        /// null, the size the entry gives in place of the picture's own.
        /// </summary>
        byte[] cover;
        string coverType;
        long? coverSize;
        /// <summary>The chart's background picture (BGIMAGE) in the manifest (null: none), with its content type and, when not null, the size the entry gives.</summary>
        byte[] bgimage;
        string bgimageType;
        long? bgimageSize;
        int bgimageGets;
        bool corruptBgimage;
        public int ResourceStatus;
        bool corrupt, mismatch, corruptMovie, corruptLyrics;
        static void Run(Func<Task> action) => Task.Run(action).GetAwaiter().GetResult();
        static T Run<T>(Func<Task<T>> action) => Task.Run(action).GetAwaiter().GetResult();
        [SetUp] public void Setup()
        {
            manifests = tjaGets = audioGets = movieGets = lyricsGets = coverGets = mirrorGets = forbidden = ResourceStatus = MirrorStatus = 0;
            corruptMirror = false;
            movie = null; movieType = "video/mp4";
            lyrics = null; lyricsFormat = "lrc";
            cover = null; coverType = "image/webp"; coverSize = null;
            bgimage = null; bgimageType = "image/webp"; bgimageSize = null; bgimageGets = 0; corruptBgimage = false;
            corrupt = mismatch = corruptMovie = corruptLyrics = false;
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
                    ["audio"] = Resource("audio", mismatch ? new byte[] { 9 } : c.Audio, "audio/ogg") };
                if (movie != null) resources["movie"] = Resource("movie", movie, movieType);
                if (lyrics != null)
                {
                    var entry = Resource("lyrics", lyrics, "text/plain; charset=utf-8");
                    if (lyricsFormat != null) entry["format"] = lyricsFormat;
                    resources["lyrics"] = entry;
                }
                if (cover != null)
                {
                    resources["cover"] = Resource("cover", cover, coverType);
                    if (coverSize.HasValue) resources["cover"]["size"] = coverSize.Value;
                }
                if (bgimage != null)
                {
                    resources["bgimage"] = Resource("bgimage", bgimage, bgimageType);
                    if (bgimageSize.HasValue) resources["bgimage"]["size"] = bgimageSize.Value;
                }
                return new JObject { ["chartId"] = OnlineFixture.IdToken(c.Id), ["resources"] = resources };
            };
            origin.CustomRequest = context =>
            {
                if (context.Request.Headers["Authorization"] != null || context.Request.Headers["Cookie"] != null || context.Request.Headers["Idempotency-Key"] != null) forbidden++;
                // A file's address is the root and its path, nothing more.
                if (context.Request.RawUrl != context.Request.Url.AbsolutePath) forbidden++;
                string path = context.Request.Url.AbsolutePath;
                // The player's root ("/mirror/...") when the site names one, else the canonical one ("/").
                bool mirror = path.StartsWith("/mirror/", StringComparison.Ordinal);
                if (mirror) { mirrorGets++; path = path.Substring("/mirror".Length); }
                bool audio = path == "/audio", video = path == "/movie", text = path == "/lyrics", picture = path == "/cover", backdrop = path == "/bgimage";
                if (audio) audioGets++; else if (video) movieGets++; else if (text) lyricsGets++; else if (picture) coverGets++; else if (backdrop) bgimageGets++; else tjaGets++;
                context.Response.StatusCode = mirror && MirrorStatus != 0 ? MirrorStatus : ResourceStatus == 0 ? 200 : ResourceStatus;
                byte[] bytes = audio ? chart.Audio : video ? movie : text ? lyrics : picture ? cover : backdrop ? bgimage : chart.Tja;
                if (corrupt || (video && corruptMovie) || (text && corruptLyrics) || (backdrop && corruptBgimage) || (mirror && corruptMirror)) bytes = bytes.Select(b => (byte)(b ^ 1)).ToArray();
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
        [TestCase(null)] [TestCase("shift-jis")] [TestCase("invalid")]
        public void Utf8DownloadIgnoresEncodingMetadataAndAcceptsBom(string encoding)
        {
            chart.Encoding = encoding;
            chart.Tja = Encoding.UTF8.GetBytes("\uFEFF" + OnlineFixture.SimpleTja());
            Run(() => client.LoadCatalogAsync(endpoint));
            var prepared = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(prepared.Tja, Does.Contain("TITLE:" + chart.Title));
            Assert.That(prepared.Tja.IndexOf('\uFEFF'), Is.EqualTo(-1));
            Assert.That(prepared.Tja, Does.Contain("#START"));
            Assert.That(tjaGets, Is.EqualTo(1));
            Assert.That(forbidden, Is.Zero);
        }
        [TestCase("chartId")] [TestCase("sha256")] [TestCase("size")] [TestCase("path")] [TestCase("address")] [TestCase("missing")]
        public void InvalidManifestIsRejectedBeforeDownload(string field)
        {
            var original = api.Manifest;
            api.Manifest = c =>
            {
                var v = original(c); var tja = (JObject)v["resources"]["tja"];
                if (field == "chartId") v["chartId"] = new string('f', 32);
                else if (field == "missing") ((JObject)v["resources"]).Remove("tja");
                else if (field == "size") tja["size"] = long.MaxValue;
                else if (field == "path") tja["path"] = "../tja";
                else if (field == "address") tja["path"] = "http://example.com/file";
                else tja[field] = "bad";
                return v;
            };
            Assert.Throws<OnlineException>(() => Run(() => client.PrepareAsync(client.Charts[0])));
            Assert.That(tjaGets + audioGets, Is.Zero);
        }
        [Test] public void First403RefreshCanRecoverWithoutChangingAccount()
        {
            var original = origin.CustomRequest; bool first = true;
            origin.CustomRequest = context =>
            {
                if (!first) return original(context);
                first = false; context.Response.StatusCode = 403; context.Response.Close(); return true;
            };
            Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(manifests, Is.EqualTo(2)); Assert.That(forbidden, Is.Zero);
        }
        [Test] public void CancelledPreparationDoesNotPublish()
        {
            using var cancel = new System.Threading.CancellationTokenSource(); cancel.Cancel();
            Assert.Throws<OperationCanceledException>(() => Run(() => client.PrepareAsync(client.Charts[0], cancel.Token)));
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
        [Test] public void MetadataOnlyChangesRebuildTjaWithoutDownloadingObjects()
        {
            var first = Run(() => client.PrepareAsync(client.Charts[0]));
            chart.Title = "Metadata only";
            chart.Difficulties[0] = ("Oni", 10, "");
            var second = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(second.AudioPath, Is.EqualTo(first.AudioPath));
            Assert.That(second.Tja, Does.Contain("TITLE:Metadata only\n"));
            Assert.That(second.Tja, Does.Contain("LEVEL:10\n"));
            Assert.That((tjaGets, audioGets), Is.EqualTo((1, 1)));
            Assert.That(Directory.GetFiles(Path.Combine(cache, "objects"), "*", SearchOption.AllDirectories), Has.Length.EqualTo(2));
        }

        [Test] public void DifferentServersShareBytesButKeepTheirOwnMetadata()
        {
            var first = Run(() => client.PrepareAsync(client.Charts[0]));
            using var otherApi = new OnlineFixture();
            otherApi.Charts.Add(new OnlineFixture.Chart { Tja = chart.Tja, Audio = chart.Audio, Title = "Other server" });
            var other = client.Add(otherApi.Server());
            Run(() => client.LoadCatalogAsync(other));
            var second = Run(() => client.PrepareAsync(client.Charts.Single(c => c.Server == other.Id)));
            Assert.That(second.AudioPath, Is.EqualTo(first.AudioPath));
            Assert.That(second.Tja, Does.Contain("TITLE:Other server\n"));
            Assert.That(otherApi.Downloads, Is.Zero);
        }

        [Test] public void CancelAfterTjaPublicationLeavesReusableObjectAndNoTemporaryFiles()
        {
            using var cancel = new System.Threading.CancellationTokenSource();
            Assert.Catch<OperationCanceledException>(() => Run(() => client.PrepareAsync(client.Charts[0], cancel.Token,
                progress => { if (progress.Chart.Status == FileProgress.State.Complete) cancel.Cancel(); })));
            Assert.That((tjaGets, audioGets), Is.EqualTo((1, 0)));
            Assert.That(Directory.GetFiles(cache, "*.part", SearchOption.AllDirectories), Is.Empty);
            Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That((tjaGets, audioGets), Is.EqualTo((1, 1)));
        }

        [TestCase(false)] [TestCase(true)]
        public void ConcurrentServersPublishTheSameObjects(bool repair)
        {
            if (repair)
            {
                var first = Run(() => client.PrepareAsync(client.Charts[0]));
                File.WriteAllBytes(first.AudioPath, new byte[] { 9, 9, 9 });
            }
            using var otherApi = new OnlineFixture();
            otherApi.Charts.Add(new OnlineFixture.Chart { Tja = chart.Tja, Audio = chart.Audio });
            var other = client.Add(otherApi.Server());
            Run(() => client.LoadCatalogAsync(other));
            var selected = client.Charts.ToArray();
            // Both requests finish verifying the same missing/damaged object before either publishes.
            using var ready = new System.Threading.Barrier(2);
            Action<DownloadProgress> progress = p => {
                if (p.Audio.Status == FileProgress.State.Downloading && p.Audio.Received == 0 &&
                    !ready.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Download barrier");
            };
            var results = Run(() => Task.WhenAll(selected.Select(c => client.PrepareAsync(c, progress: progress))));
            Assert.That(results[0].AudioPath, Is.EqualTo(results[1].AudioPath));
            Assert.That(File.ReadAllBytes(results[0].AudioPath), Is.EqualTo(chart.Audio));
            Assert.That(Directory.GetFiles(cache, "*.part", SearchOption.AllDirectories), Is.Empty);
        }

        [TestCase(403)] [TestCase(503)]
        public void ResourceErrorsAreBoundedAndNeverLoginOrProxy(int status)
        {
            ResourceStatus = status;
            Assert.Throws<HttpStatusException>(() => Run(() => client.PrepareAsync(client.Charts[0])));
            Assert.That(manifests, Is.EqualTo(2)); Assert.That(tjaGets, Is.EqualTo(2));
            Assert.That(api.Requests.Count(x => x.Contains("login")), Is.EqualTo(1)); Assert.That(api.Downloads, Is.Zero);
        }
        [Test] public void DetailManifestRaceIsBounded()
        {
            mismatch = true;
            Assert.That(Assert.Throws<OnlineException>(() => Run(() => client.PrepareAsync(client.Charts[0]))).Message, Is.EqualTo("CHART_UPDATING"));
            Assert.That(manifests, Is.EqualTo(2)); Assert.That(tjaGets + audioGets, Is.Zero);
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
            foreach (string id in new[] { "1617", "1", new string('a', 32) }) Assert.That(OnlineChart.ValidId(id), Is.True, id);
            foreach (string id in new[] { "0", "012", "-5", "1e3", "abc", "", new string('9', 19) }) Assert.That(OnlineChart.ValidId(id), Is.False, id);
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
        [Test] public void BestScoresFollowTheLatestBootstrap()
        {
            api.AddAccountScore("don", chart, "Oni", 500, 3);
            Run(() => api.ConnectAsync(client, endpoint, "don"));
            Assert.That(client.Best(client.Charts[0], 3).ClearStatus, Is.EqualTo(3));
            api.AccountScores.Clear(); Run(() => api.ConnectAsync(client, endpoint, "don"));
            Assert.That(client.Best(client.Charts[0], 3), Is.Null);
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
            Assert.That(SongLoadingScene.Describe(new DownloadProgress { Step = DownloadProgress.Stage.Files, Movie = last.Movie }), Does.Contain(L10n.Format("Menu", "loading.movieFile", L10n.Get("Menu", "loading.complete"))));
            Run(() => client.PrepareAsync(client.Charts[0], movie: true));
            Assert.That(movieGets, Is.EqualTo(1), "the second preparation plays the cached copy");
            Assert.That(forbidden, Is.Zero);
        }

        [Test]
        public void ChartPlaysWithoutAMovieThatFailsOrIsNotMp4()
        {
            movie = new byte[] { 1, 2, 3, 4 };
            corruptMovie = true;
            var prepared = Run(() => client.PrepareAsync(client.Charts[0], movie: true));
            Assert.That(prepared.AudioPath, Is.Not.Null);
            Assert.That(prepared.Chart.MoviePath, Is.Null);
            Assert.That(prepared.Chart.MovieOffset, Is.Zero, "no movieOffset in the details: 0");
            corruptMovie = false; movieType = "video/webm"; movieGets = 0;
            prepared = Run(() => client.PrepareAsync(client.Charts[0], movie: true));
            Assert.That(prepared.Chart.MoviePath, Is.Null);
            Assert.That(movieGets, Is.Zero);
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

        [Test]
        public void ChartPlaysWithoutLyricsThatFailOrAreInAnotherFormat()
        {
            lyrics = Encoding.UTF8.GetBytes("[00:01.00]a\n");
            corruptLyrics = true;
            var prepared = Run(() => client.PrepareAsync(client.Charts[0], lyrics: true));
            Assert.That(prepared.AudioPath, Is.Not.Null);
            Assert.That(prepared.Chart.Lyrics, Is.Null);
            corruptLyrics = false; lyricsGets = 0;
            foreach (string format in new[] { "txt", null })
            {
                lyricsFormat = format;
                prepared = Run(() => client.PrepareAsync(client.Charts[0], lyrics: true));
                Assert.That(prepared.Chart.Lyrics, Is.Null, format ?? "no format, no extension");
            }
            Assert.That(lyricsGets, Is.Zero);
        }

        /// <summary>Without a format of its own an entry is read by its path's extension, in any case.</summary>
        [Test]
        public void LyricsWithoutAFormatAreReadByTheirPath()
        {
            JObject Entry(string path, byte[] bytes) => new JObject { ["path"] = path, ["sha256"] = OnlineFixture.Sha(bytes), ["size"] = bytes.Length, ["contentType"] = "text/plain" };
            var resources = new JObject { ["tja"] = Entry("tja", chart.Tja), ["audio"] = Entry("audio", chart.Audio) };
            resources["audio"]["contentType"] = "audio/ogg";
            resources["lyrics"] = Entry("ab/cdef.SRT", new byte[] { 1 });
            var manifest = OnlineResources.Parse(new JObject { ["chartId"] = OnlineFixture.IdToken(chart.Id), ["resources"] = resources }, chart.Id);
            Assert.That(manifest.Lyrics.Format, Is.EqualTo(".srt"));
            resources["lyrics"]["format"] = "ASS";
            Assert.That(OnlineResources.Parse(new JObject { ["chartId"] = OnlineFixture.IdToken(chart.Id), ["resources"] = resources }, chart.Id).Lyrics.Format, Is.EqualTo(".ass"));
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
        /// A chart has no jacket when its manifest names none, or one this game does not show:
        /// another format, or more bytes than a cover may have. It is played all the same.
        /// </summary>
        [TestCase(null)] [TestCase("image/png")] [TestCase("size")]
        public void AChartWithoutAUsableJacketHasNoneAndStillPlays(string fault)
        {
            if (fault != null) cover = new byte[] { 1, 2, 3 };
            if (fault == "image/png") coverType = fault;
            if (fault == "size") coverSize = OnlineResources.CoverLimit + 1;
            Run(() => client.LoadCatalogAsync(endpoint));
            Assert.That(Run(() => client.SongCoverAsync(client.Charts[0])), Is.Null);
            Assert.That(coverGets, Is.Zero);
            Assert.That(Run(() => client.PrepareAsync(client.Charts[0])).Tja, Does.Contain("#START"));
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
        /// A chart is played on the stage when its background picture fails, is not a WebP or is
        /// bigger than a picture may be.
        /// </summary>
        [TestCase("corrupt")] [TestCase("image/png")] [TestCase("size")]
        public void AChartWithoutAUsableBackgroundPictureStillPlays(string fault)
        {
            bgimage = new byte[] { 1, 2, 3, 4 };
            if (fault == "corrupt") corruptBgimage = true;
            if (fault == "image/png") bgimageType = fault;
            if (fault == "size") bgimageSize = OnlineResources.BgImageLimit + 1;
            var prepared = Run(() => client.PrepareAsync(client.Charts[0], backgroundImage: true));
            Assert.That(prepared.Tja, Does.Contain("#START"));
            Assert.That(prepared.Chart.BackgroundImagePath, Is.Null);
            if (fault == "corrupt") Assert.That(bgimageGets, Is.GreaterThan(0));
            else Assert.That(bgimageGets, Is.Zero, "an entry this game cannot use is not fetched");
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

        [TestCase(503)]
        public void AFileTheMirrorRefusesComesFromTheCanonicalRoot(int status)
        {
            UseMirror();
            MirrorStatus = status;
            var result = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(File.ReadAllBytes(result.AudioPath), Is.EqualTo(chart.Audio));
            Assert.That((mirrorGets, tjaGets, audioGets, manifests, forbidden), Is.EqualTo((2, 2, 2, 1, 0)), "Each file once from each root.");
        }

        [Test]
        public void AFileTheMirrorSendsWrongComesFromTheCanonicalRoot()
        {
            UseMirror();
            corruptMirror = true;
            var result = Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(File.ReadAllBytes(result.AudioPath), Is.EqualTo(chart.Audio));
            Assert.That(TjaParser.Parse(result.Tja, "Oni").Level, Is.EqualTo(8));
            Assert.That((mirrorGets, tjaGets, audioGets), Is.EqualTo((2, 2, 2)));
        }

        [Test]
        public void AFileNeitherRootGivesIsNotKept()
        {
            UseMirror();
            corruptMirror = true; corrupt = true;
            Assert.That(Assert.Throws<OnlineException>(() => Run(() => client.PrepareAsync(client.Charts[0]))).Message, Is.EqualTo("DOWNLOAD_INTEGRITY_FAILED"));
            Assert.That((mirrorGets, tjaGets), Is.EqualTo((1, 2)), "The canonical root is tried once, not again and again.");
            string objects = Path.Combine(cache, "objects");
            Assert.That(Directory.Exists(objects) ? Directory.GetFiles(objects, "*", SearchOption.AllDirectories) : new string[0], Is.Empty);
        }
    }
}

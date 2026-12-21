using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>OnlineClient against the local fixture API, after OurTaikoPlayer's tests/fanmade/client.cpp.</summary>
    public sealed class OnlineClientTests
    {
        OnlineFixture fixture;
        OnlineClient client;
        string cache;
        OnlineFixture.Chart first, second;

        [SetUp]
        public void SetUp()
        {
            fixture = new OnlineFixture();
            first = new OnlineFixture.Chart { Title = "First", Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja()), Audio = new byte[] { 1, 2, 3, 4 }, Categories = new[] { "game", "pop" } };
            second = new OnlineFixture.Chart { Title = "Second", Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja("Hard")), Audio = new byte[] { 5, 6 }, Categories = new[] { "pop" } };
            second.Difficulties[0] = ("Hard", 5, "");
            fixture.Charts.Add(first); fixture.Charts.Add(second);
            cache = Path.Combine(Path.GetTempPath(), "ourtaiko-fanmade-" + Guid.NewGuid().ToString("N"));
            client = new OnlineClient(cache);
        }

        [TearDown]
        public void TearDown()
        {
            client.Dispose();
            fixture.Dispose();
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
        }

        /// <summary>
        /// Runs the body on the thread pool and waits for it, as the overload below does: the client's
        /// awaits must not resume on the blocked Editor main thread.
        /// </summary>
        static void Run(Func<Task> body) => Task.Run(body).GetAwaiter().GetResult();
        static T Run<T>(Func<Task<T>> body) => Task.Run(body).GetAwaiter().GetResult();

        /// <summary>The song list, and unless a guest, don signed in to 1P's seat with its OurTaiko account.</summary>
        OnlineEndpoint Connect(bool guest)
        {
            var endpoint = client.Add(fixture.Server());
            Run(() => fixture.ConnectAsync(client, endpoint, guest ? null : "don"));
            return endpoint;
        }

        [Test]
        public void GuestLoadsEveryCategoryAsOneFlatListWithoutSigningIn()
        {
            var endpoint = Connect(guest: true);
            Assert.That(endpoint.IsConnected, Is.True);
            Assert.That(endpoint.IsAuthenticated, Is.False);
            Assert.That(fixture.Requests, Is.EquivalentTo(new[] { "GET /api/v2/game/catalog" }));
            Assert.That(fixture.Downloads, Is.Zero);
            Assert.That(client.Add(fixture.Server()), Is.SameAs(endpoint), "A connected endpoint is reused.");
            // First is in both categories but listed once, under the first category.
            Assert.That(client.Charts.Select(c => c.Title), Is.EqualTo(new[] { "First", "Second" }));
            Assert.That(client.Charts[0].Genre, Is.EqualTo("GAME"));
            Assert.That(client.Charts[1].Genre, Is.EqualTo("J-POP"));
            Assert.That(endpoint.ChartCount, Is.EqualTo(2));
            // Each category keeps its own list for its song-select folder; First is in both.
            Assert.That(client.Categories.Select(c => c.Title), Is.EqualTo(new[] { "Game", "Pop" }));
            Assert.That(client.Categories[0].ChartIds, Is.EqualTo(new[] { first.Id }));
            Assert.That(client.Categories[1].ChartIds, Is.EqualTo(new[] { first.Id, second.Id }));
            Assert.That(client.Categories[1].ServerName, Is.EqualTo("Fixture"));
            var info = client.Charts[0].ToSongInfo("en");
            Assert.That(info.Title, Is.EqualTo("First"));
            Assert.That(info.Course(Difficulty.Oni).Level, Is.EqualTo(8));
        }

        [Test]
        public void SigningInLoadsTheAccountsBestScores()
        {
            fixture.AddAccountScore("don", first, "Oni", 500000);
            fixture.AddAccountScore("don", first, "Oni", 700000);
            fixture.AddAccountScore("other", first, "Oni", 900000);
            var endpoint = Connect(guest: false);
            Assert.That(endpoint.IsAuthenticated, Is.True);
            Assert.That(endpoint.Seats[0].Nickname, Is.EqualTo("DON"));
            Assert.That(client.Best(client.Charts[0], (int)Difficulty.Oni).Score, Is.EqualTo(700000));
            Assert.That(client.Best(client.Charts[0], (int)Difficulty.Hard), Is.Null);
            Assert.That(fixture.Requests, Is.EquivalentTo(new[]
            {
                "GET /api/v2/game/catalog", "POST /api/v1/game/account/login", "POST /api/v1/game/tokens",
                "GET /api/v2/game/scores", "GET /api/v2/game/playlists",
            }));
        }

        [Test]
        public void SnapshotPreservesFolderOrderEmptyFoldersAndSongOrder()
        {
            fixture.Categories.Insert(0, ("empty", "Empty", "GAME"));
            fixture.Charts.Reverse(); // Global API order differs from category order.
            Connect(guest: true);
            Assert.That(client.Categories.Select(c => c.Id), Is.EqualTo(new[] { "empty", "game", "pop" }));
            Assert.That(client.Categories[0].ChartIds, Is.Empty);
            Assert.That(client.Categories[2].ChartIds, Is.EqualTo(new[] { second.Id, first.Id }));
            Assert.That(client.Charts.Select(c => c.Id), Is.EqualTo(new[] { first.Id, second.Id }));
        }

        [Test]
        public void PlaylistsOfNumericChartIdsFollowTheCatalog()
        {
            first.Id = "1617"; second.Id = "2973";
            fixture.ChangeBootstrap = reply => reply["playlists"] = new JArray
            {
                new JObject { ["id"] = "daily", ["title"] = "Daily Challenge", ["genre"] = "バラエティー", ["kind"] = "system", ["owner"] = "",
                    ["chartIds"] = new JArray(2973L, 99L, 1617L) },
            };
            Connect(guest: true);
            Assert.That(client.Playlists.Single().ChartIds, Is.EqualTo(new[] { "2973", "1617" }));
        }

        [Test]
        public void PlaylistsListTheirPlayableCatalogChartsInOrder()
        {
            Connect(guest: true);
            Assert.That(client.Playlists, Is.Empty); // A server without playlists omits the field.
            fixture.ChangeBootstrap = reply => reply["playlists"] = new JArray
            {
                new JObject { ["id"] = "mine", ["title"] = "Mine", ["genre"] = "VOCALOID", ["kind"] = "owned", ["owner"] = "DON",
                    ["chartIds"] = new JArray(second.Id, "not-in-the-catalog", first.Id, second.Id) },
                new JObject { ["id"] = "unplayable", ["title"] = "Unplayable", ["genre"] = "GAME", ["kind"] = "favorite", ["owner"] = "KATSU",
                    ["chartIds"] = new JArray("not-in-the-catalog") },
                new JObject { ["id"] = "daily", ["title"] = "Daily Challenge", ["genre"] = "VARIETY", ["kind"] = "system", ["owner"] = "",
                    ["titleTranslations"] = new JObject { ["ja"] = "今日の課題", ["zh"] = " ", ["ko"] = 1 }, ["chartIds"] = new JArray(first.Id) },
            };
            Run(() => client.LoadCatalogAsync(client.Endpoints[0]));
            Assert.That(client.Playlists.Select(p => (p.Name.In("en"), p.Name.In("ja"), p.Name.In("zh"))), Is.EqualTo(new[]
            {
                ("Mine", "Mine", "Mine"), ("Daily Challenge", "今日の課題", "Daily Challenge"),
            }), "A name the server gives no translation of stays as it is.");
            Assert.That(client.Playlists.Select(p => (p.Id, p.Title, p.Genre, p.Kind, p.Owner, p.ServerName)), Is.EqualTo(new[]
            {
                ("mine", "Mine", "VOCALOID", "owned", "DON", "Fixture"), ("daily", "Daily Challenge", "VARIETY", "system", "", "Fixture"),
            }));
            Assert.That(client.Playlists[0].ChartIds, Is.EqualTo(new[] { second.Id, first.Id }));
            Assert.That(client.Categories.Select(c => c.Title), Is.EqualTo(new[] { "Game", "Pop" }));
            Assert.That(client.Playlists[0].Cover, Is.Null);

            // A cover is a verified download kept in the object cache. Version 2 names it by its
            // path under the distribution root, with its hash and size beside it (always WebP).
            byte[] picture = { 1, 2, 3, 4, 5 };
            int served = 0;
            fixture.CustomRequest = context =>
            {
                if (context.Request.Url.AbsolutePath != "/fanmade/cover.webp") return false;
                served++;
                if (context.Request.Url.Query.Length > 0) context.Response.StatusCode = 400;
                context.Response.ContentLength64 = picture.Length;
                context.Response.OutputStream.Write(picture, 0, picture.Length);
                context.Response.Close();
                return true;
            };
            JObject Playlist(string hash, long size, string path = "fanmade/cover.webp") => new JObject
            {
                ["id"] = "mine", ["title"] = "Mine", ["genre"] = "GAME", ["kind"] = "owned", ["owner"] = "", ["chartIds"] = new JArray(first.Id),
                ["songListCoverPath"] = path, ["songListCoverSha256"] = hash, ["songListCoverSize"] = size,
            };
            fixture.ChangeBootstrap = reply => reply["playlists"] = new JArray(Playlist(OnlineFixture.Sha(picture), picture.Length));
            Run(() => client.LoadCatalogAsync(client.Endpoints[0]));
            Assert.That(client.Playlists[0].Cover.ContentType, Is.EqualTo("image/webp"));
            Assert.That(served, Is.Zero, "Connecting does not download pictures.");
            Assert.That(Run(() => client.PlaylistCoverAsync(client.Playlists[0])), Is.EqualTo(picture));
            Assert.That(Run(() => client.PlaylistCoverAsync(client.Playlists[0])), Is.EqualTo(picture));
            Assert.That(served, Is.EqualTo(1));
            fixture.ChangeBootstrap = reply => reply["playlists"] = new JArray(Playlist(new string('0', 64), picture.Length));
            Run(() => client.LoadCatalogAsync(client.Endpoints[0]));
            Assert.That(Assert.Throws<OnlineException>(() => Run(() => client.PlaylistCoverAsync(client.Playlists[0]))).Message, Is.EqualTo("DOWNLOAD_INTEGRITY_FAILED"));
            // No path (or an empty one): no cover.
            var bare = Playlist(OnlineFixture.Sha(picture), 5); bare.Remove("songListCoverPath");
            fixture.ChangeBootstrap = reply => reply["playlists"] = new JArray(bare);
            Run(() => client.LoadCatalogAsync(client.Endpoints[0]));
            Assert.That(client.Playlists[0].Cover, Is.Null);
            foreach (var (bad, code) in new[]
            {
                (Playlist("xyz", 5), "RESOURCE_METADATA_INVALID"), (Playlist(OnlineFixture.Sha(picture), 0), "RESOURCE_METADATA_INVALID"),
                (Playlist(OnlineFixture.Sha(picture), OnlinePlaylist.MaxCoverBytes + 1), "RESOURCE_METADATA_INVALID"),
                // A path is under the root: never an address, a query or a way out of it.
                (Playlist(OnlineFixture.Sha(picture), 5, "http://example.com/cover.webp"), "RESOURCE_PATH_INVALID"),
                (Playlist(OnlineFixture.Sha(picture), 5, "/fanmade/cover.webp"), "RESOURCE_PATH_INVALID"),
                (Playlist(OnlineFixture.Sha(picture), 5, "fanmade/../cover.webp"), "RESOURCE_PATH_INVALID"),
                (Playlist(OnlineFixture.Sha(picture), 5, "fanmade/cover.webp?v=1"), "RESOURCE_PATH_INVALID"),
            })
            {
                fixture.ChangeBootstrap = reply => reply["playlists"] = new JArray(bad);
                Assert.That(Assert.Throws<OnlineException>(() => Run(() => client.LoadCatalogAsync(client.Endpoints[0]))).Message, Is.EqualTo(code));
            }

            foreach (var broken in new JToken[]
            {
                new JObject(),
                new JArray(new JObject { ["id"] = "x", ["title"] = "X", ["genre"] = "", ["kind"] = "owned", ["owner"] = "" }),
                new JArray(new JObject { ["id"] = "x", ["title"] = "X", ["genre"] = "", ["kind"] = "owned", ["owner"] = "", ["chartIds"] = new JArray(1.5) }),
            })
            {
                fixture.ChangeBootstrap = reply => reply["playlists"] = broken;
                var error = Assert.Throws<OnlineException>(() => Run(() => client.LoadCatalogAsync(client.Endpoints[0])));
                Assert.That(error.Message, Is.EqualTo("API_PLAYLIST_INVALID"));
            }
        }

        [Test]
        public void LargeCatalogStillUsesOneRequestWithoutDownloadingResources()
        {
            for (int i = 0; i < 3000; i++)
                fixture.Charts.Add(new OnlineFixture.Chart { Categories = new[] { "game", "pop" } });
            Connect(guest: true);
            Assert.That(client.Charts.Count, Is.EqualTo(3002));
            Assert.That(client.Categories[0].ChartIds.Count, Is.EqualTo(3001));
            Assert.That(client.Categories[1].ChartIds.Count, Is.EqualTo(3002));
            Assert.That(fixture.Requests, Is.EquivalentTo(new[] { "GET /api/v2/game/catalog" }));
            Assert.That(fixture.Downloads, Is.Zero);
        }

        [TestCase("missing-charts", "API_BOOTSTRAP_INVALID")]
        [TestCase("duplicate-chart", "API_BOOTSTRAP_INVALID")]
        [TestCase("wrong-total", "API_BOOTSTRAP_INVALID")]
        [TestCase("unknown-category", "API_CATEGORY_INVALID")]
        [TestCase("duplicate-membership", "API_CATEGORY_INVALID")]
        [TestCase("missing-membership", "API_CATEGORY_INVALID")]
        [TestCase("wrong-category-count", "API_CATEGORY_INVALID")]
        public void InvalidSnapshotIsNotPublishedOrRetriedThroughDeprecatedRoutes(string fault, string code)
        {
            fixture.ChangeBootstrap = snapshot =>
            {
                var charts = (JArray)snapshot["charts"];
                switch (fault)
                {
                    case "missing-charts": snapshot.Remove("charts"); break;
                    case "duplicate-chart": charts[1] = charts[0].DeepClone(); break;
                    case "wrong-total": snapshot["chartCount"] = 999; break;
                    case "unknown-category": charts[0]["categoryIds"] = new JArray("unknown"); break;
                    case "duplicate-membership": charts[0]["categoryIds"] = new JArray("game", "game"); break;
                    case "missing-membership": ((JObject)charts[0]).Remove("categoryIds"); break;
                    case "wrong-category-count": snapshot["categories"][0]["chartCount"] = 999; break;
                }
            };
            var endpoint = client.Add(fixture.Server());
            var error = Assert.Throws<OnlineException>(() => Run(() => client.LoadCatalogAsync(endpoint)));
            Assert.That(error.Message, Is.EqualTo(code));
            Assert.That(endpoint.IsConnected, Is.False);
            Assert.That(client.Charts, Is.Empty);
            Assert.That(client.Categories, Is.Empty);
            Assert.That(fixture.Requests, Is.EquivalentTo(new[] { "GET /api/v2/game/catalog" }));
        }

        [TestCase(0)]
        [TestCase(3)]
        public void ClearStatusSurvivesBootstrapSubmissionAndResponse(int clearStatus)
        {
            fixture.AddAccountScore("don", first, "Oni", 700000, clearStatus);
            Connect(guest: false);
            var chart = client.Charts[0];
            Assert.That(client.Best(chart, (int)Difficulty.Oni).ClearStatus, Is.EqualTo(clearStatus));
            Assert.That(client.Submit(chart, (int)Difficulty.Oni,
                new OnlineScore { Score = 800000, Good = 100, Bad = 10, ClearStatus = clearStatus }), Is.True);
            Run(() => client.WaitForUploadsAsync());
            Assert.That(fixture.AcceptedScores.TryDequeue(out var body), Is.True);
            Assert.That(body["ClearStatus"]?.Type, Is.EqualTo(JTokenType.Integer));
            Assert.That((int)body["ClearStatus"], Is.EqualTo(clearStatus));
            Assert.That(client.Best(chart, (int)Difficulty.Oni).ClearStatus, Is.EqualTo(clearStatus));
        }

        /// <summary>Ad-Libs as "adlib": [良, 可] and "mines" are sent only when there are any, and read back.</summary>
        [Test]
        public void AdLibAndMineCountsAreSentOnlyWhenThereAreAny()
        {
            Connect(guest: false);
            var chart = client.Charts[0];
            Assert.That(client.Submit(chart, (int)Difficulty.Oni, new OnlineScore { Score = 1000, Good = 10 }), Is.True);
            Run(() => client.WaitForUploadsAsync());
            Assert.That(fixture.AcceptedScores.TryDequeue(out var plain), Is.True);
            Assert.That(plain.ContainsKey("adlib") || plain.ContainsKey("mines"), Is.False);

            Assert.That(client.Submit(chart, (int)Difficulty.Oni,
                new OnlineScore { Score = 900000, Good = 10, AdLibGood = 3, AdLibOk = 1, Mines = 2 }), Is.True);
            Run(() => client.WaitForUploadsAsync());
            Assert.That(fixture.AcceptedScores.TryDequeue(out var body), Is.True);
            Assert.That(body["adlib"].ToObject<long[]>(), Is.EqualTo(new long[] { 3, 1 }));
            Assert.That((long)body["mines"], Is.EqualTo(2));
            var best = client.Best(chart, (int)Difficulty.Oni);
            Assert.That((best.AdLibGood, best.AdLibOk, best.Mines), Is.EqualTo((3L, 1L, 2L)));
        }

        /// <summary>
        /// The game sends the counts and no score: the server works the score out by the block's
        /// scoring (its "score" field is deprecated) and answers with it and its rank.
        /// </summary>
        [Test]
        public void AnUploadCarriesNoScoreAndTheServersScoreAndRankComeBack()
        {
            Connect(guest: false);
            var chart = client.Charts[0];
            Assert.That(client.Submit(chart, (int)Difficulty.Oni,
                new OnlineScore { Score = 999999, Good = 2, Ok = 1, Drumroll = 3, MaxCombo = 3 }), Is.True);
            Run(() => client.WaitForUploadsAsync());
            Assert.That(fixture.AcceptedScores.TryDequeue(out var body), Is.True);
            Assert.That(body.ContainsKey("score"), Is.False, "The play's own score is not sent.");
            Assert.That(((long)body["good"], (long)body["ok"], (long)body["drumroll"]), Is.EqualTo((2L, 1L, 3L)));
            var best = client.Best(chart, (int)Difficulty.Oni);
            // Four notes: 良 250000, 可 125000, a long-note hit 100; the kiwami line is 1000000.
            Assert.That(best.Score, Is.EqualTo(2 * 250000 + 125000 + 3 * 100));
            Assert.That(best.ScoreRank, Is.EqualTo(ScoreRank.BronzeSui), "62.53% of the line.");
        }

        /// <summary>A score as the servers answer with it, with "scoreRank" as given (null: left out).</summary>
        static OnlineScore WithRank(string rank)
        {
            var score = JObject.Parse("{\"id\":\"s\",\"songId\":\"song\",\"course\":\"Oni\",\"side\":\"single\",\"good\":1,\"ok\":0,\"bad\":0,"
                + "\"score\":1000,\"drumroll\":0,\"max_combo\":1,\"ClearStatus\":0}");
            if (rank != null) score["scoreRank"] = JToken.Parse(rank);
            return OnlineScore.From(score);
        }

        [TestCase("0", ScoreRank.None)]
        [TestCase("1", ScoreRank.WhiteSui)]
        [TestCase("6", ScoreRank.PurpleMiyabi)]
        [TestCase("7", ScoreRank.Kiwami)]
        public void AScoresRankIsTheServers(string rank, ScoreRank expected)
            => Assert.That(WithRank(rank).ScoreRank, Is.EqualTo(expected));

        /// <summary>
        /// No rank (a server from before ranks, or a chart replaced since) or one that is not a
        /// rank: none, never a guess.
        /// </summary>
        [TestCase(null)]
        [TestCase("8")]
        [TestCase("2.5")]
        [TestCase("\"3\"")]
        public void AMissingOrInvalidRankIsNone(string rank)
            => Assert.That(WithRank(rank).ScoreRank, Is.Null);

        [Test]
        public void AnUnreachableServerReportsANetworkCode()
        {
            var endpoint = client.Add(new ServerConfig { name = "Down", baseUrl = "http://127.0.0.1:9" });
            var error = Assert.Throws<OnlineException>(() => Run(() => client.LoadCatalogAsync(endpoint)));
            Assert.That(error.Message, Does.StartWith("NETWORK_"));
            var invalid = client.Add(new ServerConfig { name = "Bad", baseUrl = "ftp://example.com" });
            Assert.That(Assert.Throws<OnlineException>(() => Run(() => client.LoadCatalogAsync(invalid))).Message, Is.EqualTo("SERVER_URL_INVALID"));
        }

        [Test]
        public void PrepareDownloadsVerifiesCachesAndRepairsFiles()
        {
            Connect(guest: true);
            var chart = client.Charts[0];
            var (play, audio, prepared) = Run(() => client.PrepareAsync(chart));
            Assert.That(fixture.Downloads, Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(audio), Is.EqualTo(first.Audio));
            Assert.That(fixture.Requests.Where(r => r.StartsWith("GET /files/")).ToArray(), Has.Length.EqualTo(2), "Files come from the signed links.");
            Assert.That(play, Does.Contain("TITLE:First\n"));
            Assert.That(play, Does.Contain("TITLEJA:First JA\n"));
            Assert.That(play, Does.Contain("WAVE:audio.ogg\n"));
            Assert.That(play, Does.Contain("COURSE:Oni\nLEVEL:8\n"));
            Assert.That(play, Does.Not.Contain("Original Title"));
            Assert.That(TjaParser.Parse(play, "Oni").Title, Is.EqualTo("First"));

            // Objects are keyed by content hash alone, with short paths (Windows' MAX_PATH), and
            // the playable TJA never reaches the disk.
            string hash = OnlineFixture.Sha(first.Audio);
            Assert.That(audio, Is.EqualTo(Path.Combine(Path.GetFullPath(cache), "objects", hash.Substring(0, 2), hash)));
            Assert.That(Directory.GetFiles(cache, "*", SearchOption.AllDirectories).Select(f => f.Substring(cache.Length)).Max(f => f.Length), Is.LessThanOrEqualTo(80));
            Assert.That(Directory.GetFiles(Path.Combine(cache, "objects"), "*", SearchOption.AllDirectories), Has.Length.EqualTo(2));

            // A cache hit downloads nothing; a damaged object is fetched again.
            Run(() => client.PrepareAsync(chart));
            Assert.That(fixture.Downloads, Is.EqualTo(2));
            File.WriteAllBytes(audio, new byte[] { 9 });
            Run(() => client.PrepareAsync(chart));
            Assert.That(fixture.Downloads, Is.EqualTo(3));
            Assert.That(File.ReadAllBytes(audio), Is.EqualTo(first.Audio));

            // Another client of the same server reuses the verified objects.
            using var other = new OnlineClient(cache, Path.Combine(cache, "other.sqlite3"));
            var guest = other.Add(fixture.Server());
            Run(() => other.LoadCatalogAsync(guest));
            Assert.That(Run(() => other.PrepareAsync(other.Charts[0])).AudioPath, Is.EqualTo(audio));
            Assert.That(fixture.Downloads, Is.EqualTo(3));
        }

        [TestCase(0.375)]
        [TestCase(-0.625)]
        public void PrepareUsesLatestApiOffsetWithoutChangingCachedFiles(double offset)
        {
            first.Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja().Replace("OFFSET:0", "OFFSET:1.25"));
            first.Offset = 0.125;
            Connect(guest: true);
            var listed = client.Charts[0];
            var initial = Run(() => client.PrepareAsync(listed));
            Assert.That(TjaParser.Parse(initial.Tja, "Oni").Notes[0].Time, Is.EqualTo(-0.125).Within(1e-9));

            // Only the database metadata changes: the file bytes and hashes stay the same.
            first.Offset = offset;
            var prepared = Run(() => client.PrepareAsync(listed));
            var parsed = TjaParser.Parse(prepared.Tja, "Oni");
            Assert.That(prepared.Chart.Offset, Is.EqualTo(offset));
            Assert.That(parsed.Offset, Is.EqualTo(offset));
            Assert.That(parsed.Notes[0].Time, Is.EqualTo(-offset).Within(1e-9));
            Assert.That(fixture.Downloads, Is.EqualTo(2), "Metadata changes must reuse verified file objects.");
            string hash = OnlineFixture.Sha(first.Tja);
            string original = Path.Combine(cache, "objects", hash.Substring(0, 2), hash);
            Assert.That(File.ReadAllBytes(original), Is.EqualTo(first.Tja), "The hash-verified TJA stays intact.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApiOffsetOverridesGlobalAndCourseHeadersForEveryPlayer(bool paired)
        {
            var value = new OnlineFixture.Chart { Offset = -0.375 };
            value.Difficulties = paired
                ? new System.Collections.Generic.List<(string, int, string)> { ("Oni", 9, "P1"), ("Oni", 8, "P2") }
                : new System.Collections.Generic.List<(string, int, string)> { ("Hard", 4, ""), ("Oni", 9, "") };
            var chart = OnlineChart.From(value.ToJson(), "server");
            string original = paired
                ? "BPM:150\nOFFSET:2\nCOURSE:Oni\noffset:3\n#START P1\n1,\n#END\nOFFSET:4\n#START P2\n2,\n#END\n"
                : "BPM:150\nOFFSET:2\nCOURSE:Hard\noffset:3\n#START\n1,\n#END\nCOURSE:Oni\nOFFSET:4\n#START\n2,\n#END\n";
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                string play = PlayableTja.Build(original, chart);
                Assert.That(play, Does.Contain("OFFSET:-0.375\n"));
                Assert.That(play.Split('\n').Count(line => line.StartsWith("OFFSET:", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(1));
                foreach (var block in chart.Blocks)
                {
                    var parsed = TjaParser.Parse(play, block.Course, block.Side);
                    Assert.That(parsed.Offset, Is.EqualTo(-0.375));
                    Assert.That(parsed.Notes[0].Time, Is.EqualTo(0.375).Within(1e-9));
                }
            }
            finally { CultureInfo.CurrentCulture = previous; }
        }

        [Test]
        public void ApiOffsetMustBePresentAndFinite()
        {
            var value = first.ToJson();
            foreach (var invalid in new JToken[] { JValue.CreateNull(), new JValue("0.5"), new JValue(true),
                new JValue(double.NaN), new JValue(double.PositiveInfinity), new JValue(double.NegativeInfinity) })
            {
                value["offset"] = invalid;
                Assert.That(Assert.Throws<OnlineException>(() => OnlineChart.From(value, "server")).Message, Is.EqualTo("API_METADATA_INVALID"));
            }
            value.Remove("offset");
            Assert.That(Assert.Throws<OnlineException>(() => OnlineChart.From(value, "server")).Message, Is.EqualTo("API_METADATA_INVALID"));
        }

        [Test]
        public void PrepareTakesTheAuthorsReplacedFilesAndReportsProgress()
        {
            Connect(guest: true);
            var listed = client.Charts[0];
            first.Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja("Oni", 2));
            first.Title = "First v2";
            DownloadProgress last = null;
            int updates = 0;
            var (play, _, prepared) = Run(() => client.PrepareAsync(listed, progress: p => { last = p; updates++; }));
            Assert.That(prepared.BlocksKey, Is.Not.EqualTo(listed.BlocksKey), "the replaced TJA's blocks have new content hashes");
            Assert.That(prepared.Title, Is.EqualTo("First v2"));
            Assert.That(client.Charts[0].BlocksKey, Is.EqualTo(prepared.BlocksKey), "The catalog entry follows the replaced files.");
            Assert.That(TjaParser.Parse(play, "Oni").Notes.Count, Is.EqualTo(8));
            Assert.That(last.Step, Is.EqualTo(DownloadProgress.Stage.Ready));
            Assert.That(last.Audio.Status, Is.EqualTo(FileProgress.State.Complete));
            Assert.That(updates, Is.GreaterThan(4));
        }

        [Test]
        public void AnExpiredSessionIsTradedForAgain()
        {
            Connect(guest: false);
            fixture.ExpireSessions();
            Run(() => client.PrepareAsync(client.Charts[0]));
            Assert.That(fixture.Requests.Count(r => r == "POST /api/v1/game/tokens"), Is.EqualTo(2));
            Assert.That(fixture.Requests.Count(r => r == "POST /api/v1/game/account/login"), Is.EqualTo(1), "The password is not asked for again.");
        }

        [Test]
        public void ScoresQueueRetryWithTheSameKeyAndCarryTheReplay()
        {
            var endpoint = Connect(guest: false);
            var chart = client.Charts[0];
            fixture.ScoreFailures.Enqueue(503);
            var record = new PlayRecord { AudioOffsetMs = 12, VisualOffsetMs = -3 };
            record.Inputs.Add((100.5, 1)); record.Inputs.Add((100.5, 3)); record.Inputs.Add((-20, 0));
            Assert.That(client.Submit(chart, (int)Difficulty.Oni, new OnlineScore { Good = 3, MaxCombo = 3, ClearStatus = 3 }, record), Is.True);
            Run(() => client.WaitForUploadsAsync());
            Assert.That(client.PendingCount(endpoint), Is.EqualTo(1), "A temporary failure keeps the queued request.");
            string queued = client.UploadQueue.Pending(endpoint.AccountId)[0].Body;

            client.RetryNow();
            Run(() => client.WaitForUploadsAsync());
            Assert.That(client.PendingCount(endpoint), Is.EqualTo(0));
            Assert.That(fixture.AcceptedScores.TryDequeue(out var body), Is.True);
            Assert.That(body.ToString(Newtonsoft.Json.Formatting.None), Is.EqualTo(queued), "Retries send the original body.");
            Assert.That((long)body["difficultyId"], Is.EqualTo(first.BlockId("Oni")));
            Assert.That(body.ContainsKey("songId") || body.ContainsKey("difficulty"), Is.False, "The block alone names what was played.");
            Assert.That((long)body["max_combo"], Is.EqualTo(3));
            Assert.That((int)body["ClearStatus"], Is.EqualTo(3));
            var replay = (JObject)body["replay_data"];
            Assert.That((int)replay["version"], Is.EqualTo(2));
            Assert.That((int)replay["audio_offset_ms"], Is.EqualTo(12));
            Assert.That(replay["inputs"].ToString(Newtonsoft.Json.Formatting.None), Is.EqualTo("[[100.5,1],[100.5,3],[-20.0,0]]"));
            // Three 良 of four notes, as the server scored them.
            Assert.That(client.Best(chart, (int)Difficulty.Oni).Score, Is.EqualTo(750000));
        }

        [Test]
        public void APermanentRefusalIsKeptAsRejected()
        {
            var endpoint = Connect(guest: false);
            fixture.ScoreFailures.Enqueue(409);
            client.Submit(client.Charts[0], (int)Difficulty.Oni, new OnlineScore { Score = 1 });
            Run(() => client.WaitForUploadsAsync());
            Assert.That(client.PendingCount(endpoint), Is.Zero);
            Assert.That(client.UploadQueue.RejectedCount(endpoint.AccountId), Is.EqualTo(1));
        }

        [Test]
        public void GuestsNeverQueueAndScoresNameTheBlockThatWasPlayed()
        {
            Connect(guest: true);
            Assert.That(client.Submit(client.Charts[0], (int)Difficulty.Oni, new OnlineScore()), Is.False, "Guests never queue scores.");

            client.Reset();
            first.Difficulties[0] = ("Oni", 8, "P1");
            first.Difficulties.Add(("Oni", 7, "P2"));
            first.Tja = Encoding.UTF8.GetBytes("BPM:120\nCOURSE:Oni\n#START P1\n1,\n#END\n#START P2\n2,\n#END\n");
            Connect(guest: false);
            // Single play of a course without a single block reads its 1P block.
            Assert.That(client.Submit(client.Charts[0], (int)Difficulty.Oni, new OnlineScore { Good = 1, MaxCombo = 1 }), Is.True);
            Run(() => client.WaitForUploadsAsync());
            Assert.That(fixture.AcceptedScores.TryDequeue(out var body), Is.True);
            Assert.That((long)body["difficultyId"], Is.EqualTo(first.BlockId("Oni", "P1")));
            // The 1P block's one note, scored by the server: a 良 is the whole million.
            Assert.That(client.Best(client.Charts[0], (int)Difficulty.Oni).Score, Is.EqualTo(1000000));
            Assert.That(body["replay_data"].Type, Is.EqualTo(JTokenType.Null), "Every score carries replay_data.");
            Assert.That(body.ContainsKey("versionId"), Is.False);
        }

        [Test]
        public void GzippedApiRepliesAreUnpacked()
        {
            fixture.Gzip = true;
            fixture.AddAccountScore("don", first, "Oni", 600000);
            Connect(guest: false);
            Assert.That(client.Charts.Select(c => c.Title), Is.EquivalentTo(new[] { "First", "Second" }));
            Assert.That(client.Best(client.Charts.Single(c => c.Title == "First"), (int)Difficulty.Oni).Score, Is.EqualTo(600000));
            Assert.That(fixture.GzippedReplies, Is.GreaterThanOrEqualTo(3), "Catalog, scores and playlists came packed.");
        }

        [Test]
        public void BestPrefersAScoreOfTheCurrentFiles()
        {
            fixture.AddAccountScore("don", first, "Oni", 9000, latest: false);
            fixture.AddAccountScore("don", second, "Hard", 7000, latest: false);
            fixture.AddAccountScore("don", second, "Hard", 4000);
            fixture.AddAccountScore("don", second, "Hard", 8000, latest: false);
            fixture.AddAccountScore("don", second, "Hard", 3000);
            Connect(guest: false);
            Assert.That(client.Best(client.Charts.Single(c => c.Title == "First"), (int)Difficulty.Oni).Score, Is.EqualTo(9000), "Only older plays: the best of them.");
            Assert.That(client.Best(client.Charts.Single(c => c.Title == "Second"), (int)Difficulty.Hard).Score, Is.EqualTo(4000));
        }

        [TestCase("chartSlotVersion")]
        [TestCase("resourceDownloadVersion")]
        [TestCase("scoreReplayVersion")]
        public void AServerWithoutTheCurrentProtocolIsRefused(string capability)
        {
            fixture.Protocol.Remove(capability);
            var endpoint = client.Add(fixture.Server());
            var error = Assert.Throws<OnlineException>(() => Run(() => client.LoadCatalogAsync(endpoint)));
            Assert.That(error.Message, Is.EqualTo("SERVER_PROTOCOL_UNSUPPORTED"));
            Assert.That(endpoint.IsConnected, Is.False);
            Assert.That(client.Charts, Is.Empty);
        }

        [Test]
        public void PlayableTjaKeepsTheApiCourses()
        {
            var chart = OnlineChart.From(new OnlineFixture.Chart
            {
                Title = "Blocks", AudioName = "x.MP3",
                Difficulties = new System.Collections.Generic.List<(string, int, string)> { ("Hard", 4, ""), ("Oni", 9, "") },
            }.ToJson(), "server");
            string original = "TITLE:Old\nBPM:150\nCOURSE:Easy\nLEVEL:1\n#START\n1,\n#END\nCOURSE:Hard\nLEVEL:2\nSCOREINIT:1000\n#START\n2,\n#END\n"
                + "COURSE:Oni\n#START\n3,\n#END\n";
            string play = PlayableTja.Build(original, chart);
            Assert.That(play, Does.StartWith("MAKER:Tester\nTITLE:Blocks\nSUBTITLE:\nTITLEJA:Blocks JA\nWAVE:audio.mp3\n"));
            Assert.That(play, Does.Not.Contain("COURSE:Easy"));
            Assert.That(play, Does.Contain("COURSE:Hard\nLEVEL:4\nBPM:150\nSCOREINIT:1000\n#START\n2,\n#END\n"));
            Assert.That(play, Does.Contain("COURSE:Oni\nLEVEL:9\nBPM:150\n#START\n3,\n#END\n"));
            Assert.Throws<OnlineException>(() => PlayableTja.Build("COURSE:Hard\n#START\n1,\n#END\n", chart), "TJA_BLOCK_MISMATCH");

            var pair = OnlineChart.From(new OnlineFixture.Chart
            {
                Title = "Pair", Difficulties = new System.Collections.Generic.List<(string, int, string)> { ("Oni", 9, "P1"), ("Oni", 8, "P2") },
            }.ToJson(), "server");
            // The copy keeps every listed block with its #START player; the parser reads the side asked for.
            string pairTja = "BPM:150\nCOURSE:Oni\nSTYLE:Double\n#START P1\n3,\n#END\n#START P2\n4,\n#END\n";
            play = PlayableTja.Build(pairTja, pair);
            Assert.That(play, Does.Contain("COURSE:Oni\nLEVEL:9\nBPM:150\n#START P1\n3,\n#END\n"));
            Assert.That(play, Does.Contain("COURSE:Oni\nLEVEL:8\nBPM:150\n#START P2\n4,\n#END\n"));
            Assert.That(play, Does.Not.Contain("STYLE:"));
            Assert.That(TjaParser.Parse(play, "Oni", "p1").Notes[0].Kind, Is.EqualTo(NoteKind.BigDon));
            Assert.That(TjaParser.Parse(play, "Oni", "p2").Notes[0].Kind, Is.EqualTo(NoteKind.BigKa));

            // All three sides of a course in one file, as official charts have them.
            var mixed = OnlineChart.From(new OnlineFixture.Chart
            {
                Title = "Mixed", Difficulties = new System.Collections.Generic.List<(string, int, string)> { ("Oni", 9, "P1"), ("Oni", 8, "P2"), ("Oni", 7, "") },
            }.ToJson(), "server");
            string mixedTja = "BPM:150\nCOURSE:Oni\n#START\n5,\n#END\n#START P1\n3,\n#END\n#START P2\n4,\n#END\n";
            play = PlayableTja.Build(mixedTja, mixed);
            Assert.That(play, Does.EndWith("COURSE:Oni\nLEVEL:7\nBPM:150\n#START\n5,\n#END\nCOURSE:Oni\nLEVEL:9\nBPM:150\n#START P1\n3,\n#END\nCOURSE:Oni\nLEVEL:8\nBPM:150\n#START P2\n4,\n#END\n"));
            foreach (var (seat, together, level, kind) in new[] { ("p1", true, 9, NoteKind.BigDon), ("p2", true, 8, NoteKind.BigKa),
                ("p1", false, 7, NoteKind.Roll), ("p2", false, 7, NoteKind.Roll) })
            {
                // The parsed block and the score's block id come from the same seat rule.
                var block = mixed.Block(3, seat, together);
                var parsed = TjaParser.Parse(play, block.Course, block.Side);
                Assert.That((parsed.Level, parsed.Notes[0].Kind), Is.EqualTo((level, kind)), seat + (together ? " together" : " alone"));
                Assert.That(block.Level, Is.EqualTo(level));
                Assert.That(SongInfo.Read(play).PlayedBlock(Difficulty.Oni, seat, together).Side, Is.EqualTo(block.Side));
                Assert.That(SongInfo.Read(play).Course(Difficulty.Oni, seat, together).Level, Is.EqualTo(level));
            }
            Assert.That(mixed.Difficulties[3].Side, Is.EqualTo("single"), "the list shows what 1P plays alone");
            Assert.Throws<OnlineException>(() => PlayableTja.Build(pairTja, mixed), "TJA_BLOCK_MISMATCH");

            // A course with only a single block is what both seats read; a 2P-only one is not for the 1P seat.
            Assert.That(chart.Block(3, "p1"), Is.SameAs(chart.Difficulties[3])); Assert.That(chart.Block(3, "p2"), Is.SameAs(chart.Difficulties[3]));
            var only2P = OnlineChart.From(new OnlineFixture.Chart
            {
                Difficulties = new System.Collections.Generic.List<(string, int, string)> { ("Oni", 8, "P2") },
            }.ToJson(), "server");
            Assert.That(only2P.IsPlayable, Is.False); Assert.That(only2P.Block(3, "p1"), Is.Null); Assert.That(only2P.Block(3, "p2").Level, Is.EqualTo(8));
        }

        [Test]
        public void SongInfoComesStraightFromTheApiMetadata()
        {
            var json = new OnlineFixture.Chart
            {
                Title = "Meta", Subtitle = "--Sub", Bpm = 180, DemoStart = 12.5,
                Difficulties = new System.Collections.Generic.List<(string, int, string)> { ("Hard", 4, ""), ("Edit", 10, "") },
            }.ToJson();
            json["subtitleTranslations"] = new JObject { ["ja"] = "++副題" };
            json["difficulties"][1]["branching"] = true;
            var info = OnlineChart.From(json, "server").ToSongInfo("ja");
            Assert.That((info.Title, info.Subtitle, info.Bpm, info.DemoStart), Is.EqualTo(("Meta JA", "副題", 180.0, 12.5)));
            Assert.That(info.Courses().Select(c => (c.Difficulty, c.Course, c.Level)),
                Is.EqualTo(new[] { (Difficulty.Hard, "Hard", 4), (Difficulty.Ura, "Edit", 10) }));
            Assert.That(info.Courses().Select(c => c.IsBranching), Is.EqualTo(new[] { false, true }));
            ((JObject)json["difficulties"][0]).Remove("branching");
            Assert.That(Assert.Throws<OnlineException>(() => OnlineChart.From(json, "server")).Message, Is.EqualTo("API_DIFFICULTY_INVALID"), "branching is required.");
            json["difficulties"][0]["branching"] = false;
            Assert.That(OnlineChart.From(json, "server").ToSongInfo("ko").Title, Is.EqualTo("Meta"), "Missing translations show the original.");

            var keyed = new OnlineFixture.Chart
            {
                Title = "Double", Difficulties = new System.Collections.Generic.List<(string, int, string)> { ("Oni", 9, "P1"), ("Oni", 8, "P2") },
            }.ToJson();
            // One song whatever its sides: single play lists the 1P block of a course without a single one.
            var sided = OnlineChart.From(keyed, "server");
            Assert.That(sided.ToSongInfo("en").Title, Is.EqualTo("Double"));
            Assert.That(sided.ToSongInfo("en").Courses().Select(c => (c.Difficulty, c.Course, c.Level, c.IsBranching)), Is.EqualTo(new[] { (Difficulty.Oni, "Oni", 9, false) }));
            ((JObject)keyed["difficulties"][1])["side"] = "p3";
            Assert.That(Assert.Throws<OnlineException>(() => OnlineChart.From(keyed, "server")).Message, Is.EqualTo("API_DIFFICULTY_INVALID"));

            // Blocks without a side and id (a server from before chart slots) are refused.
            keyed["difficulties"] = new JArray(new JObject { ["course"] = "Oni_1p", ["level"] = 9, ["maker"] = "", ["branching"] = false });
            Assert.Throws<OnlineException>(() => OnlineChart.From(keyed, "server"));
        }

        [Test]
        public void DownloadedChartsRequireValidUtf8()
        {
            Assert.That(PlayableTja.ToUtf8(Encoding.UTF8.GetBytes("テスト中文")), Is.EqualTo("テスト中文"));
            foreach (var bytes in new[] {
                new byte[] { 0xff }, new byte[] { 0xe3, 0x81 },
                new byte[] { 0x83, 0x65, 0x83, 0x58, 0x83, 0x67 } })
            {
                var error = Assert.Throws<OnlineException>(() => PlayableTja.ToUtf8(bytes));
                Assert.That(error.Message, Is.EqualTo("TJA_ENCODING_INVALID"));
            }
        }

        [Test]
        public void ReplayRecordsThatAreTooLongOrInvalidAreSentAsNull()
        {
            var record = new PlayRecord();
            record.Inputs.Add((double.NaN, 1));
            Assert.That(record.ToJson().Type, Is.EqualTo(JTokenType.Null));
            Assert.That(PlayRecord.TypeOf(isKa: true, right: false), Is.EqualTo(0));
            Assert.That(PlayRecord.TypeOf(isKa: false, right: false), Is.EqualTo(1));
            Assert.That(PlayRecord.TypeOf(isKa: false, right: true), Is.EqualTo(2));
            Assert.That(PlayRecord.TypeOf(isKa: true, right: true), Is.EqualTo(3));
        }

        /// <summary>
        /// What a player has of a server (charts, offline cache, queued scores) is kept under the
        /// address the server is known by. Moving its API leaves that address, and so all of it,
        /// where it was.
        /// </summary>
        [Test]
        public void AServerWhoseApiIsElsewhereIsAskedThereAndKeptUnderItsOwnAddress()
        {
            var moved = new ServerConfig { name = "Moved", baseUrl = "https://old.example/", api = fixture.BaseUrl + "/api/v2/sources/fanmade/" };
            var endpoint = client.Add(moved);
            Assert.That(endpoint.HasValidUrl(), Is.True);
            Assert.That(endpoint.Config.Address("/api/v2/game/search?q=a"), Is.EqualTo(fixture.BaseUrl + "/api/v2/sources/fanmade/game/search?q=a"));
            Assert.That(endpoint.Config.ApiRoot, Is.EqualTo(fixture.BaseUrl + "/api/v2/sources/fanmade"));
            string old = OnlineEndpoint.Sha256Hex(System.Text.Encoding.UTF8.GetBytes("https://old.example\n"));
            Assert.That(endpoint.Id, Is.EqualTo(old));
            Assert.That(endpoint.AccountId, Is.EqualTo(old), "Signed out, a seat is the server itself.");

            Run(() => fixture.ConnectAsync(client, endpoint, "don"));
            Assert.That(endpoint.IsConnected, Is.True);
            Assert.That(endpoint.IsAuthenticated, Is.True);
            Assert.That(endpoint.AccountId, Is.EqualTo(OnlineEndpoint.Sha256Hex(System.Text.Encoding.UTF8.GetBytes("https://old.example\nsso:" + endpoint.Seats[0].UserId))));
            var asked = fixture.Requests.Where(r => !r.Contains("/game/account/") && !r.EndsWith(" /api/v1/game/tokens")).ToArray();
            Assert.That(asked, Is.Not.Empty);
            Assert.That(asked, Has.All.Contains(" /api/v2/sources/fanmade/"), "Every request to the server goes under its API address.");
            Assert.That(asked, Does.Contain("GET /api/v2/sources/fanmade/game/catalog"));

            // A server with no API address of its own is asked at its own, as before.
            var own = new ServerConfig { baseUrl = "https://own.example" };
            Assert.That(own.Address("/api/v2/game/catalog"), Is.EqualTo("https://own.example/api/v2/game/catalog"));
            Assert.That(own.ApiRoot, Is.EqualTo("https://own.example/api/v2"));
        }

        /// <summary>
        /// The servers that are sources of one site are loaded with one request and signed in to
        /// with one session, where each alone takes four requests and a session of its own.
        /// </summary>
        [Test]
        public void TheSourcesOfOneSiteAreLoadedAndSignedInToTogether()
        {
            fixture.SiteSources = new[] { "fanmade", "official" };
            fixture.AddAccountScore("don", first, "Oni", 700000);
            var fanmade = client.Add(fixture.Source("fanmade", "https://fanmade.example"));
            var official = client.Add(fixture.Source("official", "https://database.example"));
            var site = new[] { fanmade, official };
            Assert.That(fanmade.Config.SourceId, Is.EqualTo("fanmade"));
            Assert.That(official.Config.site, Is.EqualTo(fixture.BaseUrl));

            var failures = Run(() => client.LoadSiteAsync(site));
            Assert.That(failures, Is.All.Null);
            Assert.That(fixture.Requests, Is.EquivalentTo(new[] { "GET /api/v2/game/sources" }), "Both song lists and 段位 lists in one request.");
            foreach (var e in site)
            {
                Assert.That(e.IsConnected, Is.True);
                Assert.That(e.ChartCount, Is.GreaterThan(0));
                Assert.That(e.SsoService, Is.EqualTo(OnlineFixture.Service));
                Assert.That(e.IsAuthenticated, Is.False);
            }
            Assert.That(client.Charts.Select(c => c.Server).Distinct(), Is.EquivalentTo(new[] { fanmade.Id, official.Id }), "Each source's songs are its own.");
            Assert.That(fanmade.Id, Is.EqualTo(OnlineEndpoint.Sha256Hex(Encoding.UTF8.GetBytes("https://fanmade.example\n"))));

            var center = new AccountCenter(fixture.BaseUrl);
            var account = Run(() => center.LoginAsync("don", "katsu", "Test"));
            string service = fanmade.SsoService;
            string session = Run(() => center.TradeAsync(account.Token, service));
            int before = fixture.Requests.Count;
            Run(() => client.UseAccountAsync(site, 0, session, account.UserId, account.Nickname, c => center.TradeAsync(account.Token, service, c)));
            Assert.That(fixture.Requests.Count - before, Is.EqualTo(1), "The seat's scores and playlists on both sources in one request.");
            foreach (var e in site)
            {
                Assert.That(e.IsAuthenticated, Is.True);
                Assert.That(e.Seats[0].Nickname, Is.EqualTo("DON"));
            }
            foreach (var chart in client.Charts.Where(c => c.Id == client.Charts[0].Id))
                Assert.That(client.Best(chart, (int)Difficulty.Oni).Score, Is.EqualTo(700000));

            // A session the site no longer takes is traded for once, for all of them.
            fixture.ExpireSessions();
            before = fixture.Requests.Count(r => r == "POST /api/v1/game/tokens");
            Run(() => client.UseAccountAsync(site, 0, session, account.UserId, account.Nickname, c => center.TradeAsync(account.Token, service, c)));
            Assert.That(fixture.Requests.Count(r => r == "POST /api/v1/game/tokens") - before, Is.EqualTo(1));
            // The new session is every source's: asking either needs no further trade.
            Run(() => fanmade.AuthorizedAsync("/api/v2/game/scores"));
            Run(() => official.AuthorizedAsync("/api/v2/game/scores"));
            Assert.That(fixture.Requests.Count(r => r == "POST /api/v1/game/tokens") - before, Is.EqualTo(1), "One session for every source of the site.");

            // What is asked of one source afterwards still goes to that source.
            Run(() => client.LoadCatalogAsync(official));
            Assert.That(fixture.Requests, Does.Contain("GET /api/v2/sources/official/game/catalog"));
        }

        /// <summary>A site that has no such answer fails the load for all its sources, and none is connected.</summary>
        [Test]
        public void ASiteThatDoesNotAnswerForItsSourcesTogetherFailsTheLoadWhole()
        {
            var fanmade = client.Add(fixture.Source("fanmade", "https://fanmade.example"));
            var official = client.Add(fixture.Source("official", "https://database.example"));
            var error = Assert.Throws<HttpStatusException>(() => Run(() => client.LoadSiteAsync(new[] { fanmade, official })));
            Assert.That(error.Status, Is.EqualTo(404));
            Assert.That(fanmade.IsConnected, Is.False);
            Assert.That(official.IsConnected, Is.False);
            Assert.That(fixture.Requests, Is.EquivalentTo(new[] { "GET /api/v2/game/sources" }));
        }

        [Test]
        public void TheBuiltInServersAreTheTwoOurTaikoOnesAndGenresMapToBoardFrames()
        {
            Assert.That(ServerConfig.BuiltIn.Select(b => b.Url), Is.EqualTo(new[] { "https://fanmade.ourtaiko.org", "https://database.ourtaiko.org" }));
            // Both are song sources of one site; the game asks them there.
            Assert.That(ServerConfig.BuiltIn.Select(b => b.Api), Is.EqualTo(new[] { "https://net.ourtaiko.org/api/v2/sources/fanmade", "https://net.ourtaiko.org/api/v2/sources/official" }));
            Assert.That(ServerConfig.BuiltIn.Select(b => b.Site), Is.All.EqualTo("https://net.ourtaiko.org"), "Sources of one site: loaded and signed in to together.");
            Assert.That(ProfileCenter.DefaultBase, Is.EqualTo("https://net.ourtaiko.org"));
            Assert.That(OnlineManager.GenreFrame("GAME"), Is.EqualTo(3));
            Assert.That(OnlineManager.GenreFrame("ボーカロイド"), Is.EqualTo(8));
            Assert.That(OnlineManager.GenreFrame("Unknown"), Is.EqualTo(0));
        }

        /// <summary>
        /// The game speaks version 2 of the site's API; the account center (another service) has
        /// only its own version 1, which the game keeps.
        /// </summary>
        [Test]
        public void TheSiteIsAskedInVersionTwoAndTheAccountCenterInVersionOne()
        {
            Assert.That(ServerConfig.OwnRoot, Is.EqualTo("/api/v2"));
            var builtIn = new ServerConfig { baseUrl = ServerConfig.BuiltIn[0].Url, api = ServerConfig.BuiltIn[0].Api, site = ServerConfig.BuiltIn[0].Site };
            Assert.That(builtIn.Address("/api/v2/game/catalog"), Is.EqualTo("https://net.ourtaiko.org/api/v2/sources/fanmade/game/catalog"));
            Assert.That(builtIn.Address("/api/v2/charts/abc/resources"), Is.EqualTo("https://net.ourtaiko.org/api/v2/sources/fanmade/charts/abc/resources"));
            Assert.That(AccountCenter.DefaultIssuer, Is.EqualTo("https://sso.ourtaiko.org"));

            fixture.SiteSources = new[] { "fanmade", "official" };
            var fanmade = client.Add(fixture.Source("fanmade", "https://fanmade.example"));
            var official = client.Add(fixture.Source("official", "https://official.example"));
            Run(() => client.LoadSiteAsync(new[] { fanmade, official }));
            Run(() => fixture.ConnectAsync(client, fanmade, "don"));
            Run(() => client.PrepareAsync(client.Charts.First(c => c.Server == fanmade.Id)));
            var account = fixture.Requests.Where(r => r.Contains("/game/account/") || r.EndsWith("/game/tokens")).ToArray();
            Assert.That(account, Is.Not.Empty);
            Assert.That(account, Has.All.Contains(" /api/v1/game/"), "The account center's routes stay version 1.");
            var site = fixture.Requests.Except(account).Where(r => r.Contains(" /api/")).ToArray();
            Assert.That(site, Does.Contain("GET /api/v2/game/sources").And.Contain("GET /api/v2/distribution/source"));
            Assert.That(site, Has.All.Contains(" /api/v2/"), "Everything asked of the site is version 2.");
        }

        /// <summary>
        /// Charts come in version 2's shape from the API, and in version 1's from the offline store
        /// (kept as received before the update) and from an online room's snapshot: both read the same.
        /// </summary>
        [Test]
        public void ChartsOfEitherVersionOfTheApiReadTheSame()
        {
            var v2 = first.ToJson();
            v2["author"] = "don"; v2["authorAvatarPath"] = "sso/avatars/a/b.webp"; v2["songCoverPath"] = "fanmade/" + new string('c', 64) + ".webp";
            v2["owners"] = new JArray(new JObject { ["id"] = "x", ["nickname"] = "Don", ["avatarPath"] = "sso/avatars/a/b.webp" });
            v2["audioPreview"] = new JObject { ["path"] = "fanmade/" + new string('d', 64) + ".ogg", ["sha256"] = new string('d', 64), ["size"] = 5 };
            v2["previewPath"] = "fanmade/preview.webp";
            var v1 = first.ToJson();
            v1["uploader"] = "don"; v1["uploaderAvatarUrl"] = "https://distrib.ourtaiko.org/sso/avatars/a/b.webp";
            v1["coverUrl"] = "https://distrib.ourtaiko.org/fanmade/" + new string('c', 64) + ".webp";
            v1["owners"] = new JArray(new JObject { ["id"] = "x", ["nickname"] = "Don", ["avatarUrl"] = "https://distrib.ourtaiko.org/sso/avatars/a/b.webp" });
            v1["audioPreview"] = new JObject { ["url"] = "https://distrib.ourtaiko.org/fanmade/" + new string('d', 64) + ".ogg", ["sha256"] = new string('d', 64), ["size"] = 5 };
            v1["previewPath"] = "fanmade/preview.webp";
            var a = OnlineChart.From(v2, "server");
            var b = OnlineChart.From(v1, "server");
            Assert.That((a.Id, a.Title, a.AudioHash, a.BlocksKey, a.Maker), Is.EqualTo((first.Id, "First", OnlineFixture.Sha(first.Audio), b.BlocksKey, "Tester")));
            Assert.That((b.Id, b.Title, b.AudioHash, b.Maker, b.IsPlayable), Is.EqualTo((a.Id, a.Title, a.AudioHash, a.Maker, true)));

            // A chart the offline store kept in version 1's shape still reads back.
            var endpoint = Connect(guest: true);
            Run(() => client.PrepareAsync(client.Charts[0]));
            var entry = client.Offline.Get(endpoint.Id, first.Id);
            entry.ChartJson = v1.ToString(Newtonsoft.Json.Formatting.None);
            client.Offline.Save(entry);
            Assert.That(client.Offline.Get(endpoint.Id, first.Id).ToChart().Title, Is.EqualTo("First"));
        }

        [Test]
        public void AServersFolderWearsTheBoardItsCatalogNames()
        {
            Assert.That(OnlineClient.ReadGenreFrame(new JValue(10)), Is.EqualTo(10));
            Assert.That(OnlineClient.ReadGenreFrame(new JValue(4)), Is.EqualTo(4));
            Assert.That(OnlineClient.ReadGenreFrame(null), Is.EqualTo(0), "A server that names none keeps the default yellow.");
            Assert.That(OnlineClient.ReadGenreFrame(new JValue(13)), Is.EqualTo(0), "Past the last board.");
            Assert.That(OnlineClient.ReadGenreFrame(new JValue(-1)), Is.EqualTo(0));
            Assert.That(OnlineClient.ReadGenreFrame(new JValue("10")), Is.EqualTo(0), "Only a whole number.");
            // The song-select strips stop at 9: Fanmade's 10 takes the blue strip, Database's 4 its own.
            Assert.That(SongSelectScene.BackgroundFrame(10, 10), Is.EqualTo(1));
            Assert.That(SongSelectScene.BackgroundFrame(4, 10), Is.EqualTo(4));
            Assert.That(SongSelectScene.BackgroundFrame(12, 10), Is.EqualTo(9));
        }
    }
}

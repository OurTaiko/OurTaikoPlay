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
    /// <summary>
    /// A chart prepared once plays again while its server is unreachable (issue #4): the offline
    /// store remembers it with its categories and the hashes of its cached files.
    /// </summary>
    public sealed class OfflineCacheTests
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
            cache = Path.Combine(Path.GetTempPath(), "ourtaiko-offline-" + Guid.NewGuid().ToString("N"));
            client = new OnlineClient(cache);
        }

        [TearDown]
        public void TearDown()
        {
            client.Dispose();
            fixture.Dispose();
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
        }

        static void Run(Func<Task> body) => Task.Run(body).GetAwaiter().GetResult();
        static T Run<T>(Func<Task<T>> body) => Task.Run(body).GetAwaiter().GetResult();

        OnlineEndpoint Connect()
        {
            var endpoint = client.Add(fixture.Server());
            Run(() => fixture.ConnectAsync(client, endpoint, "don"));
            return endpoint;
        }

        [Test]
        public void APreparedChartIsRecordedWithEveryCategoryItIsListedUnder()
        {
            fixture.ChangeBootstrap = reply => reply["categories"][0]["titleTranslations"] = new JObject { ["en"] = "Game", ["ja"] = "ゲーム" };
            var endpoint = Connect();
            Assert.That(client.Offline.Get(endpoint.Id, first.Id), Is.Null, "Nothing is recorded before a chart is prepared.");
            Run(() => client.PrepareAsync(client.Charts.First(c => c.Id == first.Id)));
            var entry = client.Offline.Get(endpoint.Id, first.Id);
            Assert.That(entry, Is.Not.Null);
            Assert.That(entry.ServerUrl, Is.EqualTo(fixture.BaseUrl.TrimEnd('/')));
            Assert.That(entry.ServerName, Is.EqualTo("Fixture"));
            Assert.That(entry.CategoryList().Select(c => c.Id), Is.EqualTo(new[] { "game", "pop" }));
            Assert.That(entry.CategoryList().Select(c => (c.Name.Default, c.Name.In("ja"))), Is.EqualTo(new[] { ("Game", "ゲーム"), ("Pop", "Pop") }));
            Assert.That(entry.TjaHash, Is.EqualTo(OnlineFixture.Sha(first.Tja)));
            Assert.That(entry.AudioHash, Is.EqualTo(OnlineFixture.Sha(first.Audio)));
            var chart = entry.ToChart();
            Assert.That(chart.Title, Is.EqualTo("First"));
            Assert.That(chart.Server, Is.EqualTo(endpoint.Id));
            Assert.That(chart.Category, Is.EqualTo("Game"));
            Assert.That(chart.Genre, Is.EqualTo("GAME"));
            Assert.That(chart.AudioName, Is.EqualTo("audio.ogg"));
            Assert.That(client.Offline.Get(endpoint.Id, second.Id), Is.Null, "Only prepared charts are recorded.");
            Assert.That(new OfflineChartStore(Path.Combine(cache, "scores.sqlite3")).Scan(cache).Select(e => e.ChartId), Is.EqualTo(new[] { first.Id }),
                "The record survives a restart.");
        }

        [Test]
        public void ACachedChartPlaysWithoutItsServer()
        {
            var endpoint = Connect();
            Run(() => client.PrepareAsync(client.Charts.First(c => c.Id == first.Id)));
            int downloads = fixture.Downloads, requests = fixture.Requests.Count;
            client.Reset();
            Assert.That(client.Endpoints, Is.Empty);
            var cached = client.Offline.Get(endpoint.Id, first.Id).ToChart();
            var prepared = Run(() => client.PrepareAsync(cached));
            Assert.That(prepared.Tja, Does.Contain("TITLE:First"));
            Assert.That(prepared.Tja, Does.Contain("WAVE:audio.ogg"));
            Assert.That(prepared.Tja, Does.Contain("#START"));
            Assert.That(File.ReadAllBytes(prepared.AudioPath), Is.EqualTo(first.Audio));
            Assert.That(prepared.Chart.Id, Is.EqualTo(first.Id));
            Assert.That(fixture.Downloads, Is.EqualTo(downloads), "Nothing is downloaded offline.");
            Assert.That(fixture.Requests.Count, Is.EqualTo(requests), "The server is not contacted offline.");
            Assert.That(client.Status, Does.Contain("offline cache"));

            var never = new OnlineChart { Server = endpoint.Id, Id = second.Id };
            var error = Assert.Throws<OnlineException>(() => Run(() => client.PrepareAsync(never)));
            Assert.That(error.Message, Is.EqualTo("SERVER_NOT_CONNECTED"), "A chart never prepared has no cache to play from.");
        }

        /// <summary>
        /// A server that is listed but not connected still plays from the cache: its endpoint stays
        /// after a failed connection (an unreachable built-in server at the next start).
        /// </summary>
        [Test]
        public void ACachedChartPlaysWhenItsServerFailsToConnect()
        {
            string id = Connect().Id;
            Run(() => client.PrepareAsync(client.Charts.First(c => c.Id == first.Id)));
            client.Reset();
            var endpoint = client.Add(fixture.Server());
            Assert.That(endpoint.Id, Is.EqualTo(id));
            fixture.Dispose();
            Assert.That(() => Run(() => client.LoadCatalogAsync(endpoint)), Throws.Exception);
            Assert.That(client.Endpoint(endpoint.Id), Is.SameAs(endpoint), "The endpoint stays after the failure.");
            Assert.That(endpoint.IsConnected, Is.False);
            int requests = fixture.Requests.Count;
            var cached = client.Offline.Get(endpoint.Id, first.Id).ToChart();
            var prepared = Run(() => client.PrepareAsync(cached));
            Assert.That(File.ReadAllBytes(prepared.AudioPath), Is.EqualTo(first.Audio));
            Assert.That(client.Status, Does.Contain("offline cache"));
            var preview = Assert.Throws<OnlineException>(() => Run(() => client.PreparePreviewAsync(cached)));
            Assert.That(preview.Message, Is.EqualTo("PREVIEW_UNAVAILABLE"), "The preview reads the cache too (this one cached no excerpt).");
            Assert.That(fixture.Requests.Count, Is.EqualTo(requests), "Nothing tries the unreachable server.");
        }

        /// <summary>
        /// Skipping the start-up in Presented cancels the catalog load: the built-in server is listed
        /// but never connected, though it is reachable.
        /// </summary>
        [Test]
        public void ACachedChartPlaysWhenItsServerWasNeverConnected()
        {
            var endpoint = Connect();
            Run(() => client.PrepareAsync(client.Charts.First(c => c.Id == first.Id)));
            client.Reset();
            var listed = client.Add(fixture.Server());
            Assert.That(listed.Id, Is.EqualTo(endpoint.Id));
            Assert.That(listed.IsConnected, Is.False);
            int downloads = fixture.Downloads, requests = fixture.Requests.Count;
            var prepared = Run(() => client.PrepareAsync(client.Offline.Get(endpoint.Id, first.Id).ToChart()));
            Assert.That(File.ReadAllBytes(prepared.AudioPath), Is.EqualTo(first.Audio));
            Assert.That(fixture.Downloads, Is.EqualTo(downloads));
            Assert.That(fixture.Requests.Count, Is.EqualTo(requests), "The server is not contacted until it connects.");
        }

        [Test]
        public void ADamagedOrMissingFileRefusesThePlayAndTheScanForgetsTheChart()
        {
            var endpoint = Connect();
            Run(() => client.PrepareAsync(client.Charts.First(c => c.Id == first.Id)));
            client.Reset();
            var entry = client.Offline.Get(endpoint.Id, first.Id);
            string audio = Path.Combine(cache, "objects", entry.AudioHash.Substring(0, 2), entry.AudioHash);
            // Same size, other bytes: the hash check refuses it.
            File.WriteAllBytes(audio, new byte[] { 9, 9, 9, 9 });
            var error = Assert.Throws<OnlineException>(() => Run(() => client.PrepareAsync(entry.ToChart())));
            Assert.That(error.Message, Is.EqualTo("CACHE_FILE_MISSING"));
            Assert.That(client.Offline.Scan(cache).Select(e => e.ChartId), Is.EqualTo(new[] { first.Id }), "A file of the right size is only checked when played.");
            File.Delete(audio);
            Assert.That(client.Offline.Scan(cache), Is.Empty, "A chart whose audio is gone is not listed.");
            Assert.That(client.Offline.Get(endpoint.Id, first.Id), Is.Null);
        }

        [Test]
        public void AnOfflinePlayIsQueuedForTheAccountAndSentOnceTheServerConnectsAgain()
        {
            var endpoint = Connect();
            string account = endpoint.AccountIdOf(0);
            Run(() => client.PrepareAsync(client.Charts.First(c => c.Id == first.Id)));
            client.Reset();
            var cached = client.Offline.Get(endpoint.Id, first.Id).ToChart();
            var match = ScoreMatch.New().First;
            Assert.That(client.UploadAccount(cached, (int)Difficulty.Oni, offlineAccount: account), Is.EqualTo(account));
            Assert.That(client.Submit(cached, (int)Difficulty.Oni, new OnlineScore { Score = 4321 }), Is.False, "Without an account to queue under, nothing is queued.");
            Assert.That(client.Submit(new OnlineChart { Server = endpoint.Id, Id = second.Id }, (int)Difficulty.Oni, new OnlineScore(), offlineAccount: account), Is.False,
                "A chart that is not cached is not queued either.");
            Assert.That(client.Submit(cached, (int)Difficulty.Oni, new OnlineScore { Good = 3, Ok = 1, MaxCombo = 4 }, offlineAccount: account, match: match), Is.True);
            Assert.That(client.UploadQueue.Pending(account).Length, Is.EqualTo(1));
            Assert.That(fixture.AcceptedScores, Is.Empty);

            var again = Connect();
            Run(() => client.WaitForUploadsAsync());
            Assert.That(again.AccountIdOf(0), Is.EqualTo(account));
            Assert.That(client.UploadQueue.Pending(account), Is.Empty);
            Assert.That(fixture.AcceptedScores.TryDequeue(out var body), Is.True);
            Assert.That(((long)body["good"], (long)body["ok"]), Is.EqualTo((3L, 1L)));
            Assert.That(((string)body["match"]["id"], (int)body["match"]["seat"]), Is.EqualTo((match.Id, 1)), "A two-player play made offline is still named.");
            // The server scored the counts on its own: three 良 and a 可 of four notes.
            Assert.That(client.Best(client.Charts.First(c => c.Id == first.Id), (int)Difficulty.Oni).Score, Is.EqualTo(875000));
        }

        [Test]
        public void PreparingAgainOnlineReplacesTheRecord()
        {
            var endpoint = Connect();
            Run(() => client.PrepareAsync(client.Charts.First(c => c.Id == first.Id)));
            first.Title = "Renamed"; first.Audio = new byte[] { 7, 7, 7 };
            Run(() => client.LoadCatalogAsync(endpoint));
            Run(() => client.PrepareAsync(client.Charts.First(c => c.Id == first.Id)));
            var entry = client.Offline.Get(endpoint.Id, first.Id);
            Assert.That(entry.ToChart().Title, Is.EqualTo("Renamed"));
            Assert.That(entry.AudioHash, Is.EqualTo(OnlineFixture.Sha(first.Audio)));
            Assert.That(client.Offline.All().Length, Is.EqualTo(1));
        }
    }
}

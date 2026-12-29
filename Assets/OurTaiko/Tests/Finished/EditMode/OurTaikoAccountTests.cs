using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>
    /// OurTaiko accounts: the encrypted account file, signing both seats in through the account
    /// center (the fixture plays it) and per-seat scores and uploads.
    /// </summary>
    public sealed class OurTaikoAccountTests
    {
        OnlineFixture fixture;
        OnlineClient client;
        AccountCenter center;
        string cache;
        OnlineFixture.Chart chart;

        [SetUp]
        public void SetUp()
        {
            fixture = new OnlineFixture();
            fixture.Users["ka"] = "don";
            // A single Oni block and a P2 one, four notes each: the server scores a 良 250000, a 可 125000.
            chart = new OnlineFixture.Chart { Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja() + "#START P2\n1111,\n#END\n"), Audio = new byte[] { 1, 2, 3 } };
            chart.Difficulties.Add(("Oni", 8, "P2"));
            fixture.Charts.Add(chart);
            cache = Path.Combine(Path.GetTempPath(), "ourtaiko-accounts-" + Guid.NewGuid().ToString("N"));
            client = new OnlineClient(cache);
            center = new AccountCenter(fixture.BaseUrl);
        }

        [TearDown]
        public void TearDown()
        {
            client.Dispose();
            fixture.Dispose();
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
        }

        static T Run<T>(Func<Task<T>> body) => Task.Run(body).GetAwaiter().GetResult();
        static void Run(Func<Task> body) => Task.Run(body).GetAwaiter().GetResult();

        [Test]
        public void BrowserSignInUsesOnlyThePublicCodeInTheBrowser()
        {
            fixture.ApprovedDeviceUser = "ka";
            var account = Run(() => center.BrowserLoginAsync("2P", (url, code) =>
            {
                Assert.That(code, Is.EqualTo("TESTABCD"));
                Assert.That(url, Is.EqualTo(center.Issuer + "/game/authorize/?code=" + code + "&lang=zh-Hans"));
            }, default, locale: "zh-Hans"));
            Assert.That(account.Username, Is.EqualTo("ka"));
            Assert.That(fixture.AccountTokens[account.Token], Is.EqualTo("ka"));
            Assert.That(fixture.Requests, Has.None.EqualTo("POST /api/v1/game/account/login"));
        }

        [TestCase(410, "device/token", "DEVICE_EXPIRED")]
        [TestCase(403, "device/token", "DEVICE_DENIED")]
        public void BrowserAuthorizationReportsTheOutcomeOfItsOwnRequest(int status, string route, string expected)
        {
            fixture.CustomRequest = context =>
            {
                if (context.Request.Url.AbsolutePath != "/api/v1/game/account/" + route) return false;
                fixture.Reply(context, status, new Newtonsoft.Json.Linq.JObject { ["code"] = expected });
                return true;
            };
            var error = Assert.Throws<OnlineException>(() => Run(() => center.BrowserLoginAsync("1P", (_, _) => {}, default)));
            Assert.That(error.Message, Is.EqualTo(expected));
        }

        [Test]
        public void BrowserAuthorizationSlowsDownWhenToldToAndContinues()
        {
            int polls = 0;
            var elapsed = new System.Diagnostics.Stopwatch();
            fixture.ApprovedDeviceUser = "ka";
            fixture.CustomRequest = context =>
            {
                if (!context.Request.Url.AbsolutePath.EndsWith("/device/token") || ++polls != 1) return false;
                elapsed.Start();
                fixture.Reply(context, 429, new Newtonsoft.Json.Linq.JObject());
                return true;
            };
            Assert.That(Run(() => center.BrowserLoginAsync("1P", (_, _) => {}, default)).Username, Is.EqualTo("ka"));
            Assert.That(polls, Is.EqualTo(2));
            Assert.That(elapsed.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(5900));
        }

        [Test]
        public void BrowserSignInRecoversFromAnInterruptedPoll()
        {
            int polls = 0;
            var elapsed = new System.Diagnostics.Stopwatch();
            fixture.ApprovedDeviceUser = "ka";
            fixture.CustomRequest = context =>
            {
                if (context.Request.Url.AbsolutePath != "/api/v1/game/account/device/token" || ++polls != 1)
                    return false;
                elapsed.Start();
                // Interrupt an incomplete body so the transport observes a broken connection.
                context.Response.ContentLength64 = 64;
                context.Response.OutputStream.WriteByte((byte)'{');
                context.Response.OutputStream.Flush();
                context.Response.Abort();
                return true;
            };
            var account = Run(() => center.BrowserLoginAsync("1P", (_, _) => {}, default));
            Assert.That(account.Username, Is.EqualTo("ka"));
            Assert.That(polls, Is.EqualTo(2));
            Assert.That(elapsed.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(1900));
        }

        [Test]
        public void ThePlayersReturnFromThePageBringsOnePollForward()
        {
            fixture.DeviceInterval = 3;
            var returned = new PageReturn();
            var clock = new System.Diagnostics.Stopwatch();
            var polls = new System.Collections.Generic.List<long>();
            fixture.CustomRequest = context =>
            {
                if (context.Request.Url.AbsolutePath != "/api/v1/game/account/device/token") return false;
                polls.Add(clock.ElapsedMilliseconds);
                // Back again at once, and this time having approved: the account center, which
                // takes only so many polls, is asked at the usual time.
                if (polls.Count == 1) { returned.Signal(); return false; }
                fixture.ApprovedDeviceUser = "ka";
                return false;
            };
            var account = Run(() => center.BrowserLoginAsync("1P", (_, _) => { clock.Start(); returned.Signal(); }, default, returned));
            Assert.That(account.Username, Is.EqualTo("ka"));
            Assert.That(polls.Count, Is.EqualTo(2));
            Assert.That(polls[0], Is.LessThan(1500), "Asked when the player came back, not three seconds later.");
            Assert.That(polls[1] - polls[0], Is.GreaterThanOrEqualTo(2900));
        }

        [Test]
        public void WindowsStartsTheGameForTheReturnAddressWithoutAWindow()
        {
            Assert.That(WindowsLoginReturn.Command(@"C:\Games\Our Taiko\OurTaikoPlay.exe"),
                Is.EqualTo("\"C:\\Games\\Our Taiko\\OurTaikoPlay.exe\" -batchmode -nographics -nolog \"%1\""));
            Assert.That(WindowsLoginReturn.StartedForReturn(new[] { "OurTaikoPlay.exe", "-batchmode", "-nographics", "-nolog", "org.ourtaiko.play:/login" }), Is.True);
            Assert.That(WindowsLoginReturn.StartedForReturn(new[] { "OurTaikoPlay.exe", "ORG.OURTAIKO.PLAY:/login" }), Is.True, "Schemes have no case.");
            Assert.That(WindowsLoginReturn.StartedForReturn(new[] { "OurTaikoPlay.exe" }), Is.False);
        }

        [Test]
        public void AndroidsGameActivityTakesTheReturnAddressOnce()
        {
            System.Xml.Linq.XNamespace android = "http://schemas.android.com/apk/res/android";
            var manifest = System.Xml.Linq.XDocument.Parse(@"<manifest xmlns:android=""http://schemas.android.com/apk/res/android""><application>
<activity android:name=""com.unity3d.player.UnityPlayerGameActivity"">
  <intent-filter><action android:name=""android.intent.action.MAIN"" /><category android:name=""android.intent.category.LAUNCHER"" /></intent-filter>
</activity>
<activity android:name=""org.example.Other"" /></application></manifest>");
            OurTaiko.Editor.AndroidLoginReturn.Register(manifest);
            OurTaiko.Editor.AndroidLoginReturn.Register(manifest);
            var filters = manifest.Descendants("intent-filter").Where(filter => filter.Elements("data").Any()).ToList();
            Assert.That(filters.Count, Is.EqualTo(1));
            Assert.That((string)filters[0].Parent.Attribute(android + "name"), Is.EqualTo("com.unity3d.player.UnityPlayerGameActivity"));
            Assert.That((string)filters[0].Element("data").Attribute(android + "scheme"), Is.EqualTo(AccountCenter.ReturnScheme));
            Assert.That(filters[0].Elements().Select(e => (string)e.Attribute(android + "name")).Where(name => name != null), Is.EquivalentTo(new[]
            {
                "android.intent.action.VIEW", "android.intent.category.DEFAULT", "android.intent.category.BROWSABLE",
            }));
            // Only a single-task activity is brought back with the tab above it closed.
            Assert.That((string)filters[0].Parent.Attribute(android + "launchMode"), Is.EqualTo("singleTask"));
        }

        [Test]
        public void CancellingBrowserAuthorizationStopsBeforePolling()
        {
            using var cancel = new System.Threading.CancellationTokenSource();
            Assert.Catch<OperationCanceledException>(() => Run(() =>
                center.BrowserLoginAsync("2P", (_, _) => cancel.Cancel(), cancel.Token)));
            Assert.That(fixture.Requests, Has.None.EqualTo("POST /api/v1/game/account/device/token"));
        }

        /// <summary>A built-in style server with its catalog loaded; SignIn then seats a player with a traded session.</summary>
        OnlineEndpoint Catalog()
        {
            var e = client.Add(new ServerConfig { name = "Built-in", baseUrl = fixture.BaseUrl });
            Run(() => client.LoadCatalogAsync(e));
            return e;
        }

        OurTaikoAccount SignIn(OnlineEndpoint e, int seat, string user, string password)
        {
            var account = Run(() => center.LoginAsync(user, password, "Test"));
            string session = Run(() => center.TradeAsync(account.Token, e.SsoService));
            Run(() => client.UseAccountAsync(e, seat, session, account.UserId, account.Nickname, c => center.TradeAsync(account.Token, e.SsoService, c)));
            return account;
        }

        /// <summary>A score queued while a pass is running goes up with the next one.</summary>
        void Drain()
        {
            Run(() => client.WaitForUploadsAsync());
            client.RetryNow();
            Run(() => client.WaitForUploadsAsync());
        }

        [Test]
        public void TheAccountFileKeepsNoPasswordAndOnlyThisDeviceCanReadIt()
        {
            Directory.CreateDirectory(cache);
            string path = Path.Combine(cache, AccountStore.FileName);
            var store = new AccountStore(path, "device-a");
            var account = Run(() => center.LoginAsync("don", "katsu", "Test"));
            store.Remember(account);
            store.Seat(1, account);
            store.Save();
            string raw = Encoding.UTF8.GetString(File.ReadAllBytes(path));
            Assert.That(raw, Does.Not.Contain(account.Token).And.Not.Contain("katsu").And.Not.Contain("don"));

            var again = new AccountStore(path, "device-a");
            again.Load();
            Assert.That(again.Seats.All(s => !s.IsSignedIn), Is.True, "Nobody is seated by loading: a player picks an account when they join.");
            Assert.That(again.Saved.Single().Token, Is.EqualTo(account.Token));
            Assert.That(again.Saved[0].UserId, Is.EqualTo(OnlineFixture.UserId("don")));
            Assert.That(again.Saved[0].Nickname, Is.EqualTo("DON"));
            Assert.That(again.LastOf(1), Is.EqualTo(account.UserId), "2P is offered it first the next time.");
            Assert.That(again.LastOf(0), Is.Empty);

            var elsewhere = new AccountStore(path, "device-b");
            elsewhere.Load();
            Assert.That(elsewhere.Saved, Is.Empty, "A copy on another device reads as no account.");

            var bytes = File.ReadAllBytes(path);
            bytes[20] ^= 1;
            File.WriteAllBytes(path, bytes);
            again.Load();
            Assert.That(again.Saved, Is.Empty, "A damaged file is no account.");
        }

        static OurTaikoAccount Account(string name) => new OurTaikoAccount
        {
            Token = OnlineEndpoint.Sha256Hex(Encoding.UTF8.GetBytes("token of " + name)), UserId = OnlineFixture.UserId(name), Username = name, Nickname = name.ToUpperInvariant(),
        };

        [Test]
        public void TheDeviceKeepsTheAccountsPlayersSavedAndWhomEachSeatLastPlayedAs()
        {
            var store = new AccountStore(null, "test");
            var don = Account("don");
            store.Seat(0, don);
            Assert.That(store.Saved, Is.Empty, "Seating an account does not save it.");
            Assert.That(store.LastOf(0), Is.Empty, "An account that is not saved cannot be offered again.");
            store.Remember(don);
            store.Seat(0, don);
            Assert.That(store.IsSaved(don), Is.True);
            Assert.That(store.LastOf(0), Is.EqualTo(don.UserId));

            var again = Account("don");
            again.Nickname = "Renamed";
            store.Remember(again);
            Assert.That(store.Saved.Single().Nickname, Is.EqualTo("Renamed"), "The same player is kept once.");

            store.Seat(1, null);
            Assert.That(store.Seats[1].IsSignedIn, Is.False);
            Assert.That(store.LastOf(1), Is.EqualTo(AccountStore.Guest));

            Assert.That(store.Forget(don.UserId), Is.True);
            Assert.That(store.Saved, Is.Empty);
            Assert.That(store.LastOf(0), Is.Empty, "A forgotten account is nobody's last.");

            for (int i = 0; i < AccountStore.SavedLimit + 2; i++) store.Remember(Account("player" + i));
            Assert.That(store.Saved.Count, Is.EqualTo(AccountStore.SavedLimit));
            Assert.That(store.Saved[0].Username, Is.EqualTo("player2"), "The oldest go first.");
        }

        /// <summary>
        /// What AccountStore writes, made here by itself: AES-CBC under a key of the device, then
        /// HMAC-SHA256 over the IV and the cipher text.
        /// </summary>
        static byte[] Seal(string deviceSecret, string json)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            byte[] key = sha.ComputeHash(Encoding.UTF8.GetBytes("OurTaikoPlay account encryption\n" + deviceSecret));
            byte[] macKey = sha.ComputeHash(Encoding.UTF8.GetBytes("OurTaikoPlay account authentication\n" + deviceSecret));
            using var aes = System.Security.Cryptography.Aes.Create();
            aes.Key = key; aes.GenerateIV();
            using var encryptor = aes.CreateEncryptor();
            byte[] plain = Encoding.UTF8.GetBytes(json);
            byte[] body = aes.IV.Concat(encryptor.TransformFinalBlock(plain, 0, plain.Length)).ToArray();
            using var hmac = new System.Security.Cryptography.HMACSHA256(macKey);
            return body.Concat(hmac.ComputeHash(body)).ToArray();
        }

        [Test]
        public void AFileOfTheTwoSeatsAccountsBecomesTheSavedAccounts()
        {
            Directory.CreateDirectory(cache);
            string path = Path.Combine(cache, AccountStore.FileName);
            OurTaikoAccount don = Account("don"), ka = Account("ka");
            // What versions before the login panel wrote: the accounts of 1P and 2P.
            var old = new Newtonsoft.Json.Linq.JObject { ["seats"] = new Newtonsoft.Json.Linq.JArray(new OurTaikoAccount().ToJson(), ka.ToJson()) };
            File.WriteAllBytes(path, Seal("device-a", old.ToString()));
            var store = new AccountStore(path, "device-a");
            store.Load();
            Assert.That(store.Saved.Single().Token, Is.EqualTo(ka.Token));
            Assert.That(store.LastOf(1), Is.EqualTo(ka.UserId), "2P's account is offered to 2P first.");
            Assert.That(store.LastOf(0), Is.Empty);
            Assert.That(store.Seats.All(s => !s.IsSignedIn), Is.True);

            store.Remember(don);
            store.Seat(0, null);
            store.Save();
            var again = new AccountStore(path, "device-a");
            again.Load();
            Assert.That(again.Saved.Select(a => a.Username), Is.EqualTo(new[] { "ka", "don" }));
            Assert.That(again.LastOf(0), Is.EqualTo(AccountStore.Guest));
            Assert.That(again.LastOf(1), Is.EqualTo(ka.UserId));
        }

        [Test]
        public void TheCatalogNamesTheAccountCenterOnlyWhenItIsUsable()
        {
            var e = Catalog();
            Assert.That(e.SsoIssuer, Is.EqualTo(fixture.BaseUrl));
            Assert.That(e.SsoService, Is.EqualTo(OnlineFixture.Service));
            fixture.ChangeBootstrap = reply => reply["sso"]["issuer"] = "http://example.org";
            Run(() => client.LoadCatalogAsync(e));
            Assert.That(e.SsoService, Is.Empty);
        }

        [Test]
        public void EachSeatHasItsOwnScoresAndUploadsWithItsOwnSession()
        {
            fixture.AddAccountScore("don", chart, "Oni", 900000);
            fixture.AddAccountScore("ka", chart, "Oni", 800000, player: "P2");
            var e = Catalog();
            SignIn(e, 0, "don", "katsu");
            SignIn(e, 1, "ka", "don");
            Assert.That(fixture.Requests, Has.None.EqualTo("POST /api/v2/game/login"), "No password goes to the game server.");
            var listed = client.Chart(e.Id, chart.Id);
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 0, "single")?.Score, Is.EqualTo(900000));
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 1, "p2")?.Score, Is.EqualTo(800000), "2P reads its own account's p2 block.");

            // The server works each score out from the counts: both beat the seat's best.
            Assert.That(client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 3, Ok = 1, MaxCombo = 4 }, seat: 1, side: "p2"), Is.True);
            Assert.That(client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 4, MaxCombo = 4 }, seat: 0, side: "single"), Is.True);
            Drain();
            Assert.That(fixture.AcceptedUsers.ToArray(), Is.EquivalentTo(new[] { "don", "ka" }));
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 1, "p2")?.Score, Is.EqualTo(875000));
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 0, "single")?.Score, Is.EqualTo(1000000));

            client.SignOut(e, 1);
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 1, "p2"), Is.Null);
            Assert.That(client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Score = 1 }, seat: 1, side: "p2"), Is.False, "A guest seat uploads nothing.");
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 0, "single")?.Score, Is.EqualTo(1000000), "1P is untouched.");
            Assert.That(client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Score = 1 }, seat: 0, side: "p1"), Is.False, "No block on the side played: nothing uploads.");
        }

        /// <summary>
        /// The two scores of a two-player play name it only to a server whose catalog takes it now, and
        /// are otherwise sent as they were queued, letter for letter: a repeat has to be the same score.
        /// </summary>
        [Test]
        public void ATwoPlayerPlayIsNamedOnlyToAServerThatTakesIt()
        {
            fixture.Protocol.Remove("scoreMatchVersion");
            var e = Catalog();
            SignIn(e, 0, "don", "katsu");
            SignIn(e, 1, "ka", "don");
            var listed = client.Chart(e.Id, chart.Id);
            var (first, second) = ScoreMatch.New();
            Assert.That(first.Id, Does.Match("^[0-9a-f]{32}$").And.EqualTo(second.Id).And.Not.EqualTo(ScoreMatch.New().First.Id));

            Assert.That(client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 4, MaxCombo = 4 }, seat: 0, side: "single", match: first), Is.True);
            Run(() => client.WaitForUploadsAsync());
            Assert.That(fixture.AcceptedScores.TryDequeue(out var body), Is.True, "The score itself goes up.");
            Assert.That(body.ContainsKey("match"), Is.False);
            Assert.That(client.UploadQueue.RejectedCount(e.AccountIdOf(0)), Is.Zero);

            // The other score is kept too, but its answer is lost and the server is updated before it goes up again.
            fixture.ScoreFailures.Enqueue(503);
            var replay = new PlayRecord();
            // The last time, read and written again by Unity's runtime, comes out as another number.
            replay.Inputs.Add((100.5, 1)); replay.Inputs.Add((1234.567, 2)); replay.Inputs.Add((-20, 0)); replay.Inputs.Add((91303.282053379, 3));
            client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 3, Ok = 1, MaxCombo = 4 }, replay, seat: 1, side: "p2", match: second);
            Run(() => client.WaitForUploadsAsync());
            var queued = client.UploadQueue.Pending(e.AccountIdOf(1)).Single();
            Assert.That(queued.Body, Does.Contain("91303.282053379").And.Not.Contain("\"match\""));
            Drain();
            Assert.That(fixture.ScoreTexts.Last(), Is.EqualTo(queued.Body));
            client.UploadQueue.Enqueue(queued.Endpoint, queued.Key, queued.Body, queued.ChartHash, queued.AudioHash, queued.Song, second);
            fixture.Protocol["scoreMatchVersion"] = 1;
            Run(() => client.LoadCatalogAsync(e));
            Drain();
            string sent = fixture.ScoreTexts.Last(), match = ",\"match\":{\"id\":\"" + second.Id + "\",\"seat\":2}";
            Assert.That(sent, Does.EndWith(match + "}"));
            Assert.That(sent.Replace(match, ""), Is.EqualTo(queued.Body), "Nothing else of the score changes.");
            Assert.That(client.UploadQueue.Pending(e.AccountIdOf(1)), Is.Empty);
            Assert.That(client.UploadQueue.RejectedCount(e.AccountIdOf(1)), Is.Zero, "The server knows it for the same score.");
            Assert.That(fixture.AcceptedScores.TryDequeue(out _) && fixture.AcceptedScores.IsEmpty, Is.True, "Kept once.");

            client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 1, MaxCombo = 1 }, seat: 0, side: "single");
            Drain();
            Assert.That(fixture.AcceptedScores.Single().ContainsKey("match"), Is.False, "A play alone names none.");
        }

        /// <summary>
        /// A server put back to a version without the field refuses it while the game still has the
        /// catalog that named it: the score waits and goes up without. A score refused for itself is
        /// still kept aside, and not sent again.
        /// </summary>
        [Test]
        public void AScoreTheServerNoLongerTakesAMatchWithGoesUpWithoutIt()
        {
            var e = Catalog();
            SignIn(e, 0, "don", "katsu");
            var listed = client.Chart(e.Id, chart.Id);
            string account = e.AccountIdOf(0);
            void Submit()
            {
                client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 4, MaxCombo = 4 }, seat: 0, side: "single", match: ScoreMatch.New().First);
                Run(() => client.WaitForUploadsAsync());
            }
            Assert.That(e.TakesScoreMatches, Is.True);

            fixture.Protocol.Remove("scoreMatchVersion");
            Submit();
            Assert.That(fixture.ScoreTexts.Single(), Does.Contain("\"match\""));
            Assert.That((client.UploadQueue.Pending(account).Length, client.UploadQueue.RejectedCount(account)), Is.EqualTo((1, 0)), "It waits for the next pass.");
            Assert.That(e.TakesScoreMatches, Is.False);
            Drain();
            Assert.That(fixture.AcceptedScores.Single().ContainsKey("match"), Is.False);
            Assert.That((client.UploadQueue.Pending(account).Length, client.UploadQueue.RejectedCount(account)), Is.EqualTo((0, 0)));

            // The score itself is what the server refuses.
            fixture.Protocol["scoreMatchVersion"] = 1;
            Run(() => client.LoadCatalogAsync(e));
            fixture.ScoreFailures.Enqueue(400); fixture.ScoreFailures.Enqueue(400);
            Submit();
            Drain();
            Assert.That((client.UploadQueue.Pending(account).Length, client.UploadQueue.RejectedCount(account)), Is.EqualTo((0, 1)));
            int asked = fixture.ScoreTexts.Count;
            Drain();
            Assert.That(fixture.ScoreTexts.Count, Is.EqualTo(asked), "Never sent again.");

            // Any other refusal says nothing about the field.
            Run(() => client.LoadCatalogAsync(e));
            fixture.ScoreFailures.Enqueue(409);
            Submit();
            Assert.That((client.UploadQueue.Pending(account).Length, client.UploadQueue.RejectedCount(account)), Is.EqualTo((0, 2)));
            Assert.That(e.TakesScoreMatches, Is.True);
        }

        /// <summary>
        /// A remote play's score never goes up as a play alone or as one at this machine. It waits for a
        /// server that takes it, through whatever that server says meanwhile, and holds up no other score.
        /// </summary>
        [Test]
        public void ARemotePlaysScoreWaitsForAServerThatTakesItAndHoldsUpNoOther()
        {
            fixture.Protocol.Remove("remoteScoreMatchVersion");
            var e = Catalog();
            SignIn(e, 0, "don", "katsu");
            var listed = client.Chart(e.Id, chart.Id);
            string account = e.AccountIdOf(0);
            var play = new ScoreMatch(new string('a', 32), 2, remote: true);
            void Reload() => Run(() => client.LoadCatalogAsync(e));

            client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 4, MaxCombo = 4 }, seat: 0, side: "single", match: play);
            client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 3, Ok = 1, MaxCombo = 4 }, seat: 0, side: "single", match: ScoreMatch.New().First);
            Run(() => client.WaitForUploadsAsync());
            Assert.That(fixture.AcceptedScores.TryDequeue(out var local), Is.True, "The one after it goes up.");
            Assert.That(((long)local["good"], local["match"]["remote"] == null), Is.EqualTo((3L, true)));
            Assert.That(fixture.ScoreTexts, Has.Count.EqualTo(1), "The remote one is not even tried.");
            var queued = client.UploadQueue.Pending(account).Single();
            Assert.That((queued.MatchId, queued.MatchSeat, queued.MatchRemote, queued.Body.Contains("match")), Is.EqualTo((play.Id, 2, true, false)));

            // A server put back to the version without the field while the game still has the catalog that named it.
            fixture.Protocol["remoteScoreMatchVersion"] = 1;
            Reload();
            fixture.Protocol.Remove("remoteScoreMatchVersion");
            Drain();
            Assert.That(fixture.ScoreTexts, Has.Count.EqualTo(2));
            Drain();
            Assert.That(fixture.ScoreTexts, Has.Count.EqualTo(2), "Not again to the same catalog.");
            Assert.That((client.UploadQueue.Pending(account).Length, client.UploadQueue.RejectedCount(account), e.TakesScoreMatches), Is.EqualTo((1, 0, true)));

            fixture.Protocol["remoteScoreMatchVersion"] = 1;
            Reload();
            Drain();
            Assert.That(fixture.ScoreTexts.Last(), Is.EqualTo(queued.Body.Substring(0, queued.Body.Length - 1) + ",\"match\":{\"id\":\"" + play.Id + "\",\"seat\":2,\"remote\":true}}"));
            Assert.That(fixture.AcceptedScores, Has.Count.EqualTo(1));
            Assert.That((client.UploadQueue.Pending(account).Length, client.UploadQueue.RejectedCount(account)), Is.EqualTo((0, 0)));

            // What the server refuses for the score itself is kept aside as any other.
            fixture.ScoreFailures.Enqueue(409);
            client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 1, MaxCombo = 1 }, seat: 0, side: "single", match: play);
            Run(() => client.WaitForUploadsAsync());
            Assert.That((client.UploadQueue.Pending(account).Length, client.UploadQueue.RejectedCount(account)), Is.EqualTo((0, 1)));
        }

        [Test]
        public void AnExpiredSessionIsTradedAgainAndTheScoreStillGoesUp()
        {
            var e = Catalog();
            SignIn(e, 0, "don", "katsu");
            fixture.ExpireSessions();
            var listed = client.Chart(e.Id, chart.Id);
            Assert.That(client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Score = 1000, Good = 1, MaxCombo = 1 }), Is.True);
            Run(() => client.WaitForUploadsAsync());
            Assert.That(fixture.AcceptedUsers.ToArray(), Is.EqualTo(new[] { "don" }));
            Assert.That(fixture.Requests.Count(r => r == "POST /api/v1/game/tokens"), Is.EqualTo(2));
            Assert.That(client.PendingCount(e), Is.Zero);
        }

        [Test]
        public void RequestsRefusedTogetherTradeForOneSession()
        {
            string first = new string('a', 64), second = new string('b', 64);
            int trades = 0;
            var session = new GameSession(first, async cancel =>
            {
                System.Threading.Interlocked.Increment(ref trades);
                await Task.Delay(50, cancel);
                return second;
            });
            Task<string> Send(string token) => token == first ? Task.FromException<string>(new HttpStatusException(401)) : Task.FromResult(token);
            var answers = Run(() => Task.WhenAll(Enumerable.Range(0, 4).Select(_ => session.SendAsync(Send, default))));
            Assert.That(answers, Is.All.EqualTo(second));
            Assert.That(trades, Is.EqualTo(1), "The later ones take what the first got.");
            Assert.That(session.Token, Is.EqualTo(second));
        }

        [Test]
        public void ProfileNameplatesMapToTheGamesBandsAndLanguages()
        {
            string id = OnlineFixture.UserId("don");
            fixture.Nameplates[id] = Newtonsoft.Json.Linq.JObject.Parse(
                "{\"title\":{\"name\":\"太鼓の達人\",\"nameTranslations\":{\"en\":\"Taiko Master\",\"zh-Hans\":\"太鼓达人\"},\"style\":\"purple\"},\"dan\":{\"index\":11,\"gold\":false}}");
            var profiles = new ProfileCenter(fixture.BaseUrl);
            var english = Run(() => profiles.NameplateAsync(id, "en"));
            Assert.That(english.Title, Is.EqualTo("Taiko Master"));
            Assert.That(english.BandStyle, Is.EqualTo("purple"));
            Assert.That(english.Dan, Is.EqualTo(11));
            Assert.That(english.Gold, Is.False);
            Assert.That(Run(() => profiles.NameplateAsync(id, "zh")).Title, Is.EqualTo("太鼓达人"));
            Assert.That(Run(() => profiles.NameplateAsync(id, "ko")).Title, Is.EqualTo("太鼓の達人"), "No translation: the title's own name.");
            var plain = Run(() => profiles.NameplateAsync(OnlineFixture.UserId("ka"), "en"));
            Assert.That(plain.Title, Is.Empty);
            Assert.That(plain.Dan, Is.EqualTo(-1));

            // The title's layers, each an item of its own slot.
            Assert.That(ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"title\":{\"name\":\"x\",\"style\":\"wood\",\"layers\":{\"band\":\"band/lumen-title-toho_y22\",\"effect\":null,\"icon\":\"icon/lumen-title-crown_gold\"}}}"), "en").Layers,
                Is.EqualTo(new TitleParts("band/lumen-title-toho_y22", null, "icon/lumen-title-crown_gold")));
            // Which picture each part is, by hash, where the site says: a hash that is none, or of a
            // layer the title does not wear, is left out.
            string hash = new string('a', 64);
            var told = ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"title\":{\"name\":\"x\",\"style\":\"gold\",\"layers\":{\"band\":\"band/lumen-title-gold\",\"effect\":\"effect/lumen-title-gold\",\"icon\":null,"
                + "\"hashes\":{\"band\":\"" + hash + "\",\"effect\":\"ABC\",\"icon\":\"" + hash + "\"}}}}"), "en").Layers.Value;
            Assert.That((told.BandHash, told.EffectHash, told.IconHash), Is.EqualTo((hash, (string)null, (string)null)));
            var kept = new PlayerInfo();
            kept.SetProfileLayers(told);
            Assert.That(PlayerInfo.FromJson(kept.ToJson()).ProfileLayers, Is.EqualTo(told), "player.json keeps them.");
        }

        /// <summary>The fixture as the site, its two sources loaded; with a user, 1P signed in to it.</summary>
        OnlineEndpoint[] Site(string user = null, string password = "katsu")
        {
            fixture.SiteSources = new[] { "fanmade", "official" };
            var site = new[] { client.Add(fixture.Source("fanmade", "https://fanmade.example")), client.Add(fixture.Source("official", "https://database.example")) };
            Assert.That(Run(() => client.LoadSiteAsync(site)), Is.All.Null);
            if (user == null) return site;
            var account = Run(() => center.LoginAsync(user, password, "Test"));
            string service = site[0].SsoService, session = Run(() => center.TradeAsync(account.Token, service));
            Run(() => client.UseAccountAsync(site, 0, session, account.UserId, account.Nickname, c => center.TradeAsync(account.Token, service, c)));
            return site;
        }

        [Test]
        public void AnAttemptGoesToTheSiteWithTheScoresOfBothSources()
        {
            var site = Site("don");
            OnlineChart fanmade = client.Chart(site[0].Id, chart.Id), official = client.Chart(site[1].Id, chart.Id);
            var record = new PlayRecord { Speed = 20 };
            record.Inputs.Add((10, 1));
            // The scores are not queued on their own: they are part of the attempt, each with its source
            // and what it was played on.
            var first = client.DanAttemptScore(fanmade, (int)Difficulty.Oni, new OnlineScore { Good = 2, MaxCombo = 2, ClearStatus = 1 }, record, "single");
            var second = client.DanAttemptScore(official, (int)Difficulty.Oni, new OnlineScore { Good = 1, MaxCombo = 1 }, null, "p2");
            Assert.That(site.Select(e => client.UploadQueue.Pending(e.AccountIdOf(0)).Length), Is.All.Zero);
            Assert.That(((string)first["source"], (long)first["difficultyId"]), Is.EqualTo(("fanmade", chart.BlockId("Oni"))));
            Assert.That(((string)second["source"], (long)second["difficultyId"]), Is.EqualTo(("official", chart.BlockId("Oni", "P2"))));
            Assert.That((string)first["audioHash"], Is.EqualTo(fanmade.AudioHash));
            Assert.That((string)first["chartHash"], Is.Not.Empty);
            Assert.That((int)first["replay_data"]["options"]["speed"], Is.EqualTo(20));
            Assert.That(client.DanAttemptScore(new OnlineChart { Server = "elsewhere" }, (int)Difficulty.Oni, new OnlineScore(), null, "single"), Is.Null, "A chart of no source of the site.");

            // Three songs played, the last without a score to give.
            string key = client.SubmitDanAttempt("7", 2, 3, new[] { first, second });
            Drain();
            Assert.That(fixture.DanAttemptPaths, Is.EqualTo(new[] { "/api/v2/game/dan-results" }), "Once, to the site itself.");
            Assert.That(fixture.DanAttemptKeys.Single(), Is.EqualTo(key));
            var sent = fixture.DanAttempts.Single();
            Assert.That(sent.User, Is.EqualTo("don"));
            Assert.That(((string)sent.Body["courseId"], (int)sent.Body["verdict"], sent.Body.Count), Is.EqualTo(("7", 2, 3)));
            var scores = (Newtonsoft.Json.Linq.JArray)sent.Body["scores"];
            Assert.That(scores.Take(2).Select(s => ((string)s["source"], (int)s["good"])), Is.EqualTo(new[] { ("fanmade", 2), ("official", 1) }));
            // No score goes with them: the server works it out from the counts ("score" is deprecated).
            Assert.That(((Newtonsoft.Json.Linq.JObject)scores[0]).ContainsKey("score"), Is.False);
            Assert.That((scores.Count, scores[2].Type), Is.EqualTo((3, Newtonsoft.Json.Linq.JTokenType.Null)), "One entry a song played.");
            Assert.That(fixture.AcceptedScores, Is.Empty, "Nothing went to /game/scores.");
            // What the site saved is the account's score from then on, each on its own source.
            Assert.That(client.Best(fanmade, (int)Difficulty.Oni, 0, "single")?.Score, Is.EqualTo(500000));
            Assert.That(client.Best(official, (int)Difficulty.Oni, 0, "p2")?.Score, Is.EqualTo(250000));
            Assert.That(client.Best(official, (int)Difficulty.Oni, 0, "single"), Is.Null);
        }

        [Test]
        public void AttemptsWaitInTheQueueUntilTheSiteTakesThemWithTheirAward()
        {
            fixture.DanProfileReply = Newtonsoft.Json.Linq.JObject.Parse("{\"granted\":{\"dan\":{\"index\":20,\"verdict\":4,\"upgraded\":true}},\"nameplate\":{}}");
            Site();
            Assert.That(client.SubmitDanAttempt("7", 4, 1), Is.Null, "A guest uploads nothing.");
            var site = Site("don");
            string queue = site[0].SiteAccountIdOf(0);
            Assert.That(site[1].SiteAccountIdOf(0), Is.EqualTo(queue));
            Assert.That(site.Select(e => e.AccountIdOf(0)), Has.None.EqualTo(queue), "Apart from what older versions queued.");
            string key = client.SubmitDanAttempt("7", 4, 1);
            Drain();
            Assert.That((int)client.Award(key).Profile["granted"]["dan"]["index"], Is.EqualTo(20));
            Assert.That(client.DanQueue.Pending(queue), Is.Empty);

            // A site that cannot give the award yet still records the attempt; the game sends the
            // attempt again, so that it is asked for again.
            var granted = fixture.DanProfileReply;
            fixture.DanProfileReply = null;
            string later = client.SubmitDanAttempt("7", 1, 1);
            Drain();
            Assert.That(client.Award(later).Profile, Is.Null);
            Assert.That(client.Award(later).Error, Does.Contain("unreachable"));
            Assert.That(client.DanQueue.Pending(queue).Single().Key, Is.EqualTo(later));
            fixture.DanProfileReply = granted;
            Drain();
            Assert.That(client.Award(later).Profile, Is.Not.Null);
            Assert.That(client.DanQueue.Pending(queue), Is.Empty);

            // While the site is down the attempt waits, also through a restart of the game, and goes up
            // as it was queued.
            fixture.Fail["/api/v2/game/dan-results"] = 503;
            string waiting = client.SubmitDanAttempt("7", 2, 1);
            Drain();
            Assert.That(client.Award(waiting), Is.Null);
            client.Dispose();
            client = new OnlineClient(cache);
            fixture.Fail.TryRemove("/api/v2/game/dan-results", out _);
            Site("don");
            Drain();
            Assert.That(client.Award(waiting), Is.Not.Null);
            Assert.That(fixture.DanAttemptKeys.Last(), Is.EqualTo(waiting));
            Assert.That((int)fixture.DanAttempts.Last().Body["verdict"], Is.EqualTo(2));
        }

        /// <summary>
        /// Attempts a version from before the site's own courses left in the queue, under the account of
        /// one source, still go to that source in the form it takes.
        /// </summary>
        [Test]
        public void AttemptsOlderVersionsQueuedGoToTheirSource()
        {
            var site = Site("don");
            client.DanQueue.Enqueue(site[1].AccountIdOf(0), "0123456789abcdef", "{\"courseId\":\"7\",\"verdict\":3,\"scores\":[{\"difficultyId\":" + chart.BlockId("Oni") + ",\"good\":2,\"ok\":0,\"bad\":0,\"drumroll\":0,\"max_combo\":2}]}");
            // From still earlier: a count of songs.
            client.DanQueue.Enqueue(site[0].AccountIdOf(0), "fedcba9876543210", "{\"courseId\":\"7\",\"verdict\":1,\"songsPlayed\":1}");
            Drain();
            Assert.That(fixture.DanAttemptPaths, Is.EquivalentTo(new[] { "/api/v2/sources/official/game/dan-results", "/api/v2/sources/fanmade/game/dan-attempts" }));
            Assert.That(fixture.DanAttemptKeys, Is.EquivalentTo(new[] { "0123456789abcdef", "fedcba9876543210" }));
            Assert.That(client.Best(client.Chart(site[1].Id, chart.Id), (int)Difficulty.Oni, 0, "single")?.Score, Is.EqualTo(500000), "Its score is of that source.");
            Assert.That(site.Select(e => client.DanQueue.Pending(e.AccountIdOf(0)).Length), Is.All.Zero);
        }

        [Test]
        public void TheSitesPacksComeWithTheSongListsAndACourseByItsCode()
        {
            Assert.That(client.DanPacks, Is.Null);
            Assert.That(Assert.Catch<OnlineException>(() => Run(() => client.DanByCodeAsync("AB12CD"))).Message, Is.EqualTo("SERVER_NOT_CONNECTED"));
            fixture.DanPacks = Newtonsoft.Json.Linq.JArray.Parse("[{\"id\":\"p\",\"dans\":[{\"id\":\"7\",\"code\":\"AB12CD\"}]}]");
            fixture.UnlistedDans = Newtonsoft.Json.Linq.JArray.Parse("[{\"id\":\"8\",\"code\":\"ZZZZZZ\"}]");
            const string route = "GET /api/v2/game/dans";
            int Asked() => fixture.Requests.Count(r => r == route);

            // A site that keeps the packs waiting holds up neither the song lists nor what else is asked of it.
            using var answer = new System.Threading.ManualResetEventSlim();
            fixture.CustomRequest = context =>
            {
                if (context.Request.Url.AbsolutePath == "/api/v2/game/dans") answer.Wait(TimeSpan.FromSeconds(30));
                return false;
            };
            fixture.Fail["/api/v2/game/dans"] = 500;
            var load = Task.Run(() => Site());
            Assert.That(load.Wait(TimeSpan.FromSeconds(5)), Is.True, "The song lists waited for the packs.");
            var site = load.Result;
            Assert.That(Task.Run(() => client.LoadCatalogAsync(site[0])).Wait(TimeSpan.FromSeconds(5)), Is.True, "The packs' request holds the transport.");
            Assert.That(client.DanPacksNow, Is.EqualTo(OnlineClient.DanPacksState.Loading));
            var again = client.LoadDanPacksAsync();
            answer.Set();
            Run(() => again);
            Assert.That(Asked(), Is.EqualTo(1), "Asked twice, sent once.");
            Assert.That((client.DanPacks, client.DanPacksNow), Is.EqualTo(((Newtonsoft.Json.Linq.JArray)null, OnlineClient.DanPacksState.Failed)));

            // Failed once, they can be asked for by themselves.
            fixture.Fail.TryRemove("/api/v2/game/dans", out _);
            Run(() => client.LoadDanPacksAsync());
            Assert.That((string)client.DanPacks.Single()["id"], Is.EqualTo("p"));
            Assert.That((string)Run(() => client.DanByCodeAsync("ZZZZZZ"))["id"], Is.EqualTo("8"), "In a pack or not.");
            Assert.That(Assert.Catch<HttpStatusException>(() => Run(() => client.DanByCodeAsync("NOSUCH"))).Status, Is.EqualTo(404));

            // Packs that cannot be read leave the ones there were, and the song lists load all the same.
            fixture.Fail["/api/v2/game/dans"] = 500;
            fixture.Charts.Add(new OnlineFixture.Chart { Tja = chart.Tja, Audio = chart.Audio });
            Assert.That(Run(() => client.LoadSiteAsync(site)), Is.All.Null);
            Assert.That(site.Select(e => e.ChartCount), Is.All.EqualTo(2));
            Run(() => client.LoadDanPacksAsync());
            Assert.That((string)client.DanPacks.Single()["id"], Is.EqualTo("p"));
            Assert.That(client.DanPacksNow, Is.EqualTo(OnlineClient.DanPacksState.Loaded));
        }

        [Test]
        public void BothSeatsOnOneAccountUploadItsScoresOnce()
        {
            var e = Catalog();
            SignIn(e, 0, "don", "katsu");
            SignIn(e, 1, "don", "katsu");
            Assert.That(e.AccountIdOf(0), Is.EqualTo(e.AccountIdOf(1)));
            var listed = client.Chart(e.Id, chart.Id);
            client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 1, MaxCombo = 1 }, seat: 0, side: "single");
            client.Submit(listed, (int)Difficulty.Oni, new OnlineScore { Good = 2, MaxCombo = 2 }, seat: 1, side: "p2");
            Drain();
            Assert.That(fixture.AcceptedScores.Select(s => (long)s["good"]), Is.EquivalentTo(new[] { 1L, 2L }));
            // Each seat played its own block (2P the P2 one); both seats see both plays.
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 0, "single")?.Score, Is.EqualTo(250000));
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 1, "p2")?.Score, Is.EqualTo(500000));
            Assert.That(e.Seats[0].ScoreCount, Is.EqualTo(2));
            Assert.That(e.Seats[1].ScoreCount, Is.EqualTo(2));
        }

        /// <summary>
        /// Another player taking the seat while an upload pass is on its way: what the first one had
        /// queued is not sent as theirs, and what was sent is not theirs either.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WhatIsLeftInAQueueIsNotSentAsThePlayerWhoTookTheSeat(bool attempts)
        {
            var site = Site("don");
            var listed = client.Chart(site[0].Id, chart.Id);
            string queue = attempts ? site[0].SiteAccountIdOf(0) : site[0].AccountIdOf(0);
            string[] Waiting() => attempts ? client.DanQueue.Pending(queue).Select(q => q.Key).ToArray() : client.UploadQueue.Pending(queue).Select(q => q.Key).ToArray();
            string route = attempts ? "/api/v2/game/dan-results" : "/api/v2/sources/fanmade/game/scores";
            using var sending = new System.Threading.ManualResetEventSlim();
            using var answer = new System.Threading.ManualResetEventSlim();
            fixture.CustomRequest = context =>
            {
                if (context.Request.HttpMethod != "POST" || context.Request.Url.AbsolutePath != route || sending.IsSet) return false;
                sending.Set();
                answer.Wait(TimeSpan.FromSeconds(10));
                return false;
            };
            for (int i = 0; i < 2; i++)
            {
                var score = new OnlineScore { Good = i + 1, MaxCombo = i + 1 };
                if (attempts) client.SubmitDanAttempt("7", 2, 1, new[] { client.DanAttemptScore(listed, (int)Difficulty.Oni, score, null, "single") });
                else client.Submit(listed, (int)Difficulty.Oni, score, side: "single");
            }
            Assert.That(sending.Wait(TimeSpan.FromSeconds(10)), Is.True);
            // The sign-in waits for the request under way, and is next in line after it.
            var account = Run(() => center.LoginAsync("ka", "don", "Test"));
            string session = Run(() => center.TradeAsync(account.Token, site[0].SsoService));
            using var waiting = new System.Threading.ManualResetEventSlim();
            var signIn = Task.Run(() =>
            {
                var use = client.UseAccountAsync(site, 0, session, account.UserId, account.Nickname, null);
                waiting.Set();
                return use;
            });
            Assert.That(waiting.Wait(TimeSpan.FromSeconds(10)), Is.True);
            answer.Set();
            Run(() => signIn);
            Drain();

            var users = attempts ? fixture.DanAttempts.Select(a => a.User) : fixture.AcceptedUsers;
            Assert.That(users, Is.EqualTo(new[] { "don" }));
            Assert.That(Waiting().Length, Is.EqualTo(1), "The second waits for its own player.");
            Assert.That(site.Select(e => e.Seats[0].ScoreCount), Is.All.Zero, "The first one's score is not the new player's.");

            var back = Run(() => center.LoginAsync("don", "katsu", "Test"));
            session = Run(() => center.TradeAsync(back.Token, site[0].SsoService));
            Run(() => client.UseAccountAsync(site, 0, session, back.UserId, back.Nickname, null));
            Drain();
            Assert.That(users, Is.EqualTo(new[] { "don", "don" }));
            Assert.That(Waiting(), Is.Empty);
        }

        [Test]
        public void TheAccountCenterAnswersAreChecked()
        {
            Assert.That(Assert.Catch<HttpStatusException>(() => Run(() => center.LoginAsync("don", "wrong", "Test"))).Status, Is.EqualTo(401));
            var account = Run(() => center.LoginAsync("don", "katsu", "Test"));
            account.Username = "";
            Assert.That(Run(() => center.TradeAsync(account, OnlineFixture.Service)), Has.Length.EqualTo(64));
            Assert.That(account.Username, Is.EqualTo("don"), "A trade for a remembered account refreshes who it is.");
            Run(() => center.LogoutAsync(account.Token));
            Assert.That(Assert.Catch<HttpStatusException>(() => Run(() => center.TradeAsync(account, OnlineFixture.Service))).Status, Is.EqualTo(401));
            Assert.That(Assert.Catch<HttpStatusException>(() => Run(() => center.TradeAsync(account.Token, OnlineFixture.Service))).Status, Is.EqualTo(401));
        }
    }
}

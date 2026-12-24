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
                Assert.That(url, Is.EqualTo(center.Issuer + "/game/authorize/?code=" + code));
            }, default));
            Assert.That(account.Username, Is.EqualTo("ka"));
            Assert.That(fixture.AccountTokens[account.Token], Is.EqualTo("ka"));
            Assert.That(fixture.Requests, Has.None.EqualTo("POST /api/v1/game/account/login"));
        }

        [TestCase(404, "device", "DEVICE_UNAVAILABLE")]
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

        [TestCase(202)]
        [TestCase(429)]
        public void BrowserAuthorizationContinuesPolling(int firstStatus)
        {
            int polls = 0;
            var elapsed = new System.Diagnostics.Stopwatch();
            fixture.ApprovedDeviceUser = "ka";
            fixture.CustomRequest = context =>
            {
                if (!context.Request.Url.AbsolutePath.EndsWith("/device/token") || ++polls != 1) return false;
                elapsed.Start();
                fixture.Reply(context, firstStatus, new Newtonsoft.Json.Linq.JObject { ["pending"] = true });
                return true;
            };
            Assert.That(Run(() => center.BrowserLoginAsync("1P", (_, _) => {}, default)).Username, Is.EqualTo("ka"));
            Assert.That(polls, Is.EqualTo(2));
            Assert.That(elapsed.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(firstStatus == 429 ? 5900 : 900));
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
        public void ASignInNobodyCameBackToAsksAtTheUsualTimes()
        {
            var returned = new PageReturn();
            var clock = new System.Diagnostics.Stopwatch();
            var polls = new System.Collections.Generic.List<long>();
            fixture.CustomRequest = context =>
            {
                if (context.Request.Url.AbsolutePath != "/api/v1/game/account/device/token") return false;
                polls.Add(clock.ElapsedMilliseconds);
                if (polls.Count == 2) fixture.ApprovedDeviceUser = "ka";
                return false;
            };
            Run(() => center.BrowserLoginAsync("1P", (_, _) => clock.Start(), default, returned));
            Assert.That(polls.Count, Is.EqualTo(2));
            Assert.That(polls[0], Is.GreaterThanOrEqualTo(900));
            Assert.That(polls[1] - polls[0], Is.GreaterThanOrEqualTo(900));
        }

        [Test]
        public void OnlyAWindowOfTheGamesOwnIsGivenThePageThatComesBack()
        {
            string page = null;
            fixture.ApprovedDeviceUser = "ka";
            Run(() => center.BrowserLoginAsync("1P", (url, _) => page = url, default));
            Assert.That(page, Does.Not.Contain("return"), "The page for a browser, and for the QR code.");
            Assert.That(AccountCenter.Returning(page), Is.EqualTo(page + "&return=app"));
            Assert.That(AccountCenter.ReturningFromBrowser(page), Is.EqualTo(page + "&return=browser"));
        }

        [Test]
        public void WindowsStartsTheGameForTheReturnAddressWithoutAWindow()
        {
            Assert.That(WindowsLoginReturn.Command(@"C:\Games\Our Taiko\OurTaikoPlay.exe"),
                Is.EqualTo("\"C:\\Games\\Our Taiko\\OurTaikoPlay.exe\" -batchmode -nographics -nolog \"%1\""));
            Assert.That(WindowsLoginReturn.StartedForReturn(new[] { "OurTaikoPlay.exe", "-batchmode", "-nographics", "-nolog", "org.ourtaiko.play:/login" }), Is.True);
            Assert.That(WindowsLoginReturn.StartedForReturn(new[] { "OurTaikoPlay.exe", "ORG.OURTAIKO.PLAY:/login" }), Is.True, "Schemes have no case.");
            Assert.That(WindowsLoginReturn.StartedForReturn(new[] { "OurTaikoPlay.exe" }), Is.False);
            Assert.That(WindowsLoginReturn.StartedForReturn(new[] { "OurTaikoPlay.exe", "-screen-width", "1280", @"D:\org.ourtaiko.play\song.tja" }), Is.False);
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
            var none = System.Xml.Linq.XDocument.Parse("<manifest><application /></manifest>");
            Assert.Throws<UnityEditor.Build.BuildFailedException>(() => OurTaiko.Editor.AndroidLoginReturn.Register(none));
            filters[0].Parent.SetAttributeValue(android + "launchMode", "standard");
            Assert.Throws<UnityEditor.Build.BuildFailedException>(() => OurTaiko.Editor.AndroidLoginReturn.Register(manifest));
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
        public void TheDeviceNotesWhenEachAccountWasLastPlayedAs()
        {
            Directory.CreateDirectory(cache);
            string path = Path.Combine(cache, AccountStore.FileName);
            var store = new AccountStore(path, "test");
            var time = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
            store.Now = () => time;
            OurTaikoAccount don = Account("don"), ka = Account("ka"), bachi = Account("bachi");
            store.Remember(don); store.Remember(ka); store.Remember(bachi);
            Assert.That(store.ByLastUse().Select(a => a.Username), Is.EqualTo(new[] { "bachi", "ka", "don" }),
                "Accounts nobody has played as since they were kept: the one kept last first.");

            store.Seat(0, ka);
            time = time.AddMinutes(5);
            store.Seat(1, don);
            Assert.That(ka.LastUsed, Is.EqualTo(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds()));
            Assert.That(store.ByLastUse().Select(a => a.Username), Is.EqualTo(new[] { "don", "ka", "bachi" }), "The one played as last first.");
            Assert.That(store.Saved.Select(a => a.Username), Is.EqualTo(new[] { "don", "ka", "bachi" }), "The saved list itself keeps its order.");

            // A sign-in of the same player that is not kept still counts for the kept one.
            time = time.AddMinutes(5);
            store.Seat(0, Account("bachi"));
            Assert.That(store.ByLastUse()[0].Username, Is.EqualTo("bachi"));

            store.Save();
            var again = new AccountStore(path, "test");
            again.Load();
            Assert.That(again.ByLastUse().Select(a => a.Username), Is.EqualTo(new[] { "bachi", "don", "ka" }), "The times are kept with the accounts.");
        }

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
            foreach (var issuer in new[] { "http://example.org", "ftp://127.0.0.1", "https://user@example.org", "nonsense" })
            {
                fixture.ChangeBootstrap = reply => reply["sso"]["issuer"] = issuer;
                Run(() => client.LoadCatalogAsync(e));
                Assert.That(e.SsoService, Is.Empty, issuer);
            }
            fixture.ChangeBootstrap = null;
            fixture.AccountCenter = false;
            Run(() => client.LoadCatalogAsync(e));
            Assert.That(e.SsoIssuer, Is.Empty);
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

            var fixedSession = new GameSession(first, null);
            Assert.That(Assert.Catch<HttpStatusException>(() => Run(() => fixedSession.SendAsync(Send, default))).Status, Is.EqualTo(401),
                "A session nothing can replace hands the refusal on.");
            Assert.That(Assert.Catch<OnlineException>(() => new GameSession("not a session", null)).Message, Is.EqualTo("API_TOKEN_INVALID"));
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
            Assert.That(ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse("{\"title\":{\"name\":\"x\",\"style\":\"rainbow\"},\"dan\":{\"index\":99}}"), "en").BandStyle, Is.EqualTo("rainbow"));
            Assert.That(ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse("{\"dan\":{\"index\":99}}"), "en").Dan, Is.EqualTo(-1));

            // The title's layers, each an item of its own slot; anything else is none, and the title
            // is drawn as its style.
            Assert.That(ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"title\":{\"name\":\"x\",\"style\":\"wood\",\"layers\":{\"band\":\"band/lumen-title-toho_y22\",\"effect\":null,\"icon\":\"icon/lumen-title-crown_gold\"}}}"), "en").Layers,
                Is.EqualTo(new TitleParts("band/lumen-title-toho_y22", null, "icon/lumen-title-crown_gold")));
            Assert.That(ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"title\":{\"name\":\"x\",\"style\":\"gold\",\"layers\":{\"band\":\"icon/lumen-title-crown_gold\"}}}"), "en").Layers, Is.Null);
            Assert.That(ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"title\":{\"name\":\"x\",\"style\":\"gold\",\"layers\":{\"band\":\"band/lumen-title-gold\",\"icon\":\"band/lumen-title-gold\"}}}"), "en").Layers,
                Is.EqualTo(new TitleParts("band/lumen-title-gold", null, null)), "An item out of its slot is none.");
            Assert.That(ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse("{\"title\":{\"name\":\"x\",\"style\":\"gold\"}}"), "en").Layers, Is.Null);
            // Whether the effect runs over the plate, as the title says; nothing overflows without one.
            Assert.That(ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"title\":{\"name\":\"x\",\"style\":\"gold\",\"layers\":{\"band\":\"band/lumen-title-gold\",\"effect\":\"effect/lumen-title-gold\",\"effectOverflow\":true}}}"), "en").Layers,
                Is.EqualTo(new TitleParts("band/lumen-title-gold", "effect/lumen-title-gold", null, effectOverflow: true)));
            Assert.That(ProfileNameplate.From(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"title\":{\"name\":\"x\",\"style\":\"wood\",\"layers\":{\"band\":\"band/lumen-title-wood\",\"effectOverflow\":true}}}"), "en").Layers,
                Is.EqualTo(new TitleParts("band/lumen-title-wood", null, null)));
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

        [Test]
        public void AnAttemptGoesToDanResultsWithItsSongsScores()
        {
            fixture.Dans = Newtonsoft.Json.Linq.JArray.Parse("[]");
            fixture.DanProfileReply = Newtonsoft.Json.Linq.JObject.Parse("{\"granted\":{}}");
            var e = Catalog();
            SignIn(e, 0, "don", "katsu");
            var listed = client.Chart(e.Id, chart.Id);
            var record = new PlayRecord { Speed = 20 };
            record.Inputs.Add((10, 1));
            // The score is not queued on its own: it is part of the attempt, with what it was played on.
            var score = client.DanAttemptScore(fixture.BaseUrl, listed, (int)Difficulty.Oni, new OnlineScore { Good = 2, MaxCombo = 2, ClearStatus = 1 }, record, "single");
            Assert.That(client.UploadQueue.Pending(e.AccountIdOf(0)), Is.Empty);
            Assert.That((long)score["difficultyId"], Is.EqualTo(chart.BlockId("Oni")));
            Assert.That((string)score["audioHash"], Is.EqualTo(listed.AudioHash));
            Assert.That((string)score["chartHash"], Is.Not.Empty);
            Assert.That((int)score["replay_data"]["options"]["speed"], Is.EqualTo(20));
            Assert.That(client.DanAttemptScore("https://elsewhere.example", listed, (int)Difficulty.Oni, new OnlineScore(), null, "single"), Is.Null, "Another server's attempt does not take it.");
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 0, "single"), Is.Null);
            client.SubmitDanAttempt(fixture.BaseUrl, "7", 2, 2, new[] { score, null });
            Drain();
            var sent = fixture.DanAttempts.Single().Body;
            Assert.That(fixture.DanAttemptPaths.Single(), Is.EqualTo("/api/v2/game/dan-results"));
            Assert.That(sent.ContainsKey("songsPlayed"), Is.False, "The scores say how many songs were played.");
            var scores = (Newtonsoft.Json.Linq.JArray)sent["scores"];
            Assert.That((int)scores[0]["good"], Is.EqualTo(2));
            // No score goes with it: the server works it out from the counts ("score" is deprecated).
            Assert.That(((Newtonsoft.Json.Linq.JObject)scores[0]).ContainsKey("score"), Is.False);
            Assert.That(scores[1].Type, Is.EqualTo(Newtonsoft.Json.Linq.JTokenType.Null));
            Assert.That(fixture.AcceptedScores, Is.Empty, "Nothing went to /game/scores.");
            // What the server saved is the account's score from then on: two 良 of four notes.
            Assert.That(client.Best(listed, (int)Difficulty.Oni, 0, "single")?.Score, Is.EqualTo(500000));
            // One entry a song played, whatever was given.
            client.SubmitDanAttempt(fixture.BaseUrl, "7", 2, 2, new[] { score });
            Drain();
            var padded = (Newtonsoft.Json.Linq.JArray)fixture.DanAttempts.Last().Body["scores"];
            Assert.That(padded.Count, Is.EqualTo(2));
            Assert.That(padded[1].Type, Is.EqualTo(Newtonsoft.Json.Linq.JTokenType.Null));
            Assert.That(fixture.DanAttemptPaths, Is.All.EqualTo("/api/v2/game/dan-results"));
            // An attempt a version before this one left in the queue, a count of songs, still goes
            // where that form is taken.
            client.DanQueue.Enqueue(e.AccountIdOf(0), "0123456789abcdef0123456789abcdef", "{\"courseId\":\"7\",\"verdict\":1,\"songsPlayed\":1}");
            client.RetryNow();
            Drain();
            Assert.That(fixture.DanAttemptPaths.Last(), Is.EqualTo("/api/v2/game/dan-attempts"));
            Assert.That((int)fixture.DanAttempts.Last().Body["songsPlayed"], Is.EqualTo(1));
        }

        [Test]
        public void ServerCoursesComeWithTheCatalogAndAttemptsGoUpWithTheirAward()
        {
            fixture.Dans = Newtonsoft.Json.Linq.JArray.Parse("[{\"format\":1,\"id\":\"7\",\"title\":{\"ja\":\"十段\"},\"color\":3,\"official\":true," +
                "\"songs\":[{\"chart\":{\"id\":\"" + chart.Id + "\",\"course\":\"Oni\"},\"title\":\"Fixture Song\"}]," +
                "\"exams\":[{\"type\":\"gauge\",\"range\":\"more\",\"value\":[100]}],\"rewards\":{\"dan\":20}}]");
            fixture.DanProfileReply = Newtonsoft.Json.Linq.JObject.Parse("{\"granted\":{\"dan\":{\"index\":20,\"verdict\":4,\"upgraded\":true},\"titles\":[{\"id\":\"m\",\"name\":\"太鼓の達人\",\"new\":true}]},\"nameplate\":{}}");
            var e = Catalog();
            var listed = client.Dans.Single();
            Assert.That(listed.Server, Is.EqualTo(fixture.BaseUrl));
            Assert.That((string)listed.Dans[0]["id"], Is.EqualTo("7"));
            // Kept apart from the answer: a node of it would hold the whole catalog in memory.
            Assert.That(listed.Dans.Parent, Is.Null);
            var entries = DanCourseLoader.LoadServer(listed.Server, listed.Dans, new DanCourseResolver(Array.Empty<SongDefinition>(), (server, id) => null));
            Assert.That(entries.Single().Course.Id, Is.EqualTo("7"));
            Assert.That(entries.Single().Course.DanIndex, Is.EqualTo(20));

            Assert.That(client.SubmitDanAttempt(fixture.BaseUrl, "7", 4, 1), Is.Null, "A guest uploads nothing.");
            SignIn(e, 0, "don", "katsu");
            string key = client.SubmitDanAttempt(fixture.BaseUrl + "/", "7", 4, 1);
            Assert.That(key, Is.Not.Null);
            Drain();
            var sent = fixture.DanAttempts.Single();
            Assert.That(sent.User, Is.EqualTo("don"));
            Assert.That((string)sent.Body["courseId"], Is.EqualTo("7"));
            Assert.That((int)sent.Body["verdict"], Is.EqualTo(4));
            // A song without a score of its own is still a song played.
            Assert.That(sent.Body.ContainsKey("songsPlayed"), Is.False);
            Assert.That(((Newtonsoft.Json.Linq.JArray)sent.Body["scores"]).Single().Type, Is.EqualTo(Newtonsoft.Json.Linq.JTokenType.Null));
            Assert.That(fixture.DanAttemptPaths.Single(), Is.EqualTo("/api/v2/game/dan-results"));
            var award = client.Award(key);
            Assert.That((int)award.Profile["granted"]["dan"]["index"], Is.EqualTo(20));
            Assert.That(client.DanQueue.Pending(e.AccountIdOf(0)), Is.Empty);

            // A server that cannot reach Profile still records the attempt; the game says it comes later
            // and sends the attempt again, so that the server asks Profile again.
            var granted = fixture.DanProfileReply;
            fixture.DanProfileReply = null;
            string later = client.SubmitDanAttempt(fixture.BaseUrl, "7", 1, 1);
            Drain();
            Assert.That(client.Award(later).Profile, Is.Null);
            Assert.That(client.Award(later).Error, Does.Contain("unreachable"));
            Assert.That(client.DanQueue.Pending(e.AccountIdOf(0)).Single().Key, Is.EqualTo(later));
            int uploads = fixture.DanAttempts.Count;
            fixture.DanProfileReply = granted;
            Drain();
            Assert.That(fixture.DanAttempts.Count, Is.GreaterThan(uploads));
            Assert.That((int)fixture.DanAttempts.Last().Body["verdict"], Is.EqualTo(1));
            Assert.That(client.Award(later).Profile, Is.Not.Null);
            Assert.That(client.DanQueue.Pending(e.AccountIdOf(0)), Is.Empty);

            // While the server is down the attempt waits in the queue.
            fixture.Fail["/api/v2/game/dan-results"] = 503;
            string waiting = client.SubmitDanAttempt(fixture.BaseUrl, "7", 2, 1);
            Drain();
            Assert.That(client.Award(waiting), Is.Null);
            Assert.That(client.DanQueue.Pending(e.AccountIdOf(0)).Length, Is.EqualTo(1));
            fixture.Fail.TryRemove("/api/v2/game/dan-results", out _);
            Drain();
            Assert.That(client.Award(waiting), Is.Not.Null);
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

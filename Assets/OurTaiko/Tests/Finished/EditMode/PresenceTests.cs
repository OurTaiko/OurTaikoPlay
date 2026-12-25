using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The site's presence without a server: what a seat reports and when (Presence).
    /// </summary>
    public sealed class PresenceTests
    {
        /// <summary>A site that answers at once and keeps what it was told.</summary>
        sealed class Site : IPresenceSite
        {
            public readonly List<JObject> Reports = new List<JObject>();
            /// <summary>An HTTP status to refuse with, or -1 for no answer at all; 0 answers.</summary>
            public int Fail;
            public int Interval = 30;
            public bool Current { get; set; } = true;

            public Task<string> ReportAsync(string body, CancellationToken cancel)
            {
                Reports.Add(JObject.Parse(body));
                if (Fail < 0) return Task.FromException<string>(new OnlineException("NETWORK_ERROR"));
                if (Fail > 0) return Task.FromException<string>(new HttpStatusException(Fail));
                var answer = new JObject { ["cameOnline"] = new JArray(), ["interval"] = Interval };
                return Task.FromResult(answer.ToString());
            }

            public Task LeaveAsync(string session, CancellationToken cancel) => Task.CompletedTask;
        }

        static readonly string Don = OnlineFixture.UserId("don"), Friend = OnlineFixture.UserId("friend");
        const string Chart = "0123456789abcdef0123456789abcdef";

        static JObject Entry(string user, string kind = "online", string nickname = "Friend", string avatar = "sso/avatars/a/b.webp")
            => new JObject { ["userId"] = user, ["nickname"] = nickname, ["avatarPath"] = avatar, ["kind"] = kind };

        double now;
        Presence presence;

        [SetUp]
        public void SetUp()
        {
            now = 1000;
            presence = new Presence(() => now);
        }

        /// <summary>Lets `seconds` pass and sends what is due.</summary>
        void After(double seconds)
        {
            now += seconds;
            presence.Pump();
        }

        [Test]
        public void AReportSaysOnlyWhatTheSiteKnows()
        {
            var menu = JObject.Parse(new PresenceActivity(PresenceActivity.Menu).Body("abcdefgh"));
            Assert.That(menu.Properties().Select(p => p.Name), Is.EquivalentTo(new[] { "session", "activity" }), "The site refuses a field it does not know.");
            Assert.That(((string)menu["session"], (string)menu["activity"]), Is.EqualTo(("abcdefgh", "menu")));

            var playing = JObject.Parse(new PresenceActivity(PresenceActivity.Playing, "fanmade", Chart, "", "Oni", PresenceActivity.Double, 200).Body("s"));
            Assert.That(playing.ToString(Newtonsoft.Json.Formatting.None), Is.EqualTo(
                "{\"session\":\"s\",\"activity\":\"playing\",\"source\":\"fanmade\",\"chartId\":\"" + Chart + "\",\"course\":\"Oni\",\"mode\":\"double\",\"ttl\":200}"));

            // A song of the player's own folders, a numbered chart of an older server, a chart without its source: no id leaves.
            foreach (var local in new[]
            {
                new PresenceActivity(PresenceActivity.Playing, "", "", "", "Oni", PresenceActivity.Single),
                new PresenceActivity(PresenceActivity.Playing, "fanmade", "12345", "", "Oni", PresenceActivity.Single),
                new PresenceActivity(PresenceActivity.Playing, "", Chart, "", "Oni", PresenceActivity.Single),
            })
            {
                var body = JObject.Parse(local.Body("s"));
                Assert.That(body.Properties().Select(p => p.Name), Is.EquivalentTo(new[] { "session", "activity", "course", "mode" }));
            }
            var dan = JObject.Parse(new PresenceActivity(PresenceActivity.Dan, "official", "", Chart).Body("s"));
            Assert.That(((string)dan["source"], (string)dan["danId"], dan["chartId"]), Is.EqualTo(("official", Chart, (JToken)null)));
        }

        [Test]
        public void ASeatReportsWhenItSitsDownAndEveryInterval()
        {
            var site = new Site();
            presence.Pump();
            Assert.That(site.Reports, Is.Empty, "Nobody sits there.");
            presence.Use(0, Don, site);
            presence.Pump();
            Assert.That(site.Reports.Count, Is.EqualTo(1));
            Assert.That(((string)site.Reports[0]["session"], (string)site.Reports[0]["activity"]), Is.EqualTo((presence.SessionOf(0), "menu")));
            Assert.That(presence.SessionOf(0), Does.Match("^[A-Za-z0-9_-]{8,64}$"));
            Assert.That(presence.SessionOf(1), Is.Not.EqualTo(presence.SessionOf(0)), "Each seat is a session of its own.");

            After(29);
            Assert.That(site.Reports.Count, Is.EqualTo(1), "Not before the interval.");
            After(1);
            Assert.That(site.Reports.Count, Is.EqualTo(2));

            // The site names another interval.
            site.Interval = 60;
            After(30);
            Assert.That(site.Reports.Count, Is.EqualTo(3));
            After(59);
            Assert.That(site.Reports.Count, Is.EqualTo(3));
            After(1);
            Assert.That(site.Reports.Count, Is.EqualTo(4));
        }

        [Test]
        public void APlayIsReportedOnceAndNotAgainWhileItHolds()
        {
            var site = new Site();
            presence.Use(0, Don, site);
            presence.Pump();
            presence.Set(0, new PresenceActivity(PresenceActivity.Playing, "fanmade", Chart, "", "Oni", PresenceActivity.Single, 180));
            After(10);
            Assert.That(site.Reports.Count, Is.EqualTo(2));
            Assert.That((int)site.Reports[1]["ttl"], Is.EqualTo(180));
            for (int i = 0; i < 16; i++) After(10);
            Assert.That(site.Reports.Count, Is.EqualTo(2), "Nothing is sent during the song.");
            // Still at it as the report runs out (a long pause): said once more, before it does.
            After(180 - 160 - Presence.HoldMarginSeconds);
            Assert.That(site.Reports.Count, Is.EqualTo(3));
            // The result is another activity: at once.
            presence.Set(0, new PresenceActivity(PresenceActivity.Result, "fanmade", Chart, "", "Oni", PresenceActivity.Single));
            After(Presence.MinGapSeconds);
            Assert.That((string)site.Reports.Last()["activity"], Is.EqualTo("result"));
            Assert.That(site.Reports.Last()["ttl"], Is.Null);
        }

        [Test]
        public void AFailedReportWaitsForTheNextInterval()
        {
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try
            {
                var site = new Site { Fail = -1 };
                presence.Use(0, Don, site);
                presence.Pump();
                After(Presence.MinGapSeconds - 1);
                Assert.That(site.Reports.Count, Is.EqualTo(1));
                // Never said: said again as soon as it may be.
                After(1);
                Assert.That(site.Reports.Count, Is.EqualTo(2));
                site.Fail = 0;
                After(Presence.MinGapSeconds);
                Assert.That(site.Reports.Count, Is.EqualTo(3));
                After(Presence.MinGapSeconds);
                Assert.That(site.Reports.Count, Is.EqualTo(3), "Said now: the interval again.");

                // A report the site refuses as wrong is not repeated until the activity changes.
                site.Fail = 400;
                presence.Set(0, new PresenceActivity(PresenceActivity.Dan));
                After(Presence.MinGapSeconds);
                Assert.That(site.Reports.Count, Is.EqualTo(4));
                After(Presence.MinGapSeconds);
                Assert.That(site.Reports.Count, Is.EqualTo(4));
                After(Presence.DefaultIntervalSeconds);
                Assert.That(site.Reports.Count, Is.EqualTo(5), "It is still how the site knows the player is there.");
            }
            finally { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false; }
        }

        /// <summary>
        /// Against the fixture: a seat signed in to a site's source reports to the site and hears
        /// its answer, says it is gone as it is signed out, and leaves a site from before presence alone.
        /// </summary>
        [Test]
        public void ASeatReportsToTheSiteItsServerIsASourceOf()
        {
            string cache = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ourtaiko-fanmade-" + System.Guid.NewGuid().ToString("N"));
            var fixture = new OnlineFixture { PresenceOn = true, PresenceInterval = 45, SiteSources = new[] { "fanmade" } };
            var client = new OnlineClient(cache);
            // The game's own presence is the one a sign-out tells; its continuations need no main thread here.
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                fixture.Charts.Add(new OnlineFixture.Chart { Tja = System.Text.Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja()) });
                var endpoint = client.Add(fixture.Source("fanmade", "https://fanmade.example"));
                Assert.That(Run(() => client.LoadSiteAsync(new[] { endpoint })), Is.All.Null);
                var center = new AccountCenter(fixture.BaseUrl);
                var account = Run(() => center.LoginAsync("don", "katsu", "Test"));
                string service = endpoint.SsoService;
                string session = Run(() => center.TradeAsync(account.Token, service));
                Run(() => client.UseAccountAsync(new[] { endpoint }, 0, session, account.UserId, account.Nickname, c => center.TradeAsync(account.Token, service, c)));

                var shared = Presence.Shared;
                // An editor that has left play mode keeps the game's own put away, as the quit left it (L10nPlaySessionTests).
                shared.Resume();
                var heard = new List<FriendOnline>();
                shared.CameOnline += heard.Add;
                try
                {
                    fixture.CameOnline.Enqueue(Entry(Friend, "game"));
                    shared.Set(0, new PresenceActivity(PresenceActivity.Playing, "fanmade", Chart, "", "Oni", PresenceActivity.Single, 200));
                    shared.Follow(0, endpoint);
                    shared.Follow(0, endpoint);
                    shared.Pump();
                    Wait(() => heard.Count == 1, "The site's answer was not heard.");
                    Assert.That(fixture.Requests, Has.Exactly(1).EqualTo("PUT " + Presence.Route));
                    Assert.That(fixture.PresenceReports.TryPeek(out var report), Is.True);
                    Assert.That(report.User, Is.EqualTo("don"));
                    Assert.That(((string)report.Body["session"], (string)report.Body["activity"], (string)report.Body["chartId"], (int)report.Body["ttl"]),
                        Is.EqualTo((shared.SessionOf(0), "playing", Chart, 200)));
                    Assert.That((heard[0].UserId, heard[0].Kind), Is.EqualTo((Friend, FriendOnline.Game)));

                    // Signed out: the site is told while the seat can still speak for the player.
                    client.SignOut(endpoint, 0);
                    Wait(() => fixture.PresenceLeaves.Count == 1, "Leaving was not said.");
                    Assert.That(fixture.PresenceLeaves.TryPeek(out var left), Is.True);
                    Assert.That(left, Is.EqualTo(("don", shared.SessionOf(0))));
                    shared.Follow(0, endpoint);
                    shared.Pump();
                    Assert.That(fixture.Requests, Has.Exactly(1).EqualTo("PUT " + Presence.Route), "A guest's seat reports nothing.");
                }
                finally
                {
                    shared.CameOnline -= heard.Add;
                    shared.Leave(0);
                }
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(context);
                client.Dispose();
                fixture.Dispose();
                try { System.IO.Directory.Delete(cache, true); } catch (System.IO.IOException) { }
            }
        }

        static T Run<T>(System.Func<Task<T>> body) => Task.Run(body).GetAwaiter().GetResult();
        static void Run(System.Func<Task> body) => Task.Run(body).GetAwaiter().GetResult();

        /// <summary>Waits up to ten seconds for what another thread brings.</summary>
        static void Wait(System.Func<bool> done, string otherwise)
        {
            var until = System.DateTime.UtcNow.AddSeconds(10);
            while (!done())
            {
                if (System.DateTime.UtcNow > until) Assert.Fail(otherwise);
                Thread.Sleep(10);
            }
        }
    }
}

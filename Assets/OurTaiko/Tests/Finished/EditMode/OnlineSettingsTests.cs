using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>An account's own game settings: read from the site's answer, kept an account, and a seat's while its player sits there.</summary>
    public sealed class OnlineSettingsTests
    {
        const string Full = "{\"scoreTableCourses\":\"hard\",\"playOptions\":{\"speed\":20,\"doron\":true,\"abekobe\":false,\"random\":\"kimagure\",\"neiro\":-1}}";

        static (int, bool, bool, RandomMode, int)? Options(string settings)
        {
            var o = PlayerGameSettings.Read(JToken.Parse(settings)).PlayOptions;
            return o == null ? ((int, bool, bool, RandomMode, int)?)null : (o.speed, o.display, o.inverse, o.random, o.neiro);
        }

        [Test]
        public void ReadsWhatTheSiteAnswers()
        {
            var read = PlayerGameSettings.Read(JToken.Parse(Full));
            Assert.That(read.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Hard));
            Assert.That(Options(Full), Is.EqualTo((20, true, false, RandomMode.Kimagure, PlayOptions.Mute)));
            Assert.That(read.PlayOptions.auto, Is.False);
            string[] courses = { "oni_ura", "easy", "normal", "hard", "oni", "ura" };
            for (int i = 0; i < courses.Length; i++)
                Assert.That(PlayerGameSettings.Read(new JObject { ["scoreTableCourses"] = courses[i] }).ScoreTableCourses, Is.EqualTo((ScoreTallyCourses)i));
            Assert.That(read.ScoreTableScope, Is.Null, "Not set on the site: the device's.");
            string[] scopes = { "folder", "all" };
            for (int i = 0; i < scopes.Length; i++)
                Assert.That(PlayerGameSettings.Read(new JObject { ["scoreTableScope"] = scopes[i] }).ScoreTableScope, Is.EqualTo((ScoreTallyScope)i));
            var both = PlayerGameSettings.Read(JToken.Parse("{\"scoreTableCourses\":\"easy\",\"scoreTableScope\":\"all\"}"));
            Assert.That(both.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Easy));
            Assert.That(both.ScoreTableScope, Is.EqualTo(ScoreTallyScope.All));
            Assert.That(Options("{\"playOptions\":{\"speed\":10,\"doron\":false,\"abekobe\":true,\"random\":\"none\",\"neiro\":0}}"),
                Is.EqualTo((10, false, true, RandomMode.Off, 0)));
            Assert.That(Options("{\"playOptions\":{\"speed\":40,\"doron\":false,\"abekobe\":false,\"random\":\"detarame\",\"neiro\":20}}"),
                Is.EqualTo((40, false, false, RandomMode.Detarame, 20)));
        }

        [Test]
        public void ASettingThatIsNotSetOrNotKnownFollowsTheDevice()
        {
            var none = PlayerGameSettings.Read(new JObject());
            Assert.That(none.ScoreTableCourses, Is.Null);
            Assert.That(none.PlayOptions, Is.Null);
            Assert.That(PlayerGameSettings.Read(null).PlayOptions, Is.Null);
            Assert.That(PlayerGameSettings.Read(JToken.Parse("[]")).ScoreTableCourses, Is.Null);
            // A later site's value this game does not know leaves the other setting be.
            var partly = PlayerGameSettings.Read(JToken.Parse(Full.Replace("\"hard\"", "\"tower\"")));
            Assert.That(partly.ScoreTableCourses, Is.Null);
            Assert.That(partly.PlayOptions.speed, Is.EqualTo(20));
            Assert.That(PlayerGameSettings.Read(JToken.Parse("{\"scoreTableCourses\":3}")).ScoreTableCourses, Is.Null);
            Assert.That(none.ScoreTableScope, Is.Null);
            foreach (string scope in new[] { "\"genre\"", "\"All\"", "\"\"", "1", "true", "null", "[\"all\"]" })
            {
                var odd = PlayerGameSettings.Read(JToken.Parse("{\"scoreTableCourses\":\"hard\",\"scoreTableScope\":" + scope + "}"));
                Assert.That(odd.ScoreTableScope, Is.Null, scope);
                Assert.That(odd.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Hard), scope);
            }
            foreach (string options in new[]
            {
                "{\"speed\":20,\"doron\":true,\"abekobe\":false,\"random\":\"kimagure\"}",
                "{\"speed\":0,\"doron\":true,\"abekobe\":false,\"random\":\"none\",\"neiro\":0}",
                "{\"speed\":41,\"doron\":true,\"abekobe\":false,\"random\":\"none\",\"neiro\":0}",
                "{\"speed\":20,\"doron\":true,\"abekobe\":false,\"random\":\"mirror\",\"neiro\":0}",
                "{\"speed\":20,\"doron\":true,\"abekobe\":false,\"random\":\"none\",\"neiro\":-2}",
                "{\"speed\":\"20\",\"doron\":true,\"abekobe\":false,\"random\":\"none\",\"neiro\":0}",
                "{\"speed\":20,\"doron\":1,\"abekobe\":false,\"random\":\"none\",\"neiro\":0}",
                "null", "7",
            })
            {
                var read = PlayerGameSettings.Read(JToken.Parse("{\"scoreTableCourses\":\"ura\",\"playOptions\":" + options + "}"));
                Assert.That(read.PlayOptions, Is.Null, options);
                Assert.That(read.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Ura), options);
            }
        }

        [Test]
        public void ReadsThePlayScreensSettings()
        {
            string[] displays = { "good_ok", "ok", "off" };
            for (int i = 0; i < displays.Length; i++)
                Assert.That(PlayerGameSettings.Read(new JObject { ["timingDisplay"] = displays[i] }).TimingDisplay, Is.EqualTo((TimingDisplay)i));
            var read = PlayerGameSettings.Read(JToken.Parse("{\"judgeCounter\":false,\"practiceTimingReview\":true}"));
            Assert.That((read.TimingDisplay, read.JudgeCounter, read.PracticeTimingReview), Is.EqualTo(((TimingDisplay?)null, (bool?)false, (bool?)true)));
            var none = PlayerGameSettings.Read(JToken.Parse(Full));
            Assert.That((none.TimingDisplay, none.JudgeCounter, none.PracticeTimingReview), Is.EqualTo(((TimingDisplay?)null, (bool?)null, (bool?)null)),
                "Not set: each follows the device.");
            // A value this game does not know follows the device, and leaves the others be.
            var odd = PlayerGameSettings.Read(JToken.Parse("{\"timingDisplay\":\"bad\",\"judgeCounter\":\"false\",\"practiceTimingReview\":0,\"scoreTableCourses\":\"oni\"}"));
            Assert.That((odd.TimingDisplay, odd.JudgeCounter, odd.PracticeTimingReview), Is.EqualTo(((TimingDisplay?)null, (bool?)null, (bool?)null)));
            Assert.That(odd.ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Oni));
            Assert.That(PlayerGameSettings.Read(JToken.Parse("{\"timingDisplay\":1}")).TimingDisplay, Is.Null);
        }

        [Test]
        public void TheStoreKeepsEachAccountsSettings()
        {
            string root = Path.Combine(Path.GetTempPath(), "ourtaiko-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string file = Path.Combine(root, "scores.sqlite3");
                string don = OnlineFixture.UserId("don"), ka = OnlineFixture.UserId("ka");
                var store = new OnlineSettingsStore(new GameDatabase(file));
                Assert.That(store.Get(don), Is.Null, "Never read on this device.");
                store.Save(don, Full); store.Save(ka, "{}");
                store.Save(don, "{\"scoreTableCourses\":\"oni\"}");
                store.Save("not an id", Full); store.Save(null, Full);
                var again = new OnlineSettingsStore(new GameDatabase(file));
                Assert.That(again.Get(don), Is.EqualTo("{\"scoreTableCourses\":\"oni\"}"), "The last answer stands.");
                Assert.That(again.Get(ka), Is.EqualTo("{}"));
                Assert.That(again.Get("not an id"), Is.Null);
                Assert.That(again.Get(null), Is.Null);
            }
            finally { Directory.Delete(root, true); }
        }

        static void Run(Func<Task> body) => Task.Run(body).GetAwaiter().GetResult();
        static T Run<T>(Func<Task<T>> body) => Task.Run(body).GetAwaiter().GetResult();

        /// <summary>
        /// A seat's settings against the fixture: known from the device the moment the account sits
        /// down, the site's once it answers, and nobody's once the player leaves.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ASeatHasItsAccountsSettings(bool site)
        {
            string cache = Path.Combine(Path.GetTempPath(), "ourtaiko-fanmade-" + Guid.NewGuid().ToString("N"));
            var changes = new List<int>();
            Action<int> changed = seat => { lock (changes) changes.Add(seat); };
            var fixture = new OnlineFixture();
            if (site) fixture.SiteSources = new[] { "fanmade" };
            var client = new OnlineClient(cache);
            OnlineSettings.Changed += changed;
            try
            {
                fixture.Charts.Add(new OnlineFixture.Chart { Tja = Encoding.UTF8.GetBytes(OnlineFixture.SimpleTja()) });
                // A server by itself has the route as its own; a source of a site is asked at the site.
                var endpoint = client.Add(site ? fixture.Source("fanmade", "https://fanmade.example") : fixture.Server());
                if (site)
                {
                    Assert.That(Run(() => client.LoadSiteAsync(new[] { endpoint })), Is.All.Null);
                    var center = new AccountCenter(fixture.BaseUrl);
                    var account = Run(() => center.LoginAsync("don", "katsu", "Test"));
                    string service = endpoint.SsoService;
                    string session = Run(() => center.TradeAsync(account.Token, service));
                    Run(() => client.UseAccountAsync(new[] { endpoint }, 0, session, account.UserId, account.Nickname, c => center.TradeAsync(account.Token, service, c)));
                }
                else Run(() => fixture.ConnectAsync(client, endpoint, "don"));
                Assert.That(endpoint.IsAuthenticated, Is.True);
                string don = OnlineFixture.UserId("don");
                var settings = client.Settings;
                Assert.That(settings.Of(0), Is.Null, "A guest's seat has none.");
                Assert.That(Run(() => settings.FetchAsync(0, endpoint)), Is.False, "Nor anything to ask for.");

                settings.Seat(0, don);
                Assert.That(changes, Is.EqualTo(new[] { 0 }));
                Assert.That(settings.Of(0).ScoreTableCourses, Is.Null, "Never read for this account: everything follows the device.");
                Assert.That(settings.Of(0).PlayOptions, Is.Null);
                Assert.That(settings.Of(1), Is.Null);

                fixture.GameSettings["don"] = JObject.Parse(Full);
                Assert.That(Run(() => settings.FetchAsync(0, endpoint)), Is.True);
                Assert.That(fixture.Requests, Has.Some.EqualTo("GET " + OnlineSettings.Route));
                Assert.That(changes, Is.EqualTo(new[] { 0, 0 }));
                Assert.That(settings.Of(0).ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Hard));
                Assert.That(settings.Of(0).PlayOptions.speed, Is.EqualTo(20));
                Assert.That(Run(() => settings.FetchAsync(0, endpoint)), Is.True);
                Assert.That(changes.Count, Is.EqualTo(2), "The same answer changes nothing.");
                settings.Seat(0, don);
                Assert.That(changes.Count, Is.EqualTo(2), "Nor does the same player sitting down again.");

                // The site cannot be asked: what it last said stands.
                fixture.Fail[OnlineSettings.Route] = 500;
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
                Assert.That(Run(() => settings.FetchAsync(0, endpoint)), Is.False);
                Assert.That(settings.Of(0).PlayOptions.speed, Is.EqualTo(20));
                fixture.Fail.Clear();
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;

                settings.Leave(0);
                Assert.That(settings.Of(0), Is.Null);
                Assert.That(changes.Count, Is.EqualTo(3));
                settings.Leave(0);
                Assert.That(changes.Count, Is.EqualTo(3), "An empty seat left again is no change.");

                // Another game on this device, the site out of reach: the account's settings are the kept ones.
                var later = new OnlineSettings(new OnlineSettingsStore(new GameDatabase(Path.Combine(cache, GameDatabase.FileName))));
                later.Seat(1, don);
                Assert.That(later.Of(1).ScoreTableCourses, Is.EqualTo(ScoreTallyCourses.Hard));
                Assert.That(later.Of(1).PlayOptions.display, Is.True);
                Assert.That(changes.Last(), Is.EqualTo(1));

                // The player takes a setting back on the website: it follows the device again.
                fixture.GameSettings["don"] = new JObject();
                settings.Seat(0, don);
                Assert.That(settings.Of(0).PlayOptions, Is.Not.Null, "Seated from what was kept.");
                Assert.That(Run(() => settings.FetchAsync(0, endpoint)), Is.True);
                Assert.That(settings.Of(0).PlayOptions, Is.Null);
                Assert.That(settings.Of(0).ScoreTableCourses, Is.Null);
            }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
                OnlineSettings.Changed -= changed;
                client.Dispose();
                fixture.Dispose();
                if (Directory.Exists(cache)) Directory.Delete(cache, true);
            }
        }
    }
}

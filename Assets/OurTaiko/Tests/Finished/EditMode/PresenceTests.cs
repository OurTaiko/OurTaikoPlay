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
    /// The site's presence without a server: what a seat reports and when (Presence), which of the
    /// site's activities each scene is (PresenceScenes), and the cards that say a friend came
    /// (FriendToastStack).
    /// </summary>
    public sealed class PresenceTests
    {
        /// <summary>A site that answers at once and keeps what it was told.</summary>
        sealed class Site : IPresenceSite
        {
            public readonly List<JObject> Reports = new List<JObject>();
            public readonly List<string> Left = new List<string>();
            public readonly List<JObject> Came = new List<JObject>();
            /// <summary>An HTTP status to refuse with, or -1 for no answer at all; 0 answers.</summary>
            public int Fail;
            public int Interval = 30;
            public bool Current { get; set; } = true;

            public Task<string> ReportAsync(string body, CancellationToken cancel)
            {
                Reports.Add(JObject.Parse(body));
                if (Fail < 0) return Task.FromException<string>(new OnlineException("NETWORK_ERROR"));
                if (Fail > 0) return Task.FromException<string>(new HttpStatusException(Fail));
                var answer = new JObject { ["cameOnline"] = new JArray(Came), ["interval"] = Interval };
                Came.Clear();
                return Task.FromResult(answer.ToString());
            }

            public Task LeaveAsync(string session, CancellationToken cancel)
            {
                Left.Add(session);
                return Task.CompletedTask;
            }
        }

        static readonly string Don = OnlineFixture.UserId("don"), Ka = OnlineFixture.UserId("ka"), Friend = OnlineFixture.UserId("friend");
        const string Chart = "0123456789abcdef0123456789abcdef";

        static JObject Entry(string user, string kind = "online", string nickname = "Friend", string avatar = "sso/avatars/a/b.webp")
            => new JObject { ["userId"] = user, ["nickname"] = nickname, ["avatarPath"] = avatar, ["kind"] = kind };

        double now;
        Presence presence;
        List<FriendOnline> came;

        [SetUp]
        public void SetUp()
        {
            now = 1000;
            presence = new Presence(() => now);
            came = new List<FriendOnline>();
            presence.CameOnline += came.Add;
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

            // A hold is kept within what the site takes.
            Assert.That(new PresenceActivity(PresenceActivity.Playing, holdSeconds: 5).HoldSeconds, Is.EqualTo(Presence.MinHoldSeconds));
            Assert.That(new PresenceActivity(PresenceActivity.Playing, holdSeconds: 5000).HoldSeconds, Is.EqualTo(Presence.MaxHoldSeconds));
            Assert.That(new PresenceActivity(PresenceActivity.Menu), Is.EqualTo(new PresenceActivity(PresenceActivity.Menu)));
            Assert.That(new PresenceActivity(PresenceActivity.Menu), Is.Not.EqualTo(new PresenceActivity(PresenceActivity.SongSelect)));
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
            // One it could not mean is kept within bounds.
            site.Interval = 1;
            After(60);
            After(Presence.MinIntervalSeconds - 1);
            Assert.That(site.Reports.Count, Is.EqualTo(5));
            After(1);
            Assert.That(site.Reports.Count, Is.EqualTo(6));
        }

        [Test]
        public void AnotherActivityIsReportedAtOnceButNeverTwiceInAMoment()
        {
            var site = new Site();
            presence.Use(0, Don, site);
            presence.Pump();
            presence.Set(0, new PresenceActivity(PresenceActivity.SongSelect));
            After(1);
            Assert.That(site.Reports.Count, Is.EqualTo(1), "A moment after the last report.");
            After(Presence.MinGapSeconds - 1);
            Assert.That(site.Reports.Count, Is.EqualTo(2));
            Assert.That((string)site.Reports[1]["activity"], Is.EqualTo("song_select"));

            // Screens passed through in between are never reported.
            presence.Set(0, new PresenceActivity(PresenceActivity.Dan));
            After(1);
            presence.Set(0, new PresenceActivity(PresenceActivity.Story));
            After(Presence.MinGapSeconds);
            Assert.That(site.Reports.Select(r => (string)r["activity"]), Is.EqualTo(new[] { "menu", "song_select", "story" }));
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
        public void ASiteWithoutPresenceIsNotAskedAgain()
        {
            var site = new Site { Fail = 404 };
            presence.Use(0, Don, site);
            presence.Pump();
            After(300);
            presence.Set(0, new PresenceActivity(PresenceActivity.SongSelect));
            After(300);
            Assert.That(site.Reports.Count, Is.EqualTo(1));
            presence.Leave(0);
            Assert.That(site.Left, Is.Empty, "Nor told that a player it never knew is gone.");

            // Another player sitting down asks once more.
            site.Fail = 0;
            presence.Use(0, Ka, site);
            presence.Pump();
            Assert.That(site.Reports.Count, Is.EqualTo(2));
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

        [Test]
        public void ASeatThatIsLeftSaysSoOnce()
        {
            var site = new Site();
            presence.Use(0, Don, site);
            presence.Leave(0);
            Assert.That(site.Left, Is.Empty, "The site never heard of this session.");

            presence.Use(0, Don, site);
            presence.Pump();
            presence.Leave(0);
            presence.Leave(0);
            Assert.That(site.Left, Is.EqualTo(new[] { presence.SessionOf(0) }));
            After(60);
            Assert.That(site.Reports.Count, Is.EqualTo(1), "Nothing more is reported for it.");

            // Another player takes the seat: the one before is gone, the new one reports at once.
            presence.Use(0, Don, site);
            presence.Pump();
            var other = new Site();
            presence.Use(0, Ka, other);
            presence.Pump();
            Assert.That(site.Left.Count, Is.EqualTo(2));
            Assert.That(other.Reports.Count, Is.EqualTo(1));

            // Signed out without a word (the account was refused): nobody is left to speak for.
            other.Current = false;
            After(60);
            Assert.That(other.Reports.Count, Is.EqualTo(1));
            Assert.That(other.Left, Is.Empty);
        }

        [Test]
        public void TheGamePutAwayIsGoneUntilItIsBack()
        {
            var one = new Site();
            var two = new Site();
            presence.Use(0, Don, one);
            presence.Use(1, Ka, two);
            presence.Pump();
            presence.Suspend();
            Assert.That((one.Left.Count, two.Left.Count), Is.EqualTo((1, 1)));
            After(120);
            Assert.That((one.Reports.Count, two.Reports.Count), Is.EqualTo((1, 1)), "Nothing while it is away.");
            presence.Resume();
            presence.Pump();
            Assert.That((one.Reports.Count, two.Reports.Count), Is.EqualTo((2, 2)), "Back at once.");
        }

        [Test]
        public void FriendsOfAnAnswerArePassedOnOnce()
        {
            var one = new Site();
            var two = new Site();
            presence.Use(0, Don, one);
            presence.Use(1, Ka, two);
            // Both players follow the friend; 1P also follows 2P, who sits beside them.
            one.Came.Add(Entry(Friend, "game"));
            one.Came.Add(Entry(Ka));
            one.Came.Add(new JObject { ["nickname"] = "Nobody" });
            two.Came.Add(Entry(Friend, "game"));
            presence.Pump();
            Assert.That(came.Count, Is.EqualTo(1));
            Assert.That((came[0].UserId, came[0].Nickname, came[0].Kind, came[0].Seat), Is.EqualTo((Friend, "Friend", FriendOnline.Game, 0)));
            Assert.That(came[0].AvatarUrl, Is.EqualTo(Distribution.CanonicalBase + "sso/avatars/a/b.webp"));

            // Later they come again: the site decides how often, this only drops the echo of a moment ago.
            one.Came.Add(Entry(Friend));
            After(Presence.DefaultIntervalSeconds);
            Assert.That(came.Count, Is.EqualTo(1));
            one.Came.Add(Entry(Friend, "site of tomorrow", "", "../secret"));
            After(Presence.DefaultIntervalSeconds);
            Assert.That(came.Count, Is.EqualTo(2));
            Assert.That((came[1].Kind, came[1].Nickname, came[1].AvatarUrl), Is.EqualTo((FriendOnline.Online, "", "")),
                "A kind it does not know is the plain one; a path that is none gives no picture.");
        }

        [Test]
        public void EveryScreenIsOneOfTheSitesActivities()
        {
            var play = new PresencePlay { Source = "fanmade", ChartId = Chart, DanSource = "official", DanId = Chart, Course = "Hard", Mode = PresenceActivity.Double, SongSeconds = 120 };
            PresenceActivity Of(string scene) => PresenceScenes.Of(scene, play);
            foreach (string menu in new[] { SceneSwitcher.EntryScene, SceneSwitcher.PresentedScene, SceneSwitcher.SettingScene, "", "A screen of tomorrow" })
                Assert.That(Of(menu), Is.EqualTo(new PresenceActivity(PresenceActivity.Menu)), menu);
            Assert.That(Of(SceneSwitcher.SongSelectScene), Is.EqualTo(new PresenceActivity(PresenceActivity.SongSelect)));
            Assert.That(Of(SceneSwitcher.GhostSelectScene), Is.EqualTo(new PresenceActivity(PresenceActivity.SongSelect)));
            Assert.That(Of(SceneSwitcher.SongLoadingScene), Is.Null, "Only the way into a play.");

            var playing = new PresenceActivity(PresenceActivity.Playing, "fanmade", Chart, "", "Hard", PresenceActivity.Double, 120 + PresenceScenes.HoldSlackSeconds);
            foreach (string scene in new[] { SceneSwitcher.GameScene, SceneSwitcher.DoublePlayScene, SceneSwitcher.PracticeScene })
                Assert.That(Of(scene), Is.EqualTo(playing), scene);
            Assert.That(Of(SceneSwitcher.ResultScene), Is.EqualTo(new PresenceActivity(PresenceActivity.Result, "fanmade", Chart, "", "Hard", PresenceActivity.Double)));
            var unknown = play;
            unknown.SongSeconds = 0;
            Assert.That(PresenceScenes.Of(SceneSwitcher.GameScene, unknown).HoldSeconds, Is.EqualTo(PresenceScenes.UnknownHoldSeconds));

            Assert.That(Of(SceneSwitcher.DanSelectScene), Is.EqualTo(new PresenceActivity(PresenceActivity.Dan)));
            Assert.That(Of(SceneSwitcher.DanPlayScene), Is.EqualTo(new PresenceActivity(PresenceActivity.Dan, "official", "", Chart, holdSeconds: PresenceScenes.DanHoldSeconds)));
            Assert.That(Of(SceneSwitcher.DanResultScene), Is.EqualTo(new PresenceActivity(PresenceActivity.Dan, "official", "", Chart)));
            Assert.That(Of(SceneSwitcher.RpgSelectScene), Is.EqualTo(new PresenceActivity(PresenceActivity.Battle)));
            Assert.That(Of(SceneSwitcher.RpgPlayScene).Kind, Is.EqualTo(PresenceActivity.Battle));
            Assert.That(Of(SceneSwitcher.RpgPlayScene).HoldSeconds, Is.GreaterThan(0));
            Assert.That(Of(SceneSwitcher.RpgPlayScene).ChartId, Is.Empty);
            Assert.That(Of(SceneSwitcher.RpgResultScene), Is.EqualTo(new PresenceActivity(PresenceActivity.Battle)));
            Assert.That(Of(SceneSwitcher.StoryRoomScene), Is.EqualTo(new PresenceActivity(PresenceActivity.Story)));
            Assert.That(Of(SceneSwitcher.MultiRoomScene), Is.EqualTo(new PresenceActivity(PresenceActivity.MultiRoom)));
            Assert.That(Of(SceneSwitcher.RemoteRoomScene), Is.EqualTo(new PresenceActivity(PresenceActivity.RemoteRoom)));
            Assert.That(Of(SceneSwitcher.WorldScene), Is.EqualTo(new PresenceActivity(PresenceActivity.WorldLobby)));

            // Picking a song for a room is still being in the room.
            play.MultiPick = true;
            Assert.That(Of(SceneSwitcher.SongSelectScene), Is.EqualTo(new PresenceActivity(PresenceActivity.MultiRoom)));
            play.MultiPick = false; play.RemotePick = true;
            Assert.That(Of(SceneSwitcher.SongSelectScene), Is.EqualTo(new PresenceActivity(PresenceActivity.RemoteRoom)));
            play.InHall = true;
            Assert.That(Of(SceneSwitcher.SongSelectScene), Is.EqualTo(new PresenceActivity(PresenceActivity.WorldLobby)), "At a cabinet the seat is a remote session too.");

            foreach (string busy in new[] { SceneSwitcher.GameScene, SceneSwitcher.DoublePlayScene, SceneSwitcher.PracticeScene, SceneSwitcher.RpgPlayScene,
                SceneSwitcher.DanPlayScene, SceneSwitcher.SongLoadingScene, SceneSwitcher.ResultScene, SceneSwitcher.DanResultScene, SceneSwitcher.RpgResultScene })
                Assert.That(PresenceScenes.IsBusy(busy), Is.True, busy);
            foreach (string calm in new[] { SceneSwitcher.EntryScene, SceneSwitcher.SongSelectScene, SceneSwitcher.DanSelectScene, SceneSwitcher.MultiRoomScene })
                Assert.That(PresenceScenes.IsBusy(calm), Is.False, calm);
        }

        [Test]
        public void FriendCardsStackToThreeAndTheTopOneTakesTheRest()
        {
            var stack = new FriendToastStack();
            FriendOnline Named(string name) => new FriendOnline { UserId = Friend, Nickname = name };
            var a = stack.Add(Named("A"), 0);
            var b = stack.Add(Named("B"), 1);
            var c = stack.Add(Named("C"), 2);
            Assert.That(stack.Cards, Is.EqualTo(new[] { a, b, c }), "The oldest at the bottom.");
            Assert.That(FriendToastStack.Shown(a, 0), Is.Zero);
            Assert.That(FriendToastStack.Shown(a, FriendToastStack.InSeconds / 2), Is.EqualTo(0.5).Within(1e-9));
            Assert.That(FriendToastStack.Shown(c, 2 + FriendToastStack.InSeconds), Is.EqualTo(1).Within(1e-9));
            Assert.That(FriendToastStack.Shown(a, 3), Is.EqualTo(1));
            Assert.That(FriendToastStack.Shown(a, FriendToastStack.LifeSeconds - FriendToastStack.OutSeconds / 2), Is.EqualTo(0.5).Within(1e-9));

            // Full: the fourth and fifth join the top card, which holds its whole time again.
            Assert.That(stack.Add(Named("D"), 4), Is.SameAs(c));
            Assert.That(stack.Add(Named("E"), 4.5), Is.SameAs(c));
            Assert.That((stack.Cards.Count, c.Count, c.Friend.Nickname), Is.EqualTo((3, 3, "C")));
            Assert.That(FriendToastStack.Shown(c, 4.5), Is.EqualTo(1).Within(1e-9), "It stays where it is.");

            const double moment = 0.01;
            Assert.That(stack.Tick(FriendToastStack.LifeSeconds - moment), Is.False);
            Assert.That(stack.Tick(FriendToastStack.LifeSeconds + moment), Is.True);
            Assert.That(stack.Cards, Is.EqualTo(new[] { b, c }));
            Assert.That(stack.Tick(1 + FriendToastStack.LifeSeconds + moment), Is.True);
            Assert.That(stack.Tick(2 + FriendToastStack.LifeSeconds + moment), Is.False, "The top card was given more time.");
            Assert.That(stack.Tick(4.5 - FriendToastStack.InSeconds + FriendToastStack.LifeSeconds + moment), Is.True);
            Assert.That(stack.Cards, Is.Empty);

            // Room again: a card of their own.
            var f = stack.Add(Named("F"), 20);
            Assert.That((f.Count, stack.Cards.Count), Is.EqualTo((1, 1)));
            stack.Clear();
            Assert.That(stack.Cards, Is.Empty);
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

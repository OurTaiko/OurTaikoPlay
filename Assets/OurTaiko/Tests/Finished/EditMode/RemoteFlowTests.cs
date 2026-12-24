using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Tests
{
    /// <summary>What the screens of remote two-player play do and say for a state of the room (RemoteFlow, RemoteText).</summary>
    public sealed class RemoteFlowTests
    {
        const string Room = SceneSwitcher.RemoteRoomScene, Select = SceneSwitcher.SongSelectScene, Result = SceneSwitcher.ResultScene;

        [Test]
        public void TheRoomTakesThePlayerFromScreenToScreen()
        {
            string Next(string scene, Phase phase, bool chooser = true, bool picking = true, bool met = true, bool open = true)
                => RemoteFlow.SceneFor(scene, open, phase, chooser, picking, met);
            Assert.That(Next(Room, Phase.Select), Is.EqualTo(Select));
            Assert.That(Next(Room, Phase.Select, met: false), Is.Null, "They greet each other first.");
            Assert.That(Next(Room, Phase.Select, chooser: false), Is.Null);
            Assert.That(Next(Room, Phase.Setup), Is.Null);
            Assert.That(Next(Select, Phase.Select), Is.Null);
            Assert.That(Next(Select, Phase.Setup), Is.EqualTo(Room), "The song was taken.");
            Assert.That(Next(Select, Phase.Select, open: false), Is.EqualTo(Room), "The partner left.");
            Assert.That(Next(Select, Phase.Setup, picking: false), Is.Null, "A song select of another mode.");
            // The own play may have ended while the partner's goes on, and a result is looked at for as long as the player likes.
            foreach (var phase in new[] { Phase.Playing, Phase.Result }) Assert.That(Next(Result, phase), Is.Null);
            Assert.That(Next(Result, Phase.Select), Is.EqualTo(Select));
            Assert.That(Next(Result, Phase.Select, chooser: false), Is.EqualTo(Room));
            Assert.That(Next(Result, Phase.Setup, chooser: false), Is.EqualTo(Room), "The partner had picked before this result was left.");
            Assert.That(Next(Result, Phase.Select, open: false), Is.Null, "The result stays when the partner leaves.");
            foreach (string scene in new[] { SceneSwitcher.DoublePlayScene, SceneSwitcher.SongLoadingScene, SceneSwitcher.EntryScene })
                Assert.That(Next(scene, Phase.Select, open: false), Is.Null, scene);
        }

        [Test]
        public void ACabinetIsEnteredFromTheHallAndLeftForIt()
        {
            const string Hall = SceneSwitcher.WorldScene;
            string Next(string scene, Phase phase, bool closed = false, bool leaving = false, bool chooser = true, bool met = true)
                => RemoteFlow.CabinetSceneFor(scene, closed ? RemoteStatus.Closed : RemoteStatus.Connected, leaving, phase, chooser, met);
            Assert.That(Next(Hall, Phase.Unspecified), Is.Null, "Not before the seat is taken.");
            Assert.That(Next(Hall, Phase.Select), Is.EqualTo(Select));
            Assert.That(Next(Hall, Phase.Select, met: false), Is.EqualTo(Room), "The two greet each other first.");
            Assert.That(Next(Hall, Phase.Select, chooser: false), Is.EqualTo(Room));
            Assert.That(Next(Hall, Phase.Waiting), Is.EqualTo(Room));
            Assert.That(Next(Select, Phase.Setup), Is.EqualTo(Room));
            Assert.That(Next(Result, Phase.Result), Is.Null);
            Assert.That((Next(Hall, Phase.Select, closed: true), Next(Hall, Phase.Select, leaving: true)), Is.EqualTo(((string)null, (string)null)));
            foreach (string scene in new[] { Room, Select })
            {
                Assert.That(Next(scene, Phase.Select, closed: true), Is.EqualTo(Hall), scene);
                Assert.That(Next(scene, Phase.Setup, leaving: true), Is.Null, "The leaving is waited for.");
            }
            foreach (string scene in new[] { SceneSwitcher.GameScene, SceneSwitcher.DoublePlayScene, SceneSwitcher.SongLoadingScene, Result })
                Assert.That(Next(scene, Phase.Playing, closed: true), Is.Null, "It ends by itself: " + scene);
        }

        [Test]
        public void TheRoomScreenShowsWhatTheRoomIsDoing()
        {
            RemoteView View(Phase phase, RemoteStatus status = RemoteStatus.Connected, bool met = true, bool leaving = false, bool plays = true, bool code = false)
                => RemoteFlow.ViewOf(status, phase, met, leaving, plays, code);
            Assert.That(RemoteFlow.ViewOf(null, false), Is.EqualTo(RemoteView.Menu));
            Assert.That(RemoteFlow.ViewOf(null, true), Is.EqualTo(RemoteView.Code));
            Assert.That(View(Phase.Unspecified, RemoteStatus.Connecting, met: false), Is.EqualTo(RemoteView.Connecting));
            Assert.That(View(Phase.Unspecified, RemoteStatus.Connecting, met: false, code: true), Is.EqualTo(RemoteView.Code));
            Assert.That(View(Phase.Unspecified, RemoteStatus.Closed, met: false, code: true), Is.EqualTo(RemoteView.Code), "A wrong number is corrected there.");
            Assert.That(View(Phase.Waiting, RemoteStatus.Closed, met: false), Is.EqualTo(RemoteView.Menu));
            Assert.That(View(Phase.Waiting, met: false, code: true), Is.EqualTo(RemoteView.Waiting));
            Assert.That(View(Phase.Select), Is.EqualTo(RemoteView.Choosing));
            Assert.That(View(Phase.Setup, RemoteStatus.Reconnecting), Is.EqualTo(RemoteView.Setup));
            foreach (var phase in new[] { Phase.Loading, Phase.Starting, Phase.Playing }) Assert.That(View(phase), Is.EqualTo(RemoteView.Starting));
            Assert.That(View(Phase.Playing, plays: false), Is.EqualTo(RemoteView.PartnerPlaying));
            Assert.That(View(Phase.Result, plays: false), Is.EqualTo(RemoteView.Over));
            Assert.That(View(Phase.Setup, leaving: true), Is.EqualTo(RemoteView.Leaving));
            foreach (var phase in new[] { Phase.Select, Phase.Setup, Phase.Result }) Assert.That(View(phase, RemoteStatus.Closed), Is.EqualTo(RemoteView.Ended));
        }

        [Test]
        public void EachSeatsLoadingIsTold()
        {
            Member Of(bool prepared, bool connected = true) => new Member { Connected = connected, Prepared = prepared };
            Assert.That(RemoteFlow.LoadOf(Of(false), Of(true), true), Is.EqualTo(RemoteLoad.Downloading));
            Assert.That(RemoteFlow.LoadOf(Of(true), Of(false), true), Is.EqualTo(RemoteLoad.WaitingForPartner));
            Assert.That(RemoteFlow.LoadOf(Of(true), Of(false), false), Is.EqualTo(RemoteLoad.Ready), "The partner's side says what they have, not whom they wait for.");
            Assert.That(RemoteFlow.LoadOf(Of(true), Of(true), true), Is.EqualTo(RemoteLoad.Ready));
            Assert.That(RemoteFlow.LoadOf(Of(true, false), Of(true), false), Is.EqualTo(RemoteLoad.Reconnecting));
        }

        [Test]
        public void ThePartnersNumbersAreShownOnlyOnceTheyHaveSaidThem()
        {
            Assert.That(RemoteFlow.RowOf(RemotePartnerState.Finished, true, "PARTNER_LEFT"), Is.EqualTo(RemoteRow.Confirmed), "Their leaving afterwards takes nothing back.");
            Assert.That(RemoteFlow.RowOf(RemotePartnerState.Playing, false, null), Is.EqualTo(RemoteRow.Waiting));
            Assert.That(RemoteFlow.RowOf(RemotePartnerState.Reconnecting, false, null), Is.EqualTo(RemoteRow.Reconnecting));
            Assert.That(RemoteFlow.RowOf(RemotePartnerState.Left, false, null), Is.EqualTo(RemoteRow.Left));
            Assert.That(RemoteFlow.RowOf(RemotePartnerState.Playing, false, "PARTNER_LEFT"), Is.EqualTo(RemoteRow.Left));
            Assert.That(RemoteFlow.RowOf(RemotePartnerState.Playing, false, "CONNECTION_LOST"), Is.EqualTo(RemoteRow.Lost));
        }

        internal static OnlineChart Chart()
        {
            var chart = new OnlineChart();
            void Add(int course, string name, string side, long id) => chart.Blocks.Add(new OnlineDifficulty { Course = name, Side = side, Id = id, Level = 5 });
            Add(1, "Normal", "single", 11);
            Add(3, "Oni", "single", 12); Add(3, "Oni", "p1", 13); Add(3, "Oni", "p2", 14);
            chart.Difficulties[1] = chart.Blocks[0];
            chart.Difficulties[3] = chart.Blocks[1];
            return chart;
        }

        [Test]
        public void ACourseIsStartedOnAndRememberedByTheBlockTheSeatReads()
        {
            var chart = Chart();
            Assert.That(RemoteFlow.CoursesFor(chart, 0, true), Is.EqualTo(new[] { 1, 3 }));
            Assert.That(RemoteFlow.CourseOf(chart, 0, true, new Setup { DifficultyId = 13 }), Is.EqualTo(3), "Two play: 1P's own block.");
            Assert.That(RemoteFlow.CourseOf(chart, 1, true, new Setup { DifficultyId = 13 }), Is.EqualTo(-1), "Not what 2P reads.");
            Assert.That(RemoteFlow.CourseOf(chart, 1, true, new Setup { DifficultyId = 99 }), Is.EqualTo(-1), "Another song's.");
            Assert.That(RemoteFlow.CourseOf(chart, 1, true, null), Is.EqualTo(-1));
            Assert.That((RemoteFlow.CourseOf(chart, 1, false, new Setup { DifficultyId = 12 }), RemoteFlow.CourseOf(chart, 1, false, new Setup { DifficultyId = 14 })), Is.EqualTo((3, -1)), "Alone at 2P's drum: the course as one plays it.");
            Assert.That(RemoteFlow.StartCourse(new[] { 1, 3 }, 3), Is.EqualTo(3));
            Assert.That(RemoteFlow.StartCourse(new[] { 1, 3 }, 2), Is.EqualTo(3));
            Assert.That(RemoteFlow.StartCourse(new[] { 0, 1 }, -1), Is.EqualTo(1), "Oni without a last one, else the nearest.");
            Assert.That(RemoteFlow.StartCourse(new int[0], 3), Is.EqualTo(-1));
        }

        /// <summary>Every code the server or the game can give has its own words, in every language; a new one says its name.</summary>
        [Test]
        public void EveryReasonHasItsWords()
        {
            var rows = File.ReadAllLines("Assets/OurTaiko/Localization/Strings/Remote.csv").Skip(1).Select(line => line.Split(',')[0]).ToList();
            string[] ends = { "PARTNER_LEFT", "ROOM_NOT_FOUND", "ROOM_FULL", "SAME_ACCOUNT", "RULES_MISMATCH", "UPDATE_REQUIRED", "RESUME_REFUSED", "REPLACED", "IDLE", "DRAINING",
                "PROTOCOL_ERROR", "NOT_AVAILABLE", "SIGN_IN_REQUIRED", "AUTH_REQUIRED", "AUTH_UNAVAILABLE", "BANNED", "SERVER_UNREACHABLE", "TIMEOUT", "SERVER_FULL",
                "CONNECTION_LOST", "TOO_MANY_MESSAGES" };
            // A cabinet's words stand in for the room's of the same name, except for what only a cabinet has to say.
            string[] own = { "cabinet.songs", "cabinet.partnerLeft", "cabinet.nextPlayer", "cabinet.error.TURN_OVER", "cabinet.error.REMOVED" };
            Assert.That(own.Except(rows), Is.Empty);
            Assert.That(rows.Where(key => key.StartsWith("cabinet.") && !own.Contains(key) && !rows.Contains(key.Substring("cabinet.".Length))), Is.Empty);
            Assert.That(ends.Where(code => !rows.Contains("error." + code)), Is.Empty);
            Assert.That(new[] { "NOT_CHOOSER", "SONG_UNAVAILABLE", "LOAD_FAILED", "AUDIO_MISMATCH", "CHART_MISMATCH", "LOAD_TIMEOUT", "START_VOIDED" }.Where(code => !rows.Contains("failed." + code)), Is.Empty);
            Assert.That(RemoteText.Describe("LEFT"), Is.Empty);
            Assert.That(RemoteText.Describe("SOMETHING_NEW"), Does.Contain("SOMETHING_NEW"));
            Assert.That(RemoteText.Describe(new RemoteNotice("LOAD_FAILED", 1), 1), Is.EqualTo(RemoteText.Format("failed.LOAD_FAILED", RemoteText.Get("who.you"))));
            Assert.That(RemoteText.Describe(new RemoteNotice("LOAD_FAILED", 1), 0), Is.EqualTo(RemoteText.Format("failed.LOAD_FAILED", RemoteText.Get("who.partner"))));
            Assert.That(RemoteText.Describe(new RemoteNotice("LOAD_FAILED", null), 0), Is.EqualTo(RemoteText.Get("failed.LOAD_FAILED.nobody")));
        }
    }
}

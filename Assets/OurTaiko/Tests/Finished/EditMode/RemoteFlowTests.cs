using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Tests
{
    /// <summary>Where the screens of remote two-player play take the player, and which block of a song a seat reads (RemoteFlow).</summary>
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
        public void ACourseIsRememberedByTheBlockTheSeatReads()
        {
            var chart = Chart();
            Assert.That(RemoteFlow.CoursesFor(chart, 0, true), Is.EqualTo(new[] { 1, 3 }));
            Assert.That(RemoteFlow.CourseOf(chart, 0, true, new Setup { DifficultyId = 13 }), Is.EqualTo(3), "Two play: 1P's own block.");
            Assert.That(RemoteFlow.CourseOf(chart, 1, true, new Setup { DifficultyId = 13 }), Is.EqualTo(-1), "Not what 2P reads.");
            Assert.That((RemoteFlow.CourseOf(chart, 1, false, new Setup { DifficultyId = 12 }), RemoteFlow.CourseOf(chart, 1, false, new Setup { DifficultyId = 14 })), Is.EqualTo((3, -1)), "Alone at 2P's drum: the course as one plays it.");
        }
    }
}

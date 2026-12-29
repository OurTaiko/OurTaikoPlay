using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.World;
using OurTaiko.World.Proto;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// World mode's arcade from Entry's board through its door, to a cabinet by feet and by drum alone, a queue and
    /// the turn it gives, and out again, against a hall that lives in the test. The seat at the cabinet, and what is
    /// played there, has tests of its own.
    /// </summary>
    public sealed class WorldLobbyFlowTests
    {
        FakeHall hall;
        OnlineFixture fixture;
        GameSettings saved;
        Keyboard keyboard;
        double clock;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;
        /// <summary>What the site was asked about blocked players.</summary>
        readonly List<string> blocks = new List<string>();

        [SetUp]
        public void SetUp()
        {
            hall = new FakeHall();
            blocks.Clear();
            fixture = new OnlineFixture();
            fixture.CustomRequest = context =>
            {
                string path = context.Request.Url.AbsolutePath;
                if (!path.StartsWith("/api/v2/game/blocks", StringComparison.Ordinal)) return false;
                if (context.Request.HttpMethod != "GET") lock (blocks) blocks.Add(context.Request.HttpMethod + " " + path.Split('/').Last());
                return Reply(context, Encoding.UTF8.GetBytes("{\"players\":[{\"id\":\"ka\",\"nickname\":\"Katsu\",\"avatarPath\":\"\"}]}"));
            };
            Forget();
            saved = SettingManager.EnsureInstance().Settings.Clone();
            var settings = new GameSettings();
            settings.general.worldMode = true;
            SettingManager.EnsureInstance().UseUnsaved(settings);
            var input = InputSystem.settings;
            originalBackground = input.backgroundBehavior;
            originalEditorBehavior = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("WorldLobbyKeyboard");
            keyboard.MakeCurrent();
            clock = InputState.currentTime;
        }

        static bool Reply(HttpListenerContext context, byte[] body)
        {
            context.Response.ContentLength64 = body.Length;
            context.Response.OutputStream.Write(body, 0, body.Length);
            context.Response.Close();
            return true;
        }

        static void Forget()
        {
            WorldSession.Current?.Dispose(); WorldSession.Forget();
            RemoteSession.Current?.Dispose(); RemoteSession.Forget();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Forget();
            WorldSession.Services = new WorldServices();
            CabinetScreen.Source = new SiteWatchSource();
            if (RemoteDirector.Instance != null) Object.Destroy(RemoteDirector.Instance.gameObject);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            if (!previous.name.StartsWith("InitTestScene") && previous.name != "WorldLobbyTearDown")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("WorldLobbyTearDown"));
                yield return SceneManager.UnloadSceneAsync(previous);
            }
            fixture.Dispose();
            TestData.UseServers();
            SceneSwitcher.EnsureInstance().SetSeats(Side.P1);
            SettingManager.EnsureInstance().UseUnsaved(saved);
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = originalBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
        }

        // ---------------------------------------------------------------- steps

        IEnumerator SignIn(string language)
        {
            var settings = SettingManager.Instance.Settings.Clone();
            settings.general.language = language;
            SettingManager.Instance.UseUnsaved(settings);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers();
            var online = OnlineManager.Instance;
            online.UseUnsavedSite(TestData.OnlineCache, fixture.BaseUrl, ("Fanmade", "https://fanmade.example", "fanmade"));
            online.UseAccounts(new AccountStore(null, "test"), new AccountCenter(fixture.BaseUrl));
            online.UseProfiles(new ProfileCenter(fixture.BaseUrl));
            yield return TestData.Connect("don");
            WorldSession.Services = new WorldServices
            {
                Find = _ => Task.FromResult(new WorldPlace { Url = "http://world.test" }),
                GameSession = (_, _) => Task.FromResult("session"),
                Open = _ => hall,
                Blocked = _ => Task.FromResult(Enumerable.Empty<string>()),
            };
        }

        static WorldLobbyScene Lobby => Object.FindAnyObjectByType<WorldLobbyScene>();
        static string Text(string key, params object[] args) => args.Length == 0 ? WorldText.Get(key) : WorldText.Format(key, args);
        static int People => Object.FindObjectsByType<HallPerson>(FindObjectsInactive.Include).Length;

        static IEnumerator Shows(HallPanel panel, float seconds = 15)
        {
            yield return Waits.Until(() => Lobby != null && Lobby.Shown == panel && !SceneSwitcher.Instance.IsInputBlocked, () => "The hall shows " + Lobby?.Shown + ", not " + panel + "; " + Lobby?.AllText, seconds);
            yield return null;
        }

        void Hold(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys), clock = Math.Max(clock + 0.001, GameTimeline.InputNow));

        IEnumerator Press(params Key[] keys)
        {
            Hold(keys); yield return null;
            Hold(); yield return null;
        }

        /// <summary>Straight into the hall, by a player who has been told who sees them.</summary>
        static IEnumerator OpenHall()
        {
            var settings = SettingManager.Instance.Settings.Clone();
            settings.general.worldTold = true;
            SettingManager.Instance.UseUnsaved(settings);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.WorldScene);
            yield return Shows(HallPanel.None);
        }

        static IEnumerator Shoot(string name) => HallPicture.Take("WorldUi" + name + ".png", 1920, 1080);

        // ---------------------------------------------------------------- tests

        /// <summary>In by Entry's board, to a cabinet on foot, by the list with nothing but a drum, into a queue, to one's turn, and out.</summary>
        [UnityTest]
        public IEnumerator FromEntryToACabinetAndOut()
        {
            yield return SignIn("ja");
            hall.Come(FakeHall.Somebody("ka", "Katsu", 1.4f, -1.2f, 200));
            hall.Welcome.Players[0].X = 0.2f;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return new WaitForSecondsRealtime(.3f);
            entry.Don();
            yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now), seconds: 3);
            yield return new WaitForSecondsRealtime(1);
            int board = Array.FindIndex(entry.Modes, mode => mode.Scene == SceneSwitcher.WorldScene);
            entry.Ka(board);
            yield return new WaitForSecondsRealtime(.8f);
            entry.Don();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.WorldScene, "Never left Entry", 20);
            yield return Shows(HallPanel.Intro);
            yield return Press(Key.Enter);
            yield return Shows(HallPanel.None);
            Assert.That(SettingManager.Instance.Settings.general.worldTold, Is.True);
            Assert.That(People, Is.EqualTo(2));

            // A finger or the mouse where no plate is comes to the pad.
            var under = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = new Vector2(Screen.width, Screen.height) / 2 }, under);
            Assert.That(under.Select(hit => hit.gameObject), Has.Member(Lobby.pad.gameObject));

            // The scene keeps to the plan, which the server has too.
            for (int i = 1; i <= HallPlan.Cabinets; i++)
            {
                var place = Lobby.points.Of(i);
                Assert.That(Vector3.Distance(place.stand1.position, HallPlan.Stand(i, 1)) + Vector3.Distance(place.stand2.position, HallPlan.Stand(i, 2))
                    + Vector3.Distance(place.off.position, HallPlan.Off(i)) + Vector3.Distance(Lobby.cabinets[i - 1].transform.position, HallPlan.Cabinet(i)), Is.LessThan(1e-3f));
            }

            // On foot: ahead from the door to the cabinets, and not through them.
            var walker = Lobby.walker;
            Assert.That(Vector3.Distance(walker.Position, HallPlan.Entrance + Vector3.right * 0.2f), Is.LessThan(0.01f), "Not where the hall put them");
            Hold(Key.W, Key.LeftShift);
            yield return Waits.Until(() => Lobby.Near != 0, "Never got to a cabinet", 15);
            yield return new WaitForSeconds(2);
            Hold();
            yield return new WaitForSeconds(.4f);
            Assert.That(walker.Position.z, Is.InRange(3.6f, HallPlan.WalkZ), "Before the cabinets, or between them.");
            Assert.That(hall.Got(message => message.Move).Last().Z, Is.EqualTo(walker.Position.z).Within(0.05f));
            int near = Lobby.Near;
            yield return Press(Key.E);
            yield return Shows(HallPanel.Cabinet);
            Assert.That((Lobby.Cabinet, Lobby.Focused.Key), Is.EqualTo((near, "solo")));
            yield return Shoot("Cabinet");
            Lobby.Press("solo");
            yield return Waits.Until(() => hall.Got(message => message.Sit).Count == 1, "Nothing was asked");
            Assert.That(hall.Got(message => message.Sit)[0].CabinetId, Is.EqualTo(near));
            hall.Say(new ServerMessage { Notice = new Notice { Code = "CABINET_BUSY" } });
            yield return Waits.Until(() => RemoteDirector.Instance != null && RemoteDirector.Instance.ToastText == Text("notice.CABINET_BUSY"), "The refusal was not said");
            // A seat whose ticket is not taken: the player stays in the hall and is let go from the drum.
            Lobby.Press("solo");
            hall.Say(new ServerMessage { SeatTicket = new SeatTicket { CabinetId = (uint)near, Seat = Remote.Proto.Seat._1P, Ticket = "ticket" } });
            yield return Waits.Until(() => hall.Got(message => message.Stand).Count == 1, "They are held at the drum");
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneSwitcher.WorldScene));
            yield return Shows(HallPanel.None);
            Assert.That((RemoteSession.Current, SceneSwitcher.Instance.CabinetTurn), Is.EqualTo(((RemoteSession)null, (ICabinetTurn)null)));

            hall.IsDown = true;
            yield return Waits.Until(() => Lobby.Session.Status == WorldStatus.Reconnecting && Lobby.AllText.Contains(Text("connect.lost")), "The lost connection was not said");
            hall.IsDown = false;
            yield return Waits.Until(() => Lobby.Session.Status == WorldStatus.Connected, "Never came back", 15);
            yield return Shows(HallPanel.None);

            hall.Sit("ka2", "カッちゃん", 4, 1);
            // With a drum alone: don for the list, ka along it, don to go.
            hall.Change(4, cabinet => { cabinet.State = CabinetState.Playing; cabinet.Room = FakeHall.RoomOf("さいたま2000", ("ka2", "カッちゃん")); cabinet.SongsThisTurn = 1; });
            yield return Press(Key.F);
            yield return Shows(HallPanel.List);
            for (int guard = 0; Lobby.Focused.Key != "cabinet:4" && guard < 8; guard++) yield return Press(Key.K);
            yield return Press(Key.J);
            yield return Shows(HallPanel.Cabinet, 20);
            Assert.That((Lobby.Cabinet, Lobby.Focused.Key), Is.EqualTo((4, "queue")));
            yield return Press(Key.F);
            yield return Waits.Until(() => Lobby.Session.QueuedAt == 4, "Not in the queue");
            yield return null;
            yield return null;
            Assert.That(Lobby.Controls.Select(control => control.Key), Is.SupersetOf(new[] { "dequeue", "watch" }));
            Lobby.Press("watch");
            yield return Shows(HallPanel.Watch);

            // The turn comes over anything else, with the server's time.
            hall.Say(new ServerMessage { Offer = new Offer { Id = 7, What = Offer.Types.What.Turn, CabinetId = 4, AnswerMs = 20000 } });
            yield return Shows(HallPanel.Offer);
            Assert.That(Lobby.Session.OfferRemainingMs, Is.InRange(17000, 20000));
            yield return Shoot("Turn");
            Lobby.Press("decline");
            yield return Waits.Until(() => hall.Got(message => message.OfferAnswer).Count == 1, "No answer");
            Assert.That(hall.Got(message => message.OfferAnswer)[0].Accept, Is.False);
            yield return Shows(HallPanel.Watch);
            Lobby.Press("leave");
            yield return Shows(HallPanel.None);

            yield return Press(Key.Escape);
            yield return Shows(HallPanel.Menu);
            Lobby.Press("leave");
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.EntryScene, "Never came out", 20);
            Assert.That(hall.Got(message => message.Leave), Has.Count.EqualTo(1));
        }

        /// <summary>Somebody who is blocked is not seen from then on, nor what they show, until they are unblocked.</summary>
        [UnityTest]
        public IEnumerator TheBlockedAreNotSeen()
        {
            yield return SignIn("zh");
            hall.Come(FakeHall.Somebody("ka", "Katsu", 0.3f, -3.4f, 180));
            yield return OpenHall();
            var lobby = Lobby;
            Assert.That(lobby.people.Of("ka"), Is.Not.Null);
            // Right before the player, and no cabinet in reach: E is for them.
            yield return Press(Key.E);
            yield return Shows(HallPanel.Person);
            lobby.Press("block");
            yield return Shows(HallPanel.Block);
            lobby.Press("yes");
            yield return Waits.Until(() => lobby.people.Of("ka") == null, "They are still there");
            yield return null;
            Assert.That(People, Is.EqualTo(1), "Their nameplate is a part of them.");
            yield return Waits.Until(() => hall.Got(message => message.BlocksChanged).Count == 1, "The hall was not told");
            // They go on walking and waving for the others.
            hall.Say(new ServerMessage { Emote = new EmoteShown { UserId = "ka", Id = 2 } });
            hall.Frame(player => { player.X += 0.2f; return true; });
            yield return new WaitForSecondsRealtime(.5f);
            Assert.That(lobby.people.Of("ka"), Is.Null);
            yield return Press(Key.Escape);
            yield return Shows(HallPanel.Menu);
            lobby.Press("blocks");
            yield return Shows(HallPanel.Blocks);
            yield return Waits.Until(() => lobby.Controls.Any(control => control.Key == "unblock:0"), "The list never came");
            lobby.Press("unblock:0");
            yield return Waits.Until(() => lobby.people.Of("ka") != null, "They did not come back");
            yield return new WaitForSecondsRealtime(.4f);
            Assert.That(lobby.people.Of("ka").transform.position.x, Is.EqualTo(0.5f).Within(0.05f));
            lock (blocks) Assert.That(blocks, Is.EqualTo(new[] { "PUT ka", "DELETE ka" }));
            yield return Waits.Until(() => hall.Got(message => message.BlocksChanged).Count == 2, "The hall was not told");
        }

        /// <summary>
        /// A full hall, with two plays near enough to be watched, and one of them watched closely. It goes on by
        /// frames (Run), so that a slow machine sees as much as a fast one: the workflow's machine draws without a
        /// graphics card, and may need more than the three minutes a test has otherwise.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator AFullHall()
        {
            yield return SignIn("ja");
            hall.Fill();
            CabinetScreen.Source = hall;
            yield return OpenHall();
            var lobby = Lobby;
            IEnumerator Run(float seconds)
            {
                for (float left = seconds; left > 0; left -= 0.1f) { hall.Walk(); yield return new WaitForSecondsRealtime(0.1f); }
            }
            lobby.walker.Place(new Vector3(-2.4f, 0, 0.4f), 0);
            lobby.eye.Follow(lobby.walker.transform, 4);
            yield return Run(4);
            yield return Shoot("Cabinets");
            Assert.That(lobby.Session.Watch.Cabinets, Is.EquivalentTo(new uint[] { 1, 2 }));
            Assert.That(lobby.show.ScreenOf(1).IsLive && lobby.show.ScreenOf(2).IsLive, Is.True, "Both screens show their plays.");
            lobby.Go(2);
            yield return Shows(HallPanel.Cabinet);
            // Out of the hall while a play is watched and its music heard.
            lobby.WatchCabinet(2);
            yield return Run(1.2f);
            Assert.That((lobby.show.ScreenOf(1).Hearing, lobby.show.ScreenOf(2).Hearing), Is.EqualTo((WatchHearing.Nothing, WatchHearing.Focus)));
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
        }
    }
}

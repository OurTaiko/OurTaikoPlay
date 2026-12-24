using System;
using System.Collections;
using System.Collections.Concurrent;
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
        /// <summary>By player, the model they chose.</summary>
        readonly ConcurrentDictionary<string, byte[]> models = new ConcurrentDictionary<string, byte[]>();

        [SetUp]
        public void SetUp()
        {
            hall = new FakeHall();
            blocks.Clear();
            models.Clear();
            fixture = new OnlineFixture();
            fixture.CustomRequest = context =>
            {
                string path = context.Request.Url.AbsolutePath;
                if (ModelAt(path) is { } model) return Reply(context, model);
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

        /// <summary>What the site says of a player's model, or the file of one; null for anything else.</summary>
        byte[] ModelAt(string path)
        {
            foreach (var (player, file) in models)
            {
                using var sha = System.Security.Cryptography.SHA256.Create();
                string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant(), at = "player-models/" + hash + ".glb";
                if (path == "/" + at) return file;
                if (path == "/api/v2/users/" + player + "/player-model")
                    return Encoding.UTF8.GetBytes("{\"model\":{\"hash\":\"" + hash + "\",\"path\":\"" + at + "\",\"size\":" + file.Length + ",\"visibility\":\"public\"}}");
            }
            return null;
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

        static IEnumerator Shoot(string name, int width = 1920, int height = 1080) => HallPicture.Take("WorldUi" + name + ".png", width, height);

        /// <summary>
        /// The hall from its four corners. Nothing that is drawn for the screens, the boards or the panels stands in
        /// it, which a camera that sees all layers would show.
        /// </summary>
        static IEnumerator LookFromTheCorners()
        {
            var eye = Camera.main;
            for (int i = 0; i < 4; i++)
            {
                var corner = new Vector3(i % 2 == 0 ? -6.5f : 6.5f, 0, i < 2 ? -4.5f : 3.4f);
                float across = Mathf.Atan2(-corner.x, -corner.z) * Mathf.Rad2Deg;
                Lobby.walker.Place(corner, across);
                Lobby.eye.Follow(Lobby.walker.transform, across);
                yield return Shoot("Corner" + i);
                int own = eye.cullingMask;
                var seen = Seen(eye);
                eye.cullingMask = ~0;
                var all = Seen(eye);
                eye.cullingMask = own;
                string unlike = Unlike(seen, all);
                // Whether it is the layers at all: the same picture again, and what of the boards' layer the eye could see.
                if (unlike.Length > 0)
                {
                    string again = Unlike(seen, Seen(eye));
                    unlike += ". The eye's own picture taken again: " + (again.Length == 0 ? "alike" : again) + ". On the boards' layer before the eye: " + OnTheBoardsLayer(eye);
                }
                Assert.That(unlike, Is.Empty, "From corner " + i);
                Assert.That(seen.Select(color => (color.r >> 4, color.g >> 4, color.b >> 4)).Distinct().Count(), Is.GreaterThan(100), "All one colour.");
            }
        }

        /// <summary>Where two of Seen's pictures are not alike, and how: empty when they are. It is all there is to go by where the run keeps no pictures.</summary>
        static string Unlike(Color32[] seen, Color32[] all)
        {
            var off = Enumerable.Range(0, seen.Length).Where(k => Mathf.Abs(seen[k].r - all[k].r) + Mathf.Abs(seen[k].g - all[k].g) + Mathf.Abs(seen[k].b - all[k].b) > 12).ToArray();
            if (off.Length == 0) return "";
            string At(int k) => "(" + k % 320 + ", " + k / 320 + ") #" + ColorUtility.ToHtmlStringRGB(seen[k]) + " with all layers #" + ColorUtility.ToHtmlStringRGB(all[k]);
            return off.Length + " pixels of 320 x 180, from the bottom left, across " + off.Min(k => k % 320) + " to " + off.Max(k => k % 320) + " and up " + off.Min(k => k / 320) + " to " + off.Max(k => k / 320)
                + ": " + string.Join("; ", off.Take(6).Select(At));
        }

        static string OnTheBoardsLayer(Camera eye)
        {
            var planes = GeometryUtility.CalculateFrustumPlanes(eye);
            var drawn = Object.FindObjectsByType<Renderer>().Where(part => part.gameObject.layer == HallBoards.Layer && part.enabled && GeometryUtility.TestPlanesAABB(planes, part.bounds))
                .Select(part => part.name + " of " + part.transform.root.name + " at " + part.bounds.center);
            var canvases = Object.FindObjectsByType<Canvas>().Where(canvas => canvas.isRootCanvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay && canvas.gameObject.layer == HallBoards.Layer)
                .Select(canvas => "canvas " + canvas.name + " of " + canvas.transform.root.name + " at " + canvas.transform.position);
            return string.Join("; ", drawn.Concat(canvases).DefaultIfEmpty("nothing"));
        }

        static Color32[] Seen(Camera eye)
        {
            var target = RenderTexture.GetTemporary(320, 180, 24, RenderTextureFormat.ARGB32);
            var picture = new Texture2D(320, 180, TextureFormat.RGB24, false);
            var active = RenderTexture.active;
            eye.targetTexture = target; eye.Render(); eye.targetTexture = null;
            RenderTexture.active = target;
            picture.ReadPixels(new Rect(0, 0, 320, 180), 0, 0);
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(target);
            var colors = picture.GetPixels32();
            Object.Destroy(picture);
            return colors;
        }

        static IEnumerator ShootAll(string name)
        {
            yield return Shoot(name);
            yield return Shoot(name + "Wide", 2340, 1080);
            yield return Shoot(name + "Tablet", 1440, 1080);
        }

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
            Assert.That(entry.Modes[board].Title, Is.EqualTo(L10n.Get("Menu", "entry.world.title")));
            Assert.That(entry.IsSinglePlayerOnly(board), Is.True);
            entry.Ka(board);
            yield return new WaitForSecondsRealtime(.8f);
            TestCapture.Capture("WorldUiEntryBoard.png");
            entry.Don();
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.WorldScene, "Never left Entry", 20);
            yield return Shows(HallPanel.Intro);
            yield return ShootAll("Intro");
            yield return Press(Key.Enter);
            yield return Shows(HallPanel.None);
            Assert.That(SettingManager.Instance.Settings.general.worldTold, Is.True);
            Assert.That(Lobby.AllText, Does.Contain(Text("hall.people", 2, 30)));
            Assert.That(People, Is.EqualTo(2));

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
            Hold();
            yield return new WaitForSeconds(1.5f);
            yield return Shoot("Near");
            Hold(Key.W, Key.LeftShift);
            yield return new WaitForSeconds(2);
            Hold();
            yield return new WaitForSeconds(.4f);
            Assert.That(walker.Position.z, Is.InRange(3.6f, HallPlan.WalkZ), "Before the cabinets, or between them.");
            Assert.That(hall.Got(message => message.Move).Last().Z, Is.EqualTo(walker.Position.z).Within(0.05f));
            int near = Lobby.Near;
            yield return Press(Key.E);
            yield return Shows(HallPanel.Cabinet);
            yield return new WaitForSeconds(1);
            Assert.That((Lobby.Cabinet, Lobby.Focused.Key), Is.EqualTo((near, "solo")));
            yield return ShootAll("Cabinet");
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
            yield return ShootAll("Lost");
            hall.IsDown = false;
            yield return Waits.Until(() => Lobby.Session.Status == WorldStatus.Connected, "Never came back", 15);
            yield return Shows(HallPanel.None);

            hall.Sit("ka2", "カッちゃん", 4, 1);
            // With a drum alone: don for the list, ka along it, don to go.
            hall.Change(4, cabinet => { cabinet.State = CabinetState.Playing; cabinet.Room = FakeHall.RoomOf("さいたま2000", ("ka2", "カッちゃん")); cabinet.SongsThisTurn = 1; });
            yield return Press(Key.F);
            yield return Shows(HallPanel.List);
            yield return ShootAll("List");
            for (int guard = 0; Lobby.Focused.Key != "cabinet:4" && guard < 8; guard++) yield return Press(Key.K);
            yield return Press(Key.J);
            yield return Shows(HallPanel.Cabinet, 20);
            Assert.That((Lobby.Cabinet, Lobby.Focused.Key), Is.EqualTo((4, "queue")));
            yield return Press(Key.F);
            yield return Waits.Until(() => Lobby.Session.QueuedAt == 4, "Not in the queue");
            yield return null;
            yield return null;
            Assert.That(Lobby.AllText, Does.Contain(Text("queue.next")));
            Assert.That(Lobby.Controls.Select(control => control.Key), Is.SupersetOf(new[] { "dequeue", "watch" }));
            yield return Shoot("Queued");
            Lobby.Press("watch");
            yield return Shows(HallPanel.Watch);
            yield return new WaitForSecondsRealtime(.8f);
            yield return ShootAll("Watch");

            // The turn comes over anything else, with the server's time.
            hall.Say(new ServerMessage { Offer = new Offer { Id = 7, What = Offer.Types.What.Turn, CabinetId = 4, AnswerMs = 20000 } });
            yield return Shows(HallPanel.Offer);
            Assert.That(Lobby.sound.Last, Is.EqualTo(Lobby.sound.turn));
            Assert.That(Lobby.Session.OfferRemainingMs, Is.InRange(17000, 20000));
            yield return ShootAll("Turn");
            Lobby.Press("decline");
            yield return Waits.Until(() => hall.Got(message => message.OfferAnswer).Count == 1, "No answer");
            Assert.That(hall.Got(message => message.OfferAnswer)[0].Accept, Is.False);
            yield return Shows(HallPanel.Watch);
            Lobby.Press("leave");
            yield return Shows(HallPanel.None);

            yield return Press(Key.Escape);
            yield return Shows(HallPanel.Menu);
            yield return Shoot("Menu");
            var pipeline = UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset;
            Assert.That(pipeline.msaaSampleCount, Is.EqualTo(4));
            Lobby.Press("leave");
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.EntryScene, "Never came out", 20);
            Assert.That(hall.Got(message => message.Leave), Has.Count.EqualTo(1));
            Assert.That(pipeline.msaaSampleCount, Is.Not.EqualTo(4), "The other scenes have their own again.");
        }

        /// <summary>Somebody who is blocked is not seen from then on, nor what they show, until they are unblocked.</summary>
        [UnityTest]
        public IEnumerator TheBlockedAreNotSeen()
        {
            yield return SignIn("zh");
            hall.Come(FakeHall.Somebody("ka", "Katsu", 0.3f, -3.4f, 180));
            for (int i = 0; i < 4; i++) models[i == 0 ? "ka" : "other" + i] = new PersonGlb { Size = 1 - i * 0.02f }.Make();
            yield return OpenHall();
            var lobby = Lobby;
            Assert.That(lobby.people.Of("ka"), Is.Not.Null);
            yield return AModelLetGoOfIsHadAgain(lobby.people.Of("ka"));
            hall.Say(new ServerMessage { Emote = new EmoteShown { UserId = "ka", Id = 1 } });
            // Right before the player, and no cabinet in reach: E is for them.
            yield return Press(Key.E);
            yield return Shows(HallPanel.Person);
            yield return Shoot("Person");
            lobby.Press("report");
            yield return Shows(HallPanel.Report);
            yield return Shoot("Report");
            lobby.Press("back");
            yield return Shows(HallPanel.Person);
            lobby.Press("block");
            yield return Shows(HallPanel.Block);
            yield return Shoot("Block");
            lobby.Press("yes");
            yield return Waits.Until(() => lobby.people.Of("ka") == null, "They are still there");
            yield return null;
            Assert.That(People, Is.EqualTo(1), "Their nameplate is a part of them.");
            yield return Waits.Until(() => hall.Got(message => message.BlocksChanged).Count == 1, "The hall was not told");
            yield return LookFromTheCorners();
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
            yield return Shoot("Blocks");
            lobby.Press("unblock:0");
            yield return Waits.Until(() => lobby.people.Of("ka") != null, "They did not come back");
            yield return new WaitForSecondsRealtime(.4f);
            Assert.That(lobby.people.Of("ka").transform.position.x, Is.EqualTo(0.5f).Within(0.05f));
            lock (blocks) Assert.That(blocks, Is.EqualTo(new[] { "PUT ka", "DELETE ka" }));
            yield return Waits.Until(() => hall.Got(message => message.BlocksChanged).Count == 2, "The hall was not told");
        }

        /// <summary>Somebody goes far away, their model is let go of as others are worn, and they come near again in it.</summary>
        IEnumerator AModelLetGoOfIsHadAgain(HallPerson person)
        {
            bool Wears() => person.Figure.Model.Alive && person.Figure.Model != PersonModel.Default && person.Figure.Model != PersonModel.DefaultLow;
            yield return Waits.Until(Wears, "Their model never came");
            var first = person.Figure.Model;
            Lobby.people.enabled = false;
            person.SetFine(false, false);
            for (int i = 1; i < 4; i++)
            {
                var other = PersonModels.OfAsync("other" + i, default);
                yield return Waits.Until(() => other.IsCompleted, "No other model");
                Assert.That(other.Result, Is.Not.EqualTo(PersonModel.Default));
            }
            Assert.That(first.Alive, Is.False);
            Lobby.people.enabled = true;
            yield return Waits.Until(Wears, "They stay in the plain one");
        }

        /// <summary>A full hall, with two plays near enough to be watched: their players drum by their strikes, the others do not.</summary>
        [UnityTest]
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
            yield return Run(2);
            yield return ShootAll("Hall");
            // A finger on the left lower part of the screen is the stick, and shows it.
            var finger = new UnityEngine.InputSystem.UI.ExtendedPointerEventData(UnityEngine.EventSystems.EventSystem.current)
                { pointerType = UnityEngine.InputSystem.UI.UIPointerType.Touch, pointerId = 7, position = new Vector2(Screen.width, Screen.height) * 0.15f };
            float before = lobby.walker.Position.z;
            lobby.pad.OnPointerDown(finger);
            finger.position += Vector2.up * Screen.height * 0.08f;
            lobby.pad.OnDrag(finger);
            yield return Run(1);
            Assert.That(lobby.walker.Position.z, Is.GreaterThan(before + 0.8f));
            yield return Shoot("TouchWide", 2340, 1080);
            lobby.pad.OnPointerUp(finger);
            yield return Run(.5f);
            Assert.That(lobby.walker.Speed, Is.LessThan(0.1f));
            lobby.walker.Place(new Vector3(-2.4f, 0, 0.4f), 0);
            lobby.eye.Follow(lobby.walker.transform, 4);
            yield return Run(4);
            yield return Shoot("Cabinets");
            Assert.That(lobby.Session.Watch.Cabinets, Is.EquivalentTo(new uint[] { 1, 2 }));
            Assert.That(lobby.show.ScreenOf(1).IsLive && lobby.show.ScreenOf(2).IsLive, Is.True, "Both screens show their plays.");
            WatchHearing[] Heard() => Enumerable.Range(1, 4).Select(i => lobby.show.ScreenOf(i).Hearing).ToArray();
            Assert.That(Heard(), Is.EqualTo(new[] { WatchHearing.Nothing, WatchHearing.Nearby, WatchHearing.Nothing, WatchHearing.Nothing }), "The drums of the nearest alone.");
            Assert.That(lobby.people.At(2, 1).Figure.PoseByHand, Is.True, "Drums by the strikes.");
            Assert.That(lobby.people.At(4, 1).Figure.PoseByHand, Is.False);
            lobby.Go(2);
            yield return Run(1.5f);
            yield return Shows(HallPanel.Cabinet);
            yield return Shoot("Queue");
            for (int i = 0; i < 4; i++)
            {
                if (i == 0) lobby.WatchCabinet(2); else lobby.Press("view:" + i);
                yield return Run(1.2f);
                yield return Shoot("Watch" + i);
                foreach (int seat in new[] { 1, 2 }) Assert.That(lobby.people.At(lobby.Cabinet, seat).Plate.HasRoom, Is.False, "A nameplate before the watched screen");
            }
            Assert.That(Heard(), Is.EqualTo(new[] { WatchHearing.Nothing, WatchHearing.Focus, WatchHearing.Nothing, WatchHearing.Nothing }));

            // Blocked in the middle of their play: gone from the lanes, which go on, and back again.
            string[] NamesOnLanes() => Object.FindObjectsByType<WatchScene>().SelectMany(scene => scene.GetComponentsInChildren<NameplateView>()).Select(plate => plate.playerName.text).ToArray();
            string first = lobby.Session.Cabinet(2).Room.Members[0].UserId, name = lobby.Session.Cabinet(2).Room.Members[0].Nickname;
            Assert.That(NamesOnLanes(), Does.Contain(name));
            var play = lobby.Session.Watch.PlayAt(2);
            var asked = WorldModeration.BlockAsync(first);
            yield return Waits.Until(() => asked.IsCompletedSuccessfully, "The site did not take it");
            yield return null;
            yield return null;
            Assert.That(NamesOnLanes(), Has.Length.EqualTo(3).And.None.EqualTo(name));
            Assert.That((lobby.show.ScreenOf(2).IsLive, lobby.Session.Watch.PlayAt(2)), Is.EqualTo((true, play)));
            yield return Shoot("WatchBlocked");
            asked = WorldModeration.UnblockAsync(first);
            yield return Waits.Until(() => asked.IsCompletedSuccessfully, "The site did not take it");
            yield return null;
            yield return null;
            Assert.That(NamesOnLanes(), Does.Contain(name));
            lobby.Press("leave");
            hall.Say(new ServerMessage { PartyInvite = new PartyInvite { Id = 3, FromUserId = "p3", CabinetId = 1, AnswerMs = 15000 } });
            yield return Shows(HallPanel.Invite);
            yield return Shoot("Invite");
            lobby.Press("decline");
            yield return Shows(HallPanel.None);
            yield return Press(Key.Q);
            yield return Shows(HallPanel.Emotes);
            yield return ShootAll("Emotes");
            yield return Press(Key.F);
            yield return Waits.Until(() => hall.Got(message => message.Emote).Count == 1, "No emote");
            // Out of the hall while a play is watched and its music heard.
            lobby.WatchCabinet(2);
            yield return Run(1.2f);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
        }
    }
}

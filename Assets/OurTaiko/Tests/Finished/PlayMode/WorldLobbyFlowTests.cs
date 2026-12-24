using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf;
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
using UnityEngine.UI;
using InputBatch = OurTaiko.Remote.Proto.InputBatch;
using Member = OurTaiko.Remote.Proto.Member;
using Seat = OurTaiko.Remote.Proto.Seat;
using Song = OurTaiko.Remote.Proto.Song;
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
        /// <summary>The hall of OurTaikoNet's cmd/world, as far as this test needs one: it answers what the player asks on the stream's threads.</summary>
        sealed class FakeHall : IWorldLine
        {
            sealed class Stream : ILiveStream<ClientMessage, ServerMessage>, ILiveStream<WatchRequest, WatchEvent>
            {
                readonly FakeHall hall;
                readonly SemaphoreSlim any = new SemaphoreSlim(0);
                readonly ConcurrentQueue<object> inbox = new ConcurrentQueue<object>();
                public Stream(FakeHall hall) => this.hall = hall;
                public void Put(object item) { inbox.Enqueue(item); any.Release(); }
                async Task<object> Next(CancellationToken cancel) { await any.WaitAsync(cancel); inbox.TryDequeue(out var next); return next; }
                public Task SendAsync(ClientMessage message) { lock (hall) hall.Take(this, message.Clone()); return Task.CompletedTask; }
                public Task SendAsync(WatchRequest message) { lock (hall) hall.Take(this, message.Clone()); return Task.CompletedTask; }
                async Task<ServerMessage> ILiveStream<ClientMessage, ServerMessage>.ReceiveAsync(CancellationToken cancel) => (ServerMessage)await Next(cancel);
                async Task<WatchEvent> ILiveStream<WatchRequest, WatchEvent>.ReceiveAsync(CancellationToken cancel) => (WatchEvent)await Next(cancel);
                public void Dispose() { }
            }

            readonly Stopwatch watch = Stopwatch.StartNew();
            readonly List<ClientMessage> received = new List<ClientMessage>();
            readonly HashSet<uint> watched = new HashSet<uint>();
            readonly Dictionary<uint, (int Sent, uint Batch)> sent = new Dictionary<uint, (int, uint)>();
            Stream line, watching;
            public readonly Welcome Welcome;
            /// <summary>By cabinet, what both of its players strike.</summary>
            public readonly Dictionary<uint, List<(double Ms, int Type)>> Plays = new Dictionary<uint, List<(double, int)>>();

            public FakeHall()
            {
                Welcome = new Welcome
                {
                    UserId = "me", ResumeToken = "token", Protocol = WorldSession.Protocol,
                    Lobby = new Lobby { Id = "arcade-1", Scene = "arcade-1", Capacity = 30, MinX = -8.6f, MaxX = 8.6f, MinZ = -5.6f, MaxZ = 5.6f, SpawnZ = -4.8f },
                    Limits = new Limits { WalkSpeed = 2.5f, RunSpeed = 4.5f, MaxSpeed = 6, PositionIntervalMs = 100, OfferMs = 20000, SongsPerTurn = 3, QueueLength = 20, WatchDelayMs = 1500, WatchCabinets = 3 },
                };
                Welcome.Players.Add(new Player { UserId = "me", Number = 1, Nickname = "Don", Z = -4.8f, Gait = Gait.Standing, Rules = 1 });
                for (uint id = 1; id <= 4; id++) Welcome.Cabinets.Add(new Cabinet { Id = id, Rev = 1, State = CabinetState.Idle });
            }

            public double NowMs => watch.Elapsed.TotalMilliseconds + 1000000;
            public ILiveStream<ClientMessage, ServerMessage> Connect(string session, CancellationToken cancel) { lock (this) return line = new Stream(this); }
            public ILiveStream<WatchRequest, WatchEvent> Watch(string session, CancellationToken cancel) { lock (this) return watching = new Stream(this); }
            public IRemoteStream Seat(string session, CancellationToken cancel) => throw new NotSupportedException();
            public void Renew(IDisposable lost) { }
            public void Dispose() { }

            public List<T> Got<T>(Func<ClientMessage, T> part) where T : class { lock (this) return received.Select(part).Where(p => p != null).ToList(); }
            public Cabinet Cabinet(uint id) => Welcome.Cabinets[(int)id - 1];
            public void Say(ServerMessage message) { lock (this) line.Put(message); }

            /// <summary>The test changes a cabinet, and the player is shown it.</summary>
            public void Change(uint id, Action<Cabinet> change)
            {
                lock (this)
                {
                    var cabinet = Cabinet(id);
                    change(cabinet);
                    cabinet.Rev++; cabinet.ServerTimeMs = (long)NowMs;
                    line?.Put(new ServerMessage { Cabinet = cabinet.Clone() });
                }
            }

            public void Come(Player player)
            {
                lock (this)
                {
                    player.Number = (uint)Welcome.Players.Count + 1;
                    Welcome.Players.Add(player);
                    if (line == null) return;
                    var roster = new Roster();
                    roster.Changed.Add(player.Clone());
                    line.Put(new ServerMessage { Roster = roster });
                }
            }

            /// <summary>Who has been moved, as the server says it every 100 ms, and what has been struck.</summary>
            public void Frame(Func<Player, bool> move)
            {
                lock (this)
                {
                    var frame = new Positions { ServerMs = NowMs };
                    foreach (var player in Welcome.Players)
                        if (player.UserId != "me" && player.CabinetId == 0 && move(player))
                            frame.Moved.Add(new Position { Player = player.Number, X = player.X, Z = player.Z, Yaw = player.Yaw, Gait = player.Gait });
                    line.Put(new ServerMessage { Positions = frame });
                    foreach (uint id in watched) SendPlay(id);
                }
            }

            void SendPlay(uint id)
            {
                var strikes = Plays[id];
                var cabinet = Cabinet(id);
                double to = NowMs - cabinet.StartServerMs;
                var (from, batch) = sent[id];
                int until = from;
                while (until < strikes.Count && strikes[until].Ms <= to) until++;
                var frame = new WatchFrame { CabinetId = id, MatchId = cabinet.Room.MatchId, SyncMs = to };
                foreach (var member in cabinet.Room.Members)
                {
                    var struck = new InputBatch { MatchId = cabinet.Room.MatchId, Batch = batch + 1, ProgressMs = to };
                    struck.TimesMs.AddRange(strikes.Skip(from).Take(until - from).Select(strike => strike.Ms));
                    struck.Types_ = ByteString.CopyFrom(strikes.Skip(from).Take(until - from).Select(strike => (byte)strike.Type).ToArray());
                    frame.Batches.Add(new SeatBatch { Seat = member.Seat, Batch = struck });
                }
                sent[id] = (until, batch + 1);
                watching.Put(new WatchEvent { Frame = frame });
            }

            void Take(Stream from, WatchRequest message)
            {
                if (message.Clock != null) from.Put(new WatchEvent { Clock = new ClockPong { Id = message.Clock.Id, ServerMs = NowMs } });
                if (message.Unsubscribe != null) watched.Remove(message.Unsubscribe.CabinetId);
                if (message.Subscribe == null) return;
                uint id = message.Subscribe.CabinetId;
                var cabinet = Cabinet(id);
                if (!Plays.ContainsKey(id)) return;
                watched.Add(id);
                sent[id] = (0, 0);
                from.Put(new WatchEvent { Begin = new WatchBegin { CabinetId = id, Room = cabinet.Room.Clone(), StartServerMs = cabinet.StartServerMs, DelayMs = 1500, Rules = 1 } });
            }

            void Take(Stream from, ClientMessage message)
            {
                received.Add(message);
                if (message.Clock != null) from.Put(new ServerMessage { Clock = new ClockPong { Id = message.Clock.Id, ServerMs = NowMs } });
                if (message.Enter != null) from.Put(new ServerMessage { Welcome = Welcome.Clone() });
                if (message.Emote != null) from.Put(new ServerMessage { Emote = new EmoteShown { UserId = "me", Id = message.Emote.Id } });
                if (message.Leave != null) { from.Put(new ServerMessage { Closed = new Closed { Code = "LEFT" } }); from.Put(null); }
                if (message.Enqueue != null) Change(message.Enqueue.CabinetId, cabinet => { var entry = new QueueEntry(); entry.UserIds.Add("me"); cabinet.Queue.Add(entry); });
                if (message.Dequeue == null && message.OfferAnswer is not { Accept: false }) return;
                foreach (var cabinet in Welcome.Cabinets)
                    if (cabinet.Queue.FirstOrDefault(entry => entry.UserIds.Contains("me")) is { } mine) Change(cabinet.Id, _ => cabinet.Queue.Remove(mine));
            }
        }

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
                byte[] body = Encoding.UTF8.GetBytes("{\"players\":[{\"id\":\"ka\",\"nickname\":\"Katsu\",\"avatarPath\":\"\"}]}");
                context.Response.ContentLength64 = body.Length;
                context.Response.OutputStream.Write(body, 0, body.Length);
                context.Response.Close();
                return true;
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
            L10n.SetLanguage(language);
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

        /// <summary>The hall and what is over it, as a screen of a shape has it.</summary>
        static IEnumerator Shoot(string name, int width = 1920, int height = 1080)
        {
            if (!TestCapture.Enabled) yield break;
            var eye = Camera.main;
            var canvas = Lobby.stage.GetComponentInParent<Canvas>();
            var over = new GameObject("Over", typeof(Camera)).GetComponent<Camera>();
            over.clearFlags = CameraClearFlags.Nothing; over.cullingMask = 1 << HallBoards.Layer; over.enabled = false; over.orthographic = true;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            over.targetTexture = target;
            canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = over; canvas.planeDistance = 1;
            canvas.GetComponent<CanvasScaler>().SendMessage("Handle");
            // It is drawn anew for the other size.
            yield return null;
            yield return null;
            var active = RenderTexture.active;
            eye.targetTexture = target; eye.Render(); eye.targetTexture = null;
            Canvas.ForceUpdateCanvases();
            over.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0); texture.Apply();
            RenderTexture.active = active;
            Directory.CreateDirectory("TestResults"); File.WriteAllBytes("TestResults/WorldUi" + name + ".png", texture.EncodeToPNG());
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.worldCamera = null;
            canvas.GetComponent<CanvasScaler>().SendMessage("Handle");
            over.targetTexture = null;
            Object.Destroy(over.gameObject); Object.Destroy(texture); Object.Destroy(target);
            yield return null;
        }

        static IEnumerator ShootAll(string name)
        {
            yield return Shoot(name);
            yield return Shoot(name + "Wide", 2340, 1080);
            yield return Shoot(name + "Tablet", 1440, 1080);
        }

        static Player Somebody(string id, string name, float x, float z, float yaw) => new Player { UserId = id, Nickname = name, X = x, Z = z, Yaw = yaw, Gait = Gait.Standing, Rules = 1 };

        static Remote.Proto.Room RoomOf(string title, params (string Id, string Name)[] members)
        {
            var room = new Remote.Proto.Room { MatchId = Guid.NewGuid().ToString("N"), Song = new Song { Source = "fanmade", ChartId = "x", Title = title } };
            for (int i = 0; i < members.Length; i++) room.Members.Add(new Member { Seat = i == 0 ? Seat._1P : Seat._2P, UserId = members[i].Id, Nickname = members[i].Name, Connected = true });
            return room;
        }

        /// <summary>Somebody at a cabinet's drum.</summary>
        void Seated(string id, string name, uint cabinet, int seat)
        {
            var stand = HallPlan.Stand((int)cabinet, seat);
            var player = Somebody(id, name, stand.x, stand.z, HallPlan.StandYaw(seat));
            player.CabinetId = cabinet; player.Seat = seat == 1 ? Seat._1P : Seat._2P;
            hall.Come(player);
        }

        // ---------------------------------------------------------------- tests

        /// <summary>In by Entry's board, to a cabinet on foot, by the list with nothing but a drum, into a queue, to one's turn, and out.</summary>
        [UnityTest]
        public IEnumerator FromEntryToACabinetAndOut()
        {
            yield return SignIn("ja");
            hall.Come(Somebody("ka", "Katsu", 1.4f, -1.2f, 200));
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
            Assert.That(Vector3.Distance(walker.Position, HallPlan.Entrance), Is.LessThan(0.01f));
            Hold(Key.W, Key.LeftShift);
            yield return Waits.Until(() => Lobby.Near != 0, "Never got to a cabinet", 15);
            yield return new WaitForSeconds(2);
            Hold();
            yield return new WaitForSeconds(.4f);
            Assert.That(walker.Position.z, Is.InRange(3.6f, HallPlan.WalkZ), "Before the cabinets, or between them.");
            Assert.That(hall.Got(message => message.Move).Last().Z, Is.EqualTo(walker.Position.z).Within(0.05f));
            yield return Shoot("Near");
            int near = Lobby.Near;
            yield return Press(Key.E);
            yield return Shows(HallPanel.Cabinet);
            Assert.That((Lobby.Cabinet, Lobby.Focused.Key), Is.EqualTo((near, "solo")));
            yield return ShootAll("Cabinet");
            Lobby.Press("solo");
            yield return Waits.Until(() => hall.Got(message => message.Sit).Count == 1, "Nothing was asked");
            Assert.That(hall.Got(message => message.Sit)[0].CabinetId, Is.EqualTo(near));
            hall.Say(new ServerMessage { Notice = new Notice { Code = "CABINET_BUSY" } });
            yield return Waits.Until(() => RemoteDirector.Instance != null && RemoteDirector.Instance.ToastText == Text("notice.CABINET_BUSY"), "The refusal was not said");
            yield return Press(Key.Escape);
            yield return Shows(HallPanel.None);

            // With a drum alone: don for the list, ka along it, don to go.
            hall.Change(4, cabinet => { cabinet.State = CabinetState.Playing; cabinet.Room = RoomOf("さいたま2000", ("ka2", "カッちゃん")); cabinet.SongsThisTurn = 1; });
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
            hall.Come(Somebody("ka", "Katsu", 0.3f, -3.4f, 180));
            yield return OpenHall();
            var lobby = Lobby;
            Assert.That(lobby.people.Of("ka"), Is.Not.Null);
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

        /// <summary>A full hall, with two plays near enough to be watched: their players drum by their strikes, the others do not.</summary>
        [UnityTest]
        public IEnumerator AFullHall()
        {
            yield return SignIn("ja");
            var names = new[] { "カツ", "どんだー", "Miko", "太鼓侍", "はなび", "りんご飴", "Tetsu", "ハチマキ", "さくら", "Kuma", "まめしば", "ゆず", "Nagi", "そら", "たいやき", "Rin", "モカ", "あずき", "Taro", "ひなた", "ラムネ", "Leo", "すず" };
            var random = new System.Random(4);
            for (int i = 0; i < names.Length; i++)
                hall.Come(Somebody("p" + i, names[i], (float)random.NextDouble() * 13 - 6.5f, (float)random.NextDouble() * 7 - 4.6f, random.Next(360)));
            Seated("a1", "ドン・キング", 1, 1);
            Seated("b1", "Mikan", 2, 1);
            Seated("b2", "ぽんず", 2, 2);
            Seated("c1", "Haru", 4, 1);
            Seated("c2", "ナツ", 4, 2);
            void Play(uint id, string title, params (string, string)[] members)
            {
                var cabinet = hall.Cabinet(id);
                cabinet.State = CabinetState.Playing; cabinet.Room = RoomOf(title, members);
                cabinet.StartServerMs = hall.NowMs; cabinet.WatchDelayMs = 1500; cabinet.SongsThisTurn = 2; cabinet.SongsPerTurn = 3;
                hall.Plays[id] = Enumerable.Range(0, 1200).Select(i => (i * 125.0, new[] { 1, 2, 1, 2, 0, 3, 1, 2 }[i % 8])).ToList();
            }
            Play(1, "天ノ弱", ("a1", "ドン・キング"));
            Play(2, "千本桜", ("b1", "Mikan"), ("b2", "ぽんず"));
            hall.Cabinet(4).State = CabinetState.Choosing; hall.Cabinet(4).Room = RoomOf("", ("c1", "Haru"), ("c2", "ナツ"));
            foreach (string id in new[] { "p1", "p2" }) { var entry = new QueueEntry(); entry.UserIds.Add(id); hall.Cabinet(2).Queue.Add(entry); }
            yield return OpenHall();
            var lobby = Lobby;
            var walks = hall.Welcome.Players.ToDictionary(player => player.UserId, _ => random.Next(3) == 0);
            bool Wander(Player player)
            {
                if (!walks[player.UserId]) return false;
                player.Yaw += (float)random.NextDouble() * 24 - 12;
                if (Mathf.Abs(player.X) > 7 || player.Z > 2.6f || player.Z < -5) player.Yaw = Mathf.Atan2(-player.X, -1 - player.Z) * Mathf.Rad2Deg;
                player.X += Mathf.Sin(player.Yaw * Mathf.Deg2Rad) * 0.15f; player.Z += Mathf.Cos(player.Yaw * Mathf.Deg2Rad) * 0.15f;
                player.Gait = Gait.Walking;
                return true;
            }
            IEnumerator Run(float seconds)
            {
                for (float left = seconds; left > 0; left -= 0.1f) { hall.Frame(Wander); yield return new WaitForSecondsRealtime(0.1f); }
            }
            yield return Run(2);
            yield return ShootAll("Hall");
            lobby.walker.Place(new Vector3(-2.4f, 0, 0.4f), 0);
            lobby.eye.Follow(lobby.walker.transform, 4);
            yield return Run(4);
            yield return Shoot("Cabinets");
            Assert.That(lobby.Session.Watch.Cabinets, Is.EquivalentTo(new uint[] { 1, 2 }));
            Assert.That(lobby.people.At(2, 1).Figure.PoseByHand, Is.True, "Drums by the strikes.");
            Assert.That(lobby.people.At(4, 1).Figure.PoseByHand, Is.False);
            lobby.Go(2);
            yield return Run(1.5f);
            yield return Shows(HallPanel.Cabinet);
            yield return Shoot("Queue");
            for (int i = 0; i < 3; i++)
            {
                if (i == 0) lobby.WatchCabinet(2); else lobby.Press("view:" + i);
                yield return Run(1.2f);
                yield return Shoot("Watch" + i);
            }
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
        }
    }
}

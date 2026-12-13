using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Multi;
using OurTaiko.Multi.Proto;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// マルチ演奏 (issue #38) against a room server that lives in the test: Entry's board opens the
    /// room screen; a private room is made; the host starts, picks a song in song select, takes a
    /// course of the song drawn; the round loads, waits for the room's start, is played with the
    /// other player's score beside the lane and reports its result; the room's ranking follows the
    /// player's own result screen. The server here is scripted by the test (it only answers join and
    /// leave by itself), so every screen is seen in a state the test chose.
    /// </summary>
    public sealed class MultiRoomFlowTests
    {
        /// <summary>The room server's end of a stream.</summary>
        sealed class FakeRoomServer : IMultiLink
        {
            public readonly List<ClientMessage> Received = new List<ClientMessage>();
            public string Token = "";
            public bool Disposed { get; private set; }
            /// <summary>How a join is answered: null puts the player in Room, a code refuses with it.</summary>
            public string RefuseJoin;
            public readonly Room Room = new Room { Code = "48213", MaxMembers = 5, MinPlayers = 2, Phase = Phase.Lobby };
            public const string Me = "0123456789abcdef0123456789abcdef", Rival = "fedcba9876543210fedcba9876543210";

            readonly Queue<ServerMessage> inbox = new Queue<ServerMessage>();
            TaskCompletionSource<ServerMessage> waiting;

            /// <summary>The messages of one kind the player has sent, oldest first: `part` picks the kind's field.</summary>
            public IEnumerable<T> Got<T>(Func<ClientMessage, T> part) where T : class => Received.Select(part).Where(p => p != null);

            public Task SendAsync(ClientMessage message)
            {
                Received.Add(message);
                if (message.KindCase == ClientMessage.KindOneofCase.Join)
                {
                    if (RefuseJoin != null) { Push(new ServerMessage { Closed = new Closed { Code = RefuseJoin } }); Push(null); return Task.CompletedTask; }
                    if (Room.Members.Count == 0)
                    {
                        Room.HostId = Me;
                        Room.Members.Add(new Member { UserId = Me, Nickname = "Don", Slot = 0, Connected = true });
                    }
                    Push(new ServerMessage { Welcome = new Welcome { UserId = Me, Nickname = "Don", Protocol = MultiSession.Protocol } });
                    Snapshot();
                }
                else if (message.KindCase == ClientMessage.KindOneofCase.Leave)
                {
                    Push(new ServerMessage { Closed = new Closed { Code = "LEFT" } });
                    Push(null);
                }
                return Task.CompletedTask;
            }

            /// <summary>The stream is refused as a session the account center no longer knows would be.</summary>
            public bool RefuseSession;

            public Task<ServerMessage> ReceiveAsync(CancellationToken cancel)
            {
                if (RefuseSession) return Task.FromException<ServerMessage>(new MultiException("AUTH_REQUIRED"));
                if (inbox.Count > 0) return Task.FromResult(inbox.Dequeue());
                var next = waiting = new TaskCompletionSource<ServerMessage>();
                cancel.Register(() => next.TrySetCanceled());
                return next.Task;
            }

            public void Dispose() => Disposed = true;

            /// <summary>Sends the player a message, in order; null ends the stream.</summary>
            public void Push(ServerMessage message)
            {
                if (waiting != null) { var next = waiting; waiting = null; next.TrySetResult(message); }
                else inbox.Enqueue(message);
            }

            public Member Member(string id) => Room.Members.First(m => m.UserId == id);

            /// <summary>The room as it now is, to the player.</summary>
            public void Snapshot(int secondsLeft = 0)
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Room.ServerTimeMs = now;
                Room.DeadlineMs = secondsLeft > 0 ? now + secondsLeft * 1000L : 0;
                Push(new ServerMessage { Room = Room.Clone() });
            }
        }

        const string Tja = "TITLE:Room\nBPM:240\nOFFSET:0\nCOURSE:Normal\nLEVEL:4\n#START\n1010,\n1010,\n#END\nCOURSE:Oni\nLEVEL:8\n#START\n1111,\n1111,\n#END\n";

        OnlineFixture fixture;
        OnlineFixture.Chart chart;
        FakeRoomServer server;
        string avatar;
        GameSettings saved;
        PlayOptions originalFirst;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;

        [SetUp]
        public void SetUp()
        {
            fixture = new OnlineFixture { SiteSources = new[] { "fanmade", "official" }, Votes = true };
            chart = new OnlineFixture.Chart
            {
                Title = "Room Song", Subtitle = "Together", AudioName = "song.ogg",
                Tja = Encoding.UTF8.GetBytes(Tja), Audio = File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/don.ogg"),
                Difficulties = new List<(string, int, string)> { ("Normal", 4, ""), ("Oni", 8, "") },
            };
            fixture.Charts.Add(chart);
            // The other player's account picture (WebP, as the account center serves them).
            byte[] picture = File.ReadAllBytes("Assets/OurTaiko/Tests/Fixtures/avatar.webp");
            fixture.CustomRequest = context =>
            {
                if (context.Request.Url.AbsolutePath != "/avatars/katsu.webp") return false;
                context.Response.ContentLength64 = picture.Length;
                context.Response.OutputStream.Write(picture, 0, picture.Length);
                context.Response.Close();
                return true;
            };
            avatar = fixture.BaseUrl + "/avatars/katsu.webp";
            server = new FakeRoomServer();
            MultiSession.Forget();
            saved = SettingManager.EnsureInstance().Settings.Clone();
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            originalFirst = PlayOptions.Shared;
            PlayOptions.Shared = new PlayOptions();
            var input = InputSystem.settings;
            originalBackground = input.backgroundBehavior;
            originalEditorBehavior = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("RoomKeyboard");
            keyboard.MakeCurrent();
        }

        /// <summary>A title that waits to be shown, for the round to keep it waiting.</summary>
        sealed class WaitingTitle : IRewardSite
        {
            public Task<string> FetchAsync(CancellationToken cancel) => Task.FromResult(new JObject
            {
                ["rewards"] = new JArray(new JObject { ["id"] = 5, ["kind"] = Reward.TitleKind,
                    ["data"] = new JObject { ["title"] = new JObject { ["id"] = "round", ["name"] = "Round Title", ["style"] = "wood" } } }),
            }.ToString());
            public Task MarkSeenAsync(IReadOnlyList<long> ids, CancellationToken cancel) => Task.CompletedTask;
            public bool Current => true;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            RewardOverlay.Instance?.Reset();
            RewardInbox.Shared.Clear();
            var leave = MultiSession.LeaveAsync();
            yield return Waits.Until(() => leave.IsCompleted, "Leaving the room did not finish.");
            if (MultiDirector.Instance != null) Object.Destroy(MultiDirector.Instance.gameObject);
            MultiTransport.Open = MultiTransport.OpenGrpc;
            MultiSession.GameSession = MultiSession.SiteSessionAsync;
            MultiSession.ResolveAddress = MultiSession.ResolveSiteAddressAsync;
            MultiSession.Forget();
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            // A test that opened no scene of the game leaves the test runner's own alone.
            var previous = SceneManager.GetActiveScene();
            if (!previous.name.StartsWith("InitTestScene") && previous.name != "RoomTearDown")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("RoomTearDown"));
                yield return SceneManager.UnloadSceneAsync(previous);
            }
            fixture.Dispose();
            TestData.UseServers();
            SceneSwitcher.EnsureInstance().SetSeats(Side.P1);
            if (saved != null) SettingManager.EnsureInstance().UseUnsaved(saved);
            PlayOptions.Shared = originalFirst;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = originalBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
        }

        /// <summary>
        /// The fixture as a site with two sources, 1P signed in (or a guest), and the room server in
        /// place of gRPC.
        /// </summary>
        IEnumerator Connect(bool signedIn = true)
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers();
            var online = OnlineManager.Instance;
            online.UseUnsavedSite(TestData.OnlineCache, fixture.BaseUrl,
                ("Fanmade", "https://fanmade.example", "fanmade"), ("Database", "https://database.example", "official"));
            online.UseAccounts(new AccountStore(null, "test"), new AccountCenter(fixture.BaseUrl));
            online.UseProfiles(new ProfileCenter(fixture.BaseUrl));
            yield return TestData.Connect(signedIn ? "don" : null);
            MultiSession.ResolveAddress = _ => Task.FromResult("http://room.test");
            MultiTransport.Open = (address, token, cancel) => { server.Token = token; return server; };
        }

        static IEnumerator WaitForScene(string scene, float seconds = 30)
        {
            yield return Waits.Until(() => SceneManager.GetActiveScene().name == scene && !SceneSwitcher.Instance.IsInputBlocked,
                () => "Still in " + SceneManager.GetActiveScene().name, seconds);
        }

        static MultiRoomScene RoomScreen => Object.FindAnyObjectByType<MultiRoomScene>();

        IEnumerator OpenRoomScreen()
        {
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return new WaitForSecondsRealtime(.3f);
            entry.Don();
            yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now), seconds: 3);
            yield return new WaitForSecondsRealtime(1);
            int board = Array.FindIndex(entry.Modes, mode => mode.Scene == SceneSwitcher.MultiRoomScene);
            Assert.That(board, Is.EqualTo(4), "マルチ演奏 sits between ゴーストバトル and ストーリー.");
            Assert.That(entry.Modes[board].Title, Is.EqualTo(L10n.Get("Menu", "entry.multi.title")));
            Assert.That(entry.Modes[^1].Scene, Is.EqualTo(SceneSwitcher.SettingScene));
            entry.Ka(board);
            yield return new WaitForSecondsRealtime(.8f);
            TestCapture.Capture("EntryMultiBoard.png");
            entry.Don();
            yield return WaitForScene(SceneSwitcher.MultiRoomScene);
        }

        /// <summary>Song select, opened for a pick: folders are opened until an online song shows, which is focused.</summary>
        static IEnumerator FocusOnlineSong(SongSelectScene select)
        {
            int opened = 0;
            for (int guard = 0; guard < 6; guard++)
            {
                var items = select.Manager.Items;
                int song = First(items.Count, i => items[i].Kind == SongSelectManager.ItemKind.Song && OnlineManager.Instance.IsOnline(items[i].Song));
                if (song >= 0)
                {
                    for (int steps = 0; select.Manager.Focused != song && steps < 30; steps++)
                    {
                        if (song > select.Manager.Focused) select.Manager.Right(); else select.Manager.Left();
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                    Assert.That(select.Manager.Focused, Is.EqualTo(song));
                    yield break;
                }
                int folder = First(items.Count, i => i > opened && items[i].Kind == SongSelectManager.ItemKind.Folder);
                Assert.That(folder, Is.GreaterThan(0), "No folder left to open.");
                select.Manager.OpenFolderAt(folder);
                opened = folder;
                yield return new WaitForSecondsRealtime(0.4f);
            }
            Assert.Fail("No online song in song select.");
        }

        /// <summary>The first index below count that fits, or -1.</summary>
        static int First(int count, Func<int, bool> fits)
        {
            for (int i = 0; i < count; i++) if (fits(i)) return i;
            return -1;
        }

        [UnityTest]
        public IEnumerator ARoundIsPlayedFromTheMenuToTheRanking()
        {
            yield return Connect();
            yield return OpenRoomScreen();
            var screen = RoomScreen;
            Assert.That(screen.Shown, Is.EqualTo(MultiRoomScene.View.Menu));
            Assert.That(screen.Controls.Select(c => c.Key), Is.EqualTo(new[] { "quick", "create", "join", "back" }));
            Assert.That(screen.AllText, Does.Contain(MultiText.Get("menu.create.title")));
            Assert.That(SceneSwitcher.Instance.Seated, Is.EquivalentTo(new[] { Side.P1 }));
            yield return null;
            TestCapture.Capture("MultiMenu.png");
            // A tablet (4:3) and a phone (19.5:9): the screen stays whole, in the middle.
            TestCapture.Capture("MultiMenuTablet.png", 2048, 1536, TestCapture.StageIsCentred(screen.stage));
            TestCapture.Capture("MultiMenuPhone.png", 2622, 1206, TestCapture.StageIsCentred(screen.stage));

            // A private room: the stream signs in with the site's game session and joins.
            screen.Move(1);
            Assert.That(screen.Focused.Key, Is.EqualTo("create"));
            screen.Confirm();
            yield return Waits.Until(() => screen.Shown == MultiRoomScene.View.Room, () => "Not in the room: " + screen.Message, 10);
            Assert.That(fixture.SessionUser(server.Token), Is.EqualTo("don"), "The stream signs in with the player's game session.");
            Assert.That(server.Received[0].Join.TargetCase, Is.EqualTo(Join.TargetOneofCase.CreatePrivate));
            Assert.That(server.Received[0].Join.Protocol, Is.EqualTo(MultiSession.Protocol));
            Assert.That(MultiSession.IsHost, Is.True);
            Assert.That(screen.AllText, Does.Contain(MultiText.Format("room.number", "48213")).And.Contain(MultiText.Get("room.private")));
            // Alone, the host cannot start.
            Assert.That(screen.Controls.Select(c => c.Key), Does.Not.Contain("start"));
            Assert.That(screen.Controls.Select(c => c.Key), Does.Contain("open"));

            // Someone joins: they can be removed, and the round can start.
            server.Room.Members.Add(new Member { UserId = FakeRoomServer.Rival, Nickname = "Katsu", AvatarUrl = avatar, Slot = 1, Connected = true });
            server.Snapshot();
            yield return Waits.Until(() => screen.Controls.Any(c => c.Key == "start"), seconds: 5);
            Assert.That(screen.AllText, Does.Contain("Katsu").And.Contain(MultiText.Format("room.players", 2)));
            // Their card wears their account picture once it has come; a player without one keeps the letter.
            yield return Waits.Until(() => MultiAvatars.Get(avatar) != null, "The account picture did not load.", 10);
            yield return null; yield return null;
            Assert.That(Object.FindObjectsByType<UnityEngine.UI.Image>().Select(i => i.sprite), Has.Member(MultiAvatars.Get(avatar)));
            Assert.That(screen.AllText.Split('\n'), Does.Contain("D").And.Not.Contain("K"));
            Assert.That(screen.Controls.Select(c => c.Key), Does.Contain("kick:" + FakeRoomServer.Rival));
            Assert.That(screen.Focused.Key, Is.EqualTo("start"), "The host's focus starts on the start plate.");
            Assert.That(screen.LastSound, Is.SameAs(MultiArt.Load().joined).And.Not.Null, "Someone coming into the lobby is heard.");
            // Up and down go by rows, as the screen looks: the bottom row is under the start plate.
            screen.MoveRow(1);
            Assert.That(screen.Focused.Key, Is.EqualTo("copy"), "The nearest of the bottom row.");
            screen.MoveRow(1);
            Assert.That(screen.Focused.Key, Is.EqualTo("copy"), "Nothing is below it.");
            screen.MoveRow(-1);
            Assert.That(screen.Focused.Key, Is.EqualTo("start"));
            // What cannot be taken back is asked twice: removing a member, opening the room.
            string kick = "kick:" + FakeRoomServer.Rival;
            screen.Press(kick);
            yield return Waits.Until(() => MultiDirector.Instance.ToastText == MultiText.Format("room.kickConfirm", "Katsu"), seconds: 3);
            screen.Press("open");
            yield return Waits.Until(() => MultiDirector.Instance.ToastText == MultiText.Get("room.openConfirm"), seconds: 3);
            screen.Press(kick);
            yield return null;
            Assert.That(server.Got(m => m.Kick), Is.Empty, "Asking for something else in between starts over.");
            Assert.That(server.Got(m => m.OpenRoom), Is.Empty);
            screen.Press(kick);
            yield return null;
            Assert.That(server.Got(m => m.Kick).Single().UserId, Is.EqualTo(FakeRoomServer.Rival));
            // The room's number goes to the clipboard, for a friend.
            string copied = null;
            screen.WriteClipboard = text => copied = text;
            screen.Press("copy");
            yield return null;
            Assert.That(copied, Is.EqualTo("48213"));
            yield return Waits.Until(() => MultiDirector.Instance.ToastText == MultiText.Format("room.copied", "48213"), seconds: 3);

            // A stamp from the other player shows over their card; the player sends one back.
            server.Push(new ServerMessage { Stamp = new StampSent { UserId = FakeRoomServer.Rival, StampId = 3 } });
            yield return Waits.Until(() => screen.AllText.Contains(MultiText.Stamp(3)), seconds: 5);
            yield return null;
            TestCapture.Capture("MultiLobby.png");
            screen.Press("stamps");
            yield return null; yield return null;
            Assert.That(screen.StampsOpen, Is.True);
            Assert.That(screen.Controls.Count(c => c.Key.StartsWith("stamp:")), Is.EqualTo(MultiSession.StampCount));
            Assert.That(screen.Focused.Key, Is.EqualTo("stamp:0"));
            screen.MoveRow(1);
            Assert.That(screen.Focused.Key, Is.EqualTo("stamp:8"), "The stamps are two rows of eight.");
            TestCapture.Capture("MultiStamps.png");
            screen.Press("stamp:12");
            yield return null; yield return null;
            Assert.That(screen.StampsOpen, Is.False);
            Assert.That(server.Got(m => m.Stamp).Single().StampId, Is.EqualTo(12));

            // The host starts; the room asks everyone for a song, and the round's choices are made in
            // song select: the banner says which room and how long is left, and beside the wheel
            // stand the members with whether each has chosen.
            screen.Press("start");
            yield return null;
            Assert.That(server.Got(m => m.LockMembers).Count(), Is.EqualTo(1));
            // A reward waits through the whole round: picking and the round's result run on the room's clock.
            RewardInbox.Shared.Heard("test\nround", 0, 1, new WaitingTitle());
            yield return Waits.Until(() => RewardInbox.Shared.Queue.Count == 1, "The reward was not fetched.");
            server.Room.Phase = Phase.SongSelect; server.Room.Round = 1;
            server.Snapshot(90);
            yield return Waits.Until(() => screen.LastSound == MultiArt.Load().started, "The round starting is heard.", 5);
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            Assert.That(SceneSwitcher.Instance.MultiPick, Is.True);
            yield return null;
            var director = MultiDirector.Instance;
            Assert.That(director.BannerText, Does.Contain(MultiText.Format("banner.room", "48213")).And.Contain(MultiText.Get("phase.songSelect")));
            Assert.That(director.Roster.IsShown, Is.True);
            Assert.That(director.Roster.AllText, Does.Contain("Don").And.Contain("Katsu"));
            Assert.That(director.Roster.Done, Is.Empty);
            Assert.That(director.Roster.CentreX, Is.GreaterThan(960), "1P's plate is on the left, so the members stand on the right.");
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.Manager.CanJoinSecond, Is.False, "A room has one player of this game.");
            Assert.That(select.Guide.Image.color.a, Is.Zero, "The room's members and hints are over this screen, not its control guide.");
            Assert.That(select.CourseGuide.Alpha, Is.Zero);
            Assert.That(select.Manager.Folders.Select(f => f.Key), Has.No.Member(SongSelectManager.LocalKey), "Local songs cannot be a room's: their folder is not offered.");
            // Stamps are sent from here too: the plate under the members opens the list, which takes
            // the keys while it is up; a member's stamp shows beside their row.
            director.Roster.StampsPressed();
            Assert.That(director.Stamps.IsOpen, Is.True);
            Assert.That(select.Manager.AcceptsInput(), Is.False);
            Assert.That(director.Stamps.Focused.Key, Is.EqualTo("stamp:0"));
            director.Stamps.MoveRow(1);
            Assert.That(director.Stamps.Focused.Key, Is.EqualTo("stamp:8"));
            director.Stamps.Press();
            Assert.That(director.Stamps.IsOpen, Is.False);
            Assert.That(server.Got(m => m.Stamp).Select(m => m.StampId), Is.EqualTo(new[] { 12, 8 }));
            server.Push(new ServerMessage { Stamp = new StampSent { UserId = FakeRoomServer.Rival, StampId = 1 } });
            yield return Waits.Until(() => director.Roster.Stamped.Contains(FakeRoomServer.Rival), seconds: 5);
            // The last seconds of a choice still to make: the banner turns urgent.
            Assert.That(director.BannerUrgent, Is.False);
            server.Snapshot(MultiDirector.UrgentSeconds - 1);
            yield return Waits.Until(() => director.BannerUrgent, seconds: 5);
            server.Snapshot(90);
            yield return Waits.Until(() => !director.BannerUrgent, seconds: 5);
            yield return new WaitForSecondsRealtime((float)RewardOverlay.QuietSeconds + 1.5f);
            Assert.That(select.IsSettled || RewardOverlay.Instance.IsShowing, Is.False, "Picking for the room is never settled.");
            TestCapture.Capture("MultiSongSelect.png", 1920, 1080, null, null, director.GetComponent<Canvas>());
            yield return FocusOnlineSong(select);
            yield return new WaitForSecondsRealtime(.8f);
            var picked = select.Manager.FocusedSong;
            string source = MultiSession.SourceOf(OnlineManager.Instance.ChartOf(picked).Server);
            Assert.That(source, Is.EqualTo("fanmade").Or.EqualTo("official"));
            SceneSwitcher.Instance.LastDifficulty[0] = (int)Difficulty.Oni;
            Assert.That(director.PickedShown, Is.False);
            select.Manager.Confirm();
            // A don on the song sends the pick at once, with the course last chosen as the wish: no
            // courses open, so no play options either. The player stays here and waits, and nothing
            // more is taken.
            yield return Waits.Until(() => server.Got(m => m.PickSong).Any(), seconds: 10);
            var pick = server.Got(m => m.PickSong).Single();
            Assert.That((pick.Source, pick.ChartId, pick.Course), Is.EqualTo((source, chart.Id, "Oni")));
            Assert.That(select.Manager.Phase, Is.EqualTo(SongSelectManager.State.Browsing), "The song's courses do not open.");
            Assert.That(select.Manager.IsOptionPanelOpen, Is.False);
            Assert.That(select.Manager.RoomWaiting, Is.True);
            Assert.That(select.Manager.AcceptsInput(), Is.False);
            Assert.That(select.Manager.FocusedSong, Is.SameAs(picked), "The wheel stays on the pick.");
            // Song select turns a little darker under the word that says the pick is in.
            yield return Waits.Until(() => director.PickedShown, seconds: 5);
            var dim = director.transform.Find("PickedDim").GetComponent<UnityEngine.UI.Image>();
            Assert.That(dim.color.a, Is.EqualTo(MultiDirector.PickedDimAlpha));
            Assert.That(director.transform.Find("Stage/Picked/Text").GetComponent<TMPro.TMP_Text>().text, Is.EqualTo(MultiText.Get("pick.picked")));
            Assert.That(dim.transform.GetSiblingIndex(), Is.Zero, "The roster, the banner and the word are over the dimming.");
            // Under the roster the control guide's ka loop plays over what a ka does now.
            Assert.That(director.UnpickHintShown, Is.True);
            Assert.That(director.transform.Find("Stage/Unpick/Text").GetComponent<TMPro.TMP_Text>().text, Is.EqualTo(MultiText.Get("pick.unpick")));
            Assert.That(director.transform.Find("Stage/Unpick/Guide").GetComponent<UnityEngine.UI.Image>().sprite, Is.Not.Null);
            int guideFrame = director.UnpickGuideFrame;
            yield return Waits.Until(() => director.UnpickGuideFrame != guideFrame, seconds: 5);
            // The picture is of the loop's first ka.
            yield return Waits.Until(() => director.UnpickGuideFrame >= 30, seconds: 5);
            TestCapture.Capture("MultiSongPicked.png", 1920, 1080, null, null, director.GetComponent<Canvas>());
            var me = server.Member(FakeRoomServer.Me);
            var rival = server.Member(FakeRoomServer.Rival);
            me.Picked = true;
            server.Snapshot(60);
            yield return Waits.Until(() => director.Roster.Done.Count == 1, seconds: 5);

            // Until the room draws, a ka takes the pick back: the room is told, the wheel is the
            // player's again where it was, and what the room said before it heard is not waited on.
            select.Manager.Ka(1);
            Assert.That(server.Got(m => m.UnpickSong).Count(), Is.EqualTo(1));
            Assert.That(select.Manager.RoomWaiting, Is.False);
            Assert.That(select.Manager.AcceptsInput(), Is.True);
            Assert.That(select.Manager.FocusedSong, Is.SameAs(picked), "The ka took the pick back; it did not move the wheel.");
            yield return Waits.Until(() => !director.PickedShown && !director.UnpickHintShown, seconds: 5);
            server.Snapshot(60);
            yield return null;
            yield return null;
            Assert.That(select.Manager.RoomWaiting, Is.False, "The room had not heard yet: its word of the pick is not a pick to wait on.");
            me.Picked = false;
            server.Snapshot(60);
            yield return Waits.Until(() => director.Roster.Done.Count == 0, seconds: 5);
            Assert.That(select.Manager.RoomUnpicking, Is.False);
            // The next don picks anew.
            select.Manager.Confirm();
            yield return Waits.Until(() => server.Got(m => m.PickSong).Count() == 2, seconds: 10);
            Assert.That(server.Got(m => m.PickSong).Last().ChartId, Is.EqualTo(chart.Id));
            Assert.That(select.Manager.RoomWaiting, Is.True);
            yield return Waits.Until(() => director.PickedShown, seconds: 5);
            me.Picked = true;
            server.Snapshot(60);
            yield return Waits.Until(() => director.Roster.Done.Count == 1, seconds: 5);
            Assert.That(director.Roster.Done, Is.EqualTo(new[] { FakeRoomServer.Me }));
            Assert.That(director.BannerText, Does.Contain(MultiText.Get("pick.waiting")));
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneSwitcher.SongSelectScene), "The player waits in song select.");

            // The draw is the wheel itself: its boards are the members' picks, each with whose it is
            // (the other player left it to chance, on the ランダム board), and it rolls by its own
            // sliding to rest on the pick the room drew.
            var song = new Song { Source = source, ChartId = chart.Id, Title = "Room Song", Subtitle = "Together", ChartJson = ByteString.CopyFromUtf8(chart.ToJson().ToString()) };
            song.Courses.Add(new Course { Course_ = "Normal", Level = 4 });
            song.Courses.Add(new Course { Course_ = "Oni", Level = 8 });
            server.Room.Song = song; server.Room.SongPickedBy = FakeRoomServer.Me;
            me.PickedSource = source; me.PickedChartId = chart.Id;
            foreach (var member in server.Room.Members) { member.Picked = true; member.Course = "Oni"; }
            server.Room.Phase = Phase.SongDraw;
            server.Snapshot(4);
            yield return Waits.Until(() => select.Manager.RoomDraw, seconds: 5);
            var draw = select.Manager.Items;
            Assert.That(draw.Select(i => i.Pick.Nickname), Is.EqualTo(new[] { "Don", "Katsu" }), "Only the picks are on the wheel.");
            Assert.That(draw[0].Song.ReadDisplayInfo().Title, Is.EqualTo("Room Song"));
            Assert.That((draw[1].Kind, draw[1].Pick.Label), Is.EqualTo((SongSelectManager.ItemKind.Random, MultiText.Get("pick.chance"))));
            Assert.That(select.Manager.RoomDrawSettled, Is.False);
            Assert.That(select.Manager.AcceptsInput(), Is.False);
            Assert.That(director.Roster.IsShown, Is.False);
            int moves = 0;
            Action<SongSelectManager.WheelItem, SongSelectManager.FocusReason> counted = (_, _) => moves++;
            select.Manager.FocusChanged += counted;
            yield return new WaitForSecondsRealtime(1f);
            TestCapture.Capture("MultiSongDrawRolling.png", 1920, 1080, null, null, director.GetComponent<Canvas>());
            yield return Waits.Until(() => select.Manager.RoomDrawSettled, seconds: 6);
            select.Manager.FocusChanged -= counted;
            Assert.That(moves, Is.GreaterThanOrEqualTo(10), "The wheel rolls past the boards, one slide each.");
            Assert.That(select.Manager.FocusedItem.Pick.Nickname, Is.EqualTo("Don"), "It rests on the pick the room drew.");
            yield return Waits.Until(() => director.BannerText.Contains(MultiText.Format("draw.pickedBy", "Don")), () => director.BannerText, 3);
            // Each board wears whose pick it is.
            Assert.That(Object.FindObjectsByType<TMPro.TextMeshProUGUI>().Count(t => t.text == "Katsu" && t.transform.parent.name == "RoomPick"), Is.GreaterThanOrEqualTo(1));
            yield return new WaitForSecondsRealtime(.7f);
            TestCapture.Capture("MultiSongDraw.png", 1920, 1080, null, null, director.GetComponent<Canvas>());

            // The drawn song's courses open in song select, on the course the room gave the player;
            // the play options are beside them as for any song. The player takes Normal and is ready.
            server.Room.Phase = Phase.Course;
            rival.Ready = true;
            server.Snapshot(15);
            yield return Waits.Until(() => select.Manager.RoomCourse && select.Manager.Phase == SongSelectManager.State.CourseSelect, seconds: 5);
            Assert.That(select.Manager.RoomDraw, Is.False);
            Assert.That(select.Manager.Items.Count, Is.EqualTo(1), "Only the drawn song is on the wheel.");
            Assert.That(select.Manager.FocusedSong.ReadDisplayInfo().Title, Is.EqualTo("Room Song"));
            yield return Waits.Until(() => select.CourseFade >= 1 && select.Manager.AcceptsInput(), seconds: 5);
            Assert.That(select.Manager.Cursor.Selected, Is.EqualTo(Difficulty.Oni), "The cursor starts on the course the player asked for.");
            Assert.That(director.Roster.Done, Is.EqualTo(new[] { FakeRoomServer.Rival }), "In this phase the members are marked as they take a course.");
            yield return null;
            Assert.That(select.CourseGuide.Alpha, Is.EqualTo(1), "The drawn song's courses are chosen here as on any song select: the panel's guide shows.");
            TestCapture.Capture("MultiCourse.png", 1920, 1080, null, null, director.GetComponent<Canvas>());
            select.Manager.Left();
            Assert.That(select.Manager.Cursor.Selected, Is.EqualTo(Difficulty.Normal));
            select.Manager.Confirm();
            yield return Waits.Until(() => server.Got(m => m.SetReady).Any(), seconds: 10);
            Assert.That(server.Got(m => m.PickCourse).Single().Course, Is.EqualTo("Normal"));
            Assert.That(server.Got(m => m.SetReady).Single().Ready, Is.True);
            Assert.That(select.Manager.RoomWaiting, Is.True);

            // Loading: the room's song on the player's course, from song select.
            me.Course = "Normal"; me.Ready = true;
            foreach (var member in server.Room.Members) member.Playing = true;
            server.Room.Phase = Phase.Loading;
            server.Snapshot(90);
            yield return WaitForScene(SceneSwitcher.GameScene, 40);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That(play.Multi, Is.Not.Null);
            Assert.That(SceneSwitcher.Instance.Request.Seats[0].Course, Is.EqualTo("Normal"));
            Assert.That(play.Session.Chart.Notes.Count, Is.EqualTo(4), "Normal's block, not the Oni the player first asked for.");
            Assert.That(play.Lane1.AutoPlay, Is.False);
            // Loaded, it waits for the room: nothing moves until every player is ready.
            yield return Waits.Until(() => play.Multi.IsWaiting, seconds: 10);
            Assert.That(server.Got(m => m.Loaded).Single().Ok, Is.True);
            Assert.That(play.Multi.Hud.IsWaiting, Is.True);
            Assert.That(play.Multi.Hud.CardCount, Is.EqualTo(2));
            // Waiting says how long the room still waits, and each card who has loaded.
            yield return null;
            Assert.That(play.Multi.Hud.WaitingText, Does.StartWith(MultiText.Get("play.waiting")).And.Contain(MultiText.Format("banner.left", "").Trim()));
            Assert.That(play.Multi.Hud.LoadedMarkOf(FakeRoomServer.Rival), Is.False, "The other player has not loaded yet.");
            Assert.That(play.Multi.Hud.CardOf(FakeRoomServer.Rival).Rank, Is.EqualTo("1"), "Equal scores share a place.");
            Assert.That(play.pauseButton.gameObject.activeSelf, Is.False, "A round cannot be paused.");
            // In its place is the way out of the room, which asks before it leaves.
            Assert.That(play.Multi.Hud.Leave.gameObject.activeInHierarchy, Is.True);
            play.Multi.Hud.Leave.onClick.Invoke();
            yield return Waits.Until(() => MultiDirector.Instance.ToastText == MultiText.Get("play.leaveConfirm"), seconds: 5);
            Assert.That(server.Got(m => m.Leave), Is.Empty, "One press only asks.");
            Assert.That(play.Multi.IsWaiting, Is.True);
            Assert.That(server.Got(m => m.Status), Is.Empty, "The song has not started.");
            TestCapture.Capture("MultiPlayWaiting.png");

            // The room starts the round: the play runs, with the other player's score beside it.
            me.Loaded = true; server.Member(FakeRoomServer.Rival).Loaded = true;
            // From here the room takes both for away from its screen, until their games say otherwise.
            me.Away = true; server.Member(FakeRoomServer.Rival).Away = true;
            server.Room.Phase = Phase.Playing;
            server.Snapshot();
            server.Push(new ServerMessage { StartPlay = new StartPlay { Round = 1 } });
            yield return Waits.Until(() => !play.Multi.IsWaiting, seconds: 5);
            Assert.That(play.Multi.Hud.IsWaiting, Is.False);
            var statuses = new PlayStatuses();
            statuses.Members.Add(new MemberStatus { UserId = FakeRoomServer.Rival, Connected = true, Status = new PlayerStatus { Score = 123450, Combo = 42, Gauge = 8600 } });
            server.Push(new ServerMessage { Statuses = statuses });
            yield return Waits.Until(() => play.Multi.Hud.CardOf(FakeRoomServer.Rival).Score == "123,450", seconds: 5);
            Assert.That(play.Multi.Hud.CardOf(FakeRoomServer.Rival), Is.EqualTo(("1", "Katsu", "123,450")));
            Assert.That(play.Multi.Hud.CardOf(FakeRoomServer.Me).Rank, Is.EqualTo("2"));
            Assert.That(play.Multi.Hud.CardOf(FakeRoomServer.Me).Name, Is.EqualTo("Don"));
            // A player's account picture lies behind their card, whole; a card without one stays plain.
            Assert.That(play.Multi.Hud.PhotoOf(FakeRoomServer.Rival), Is.SameAs(MultiAvatars.GetSquare(avatar)).And.Not.Null);
            Assert.That(MultiAvatars.GetSquare(avatar).rect.size, Is.EqualTo(new Vector2(MultiAvatars.SquareSize, MultiAvatars.SquareSize)));
            Assert.That(play.Multi.Hud.PhotoOf(FakeRoomServer.Me), Is.Null);
            // No pause, no restart.
            play.TogglePause();
            Assert.That(play.IsPaused, Is.False);
            yield return new WaitForSecondsRealtime(1.2f);
            TestCapture.Capture("MultiPlay.png");

            // The play's end goes to the room; the player's own result screen comes first.
            yield return Waits.Until(() => server.Got(m => m.Finish).Any(), seconds: 30);
            var finish = server.Got(m => m.Finish).Single();
            Assert.That(finish.Final.Bad, Is.EqualTo(4), "Nothing was struck.");
            Assert.That(finish.Cleared, Is.False);
            yield return WaitForScene(SceneSwitcher.ResultScene, 30);
            Assert.That(SceneSwitcher.Instance.ReturnScene, Is.EqualTo(SceneSwitcher.MultiRoomScene));
            var result = new Multi.Proto.PlayResult { Round = 1, TeamScore = 987650, Source = source, ChartId = chart.Id, Title = "Room Song" };
            result.Players.Add(new PlayerResult
            {
                UserId = FakeRoomServer.Rival, Nickname = "Katsu", AvatarUrl = avatar, Course = "Oni", Level = 8, Rank = 1, Award = Award.SuperStar, Slot = 1,
                Cleared = true, FullCombo = true, Status = new PlayerStatus { Score = 987650, Good = 7, Ok = 1, MaxCombo = 8, Gauge = 10000 },
            });
            result.Players.Add(new PlayerResult
            {
                UserId = FakeRoomServer.Me, Nickname = "Don", Course = "Normal", Level = 4, Rank = 2, Award = Award.NoAward, Slot = 0,
                Status = finish.Final,
            });
            server.Room.Result = result;
            server.Room.Phase = Phase.Result;
            foreach (var member in server.Room.Members) { member.Playing = member.Loaded = member.Ready = member.Picked = false; }
            server.Snapshot(10);
            yield return null;
            Assert.That(server.Got(m => m.Returned), Is.Empty, "At the player's own result screen the player is not back.");
            Assert.That(MultiDirector.Instance.BannerText, Does.Contain(MultiText.Get("phase.result")), "The result screen says what the room is doing.");

            // Leaving asks the player about the chart; "not now" goes on without a vote.
            var own = Object.FindAnyObjectByType<ResultScene>();
            yield return Waits.Until(() => own.Sequence.CanAdvance, "The result did not come in.", 20);
            yield return new WaitForSecondsRealtime((float)RewardOverlay.QuietSeconds + 0.5f);
            Assert.That(own.IsSettled || RewardOverlay.Instance.IsShowing, Is.False, "A round's result is never settled.");
            Assert.That(RewardInbox.Shared.Queue, Has.Count.EqualTo(1), "The reward still waits.");
            yield return ChartRatingFlowTests.Leave(own);
            Assert.That(own.Rating.Focused, Is.EqualTo(ChartRatingPrompt.Good));
            own.Rating.Move(1);
            own.Rating.Press();
            Assert.That(own.IsLeaving, Is.True);
            Assert.That(fixture.ChartVotes, Is.Empty);

            // Back in the room: the game says so, and again until the room has taken it in.
            yield return WaitForScene(SceneSwitcher.MultiRoomScene);
            screen = RoomScreen;
            yield return Waits.Until(() => server.Got(m => m.Returned).Count() >= 2, "The room was not told the player is back.", 10);
            me.Away = false;
            server.Snapshot(10);
            yield return null; yield return null;
            int told = server.Got(m => m.Returned).Count();
            // The ranking, then the lobby again.
            Assert.That(screen.Shown, Is.EqualTo(MultiRoomScene.View.Result));
            Assert.That(screen.AllText, Does.Contain("Katsu").And.Contain("987,650").And.Contain(MultiText.Get("result.superStar"))
                .And.Contain(MultiText.Format("result.team", "987,650")).And.Contain(MultiText.Get("result.failed")));
            // Courses and judgments are the skin's icons, not words; the picture comes in when fetched.
            var art = MultiArt.Load();
            Sprite[] Shown() => Object.FindObjectsByType<UnityEngine.UI.Image>().Where(i => i.gameObject.scene == screen.gameObject.scene).Select(i => i.sprite).ToArray();
            foreach (var icon in new[] { art.courseIcons[3], art.courseIcons[1], art.judgeGood, art.judgeOk, art.judgeBad, art.labelMaxCombo, art.labelDrumroll })
                Assert.That(Shown(), Has.Member(icon), icon.name);
            Assert.That(art.labelMaxCombo.name, Is.EqualTo("JudgeLabelMaxCombo"));
            Assert.That(screen.AllText, Does.Not.Contain(MultiText.Course("Oni")).And.Not.Contain(L10n.Get("Common", "judge.bad")).And.Not.Contain("ombo"));
            Assert.That(screen.AllText, Does.Contain("★8").And.Contain("★4"));
            yield return Waits.Until(() => MultiAvatars.Get(avatar) != null, "The account picture did not load.", 10);
            yield return null; yield return null;
            Assert.That(MultiAvatars.Get(avatar).rect.size, Is.EqualTo(new Vector2(MultiAvatars.Size, MultiAvatars.Size)));
            Assert.That(Shown(), Has.Member(MultiAvatars.Get(avatar)), "Katsu's picture is on the row.");
            Assert.That(screen.AllText.Split('\n'), Does.Contain("D").And.Not.Contain("K"), "A player without a picture keeps the letter.");
            TestCapture.Capture("MultiResult.png");
            server.Room.Phase = Phase.Lobby;
            server.Snapshot();
            screen.Press("ok");
            yield return null; yield return null;
            Assert.That(screen.Shown, Is.EqualTo(MultiRoomScene.View.Room));
            // Katsu is still at their own result screen: the lobby says who. That is not being in
            // the room, so with the host alone in it no round can begin.
            Assert.That(screen.AllText, Does.Contain(MultiText.Get("member.away")).And.Contain(MultiText.Format("room.needMore", 1)));
            Assert.That(screen.Controls.Select(c => c.Key), Does.Contain("lastResult").And.Not.Contain("start"), "One player in the room is too few.");
            Assert.That(screen.Focused.Key, Is.EqualTo("stamps"), "Without the start plate the focus is not on Katsu's remove button.");
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.That(server.Got(m => m.Returned).Count(), Is.EqualTo(told), "Once the room knows, it is not said again.");
            // A third player comes in: two are in the room, so the host may start, and is told
            // that Katsu would be left out.
            server.Room.Members.Add(new Member { UserId = "00112233445566778899aabbccddeeff", Nickname = "Mekadon", Slot = 2, Connected = true });
            server.Snapshot();
            yield return null; yield return null;
            Assert.That(screen.Controls.Select(c => c.Key), Does.Contain("start"));
            Assert.That(screen.Focused.Key, Is.EqualTo("start"));
            Assert.That(screen.AllText, Does.Contain(MultiText.Get("member.away")).And.Contain(MultiText.Format("room.startLeaves", 1)));
            TestCapture.Capture("MultiLobbyWaiting.png");
            // Katsu comes back: everyone is in the room.
            server.Member(FakeRoomServer.Rival).Away = false;
            server.Snapshot();
            yield return null; yield return null;
            Assert.That(screen.AllText, Does.Not.Contain(MultiText.Get("member.away")).And.Not.Contain(MultiText.Format("room.startLeaves", 1)));
            Assert.That(screen.AllText, Does.Contain(MultiText.Format("room.players", 3)));
            Assert.That(screen.Controls.Select(c => c.Key), Does.Contain("lastResult").And.Contain("start"));
            screen.Press("lastResult");
            yield return null; yield return null;
            Assert.That(screen.Shown, Is.EqualTo(MultiRoomScene.View.Result), "The last ranking can be looked at again.");
            // The ranking is where a round is talked over: stamps are sent from it too.
            Assert.That(screen.Controls.Select(c => c.Key), Is.EqualTo(new[] { "ok", "stamps" }));
            int sentBefore = server.Got(m => m.Stamp).Count();
            screen.Press("stamps");
            yield return null; yield return null;
            Assert.That(screen.StampsOpen, Is.True);
            screen.Press("stamp:4");
            yield return null; yield return null;
            Assert.That(server.Got(m => m.Stamp).Count(), Is.EqualTo(sentBefore + 1));
            Assert.That(screen.Shown, Is.EqualTo(MultiRoomScene.View.Result));
            screen.Back();
            yield return null; yield return null;

            // Leaving, by the plate as by Back, is asked twice: back to the menu, and from there to Entry.
            screen.Press("leave");
            yield return Waits.Until(() => MultiDirector.Instance.ToastText == MultiText.Get("room.leaveConfirm"), seconds: 3);
            Assert.That(server.Got(m => m.Leave), Is.Empty);
            Assert.That(screen.Shown, Is.EqualTo(MultiRoomScene.View.Room));
            screen.Back();
            yield return Waits.Until(() => screen.Shown == MultiRoomScene.View.Menu, seconds: 5);
            Assert.That(server.Got(m => m.Leave).Count(), Is.EqualTo(1));
            Assert.That(MultiSession.InRoom, Is.False);
            Assert.That(screen.Message, Is.Empty, "Leaving is the player's own doing.");
            screen.Back();
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

        [UnityTest]
        public IEnumerator ARefusedJoinAndAClosedRoomSayWhy()
        {
            yield return Connect();
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MultiRoomScene);
            yield return Waits.Until(() => RoomScreen != null && !SceneSwitcher.Instance.IsInputBlocked, seconds: 10);
            var screen = RoomScreen;

            // The number entry: on-screen keys and the keyboard's digits; five digits make a number.
            screen.Press("join");
            yield return null; yield return null;
            Assert.That(screen.Shown, Is.EqualTo(MultiRoomScene.View.Code));
            // The keys are a grid: up and down stay in their column, and stop at its ends.
            screen.Press("key:5");
            yield return null; yield return null;
            Assert.That(screen.Code, Is.EqualTo("5"));
            screen.MoveRow(1);
            Assert.That(screen.Focused.Key, Is.EqualTo("key:8"));
            screen.MoveRow(-1); screen.MoveRow(-1); screen.MoveRow(-1);
            Assert.That(screen.Focused.Key, Is.EqualTo("key:2"));
            // A number a friend sent is pasted: the clipboard's digits, five of them.
            screen.ReadClipboard = () => "nothing here";
            screen.Press("paste");
            yield return null; yield return null;
            Assert.That(screen.Code, Is.EqualTo("5"));
            yield return Waits.Until(() => MultiDirector.Instance.ToastText == MultiText.Get("code.pasteNothing"), seconds: 3);
            screen.ReadClipboard = () => "Room 48213, come! 99";
            screen.Press("paste");
            yield return null; yield return null;
            Assert.That(screen.Code, Is.EqualTo("48213"));
            for (int i = 0; i < 5; i++) screen.DeleteDigit();
            yield return null; yield return null;
            foreach (int digit in new[] { 1, 2, 3 }) screen.Press("key:" + digit);
            yield return null; yield return null;
            Assert.That(screen.Code, Is.EqualTo("123"));
            screen.Press("key:delete");
            yield return null; yield return null;
            screen.TypeDigit(0); screen.TypeDigit(4); screen.TypeDigit(5); screen.TypeDigit(6);
            Assert.That(screen.Code, Is.EqualTo("12045"), "A sixth digit is not taken.");
            yield return null; yield return null;
            TestCapture.Capture("MultiCode.png");

            // No such room: the entry stays, with the reason.
            server.RefuseJoin = "ROOM_NOT_FOUND";
            screen.Press("key:ok");
            yield return Waits.Until(() => !screen.IsBusy && screen.Message.Length > 0, seconds: 10);
            Assert.That(server.Received[0].Join.RoomCode, Is.EqualTo("12045"));
            Assert.That(screen.Message, Is.EqualTo(MultiText.Describe("ROOM_NOT_FOUND")));
            Assert.That(screen.Shown, Is.EqualTo(MultiRoomScene.View.Code));
            Assert.That(MultiSession.IsConnected, Is.False);

            // The room is there now. Then the host removes the player: the menu says so.
            server = new FakeRoomServer();
            server.Room.HostId = FakeRoomServer.Rival;
            server.Room.Members.Add(new Member { UserId = FakeRoomServer.Rival, Nickname = "Katsu", Slot = 0, Connected = true });
            server.Room.Members.Add(new Member { UserId = FakeRoomServer.Me, Nickname = "Don", Slot = 1, Connected = true });
            server.Room.Public = true;
            screen.Press("key:ok");
            yield return Waits.Until(() => screen.Shown == MultiRoomScene.View.Room, () => screen.Message, 10);
            Assert.That(MultiSession.IsHost, Is.False);
            Assert.That(screen.Controls.Select(c => c.Key), Is.EqualTo(new[] { "stamps", "copy", "leave" }), "A guest waits for the host.");
            Assert.That(screen.AllText, Does.Contain(MultiText.Get("room.public")).And.Contain(MultiText.Get("room.waitingHost")), "A public room is started by its host too.");
            Assert.That(MultiText.Describe("LEFT_BEHIND"), Is.EqualTo(MultiText.Get("error.LEFT_BEHIND")), "Being left out of the room has words of its own.");
            // A refused action is a notice; the room goes on.
            server.Push(new ServerMessage { Notice = new Notice { Code = "NOT_HOST" } });
            yield return Waits.Until(() => MultiDirector.Instance.ToastText == MultiText.Describe("NOT_HOST"), seconds: 5);
            Assert.That(screen.Shown, Is.EqualTo(MultiRoomScene.View.Room));
            server.Push(new ServerMessage { Closed = new Closed { Code = "KICKED" } });
            server.Push(null);
            yield return Waits.Until(() => screen.Shown == MultiRoomScene.View.Menu, seconds: 5);
            Assert.That(screen.Message, Is.EqualTo(MultiText.Describe("KICKED")));
            Assert.That(server.Disposed, Is.True);
            yield return null;
            TestCapture.Capture("MultiMenuKicked.png");
        }

        /// <summary>
        /// A room needs an account, and players sign in where they join (LoginPanel): a guest who
        /// picks a room is asked there, and so is a player whose sign-in the room server refuses.
        /// </summary>
        [UnityTest]
        public IEnumerator AGuestIsAskedWhoTheyAreBeforeARoom()
        {
            yield return Connect(signedIn: false);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MultiRoomScene);
            yield return Waits.Until(() => RoomScreen != null && !SceneSwitcher.Instance.IsInputBlocked, seconds: 10);
            var screen = RoomScreen;
            Assert.That(MultiSession.IsSignedIn, Is.False);
            var asked = new List<int>();
            Action<bool> answer = null;
            try
            {
                // Turned away at the panel: no room, and the menu says what a room needs.
                LoginPanel.Ask = (seat, done) => { asked.Add(seat); done(false); };
                screen.Press("quick");
                yield return null; yield return null;
                Assert.That(asked, Is.EqualTo(new[] { 0 }));
                Assert.That(screen.Message, Is.EqualTo(MultiText.Describe("SIGN_IN_REQUIRED")));
                Assert.That(screen.Message, Does.Not.Contain("Settings"), "Nobody signs in on the settings.");
                Assert.That(screen.IsBusy, Is.False);
                Assert.That(server.Received, Is.Empty);

                // Signed in at the panel: the room the player picked is joined.
                LoginPanel.Ask = (seat, done) => { asked.Add(seat); answer = done; };
                screen.Press("quick");
                yield return null;
                Assert.That(asked, Is.EqualTo(new[] { 0, 0 }));
                Assert.That(server.Received, Is.Empty, "Nothing is joined before the player has signed in.");
                yield return TestData.Connect("don");
                answer(true);
                yield return Waits.Until(() => screen.Shown == MultiRoomScene.View.Room, () => "Not in the room: " + screen.Message, 10);
                Assert.That(server.Received[0].Join.TargetCase, Is.EqualTo(Join.TargetOneofCase.QuickMatch));
                Assert.That(fixture.SessionUser(server.Token), Is.EqualTo("don"));

                // A sign-in the room server no longer takes, even traded for anew: asked again, once.
                screen.LeaveRoom();
                yield return Waits.Until(() => screen.Shown == MultiRoomScene.View.Menu && !MultiSession.IsConnected, seconds: 5);
                server = new FakeRoomServer { RefuseSession = true };
                var refused = server;
                LoginPanel.Ask = (seat, done) => { asked.Add(seat); refused.RefuseSession = false; done(true); };
                screen.Press("create");
                yield return Waits.Until(() => screen.Shown == MultiRoomScene.View.Room, () => "Not in the room: " + screen.Message, 10);
                Assert.That(asked, Is.EqualTo(new[] { 0, 0, 0 }));

                // Still refused after that, it is said and not asked a third time.
                screen.LeaveRoom();
                yield return Waits.Until(() => screen.Shown == MultiRoomScene.View.Menu && !MultiSession.IsConnected, seconds: 5);
                server = new FakeRoomServer { RefuseSession = true };
                LoginPanel.Ask = (seat, done) => { asked.Add(seat); done(true); };
                screen.Press("create");
                yield return Waits.Until(() => !screen.IsBusy && screen.Message.Length > 0, seconds: 10);
                Assert.That(asked, Has.Count.EqualTo(4));
                Assert.That(screen.Message, Is.EqualTo(MultiText.Describe("AUTH_REQUIRED")));
            }
            finally { TestData.SkipLoginPanel(); }
        }

        /// <summary>
        /// A round on a touch screen, which has no Back key: the plate in the corner leaves the
        /// room, asked twice. Before that, the other player's gauge is the colour of a clear from
        /// their own course's line, not Oni's.
        /// </summary>
        [UnityTest]
        public IEnumerator ARoundIsLeftByItsPlateAndEachGaugeClearsAtItsOwnCoursesLine()
        {
            yield return Connect();
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MultiRoomScene);
            yield return Waits.Until(() => RoomScreen != null && !SceneSwitcher.Instance.IsInputBlocked, seconds: 10);
            RoomScreen.Press("create");
            yield return Waits.Until(() => RoomScreen.Shown == MultiRoomScene.View.Room, () => "Not in the room: " + RoomScreen.Message, 10);

            // The room loads a round: this player on Oni, the other on Normal.
            var song = new Song { Source = "fanmade", ChartId = chart.Id, Title = "Room Song", ChartJson = ByteString.CopyFromUtf8(chart.ToJson().ToString()) };
            song.Courses.Add(new Course { Course_ = "Normal", Level = 4 });
            song.Courses.Add(new Course { Course_ = "Oni", Level = 8 });
            server.Room.Members.Add(new Member { UserId = FakeRoomServer.Rival, Nickname = "Katsu", Slot = 1, Connected = true, Course = "Normal" });
            server.Member(FakeRoomServer.Me).Course = "Oni";
            foreach (var member in server.Room.Members) { member.Picked = member.Ready = member.Playing = true; }
            server.Room.Song = song; server.Room.Round = 1; server.Room.Phase = Phase.Loading;
            server.Snapshot(90);
            yield return WaitForScene(SceneSwitcher.GameScene, 40);
            var play = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => play.Multi != null && play.Multi.IsWaiting, seconds: 10);
            var hud = play.Multi.Hud;

            // Normal clears at 7000 of 10000 points, Oni at 8000.
            IEnumerator Gauge(int points)
            {
                var statuses = new PlayStatuses();
                statuses.Members.Add(new MemberStatus { UserId = FakeRoomServer.Rival, Connected = true, Status = new PlayerStatus { Score = points, Gauge = points } });
                server.Push(new ServerMessage { Statuses = statuses });
                yield return Waits.Until(() => hud.CardOf(FakeRoomServer.Rival).Score == points.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), seconds: 5);
                yield return null;
            }
            yield return Gauge(6900);
            Assert.That(hud.ClearedOf(FakeRoomServer.Rival), Is.False);
            yield return Gauge(7200);
            Assert.That(hud.ClearedOf(FakeRoomServer.Rival), Is.True, "Cleared on Normal, short of Oni's line.");

            // The plate: once asks, twice leaves, back at the menu.
            hud.Leave.onClick.Invoke();
            yield return Waits.Until(() => MultiDirector.Instance.ToastText == MultiText.Get("play.leaveConfirm"), seconds: 5);
            Assert.That(server.Got(m => m.Leave), Is.Empty);
            hud.Leave.onClick.Invoke();
            yield return Waits.Until(() => server.Got(m => m.Leave).Any(), seconds: 5);
            yield return WaitForScene(SceneSwitcher.MultiRoomScene);
            Assert.That(RoomScreen.Shown, Is.EqualTo(MultiRoomScene.View.Menu));
            Assert.That(MultiSession.InRoom, Is.False);
        }

        static IEnumerator Await(Task task, float seconds = 10)
        {
            yield return Waits.Until(() => task.IsCompleted, "The room session's task did not finish.", seconds);
        }

        /// <summary>
        /// The stream drops without a word (a tunnel, a sleeping phone): the session joins its room
        /// again by number, as the server keeps the player's place for a while.
        /// </summary>
        [UnityTest]
        public IEnumerator ADroppedStreamJoinsTheRoomAgain()
        {
            var links = new List<FakeRoomServer>();
            MultiSession.ResolveAddress = _ => Task.FromResult("http://room.test");
            MultiSession.GameSession = (renew, _) => Task.FromResult(new string('a', 64));
            MultiTransport.Open = (address, token, cancel) => { var link = new FakeRoomServer(); links.Add(link); return link; };
            var notices = new List<string>();
            var closed = new List<string>();
            Action<string> onNotice = notices.Add, onClosed = closed.Add;
            MultiSession.NoticeReceived += onNotice; MultiSession.Closed += onClosed;
            try
            {
                var join = MultiSession.QuickMatchAsync();
                yield return Await(join);
                Assert.That(join.IsCompletedSuccessfully, Is.True, join.Exception?.ToString());
                Assert.That(MultiSession.Room.Code, Is.EqualTo("48213"));
                Assert.That(links.Single().Received[0].Join.TargetCase, Is.EqualTo(Join.TargetOneofCase.QuickMatch));

                links[0].Push(null);
                yield return null; yield return null;
                Assert.That(MultiSession.IsReconnecting, Is.True, "The screens can say so meanwhile.");
                yield return Waits.Until(() => notices.Contains("RECONNECTED"), seconds: 10);
                Assert.That(MultiSession.IsReconnecting, Is.False);
                Assert.That(links, Has.Count.EqualTo(2));
                Assert.That(links[0].Disposed, Is.True);
                Assert.That(links[1].Received[0].Join.RoomCode, Is.EqualTo("48213"), "The same room, by its number.");
                Assert.That(MultiSession.IsConnected, Is.True);
                Assert.That(closed, Is.Empty);

                // A room that is gone by then ends the session, and says so once.
                MultiTransport.Open = (address, token, cancel) => { var link = new FakeRoomServer { RefuseJoin = "ROOM_NOT_FOUND" }; links.Add(link); return link; };
                links[1].Push(null);
                yield return Waits.Until(() => closed.Count > 0, seconds: 10);
                Assert.That(closed, Is.EqualTo(new[] { "CONNECTION_LOST" }));
                Assert.That(MultiSession.InRoom, Is.False);
                Assert.That(MultiSession.ClosedCode, Is.EqualTo("CONNECTION_LOST"));
            }
            finally { MultiSession.NoticeReceived -= onNotice; MultiSession.Closed -= onClosed; }
        }

        /// <summary>A game session the server no longer accepts is traded for once more, then the join goes on.</summary>
        [UnityTest]
        public IEnumerator ARefusedSessionIsTradedForOnce()
        {
            var links = new List<FakeRoomServer>();
            var asked = new List<bool>();
            MultiSession.ResolveAddress = _ => Task.FromResult("http://room.test");
            MultiSession.GameSession = (renew, _) => { asked.Add(renew); return Task.FromResult(new string(renew ? 'b' : 'a', 64)); };
            MultiTransport.Open = (address, token, cancel) =>
            {
                var link = new FakeRoomServer { Token = token, RefuseSession = token[0] == 'a' };
                links.Add(link);
                return link;
            };
            var join = MultiSession.CreatePrivateAsync();
            yield return Await(join);
            Assert.That(join.IsCompletedSuccessfully, Is.True, join.Exception?.ToString());
            Assert.That(asked, Is.EqualTo(new[] { false, true }));
            Assert.That(links.Select(l => l.Token[0]), Is.EqualTo(new[] { 'a', 'b' }));
            Assert.That(MultiSession.InRoom, Is.True);

            // Refused again, it is the player's to sign in: no third try.
            var leave = MultiSession.LeaveAsync();
            yield return Await(leave);
            MultiSession.GameSession = (renew, _) => { asked.Add(renew); return Task.FromResult(new string('a', 64)); };
            var again = MultiSession.CreatePrivateAsync();
            yield return Await(again);
            Assert.That(again.IsFaulted, Is.True);
            Assert.That((again.Exception.GetBaseException() as MultiException)?.Code, Is.EqualTo("AUTH_REQUIRED"));
            Assert.That(asked, Is.EqualTo(new[] { false, true, false, true }));
            Assert.That(MultiSession.IsConnected, Is.False);
        }
    }
}

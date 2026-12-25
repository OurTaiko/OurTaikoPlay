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
using OurTaiko.Remote.Proto;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// 远程双人 from Entry's board through the room, the song's picking, the setup, the loading, the play and the
    /// result to the next song, against a server that lives in the test and plays the partner; and
    /// the ways it can go wrong; and the same screens as a cabinet of the hall has them, alone and with a partner who
    /// goes. The songs and scores are OnlineFixture's.
    /// </summary>
    public sealed class RemoteRoomFlowTests
    {
        /// <summary>
        /// The room of OurTaikoNet's cmd/duo, as far as the game sees it: it answers by itself, on the stream's threads,
        /// what a server answers, and the partner does what the test has them do.
        /// </summary>
        sealed class FakeDuo
        {
            sealed class Line : IRemoteStream
            {
                readonly FakeDuo duo;
                readonly SemaphoreSlim any = new SemaphoreSlim(0);
                readonly ConcurrentQueue<object> inbox = new ConcurrentQueue<object>();
                public Line(FakeDuo duo) => this.duo = duo;
                public Task SendAsync(ClientMessage message) { lock (duo) duo.Take(this, message.Clone()); return Task.CompletedTask; }
                public async Task<ServerMessage> ReceiveAsync(CancellationToken cancel)
                {
                    await any.WaitAsync(cancel);
                    inbox.TryDequeue(out var next);
                    if (next is Exception error) throw error;
                    return (ServerMessage)next;
                }
                public void Put(object item) { inbox.Enqueue(item); any.Release(); }
                public void Dispose() { }
            }

            public const string Code = "48213";
            public static readonly string Partner = OnlineFixture.UserId("ka");
            readonly Stopwatch watch = Stopwatch.StartNew();
            readonly List<ClientMessage> received = new List<ClientMessage>();
            readonly int seat;
            Line line;

            public readonly Room Room = new Room { Phase = Phase.Waiting, Round = 1, Chooser = Seat._1P };
            /// <summary>The line is down.</summary>
            public bool Mute;
            /// <summary>At a cabinet the other seat is offered to whoever comes, and waited for.</summary>
            public bool SeatIsOpen;
            /// <summary>The partner gets the song as soon as this player has; else not at all.</summary>
            public bool PartnerKeepsUp = true;
            public Func<string, string, Song> SongOf;

            public FakeDuo(int seat) => this.seat = seat;

            public IRemoteStream Open() { lock (this) return line = new Line(this); }
            public List<T> Got<T>(Func<ClientMessage, T> part) where T : class { lock (this) return received.Select(part).Where(p => p != null).ToList(); }

            Member Of(int place) => Room.Members.FirstOrDefault(m => m.Seat == (place == 0 ? Seat._1P : Seat._2P));
            Member Me => Of(seat);
            Member Other => Of(1 - seat);
            double NowMs => watch.Elapsed.TotalMilliseconds;

            /// <summary>What is said while the line is down, nobody hears.</summary>
            void Say(ServerMessage message) { if (!Mute) line.Put(message); }
            void Show() { Room.ServerTimeMs = (long)NowMs; Say(new ServerMessage { Room = Room.Clone() }); }
            void Tell(string code, Seat whose) => Say(new ServerMessage { Notice = new Notice { Code = code, Seat = whose } });

            /// <summary>The room as it was before this player came.</summary>
            public void Before(Action<Room> change) { lock (this) change(Room); }
            /// <summary>The test changes the room, and the player is shown it.</summary>
            public void Change(Action<Room> change) { lock (this) { change(Room); Show(); } }
            public void Close(string code) { lock (this) { Say(new ServerMessage { Closed = new Closed { Code = code } }); line.Put(null); } }
            public void Break() { lock (this) { Mute = true; line.Put(new RemoteException("CONNECTION_LOST")); } }

            void Sit(int place, string id, string name) => Room.Members.Add(new Member { Seat = place == 0 ? Seat._1P : Seat._2P, UserId = id, Nickname = name, Connected = true });
            public void PartnerEnters() => Change(room => { Sit(1 - seat, Partner, "Katsu"); room.Phase = Phase.Select; });
            public void PartnerPicks(string chartId) => Change(_ => Choose("fanmade", chartId));
            public void PartnerSets(Setup setup, bool ready) { lock (this) { Other.Setup = setup; Other.Ready = ready; Begin(); Show(); } }
            public void PartnerFinishes(PlayStats stats)
            {
                lock (this)
                {
                    Other.Finished = true;
                    Say(new ServerMessage { PartnerFinish = new PartnerFinish { MatchId = Room.MatchId, Stats = stats } });
                    End();
                    Show();
                }
            }
            public void PartnerAgain() { lock (this) { Other.Again = true; Next(); Show(); } }
            /// <summary>The round comes to nothing: back to the setup, nobody ready, what they had chosen kept.</summary>
            public void Fall(string code, int whose) { lock (this) FallBack(code, whose); }

            void FallBack(string code, int whose)
            {
                Tell(code, whose == 0 ? Seat._1P : Seat._2P);
                Room.Phase = Phase.Setup; Room.Round++; Room.MatchId = "";
                Clear();
                Show();
            }

            void Clear() { foreach (var member in Room.Members) { member.Ready = member.Prepared = member.Loaded = member.Finished = member.LeftPlay = member.Again = false; member.Flipped.Clear(); } }

            void Choose(string source, string chartId)
            {
                Room.Song = SongOf(source, chartId);
                Room.Phase = Phase.Setup;
                Room.Round++;
                foreach (var member in Room.Members) member.Setup = null;
                Clear();
            }

            void Begin()
            {
                if (Room.Phase != Phase.Setup || Room.Members.Any(m => !m.Ready)) return;
                Room.Phase = Phase.Loading;
            }

            void End()
            {
                if (Room.Phase != Phase.Playing || Room.Members.Any(m => !m.Finished && !m.LeftPlay)) return;
                Room.Phase = Phase.Result;
                if (Room.Members.All(m => m.Finished)) { Room.Completed++; if (Other != null) Room.Chooser = Room.Chooser == Seat._1P ? Seat._2P : Seat._1P; }
            }

            void Next()
            {
                if (Room.Members.Any(m => !m.Again && !Gone(m))) return;
                Select();
            }

            /// <summary>To the next song, without whoever has left the cabinet.</summary>
            void Select()
            {
                foreach (var member in Room.Members.Where(Gone).ToList()) Room.Members.Remove(member);
                if (Other == null) Room.Chooser = Me.Seat;
                Room.Phase = Phase.Select; Room.Song = null; Room.MatchId = "";
                foreach (var member in Room.Members) member.Setup = null;
                Clear();
            }

            static bool Gone(Member member) => member.LeftPlay && !member.Connected;
            /// <summary>At a cabinet the partner may go and the room stays: after a song their place is kept until the next one.</summary>
            public void PartnerGoes() => Change(room =>
            {
                Other.Connected = false; Other.LeftPlay = true;
                if (room.Phase != Phase.Playing && room.Phase != Phase.Result) Select();
            });

            void Take(Line from, ClientMessage message)
            {
                if (from != line) return;
                if (message.KindCase == ClientMessage.KindOneofCase.Clock)
                {
                    if (!Mute) Say(new ServerMessage { Clock = new ClockPong { Id = message.Clock.Id, ServerMs = NowMs } });
                    return;
                }
                received.Add(message);
                if (Mute) return;
                switch (message.KindCase)
                {
                    case ClientMessage.KindOneofCase.Join:
                        bool cabinet = message.Join.TargetCase == Join.TargetOneofCase.SeatTicket;
                        if (!cabinet && message.Join.TargetCase != Join.TargetOneofCase.QuickMatch) Room.Code = Code;
                        if (Me == null) Sit(seat, "don", "don");
                        // Nobody else sits there: the song is this player's to choose at once.
                        if (cabinet && Other == null && !SeatIsOpen) { Room.Phase = Phase.Select; Room.Chooser = Me.Seat; }
                        Say(new ServerMessage { Welcome = new Welcome { UserId = "don", Seat = Me.Seat, ResumeToken = "token", Protocol = 1, ReconnectMs = 15000 } });
                        Show();
                        return;
                    case ClientMessage.KindOneofCase.Leave: Say(new ServerMessage { Closed = new Closed { Code = "LEFT" } }); from.Put(null); return;
                    case ClientMessage.KindOneofCase.PickSong:
                        Choose(message.PickSong.Source, message.PickSong.ChartId);
                        break;
                    case ClientMessage.KindOneofCase.UnpickSong: Room.Phase = Phase.Select; Room.Song = null; foreach (var member in Room.Members) member.Setup = null; Clear(); break;
                    case ClientMessage.KindOneofCase.SetSetup: Me.Setup = message.SetSetup.Setup; Me.Ready = message.SetSetup.Ready; Begin(); break;
                    case ClientMessage.KindOneofCase.Prepared:
                        if (!message.Prepared.Ok) { FallBack("LOAD_FAILED", seat); return; }
                        Me.Prepared = true; Me.Flipped.Add(message.Prepared.Flipped);
                        if (PartnerKeepsUp && Other != null) Other.Prepared = true;
                        break;
                    case ClientMessage.KindOneofCase.Loaded:
                        foreach (var member in Room.Members) member.Loaded = true;
                        Room.MatchId = Guid.NewGuid().ToString("N");
                        Room.Phase = Phase.Starting;
                        Say(new ServerMessage { StartPlay = new StartPlay { Round = Room.Round, MatchId = Room.MatchId, StartServerMs = NowMs + message.Loaded.LeadMs + 400 } });
                        break;
                    case ClientMessage.KindOneofCase.StartAnswer: Room.Phase = Phase.Playing; break;
                    case ClientMessage.KindOneofCase.Inputs: Say(new ServerMessage { InputAck = new InputAck { MatchId = message.Inputs.MatchId, Batch = message.Inputs.Batch } }); return;
                    case ClientMessage.KindOneofCase.Finish: Me.Finished = true; Say(new ServerMessage { FinishAck = new FinishAck { MatchId = message.Finish.MatchId } }); End(); break;
                    case ClientMessage.KindOneofCase.Abandon: Me.LeftPlay = true; End(); break;
                    case ClientMessage.KindOneofCase.Again: Me.Again = message.Again.Ready; Next(); break;
                    default: return;
                }
                Show();
            }
        }

        /// <summary>BPM 240: a measure is a second.</summary>
        const string Tja = "TITLE:Remote Song\nBPM:240\nOFFSET:0\nCOURSE:Normal\nLEVEL:4\n#START\n1010,\n1010,\n#END\nCOURSE:Oni\nLEVEL:8\n#START\n1111,\n1111,\n#END\n";

        OnlineFixture fixture;
        OnlineFixture.Chart chart, other;
        FakeDuo duo;
        string token;
        GameSettings saved;
        PlayOptions originalFirst;
        Keyboard keyboard;
        double clock;
        InputSettings.BackgroundBehavior originalBackground;
        InputSettings.EditorInputBehaviorInPlayMode originalEditorBehavior;

        [SetUp]
        public void SetUp()
        {
            OnlineFixture.Chart Make(string title) => new OnlineFixture.Chart
            {
                Title = title, Subtitle = "Together", AudioName = "song.ogg",
                Tja = Encoding.UTF8.GetBytes(Tja.Replace("Remote Song", title)), Audio = File.ReadAllBytes("Assets/OurTaiko/DefaultSkin/Sounds/don.ogg"),
                Difficulties = new List<(string, int, string)> { ("Normal", 4, ""), ("Oni", 8, "") },
            };
            fixture = new OnlineFixture { SiteSources = new[] { "fanmade", "official" }, Votes = true };
            fixture.Charts.Add(chart = Make("Remote Song"));
            fixture.Charts.Add(other = Make("Second Song"));
            Forget();
            saved = SettingManager.EnsureInstance().Settings.Clone();
            var settings = new GameSettings();
            settings.general.remoteTwoPlayer = true;
            SettingManager.EnsureInstance().UseUnsaved(settings);
            originalFirst = PlayOptions.Shared;
            PlayOptions.Shared = new PlayOptions();
            var input = InputSystem.settings;
            originalBackground = input.backgroundBehavior;
            originalEditorBehavior = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("RemoteRoomKeyboard");
            keyboard.MakeCurrent();
            clock = InputState.currentTime;
        }

        static void Forget() { RemoteSession.Current?.Dispose(); RemoteSession.Forget(); }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Forget();
            RemoteSession.Services = new RemoteServices();
            if (RemoteDirector.Instance != null) Object.Destroy(RemoteDirector.Instance.gameObject);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            if (!previous.name.StartsWith("InitTestScene") && previous.name != "RemoteRoomTearDown")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("RemoteRoomTearDown"));
                yield return SceneManager.UnloadSceneAsync(previous);
            }
            fixture.Dispose();
            TestData.UseServers();
            SceneSwitcher.EnsureInstance().SetSeats(Side.P1);
            SettingManager.EnsureInstance().UseUnsaved(saved);
            PlayOptions.Shared = originalFirst;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = originalBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorBehavior;
        }

        // ---------------------------------------------------------------- steps

        IEnumerator Connect(int seat)
        {
            duo = new FakeDuo(seat) { SongOf = (source, id) =>
            {
                var picked = id == chart.Id ? chart : other;
                return new Song { Source = source, ChartId = id, Title = picked.Title, Subtitle = picked.Subtitle, ChartJson = ByteString.CopyFromUtf8(picked.ToJson().ToString()) };
            } };
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers();
            var online = OnlineManager.Instance;
            online.UseUnsavedSite(TestData.OnlineCache, fixture.BaseUrl,
                ("Fanmade", "https://fanmade.example", "fanmade"), ("Database", "https://database.example", "official"));
            online.UseAccounts(new AccountStore(null, "test"), new AccountCenter(fixture.BaseUrl));
            online.UseProfiles(new ProfileCenter(fixture.BaseUrl));
            yield return TestData.Connect("don");
            RemoteSession.Services = new RemoteServices
            {
                FindServer = _ => Task.FromResult(("http://duo.test", RemoteSession.Protocol)),
                OpenStream = (_, session, _) => { token = session; return duo.Open(); },
            };
        }

        static string Scene => SceneManager.GetActiveScene().name;
        static IEnumerator WaitForScene(string scene, float seconds = 30)
        {
            yield return Waits.Until(() => Scene == scene && !SceneSwitcher.Instance.IsInputBlocked, () => "Still in " + Scene + ", not " + scene, seconds);
        }

        static RemoteRoomScene Room => Object.FindAnyObjectByType<RemoteRoomScene>();
        static RemoteDirector Director => RemoteDirector.Instance;
        static string Text(string key, params object[] args) => args.Length == 0 ? RemoteText.Get(key) : RemoteText.Format(key, args);
        static IEnumerator Shows(RemoteView view, float seconds = 10)
        {
            yield return Waits.Until(() => Room != null && Room.Shown == view && !SceneSwitcher.Instance.IsInputBlocked, () => "The room shows " + Room?.Shown + ", not " + view + "; " + Room?.Message, seconds);
            yield return null;
        }

        IEnumerator Press(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys), clock = Math.Max(clock + 0.001, GameTimeline.InputNow));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(), clock += 0.001);
            yield return null;
        }

        static void Shoot(string name) => TestCapture.Capture("RemoteUi" + name + ".png", 1920, 1080, null, null, Director.GetComponent<Canvas>());

        IEnumerator OpenFromEntry()
        {
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            yield return new WaitForSecondsRealtime(.3f);
            entry.Don();
            yield return Waits.Until(() => entry.Flow.IsModeReady(entry.Now), seconds: 3);
            yield return new WaitForSecondsRealtime(1);
            int board = Array.FindIndex(entry.Modes, mode => mode.Scene == SceneSwitcher.RemoteRoomScene);
            entry.Ka(board);
            yield return new WaitForSecondsRealtime(.8f);
            entry.Don();
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Menu);
        }

        /// <summary>Into a room: 1P's own, or 2P into the friend's by its number.</summary>
        IEnumerator Enter(int seat)
        {
            if (seat == 0) { Room.Press("create"); yield return Shows(RemoteView.Waiting); }
            else
            {
                duo.Before(room =>
                {
                    room.Members.Add(new Member { Seat = Seat._1P, UserId = FakeDuo.Partner, Nickname = "Katsu", Connected = true });
                    room.Phase = Phase.Select;
                });
                Room.Press("join");
                yield return Shows(RemoteView.Code);
                foreach (var key in new[] { Key.Digit4, Key.Digit8, Key.Numpad2, Key.Digit1, Key.Digit3 }) yield return Press(key);
                Assert.That(Room.Code, Is.EqualTo(FakeDuo.Code));
                yield return null;
                Room.Press("key:ok");
            }
        }

        /// <summary>The wheel of song select on an online song: folders are opened until one shows, which is focused.</summary>
        static IEnumerator FocusOnlineSong()
        {
            var manager = SongSelectManager.Instance;
            int opened = 0;
            for (int guard = 0; guard < 6; guard++)
            {
                int song = Enumerable.Range(0, manager.Items.Count).FirstOrDefault(i => manager.Items[i].Kind == SongSelectManager.ItemKind.Song);
                if (manager.Items[song].Kind == SongSelectManager.ItemKind.Song)
                {
                    for (int steps = 0; manager.Focused != song && steps < 30; steps++)
                    {
                        if (song > manager.Focused) manager.Right(); else manager.Left();
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                    yield break;
                }
                int folder = Enumerable.Range(opened + 1, manager.Items.Count - opened - 1).First(i => manager.Items[i].Kind == SongSelectManager.ItemKind.Folder);
                manager.OpenFolderAt(folder);
                opened = folder;
                yield return new WaitForSecondsRealtime(0.4f);
            }
            Assert.Fail("No online song in song select.");
        }

        Setup SetupOf(OnlineFixture.Chart of, string course, int level) => new Setup
        {
            Course = course, Side = "single", DifficultyId = of.BlockId(course), ChartHash = of.ChartHash(course, ""), Level = level, Speed = 20, Inverse = true, Random = 1,
        };

        static PlayStats Stats => new PlayStats { Score = 987650, Good = 7, Ok = 1, Bad = 0, MaxCombo = 8, Rolls = 12, Gauge = 9000, Cleared = true, Crown = 2 };

        /// <summary>Both ready with the song in the setup: the loading, up to the lanes.</summary>
        IEnumerator BothReady(OnlineFixture.Chart of)
        {
            duo.PartnerSets(SetupOf(of, "Normal", 4), true);
            Room.Press("ready");
            yield return WaitForScene(SceneSwitcher.DoublePlayScene, 40);
        }

        IEnumerator PlayToTheEnd()
        {
            var play = Object.FindAnyObjectByType<PlayScene>();
            var own = play.Remote.Own;
            foreach (var note in own.Session.Chart.Notes)
            {
                yield return Waits.Until(() => play.IsFinished || own.RenderedTime >= note.Time);
                yield return Press(Key.F);
            }
            yield return WaitForScene(SceneSwitcher.ResultScene, 40);
        }

        static ResultScene Result => Object.FindAnyObjectByType<ResultScene>();

        // ---------------------------------------------------------------- the whole of it

        [UnityTest]
        public IEnumerator TwoPlayersPlayAndTakeTurnsToPick()
        {
            yield return Connect(1);
            yield return OpenFromEntry();
            Assert.That(SceneSwitcher.Instance.Seated, Is.EquivalentTo(new[] { Side.P1 }));
            yield return Enter(1);

            // The two meet, and the partner picks.
            yield return Shows(RemoteView.Choosing);
            Assert.That(fixture.SessionUser(token), Is.EqualTo("don"), "Signed in with the site's own session.");
            Assert.That(Room.NameAt(0), Is.EqualTo("Katsu"));
            Assert.That(Room.NameAt(1), Is.EqualTo(RemoteDirector.OwnPlayer().name));
            yield return Press(Key.F);
            duo.PartnerPicks(chart.Id);

            // Each chooses for themselves.
            yield return Shows(RemoteView.Setup);
            Assert.That(Room.Course, Is.EqualTo((int)Difficulty.Oni));
            Assert.That(Room.Controls.Any(c => c.Key == "change"), Is.False, "Only who picked it can put it back.");
            Room.Press("course:Normal"); Room.Press("course:Oni");
            Room.Press("speed+"); Room.Press("display");
            yield return null; yield return null;
            var sent = duo.Got(m => m.SetSetup).Last();
            Assert.That((sent.Ready, sent.Setup.Course, sent.Setup.DifficultyId, sent.Setup.Speed, sent.Setup.Display), Is.EqualTo((false, "Oni", chart.BlockId("Oni"), 11, true)));
            Shoot("Setup");

            // Ready can be taken back, and what is chosen changed again.
            Room.Press("ready");
            yield return Waits.Until(() => Room.AllText.Contains(Text("setup.waiting")));
            Assert.That(Room.Controls.Select(c => c.Key), Does.Not.Contain("course:Normal"));
            Room.Press("ready");
            yield return Waits.Until(() => Room.Controls.Any(c => c.Key == "course:Normal"));
            Assert.That(duo.Got(m => m.SetSetup).Last().Ready, Is.False);

            yield return BothReady(chart);
            var match = RemoteSession.Current.Match;
            Assert.That((match.LocalSeat, match.Seats[1].Course, match.Seats[0].Course), Is.EqualTo((1, "Oni", "Normal")));
            yield return PlayToTheEnd();

            // The own numbers in the own row; the partner's not before they have come.
            var result = Result;
            Assert.That(result.RemoteShown, Is.True);
            Assert.That(result.RemoteAllText, Does.Contain(Text("result.waiting")).And.Contain(PlateUi.Number(result.Result.Score)));
            Assert.That(result.RemoteControls.Select(c => c.Key), Is.EqualTo(new[] { "details", "leave" }), "Another song is asked for once both have finished.");
            duo.PartnerFinishes(Stats);
            yield return Waits.Until(() => result.RemoteAllText.Contains(PlateUi.Number(987650)), "The partner's result was not shown.");
            Shoot("Result");

            // Kept once, as this player's half of the match: never as a play alone, and never the partner's.
            yield return Waits.Until(() => fixture.AcceptedScores.Count > 0, "The score did not go up.");
            var score = fixture.AcceptedScores.Single();
            Assert.That(((int)score["good"], (int)score["ok"], (int)score["bad"]), Is.EqualTo((result.Result.Good, result.Result.Ok, result.Result.Bad)));
            Assert.That(result.Result.Good + result.Result.Ok, Is.Positive, "The drum was not heard.");
            Assert.That(score["match"], Is.Not.Null, "Uploaded as a play alone.");
            Assert.That(((string)score["match"]["id"], (int)score["match"]["seat"], (bool)score["match"]["remote"]), Is.EqualTo((duo.Room.MatchId, 2, true)));
            Assert.That(fixture.AcceptedUsers.Single(), Is.EqualTo("don"));

            // Another song, which is this player's to pick; first what they thought of the chart.
            result.PressRemote("again");
            yield return Waits.Until(() => result.Rating != null && result.Rating.IsOpen, seconds: 5);
            Assert.That(duo.Got(m => m.Again), Is.Empty);
            result.Rating.Choose(ChartRatingPrompt.Good);
            yield return Waits.Until(() => result.RemoteAllText.Contains(Text("again.waiting")));
            duo.PartnerAgain();
            yield return PickInSongSelect();
            yield return Shows(RemoteView.Setup);
            Assert.That(Room.Options.speed, Is.EqualTo(PlayOptions.DefaultSpeed), "Every song starts with the player's own options.");

            // The partner goes: why, and what next.
            duo.Close("PARTNER_LEFT");
            yield return Shows(RemoteView.Ended);
            Assert.That(Room.AllText, Does.Contain(Text("error.PARTNER_LEFT")));
            Room.Press("exit");
            yield return WaitForScene(SceneSwitcher.EntryScene);
            Assert.That(RemoteSession.Current, Is.Null);
        }

        /// <summary>This player's turn: song select has only songs both can have, and the one decided on goes to the room.</summary>
        IEnumerator PickInSongSelect()
        {
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            Assert.That(SceneSwitcher.Instance.RemotePick, Is.True);
            Assert.That(SongSelectManager.Instance.CanJoinSecond, Is.False);
            yield return FocusOnlineSong();
            SongSelectManager.Instance.Confirm();
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            var picked = duo.Got(m => m.PickSong).Last();
            Assert.That((picked.Source, picked.ChartId), Is.EqualTo((SiteRooms.SourceOf(Director.Song().onlineChart.Server), Director.Song().onlineChart.Id)));
        }

        // ---------------------------------------------------------------- what can go wrong

        [UnityTest]
        public IEnumerator AFailedLoadAndALostLineLeaveTheRoomStanding()
        {
            yield return Connect(1);
            yield return OpenFromEntry();
            yield return Enter(1);
            yield return Shows(RemoteView.Choosing);
            Room.Confirm();
            duo.PartnerPicks(chart.Id);
            yield return Shows(RemoteView.Setup);
            Room.Press("course:Normal"); Room.Press("inverse");

            duo.PartnerKeepsUp = false;
            // The partner's game cannot load it: back in the setup, which says whose it was and keeps what was chosen.
            duo.PartnerSets(SetupOf(chart, "Oni", 8), true);
            Room.Press("ready");
            yield return Waits.Until(() => Director.Loading.StateOf(1) == Text("load.waiting"), "Never loading.", 20);
            duo.Fall("LOAD_FAILED", 0);
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Setup);
            Assert.That(Room.AllText, Does.Contain(Text("failed.LOAD_FAILED", Text("who.partner"))));
            Assert.That((Room.Course, Room.Options.inverse), Is.EqualTo(((int)Difficulty.Normal, true)));

            // The partner's line, then the own.
            duo.Change(room => room.Members[0].Connected = false);
            yield return Waits.Until(() => Director.NoticeText == Text("notice.partnerAway"));
            Assert.That(Room.AllText, Does.Contain(Text("state.reconnecting")));
            duo.Change(room => room.Members[0].Connected = true);
            yield return Waits.Until(() => Director.NoticeText == "");
            duo.Break();
            yield return Waits.Until(() => Director.NoticeText == Text("notice.reconnecting"));
            duo.Mute = false;
            yield return Waits.Until(() => RemoteSession.Current.Status == RemoteStatus.Connected, "Never back.", 20);
            yield return Waits.Until(() => Director.ToastText == Text("notice.back"));
        }

        [UnityTest]
        public IEnumerator APartnerWhoLeavesTheSongLeavesTheOwnResult()
        {
            yield return Connect(0);
            yield return OpenFromEntry();
            yield return Enter(0);
            duo.PartnerEnters();
            yield return Shows(RemoteView.Choosing);
            Room.Confirm();
            yield return PickInSongSelect();
            yield return Shows(RemoteView.Setup);
            var picked = Director.Song().onlineChart.Id == chart.Id ? chart : other;
            yield return BothReady(picked);
            yield return Waits.Until(() => duo.Room.Phase == Phase.Playing, "The play did not start.");
            duo.Close("PARTNER_LEFT");
            yield return PlayToTheEnd();
            var result = Result;
            Assert.That(result.RemoteAllText, Does.Contain(Text("result.left")).And.Contain(Text("result.saved")).And.Contain(PlateUi.Number(result.Result.Score)));
            yield return Waits.Until(() => fixture.AcceptedScores.Count > 0, "The score did not go up.");
            Assert.That((bool)fixture.AcceptedScores.Single()["match"]["remote"], Is.True, "Half a match still, not a play alone.");
        }

        // ---------------------------------------------------------------- at a cabinet of the hall

        /// <summary>The turn as the hall's connection tells it; the test sets it.</summary>
        sealed class Turn : ICabinetTurn
        {
            public double RemainingMs { get; set; } = 90000;
            public int SongsThisTurn { get; set; }
            public int SongsPerTurn { get; set; } = 2;
            public bool MayPlayAgain { get; set; } = true;
        }

        Turn turn;

        /// <summary>In the hall (an empty scene of its name, which is all this asks of it) at a cabinet by its ticket. 远程双人 itself is off.</summary>
        IEnumerator SitAtCabinet()
        {
            SettingManager.Instance.Settings.general.remoteTwoPlayer = false;
            // Not from the test runner's own scene, which it does not outlive.
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            var before = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene(SceneSwitcher.WorldScene));
            yield return SceneManager.UnloadSceneAsync(before);
            turn = new Turn();
            SceneSwitcher.EnsureInstance().PlayAtCabinet(RemoteSession.SeatAt(RemoteSession.Services, "ticket"), turn);
        }

        /// <summary>Song select at a cabinet, on the first online song.</summary>
        IEnumerator PickAtCabinet()
        {
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            yield return FocusOnlineSong();
        }

        static IEnumerator BackInTheHall()
        {
            yield return WaitForScene(SceneSwitcher.WorldScene);
            yield return Waits.Until(() => RemoteSession.Current == null, "The session was not let go of.", 5);
            Assert.That(SceneSwitcher.Instance.CabinetTurn, Is.Null);
        }

        /// <summary>Alone at a cabinet, at its second drum: single play, its ordinary result and score, and out again.</summary>
        [UnityTest]
        public IEnumerator ACabinetIsPlayedAloneFromTheHallAndBack()
        {
            yield return Connect(1);
            yield return SitAtCabinet();
            yield return PickAtCabinet();
            Assert.That(duo.Got(m => m.Join).Single().SeatTicket, Is.EqualTo("ticket"));
            SongSelectManager.Instance.Confirm();
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Setup);

            Room.Press("ready");
            yield return WaitForScene(SceneSwitcher.GameScene, 40);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That((play.Remote != null, play.RemotePair, play.Lanes.Count, play.Remote.Own.Side), Is.EqualTo((true, (RemotePairMode)null, 1, 1)));
            yield return Waits.Until(() => duo.Room.Phase == Phase.Playing, "The play did not start.");
            yield return PlayToTheEnd();
            var result = Result;
            Assert.That((result.RemoteShown, SceneSwitcher.Instance.RemoteOutcome), Is.EqualTo((false, (RemoteOutcome)null)));
            yield return Waits.Until(() => fixture.AcceptedScores.Count > 0, "The score did not go up.");
            Assert.That(fixture.AcceptedScores.Single()["match"], Is.Null, "A play alone.");
            Assert.That((int)fixture.AcceptedScores.Single()["good"] + (int)fixture.AcceptedScores.Single()["ok"], Is.Positive, "The drum was not heard.");
            yield return LeaveOwnResult(result);

            // Another song, or the way out.
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Over);
            Assert.That(Room.Controls.Select(c => c.Key), Is.EqualTo(new[] { "again", "leave" }));
            Room.Press("leave");
            yield return BackInTheHall();
            Assert.That(duo.Got(m => m.Leave), Has.Count.EqualTo(1), "There is nothing to be sure of.");
        }

        /// <summary>Out of the usual result, past what they thought of the chart.</summary>
        static IEnumerator LeaveOwnResult(ResultScene result)
        {
            yield return Waits.Until(() =>
            {
                if (result.Rating != null && result.Rating.IsOpen) result.Rating.Choose(ChartRatingPrompt.Skip);
                else result.Don();
                return result.IsLeaving;
            }, "The result was not left.", 15);
        }

        /// <summary>
        /// The other seat is waited for, then two at a cabinet: as 远程双人 until one goes, when the other goes on
        /// alone; then time is up in song select.
        /// </summary>
        [UnityTest]
        public IEnumerator ACabinetsPartnerGoesAndThePlayerGoesOnAlone()
        {
            yield return Connect(1);
            duo.SeatIsOpen = true;
            yield return SitAtCabinet();
            yield return WaitsForASecondPlayer();
            duo.PartnerEnters();
            yield return Shows(RemoteView.Choosing);
            Room.Confirm();
            duo.PartnerPicks(chart.Id);
            yield return Shows(RemoteView.Setup);
            yield return BothReady(chart);
            Assert.That(Object.FindAnyObjectByType<PlayScene>().RemotePair, Is.Not.Null);
            yield return PlayToTheEnd();
            duo.PartnerFinishes(Stats);
            var result = Result;
            yield return Waits.Until(() => result.RemoteControls.Select(c => c.Key).SequenceEqual(new[] { "again", "details", "leave" }), () => string.Join(" ", result.RemoteControls.Select(c => c.Key)));
            yield return Waits.Until(() => fixture.AcceptedScores.Count > 0, "The score did not go up.");
            Assert.That((bool)fixture.AcceptedScores.Single()["match"]["remote"], Is.True);
            turn.MayPlayAgain = false;
            yield return Waits.Until(() => result.RemoteControls.Select(c => c.Key).SequenceEqual(new[] { "details", "leave" }), "Another song is offered in the next player's time.");
            turn.MayPlayAgain = true;

            duo.PartnerGoes();
            yield return Waits.Until(() => Director.NoticeText == Text("cabinet.partnerLeft") + "　" + Director.TimeText, "They are waited for.", 5);
            yield return Waits.Until(() => result.RemoteControls.Any(c => c.Key == "again"));
            result.PressRemote("again");
            yield return Waits.Until(() => result.Rating != null && result.Rating.IsOpen, seconds: 5);
            result.Rating.Choose(ChartRatingPrompt.Skip);
            yield return PickAtCabinet();
            Assert.That(RemoteSession.Current.Partner, Is.Null);
            string over = Text("cabinet.error.IDLE");
            duo.Close("IDLE");
            yield return BackInTheHall();
            Assert.That(Director.ToastText, Is.EqualTo(over));
        }

        /// <summary>The room screen while the other seat is open: only the way out; no number to give to a friend.</summary>
        IEnumerator WaitsForASecondPlayer()
        {
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Waiting);
            Assert.That(Room.Controls.Select(c => c.Key), Is.EqualTo(new[] { "cancel" }));
        }
    }
}

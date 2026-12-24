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
using Newtonsoft.Json.Linq;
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
    /// result to the next song, as 1P and as 2P, against a server that lives in the test and plays the partner; and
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
            /// <summary>What a join is refused with; null lets the player in.</summary>
            public string Refusal;
            public bool Mute, Unavailable;
            /// <summary>At a cabinet the other seat is offered to whoever comes, and waited for.</summary>
            public bool SeatIsOpen;
            /// <summary>The partner gets the song as soon as this player has; else the test says when (PartnerPrepares).</summary>
            public bool PartnerKeepsUp = true;
            /// <summary>The partner's yes to the start does not come, so that nothing is agreed on.</summary>
            public bool PartnerHoldsStart;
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
            void Tell(string code, Seat whose = Seat.Unspecified) => Say(new ServerMessage { Notice = new Notice { Code = code, Seat = whose } });

            /// <summary>The room as it was before this player came.</summary>
            public void Before(Action<Room> change) { lock (this) change(Room); }
            /// <summary>The test changes the room, and the player is shown it.</summary>
            public void Change(Action<Room> change) { lock (this) { change(Room); Show(); } }
            public void Notice(string code, int whose = -1) { lock (this) Tell(code, whose < 0 ? Seat.Unspecified : whose == 0 ? Seat._1P : Seat._2P); }
            public void Close(string code) { lock (this) { Say(new ServerMessage { Closed = new Closed { Code = code } }); line.Put(null); } }
            public void Break() { lock (this) { Mute = true; line.Put(new RemoteException("CONNECTION_LOST")); } }

            void Sit(int place, string id, string name) => Room.Members.Add(new Member { Seat = place == 0 ? Seat._1P : Seat._2P, UserId = id, Nickname = name, Connected = true });
            public void PartnerEnters(string name = "Katsu", string id = null) => Change(room => { Sit(1 - seat, id ?? Partner, name); room.Phase = Phase.Select; });
            public void PartnerPicks(string chartId) => Change(_ => Choose("fanmade", chartId));
            public void PartnerSets(Setup setup, bool ready) { lock (this) { Other.Setup = setup; Other.Ready = ready; Begin(); Show(); } }
            public void PartnerPrepares() => Change(_ => { Other.Prepared = true; });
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
                        if (Refusal != null) { Say(new ServerMessage { Closed = new Closed { Code = Refusal } }); from.Put(null); return; }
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
                        if (Unavailable) { Tell("SONG_UNAVAILABLE", Me.Seat); return; }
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
                    case ClientMessage.KindOneofCase.StartAnswer: if (PartnerHoldsStart) return; Room.Phase = Phase.Playing; break;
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
        string token, viewpoint = "";
        /// <summary>The site holds back the partner's Don, or the song's audio, until these are set.</summary>
        ManualResetEventSlim donCanGo, audioCanGo;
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
            // What the partner chose on the site: a title, a 段位 and a Don of their own.
            fixture.Nameplates[FakeDuo.Partner] = new JObject
            {
                ["title"] = new JObject { ["id"] = "rainbow", ["name"] = "虹の達人", ["nameTranslations"] = new JObject(), ["style"] = "rainbow" },
                ["dan"] = new JObject { ["index"] = 20, ["verdict"] = 5, ["gold"] = true },
            };
            var model = Resources.Load<Chara.GlbAsset>(Chara.DonLibrary.Root + "cos/0").bytes;
            string hash = OnlineFixture.Sha(model);
            donCanGo = new ManualResetEventSlim(true); audioCanGo = new ManualResetEventSlim(true);
            ManualResetEventSlim don = donCanGo, audio = audioCanGo;
            byte[] cover = File.ReadAllBytes("Assets/OurTaiko/Tests/Fixtures/playlist-cover.webp");
            var manifest = fixture.Manifest;
            fixture.Manifest = c =>
            {
                var value = manifest(c);
                value["resources"]["cover"] = new JObject { ["path"] = "files/jacket", ["sha256"] = OnlineFixture.Sha(cover), ["size"] = cover.Length, ["contentType"] = "image/webp" };
                return value;
            };
            SongJackets.Forget();
            fixture.CustomRequest = context =>
            {
                string path = context.Request.Url.AbsolutePath;
                if (path.EndsWith("/audio", StringComparison.Ordinal)) audio.Wait();
                byte[] body = path == "/3dchara/cos/77.glb" ? model : path == "/files/jacket" ? cover : path != "/api/v2/users/" + FakeDuo.Partner + "/don" ? null
                    : Encoding.UTF8.GetBytes(new JObject
                    {
                        ["look"] = JObject.Parse("{\"costume\":true,\"cos\":77,\"head\":0,\"body\":0,\"puchi\":0,\"colors\":[\"#7b3fc4\",\"#ffe9a8\",\"#2fb36b\"]}"),
                        ["files"] = new JArray(new JObject { ["kind"] = "cos", ["id"] = 77, ["3dCharaPath"] = "3dchara/cos/77.glb", ["size"] = model.Length, ["sha256"] = hash }),
                    }.ToString());
                if (body == null) return false;
                if (path.EndsWith("/don", StringComparison.Ordinal)) don.Wait();
                context.Response.ContentLength64 = body.Length;
                context.Response.OutputStream.Write(body, 0, body.Length);
                context.Response.Close();
                return true;
            };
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
            donCanGo.Set(); audioCanGo.Set();
            Forget();
            SongJackets.Forget();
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

        IEnumerator Connect(int seat, bool signedIn = true)
        {
            viewpoint = (seat + 1) + "P";
            // 1P's pictures are in Chinese and 2P's in Japanese: neither's texts may be longer than their place.
            L10n.SetLanguage(seat == 0 ? "zh" : "ja");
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
            yield return TestData.Connect(signedIn ? "don" : null);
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

        /// <summary>A picture of the screen as this player's seat has it; the wide and narrow ones have to keep the stage in the middle.</summary>
        void Shoot(string name, int width = 1920, int height = 1080)
        {
            var stage = Room != null ? Room.stage : null;
            TestCapture.Capture("RemoteUi" + viewpoint + name + ".png", width, height, stage != null ? TestCapture.StageIsCentred(stage) : null, null, Director.GetComponent<Canvas>());
        }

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
            Assert.That(entry.Modes[board - 1].Scene, Is.EqualTo(SceneSwitcher.MultiRoomScene));
            Assert.That(entry.Modes[board].Title, Is.EqualTo(L10n.Get("Menu", "entry.remote.title")));
            Assert.That(entry.IsSinglePlayerOnly(board), Is.True);
            entry.Ka(board);
            yield return new WaitForSecondsRealtime(.8f);
            TestCapture.Capture("RemoteUiEntryBoard.png");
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
                Shoot("Code");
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
        public IEnumerator TwoPlayersPlayAndTakeTurnsToPick([Values(0, 1)] int seat)
        {
            yield return Connect(seat);
            yield return OpenFromEntry();
            Assert.That(Room.Controls.Select(c => c.Key), Is.EqualTo(new[] { "quick", "create", "join", "back" }));
            Assert.That(SceneSwitcher.Instance.Seated, Is.EquivalentTo(new[] { Side.P1 }));
            if (seat == 0) { Shoot("Menu"); Shoot("MenuTablet", 2048, 1536); }
            yield return Enter(seat);
            if (seat == 0)
            {
                Assert.That(Room.AllText.Replace("\n", ""), Does.Contain(FakeDuo.Code));
                Assert.That((Room.NameAt(0), Room.NameAt(1)), Is.EqualTo((RemoteDirector.OwnPlayer().name, "")));
                string copied = null;
                Room.WriteClipboard = text => copied = text;
                Room.Press("copy");
                Assert.That(copied, Is.EqualTo(FakeDuo.Code));
                yield return new WaitForSecondsRealtime(1);
                Shoot("Waiting"); Shoot("WaitingPhone", 2622, 1206);
                duo.PartnerEnters();
            }

            // The two meet: 1P left and 2P right on both machines, heard once.
            yield return Shows(RemoteView.Choosing);
            Assert.That(fixture.SessionUser(token), Is.EqualTo("don"), "Signed in with the site's own session.");
            Assert.That(Director.LastSound, Is.SameAs(Multi.MultiArt.Load().joined));
            Assert.That(Room.NameAt(1 - seat), Is.EqualTo("Katsu"));
            Assert.That(Room.NameAt(seat), Is.EqualTo(RemoteDirector.OwnPlayer().name));
            Assert.That(Room.AllText, Does.Contain(Text("greet.first")).And.Contain(Text("greet.second")));
            // The partner as their own account has them, which makes them nobody here.
            yield return Waits.Until(() => Director.Partner.Don.cos == 77 && Director.Partner.Player.HasDan, "The partner's look did not come.");
            Assert.That((Director.Partner.Player.name, Director.Partner.Player.title), Is.EqualTo(("Katsu", "虹の達人")));
            Assert.That((Chara.DonLooks.For(0).cos, Chara.DonLooks.For(1).cos, RemoteDirector.OwnPlayer().HasDan), Is.EqualTo((0, 0, false)));
            Assert.That(Directory.GetFiles(TestData.OnlineCache, Chara.DonDownloads.StateFile).All(file => !File.ReadAllText(file).Contains(FakeDuo.Partner)), Is.True);
            yield return new WaitForSecondsRealtime(.5f);
            Shoot("Meeting");
            yield return Press(Key.F);
            if (seat == 0) yield return PickInSongSelect("Pick");
            else
            {
                yield return Waits.Until(() => Room.AllText.Contains(Text("pick.theirs")));
                yield return null;
                Shoot("PartnerPicks");
                duo.PartnerPicks(chart.Id);
            }

            // The song's card, the same on both; each chooses for themselves.
            yield return Shows(RemoteView.Setup);
            var picked = Director.Song().onlineChart.Id == chart.Id ? chart : other;
            Assert.That(Room.AllText, Does.Contain(picked.Title).And.Contain(OnlineManager.Instance.ServerDisplayName(Director.Song().onlineChart.Server)).And.Contain(Text("state.choosing")));
            Assert.That(Room.Course, Is.EqualTo((int)Difficulty.Oni));
            Assert.That(Room.Controls.Any(c => c.Key == "change"), Is.EqualTo(seat == 0), "Only who picked it can put it back.");
            Room.Press("course:Normal"); Room.Press("course:Oni");
            Room.Press("speed+"); Room.Press("display");
            yield return null; yield return null;
            var sent = duo.Got(m => m.SetSetup).Last();
            Assert.That((sent.Ready, sent.Setup.Course, sent.Setup.DifficultyId, sent.Setup.Speed, sent.Setup.Display), Is.EqualTo((false, "Oni", picked.BlockId("Oni"), 11, true)));
            Shoot("Setup");
            duo.PartnerSets(SetupOf(picked, "Normal", 4), true);
            yield return Waits.Until(() => Room.AllText.Contains(Text("setup.partnerReady")));
            yield return null;
            Shoot("SetupPartnerReady");
            duo.PartnerSets(SetupOf(picked, "Normal", 4), false);

            // Ready can be taken back, and what is chosen changed again.
            Room.Press("ready");
            yield return Waits.Until(() => Room.AllText.Contains(Text("setup.waiting")));
            Assert.That(Room.Controls.Select(c => c.Key), Does.Not.Contain("course:Normal").And.Not.Contain("change"));
            yield return null;
            Shoot("SetupReady");
            Room.Press("ready");
            yield return Waits.Until(() => Room.Controls.Any(c => c.Key == "course:Normal"));
            Assert.That(duo.Got(m => m.SetSetup).Last().Ready, Is.False);

            // Loading: whose game is how far.
            duo.PartnerKeepsUp = false;
            Room.Press("ready");
            duo.PartnerSets(SetupOf(picked, "Normal", 4), true);
            yield return Waits.Until(() => Director.Loading.StateOf(seat) == Text("load.waiting"), () => "The loading says " + Director.Loading.StateOf(seat), 20);
            Assert.That(Director.LastSound, Is.SameAs(Multi.MultiArt.Load().started));
            Assert.That(Director.Loading.StateOf(1 - seat), Is.EqualTo(Text("load.downloading")));
            yield return Waits.Until(() => SceneSwitcher.Instance.Curtain.InfoAlpha >= 1);
            yield return null; yield return null;
            TestCapture.Capture("RemoteUi" + viewpoint + "Loading.png", 1920, 1080, null, SceneSwitcher.Instance.Curtain.GetComponentInParent<Canvas>());
            duo.PartnerPrepares();
            yield return Waits.Until(() => Scene == SceneSwitcher.DoublePlayScene || Director.Loading.StateOf(seat) == Text("load.ready"));
            yield return WaitForScene(SceneSwitcher.DoublePlayScene, 40);
            duo.PartnerKeepsUp = true;
            var match = RemoteSession.Current.Match;
            Assert.That((match.LocalSeat, match.Seats[seat].Course, match.Seats[1 - seat].Course), Is.EqualTo((seat, "Oni", "Normal")));
            var lanes = Object.FindAnyObjectByType<PlayScene>().RemotePair;
            Assert.That((lanes.Partner.Look?.cos, lanes.Own.Look, match.Seats[1 - seat].Player.title), Is.EqualTo(((int?)77, (Chara.DonLook?)null, "虹の達人")));
            yield return null;
            TestCapture.Capture("RemoteUi" + viewpoint + "Play.png");
            yield return PlayToTheEnd();

            // The own numbers in the own row; the partner's not before they have come.
            var result = Result;
            Assert.That(result.RemoteShown, Is.True);
            Assert.That(result.RemoteAllText, Does.Contain(Text("result.waiting")).And.Contain(PlateUi.Number(result.Result.Score)));
            Assert.That(result.RemoteControls.Select(c => c.Key), Is.EqualTo(new[] { "details", "leave" }), "Another song is asked for once both have finished.");
            TestCapture.Capture("RemoteUi" + viewpoint + "ResultWaiting.png");
            duo.PartnerFinishes(Stats);
            yield return Waits.Until(() => result.RemoteAllText.Contains(PlateUi.Number(987650)), "The partner's result was not shown.");
            Assert.That(result.RemoteAllText, Does.Not.Contain(Text("result.waiting")).And.Contain(Text(seat == 0 ? "again.nextTheirs" : "again.nextYours")));
            yield return null;
            TestCapture.Capture("RemoteUi" + viewpoint + "Result.png");
            if (seat == 0) { TestCapture.Capture("RemoteUiResultTablet.png", 2048, 1536); TestCapture.Capture("RemoteUiResultPhone.png", 2622, 1206); }

            // Kept once, as this player's half of the match: never as a play alone, and never the partner's.
            yield return Waits.Until(() => fixture.AcceptedScores.Count > 0, "The score did not go up.");
            var score = fixture.AcceptedScores.Single();
            Assert.That(((int)score["good"], (int)score["ok"], (int)score["bad"]), Is.EqualTo((result.Result.Good, result.Result.Ok, result.Result.Bad)));
            Assert.That(result.Result.Good + result.Result.Ok, Is.Positive, "The drum was not heard.");
            Assert.That(score["match"], Is.Not.Null, "Uploaded as a play alone.");
            Assert.That(((string)score["match"]["id"], (int)score["match"]["seat"], (bool)score["match"]["remote"]), Is.EqualTo((duo.Room.MatchId, seat + 1, true)));
            Assert.That(fixture.AcceptedUsers.Single(), Is.EqualTo("don"));

            // The own result as after any play, and back.
            result.PressRemote("details");
            yield return Waits.Until(() => result.IsLeaving || result.Sequence.FadeInFinished);
            result.Don();
            yield return Waits.Until(() => { result.Don(); return result.RemoteShown; }, "The own result did not lead back.", 15);

            // Another song: asked for, taken back, asked for again; first what they thought of the chart.
            result.PressRemote("again");
            yield return Waits.Until(() => result.Rating != null && result.Rating.IsOpen, seconds: 5);
            Assert.That(duo.Got(m => m.Again), Is.Empty);
            result.Rating.Choose(ChartRatingPrompt.Good);
            yield return Waits.Until(() => result.RemoteAllText.Contains(Text("again.waiting")));
            yield return null;
            TestCapture.Capture("RemoteUi" + viewpoint + "ResultAgain.png");
            result.PressRemote("again");
            yield return Waits.Until(() => duo.Got(m => m.Again).Count == 2 && !result.RemoteAllText.Contains(Text("again.waiting")));
            duo.PartnerAgain();
            yield return Waits.Until(() => result.RemoteAllText.Contains(Text("again.partner")));
            result.PressRemote("again");
            if (seat == 1) yield return PickInSongSelect("PickSecond");
            else
            {
                yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
                Assert.That(Room.AllText, Does.Contain(Text("pick.theirs")), "They have met before: no greeting.");
                duo.PartnerPicks(other.Id);
            }
            yield return Shows(RemoteView.Setup);
            Assert.That(Room.Options.speed, Is.EqualTo(PlayOptions.DefaultSpeed), "Every song starts with the player's own options.");

            // The partner goes: why, and what next.
            duo.Close("PARTNER_LEFT");
            yield return Shows(RemoteView.Ended);
            Assert.That(Room.AllText, Does.Contain(Text("error.PARTNER_LEFT")).And.Contain(Text("result.saved")));
            Shoot("Ended");
            Room.Press("exit");
            yield return WaitForScene(SceneSwitcher.EntryScene);
            Assert.That(RemoteSession.Current, Is.Null);
        }

        /// <summary>This player's turn: song select has only songs both can have, and the one decided on goes to the room.</summary>
        IEnumerator PickInSongSelect(string picture)
        {
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            var manager = SongSelectManager.Instance;
            Assert.That(SceneSwitcher.Instance.RemotePick, Is.True);
            Assert.That(manager.CanJoinSecond, Is.False);
            yield return Waits.Until(() => Director.BannerText == Text("pick.yours"), "It does not say whose turn it is.", 5);
            yield return FocusOnlineSong();
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            yield return Waits.Until(() => select.Jacket.Alpha >= 1, "The song's jacket did not come up.");
            Shoot(picture);
            // The room's seat has the side, not the drum played here: 2P's plate and Don on the right.
            bool second = duo.Room.Members.Single(m => m.UserId == "don").Seat == Seat._2P;
            Assert.That((SceneSwitcher.Instance.Lead, select.Mirrored), Is.EqualTo((Side.P1, second)));
            Assert.That(select.view.nameplate.Info, Is.SameAs(PlayerInfoController.Instance.Info));
            yield return LinesAreClearOf(select);
            duo.Unavailable = true;
            manager.Confirm();
            yield return Waits.Until(() => Director.ToastText == Text("failed.SONG_UNAVAILABLE"), seconds: 5);
            yield return null;
            Assert.That(manager.RoomWaiting, Is.False, "Another can be picked.");
            Shoot(picture + "Refused"); Shoot(picture + "RefusedPhone", 2622, 1206); Shoot(picture + "RefusedTablet", 2048, 1536);
            duo.Unavailable = false;
            manager.Confirm();
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            var picked = duo.Got(m => m.PickSong).Last();
            Assert.That((picked.Source, picked.ChartId), Is.EqualTo((SiteRooms.SourceOf(Director.Song().onlineChart.Server), Director.Song().onlineChart.Id)));
        }

        /// <summary>Whatever the room says over song select, in any language, covers none of its boards, nor the score table, the jacket or a plate.</summary>
        IEnumerator LinesAreClearOf(SongSelectScene select)
        {
            string language = L10n.Language, banner = Director.BannerText;
            bool alone = duo.Room.Members.Count == 1;
            duo.Change(room => { room.DeadlineMs = room.ServerTimeMs + 50000; foreach (var member in room.Members) member.Connected = member.UserId == "don"; });
            yield return Waits.Until(() => Director.IdleSeconds > 0);
            foreach (string spoken in new[] { "zh", "ja", "en" })
            {
                L10n.SetLanguage(spoken);
                foreach (string said in new[] { "", "failed.SONG_UNAVAILABLE", "failed.NOT_CHOOSER", "leaveConfirm", "pick.notShareable", "notice.draining", "notice.back" })
                {
                    if (said.Length > 0) Director.Toast(Text(said));
                    yield return null; yield return null;
                    Assert.That((Director.BannerText.Length > 0, Director.ToastText), Is.EqualTo((true, said.Length > 0 ? Text(said) : "")));
                    if (said.Length == 0) Assert.That(Director.NoticeText, Is.EqualTo(alone ? "" : Text("notice.partnerAway")));
                    var parts = select.wheel.GetComponentsInChildren<SongBoardView>().Select(board => board.panel.rectTransform)
                        .Concat(select.wheel.GetComponentsInChildren<FolderBoardView>().Select(board => board.panelOpen.rectTransform))
                        .Select(panel => Of(panel, 18))
                        .Append(new Rect(select.Mirrored ? 22 : 1582, 272, 316, 316)) // a square jacket
                        .Append(Of(select.ScoreTable.Root, 0)).ToList();
                    var stage = (RectTransform)Director.transform.Find("Stage");
                    var lines = new[] { "Banner", "Toast", "Notice" }.Select(name => (RectTransform)stage.Find(name)).Where(line => line.gameObject.activeSelf).Select(line => Of(line, 0)).ToList();
                    foreach (var line in lines)
                    {
                        Assert.That(line.xMax <= 1920 && line.yMin >= 0, Is.True, line.ToString());
                        foreach (var part in parts) Assert.That(line.Overlaps(part), Is.False, spoken + " " + said + ": " + line + " covers " + part);
                    }
                    for (int i = 1; i < lines.Count; i++) Assert.That(lines[i].Overlaps(lines[i - 1]), Is.False);
                }
                yield return Waits.Until(() => Director.ToastText == "");
            }
            L10n.SetLanguage(language);
            duo.Change(room => { room.DeadlineMs = 0; foreach (var member in room.Members) member.Connected = true; });
            yield return Waits.Until(() => Director.BannerText == banner && Director.NoticeText == "" && Director.ToastText == "");

            // On the 1920x1080 stage it is on, from the top left; `shadow` px of a board's picture are its shadow.
            Rect Of(RectTransform part, float shadow)
            {
                var stage = Chara.DonStage.LayoutOf(part) ?? (RectTransform)Director.transform.Find("Stage");
                var corners = new Vector3[4];
                part.GetWorldCorners(corners);
                var low = stage.InverseTransformPoint(corners[0]); var high = stage.InverseTransformPoint(corners[2]);
                return Rect.MinMaxRect(low.x - stage.rect.xMin + shadow, stage.rect.yMax - high.y + shadow, high.x - stage.rect.xMin - shadow, stage.rect.yMax - low.y - shadow);
            }
        }

        // ---------------------------------------------------------------- what can go wrong

        /// <summary>The site answers about one partner after they have gone and another has come: the next one does not wear it.</summary>
        [UnityTest]
        public IEnumerator ALookThatComesLateIsNotTheNextPartners()
        {
            donCanGo.Reset();
            yield return Connect(0);
            yield return OpenFromEntry();
            yield return Enter(0);
            duo.PartnerEnters();
            yield return Shows(RemoteView.Choosing);
            var gone = Director.Partner;
            Assert.That((gone.UserId, gone.Don.cos, gone.Player.name), Is.EqualTo((FakeDuo.Partner, 0, "Katsu")), "Plain until it is known, and nothing waits.");
            yield return Waits.Until(() => gone.Player.HasDan, "The plate waits for the Don.");
            duo.Close("PARTNER_LEFT");
            yield return Shows(RemoteView.Ended);

            duo = new FakeDuo(0);
            Room.Press("exit");
            yield return WaitForScene(SceneSwitcher.EntryScene);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Menu);
            Room.Press("create");
            yield return Shows(RemoteView.Waiting);
            duo.PartnerEnters("Third", OnlineFixture.UserId("third"));
            yield return Shows(RemoteView.Choosing);
            donCanGo.Set();
            yield return new WaitForSecondsRealtime(1);
            var here = Director.Partner;
            Assert.That((here.UserId, here.Don.cos, here.Player.name, here.Player.HasDan), Is.EqualTo((OnlineFixture.UserId("third"), 0, "Third", false)));
            Assert.That((gone.Don.cos, Room.NameAt(1)), Is.EqualTo((0, "Third")), "An answer to nobody.");
        }

        [UnityTest]
        public IEnumerator AWrongNumberIsCorrectedAndASearchIsStopped()
        {
            yield return Connect(1);
            yield return OpenFromEntry();
            Room.Press("join");
            yield return Shows(RemoteView.Code);
            Room.Press("key:ok");
            yield return null; yield return null;
            Assert.That(Room.AllText, Does.Contain(Text("error.BAD_ROOM_CODE")));
            Room.ReadClipboard = () => "Room 12345!";
            Room.Press("paste");
            Assert.That(Room.Code, Is.EqualTo("12345"));
            foreach (string code in new[] { "ROOM_NOT_FOUND", "ROOM_FULL", "RULES_MISMATCH" })
            {
                duo.Refusal = code;
                Room.Press("key:ok");
                yield return Waits.Until(() => Room.Message == Text("error." + code), () => code + ": " + Room.Message, 10);
                yield return null;
                Assert.That((Room.Shown, Room.Code), Is.EqualTo((RemoteView.Code, "12345")), "The number stays to be corrected.");
            }
            Shoot("CodeWrong");
            Room.Back();
            yield return Shows(RemoteView.Menu);

            // A site without the service, and a game it no longer takes.
            foreach (string code in new[] { "NOT_AVAILABLE", "UPDATE_REQUIRED" })
            {
                var find = RemoteSession.Services.FindServer;
                RemoteSession.Services.FindServer = _ => Task.FromException<(string, int)>(new RemoteException(code));
                Room.Press("quick");
                yield return Waits.Until(() => Room.Message == Text("error." + code), () => code + ": " + Room.Message, 10);
                RemoteSession.Services.FindServer = find;
                yield return null;
                Assert.That(Room.Shown, Is.EqualTo(RemoteView.Menu));
            }
            Shoot("NotAvailable");

            // Looking for anyone: no number, and stopped at once.
            duo.Refusal = null;
            Room.Press("quick");
            yield return Shows(RemoteView.Waiting);
            Assert.That(Room.AllText, Does.Contain(Text("wait.anyone")));
            Assert.That(Room.Controls.Select(c => c.Key), Is.EqualTo(new[] { "cancel" }));
            yield return new WaitForSecondsRealtime(.7f);
            Shoot("Searching");
            Room.Press("cancel");
            yield return Shows(RemoteView.Menu);
            Assert.That(Room.Message, Is.Empty);
            Room.Back();
            yield return WaitForScene(SceneSwitcher.EntryScene);
        }

        [UnityTest]
        public IEnumerator AGuestSignsInAndGoesOnWithWhatTheyChose()
        {
            yield return Connect(0, signedIn: false);
            yield return OpenFromEntry();
            var ask = LoginPanel.Ask;
            try
            {
                LoginPanel.Ask = (_, done) => done(false);
                Room.Press("create");
                yield return null;
                Assert.That(Room.Message, Is.EqualTo(Text("error.SIGN_IN_REQUIRED")));
                Assert.That(RemoteSession.Current, Is.Null);
                Action<bool> answered = null;
                LoginPanel.Ask = (_, done) => answered = done;
                Room.Press("create");
                yield return TestData.Connect("don");
                answered(true);
                yield return Shows(RemoteView.Waiting);
                Assert.That(duo.Got(m => m.Join).Single().TargetCase, Is.EqualTo(Join.TargetOneofCase.CreatePrivate));
            }
            finally { LoginPanel.Ask = ask; }
        }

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

            // The round falls while the own song is still coming: its download is let go of, not waited for.
            duo.PartnerKeepsUp = false;
            audioCanGo.Reset();
            duo.PartnerSets(SetupOf(chart, "Oni", 8), true);
            Room.Press("ready");
            yield return Waits.Until(() => Object.FindAnyObjectByType<SongLoadingScene>() != null && Director.Loading.StateOf(1) == Text("load.downloading"), "Never downloading.", 20);
            yield return new WaitForSecondsRealtime(.5f);
            var loading = Object.FindAnyObjectByType<SongLoadingScene>();
            duo.Fall("LOAD_FAILED", 0);
            yield return Waits.Until(() => loading == null || loading.Error != null || !SceneSwitcher.Instance.IsInputBlocked && Scene == SceneSwitcher.RemoteRoomScene, "Waits for the download.", 10);
            Assert.That(loading == null || loading.Error == null, Is.True, "Not a failure of this machine's.");
            yield return Shows(RemoteView.Setup);
            audioCanGo.Set();

            // The partner's game cannot load it: back in the setup, which says whose it was and keeps what was chosen.
            duo.PartnerSets(SetupOf(chart, "Oni", 8), true);
            Room.Press("ready");
            yield return Waits.Until(() => Director.Loading.StateOf(1) == Text("load.waiting"), "Never loading.", 20);
            duo.Fall("LOAD_FAILED", 0);
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Setup);
            Assert.That(Room.AllText, Does.Contain(Text("failed.LOAD_FAILED", Text("who.partner"))));
            Assert.That((Room.Course, Room.Options.inverse), Is.EqualTo(((int)Difficulty.Normal, true)));
            Shoot("LoadFailed");

            // The partner's line, then the own.
            duo.Change(room => room.Members[0].Connected = false);
            yield return Waits.Until(() => Director.NoticeText == Text("notice.partnerAway"));
            Assert.That(Room.AllText, Does.Contain(Text("state.reconnecting")));
            yield return null;
            Shoot("PartnerAway");
            duo.Change(room => room.Members[0].Connected = true);
            yield return Waits.Until(() => Director.NoticeText == "");
            duo.Break();
            yield return Waits.Until(() => Director.NoticeText == Text("notice.reconnecting"));
            yield return null;
            Shoot("Reconnecting");
            duo.Mute = false;
            yield return Waits.Until(() => RemoteSession.Current.Status == RemoteStatus.Connected, "Never back.", 20);
            yield return Waits.Until(() => Director.ToastText == Text("notice.back"));

            // The server is about to go: said for as long as it holds. Leaving is asked twice.
            duo.Notice("DRAINING");
            yield return Waits.Until(() => Room.AllText.Contains(Text("notice.draining")));
            Room.Back();
            Assert.That(Director.ToastText, Is.EqualTo(Text("leaveConfirm")));
            Assert.That(duo.Got(m => m.Leave), Is.Empty);
            yield return null;
            Shoot("LeaveAsked");
            Room.Back();
            yield return Shows(RemoteView.Menu);
            Assert.That(duo.Got(m => m.Leave), Has.Count.EqualTo(1));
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
            yield return PickInSongSelect("PickAgain");
            yield return Shows(RemoteView.Setup);

            // The song put back: song select again, on the wheel as it was.
            Room.Press("change");
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            Assert.That(duo.Got(m => m.UnpickSong), Has.Count.EqualTo(1));
            Assert.That(SongSelectManager.Instance.FocusedSong?.onlineChart?.Id, Is.EqualTo(duo.Got(m => m.PickSong).Last().ChartId));
            SongSelectManager.Instance.Confirm();
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Setup);
            var picked = Director.Song().onlineChart.Id == chart.Id ? chart : other;
            yield return BothReady(picked);
            yield return Waits.Until(() => duo.Room.Phase == Phase.Playing, "The play did not start.");
            duo.Close("PARTNER_LEFT");
            yield return PlayToTheEnd();
            var result = Result;
            Assert.That(result.RemoteAllText, Does.Contain(Text("result.left")).And.Contain(Text("result.saved")).And.Contain(PlateUi.Number(result.Result.Score)));
            Assert.That(result.RemoteControls.Select(c => c.Key), Is.EqualTo(new[] { "find", "details", "exit" }));
            TestCapture.Capture("RemoteUiResultPartnerLeft.png");
            yield return Waits.Until(() => fixture.AcceptedScores.Count > 0, "The score did not go up.");
            Assert.That((bool)fixture.AcceptedScores.Single()["match"]["remote"], Is.True, "Half a match still, not a play alone.");

            // Someone else: the room screen looks for them at once.
            duo = new FakeDuo(0) { SongOf = duo.SongOf };
            result.PressRemote("find");
            yield return Waits.Until(() => result.Rating != null && result.Rating.IsOpen, seconds: 5);
            result.Rating.Choose(ChartRatingPrompt.Skip);
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Waiting);
            Assert.That(duo.Got(m => m.Join).Single().TargetCase, Is.EqualTo(Join.TargetOneofCase.QuickMatch));
        }

        /// <summary>
        /// Said yes to the start and was cut off; the song began here, and meanwhile the start came to nothing there.
        /// The song is of no match then: back to the setup as soon as the room says so, and no score of it is kept.
        /// </summary>
        [UnityTest]
        public IEnumerator ASongWhoseStartCameToNothingWhileAwayIsLeft()
        {
            const string measures = "1111,\n1111,\n";
            chart.Tja = Encoding.UTF8.GetBytes(Tja.Replace(measures, string.Concat(Enumerable.Repeat(measures, 10))));
            yield return Connect(1);
            yield return OpenFromEntry();
            yield return Enter(1);
            yield return Shows(RemoteView.Choosing);
            Room.Confirm();
            duo.PartnerPicks(chart.Id);
            yield return Shows(RemoteView.Setup);
            duo.PartnerHoldsStart = true;
            yield return BothReady(chart);
            yield return Waits.Until(() => duo.Got(m => m.StartAnswer).Any(a => a.Ok), "The start was not answered.");
            duo.Break();
            var play = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => play.SongTime > 1, "The song does not go on by itself.", 10);
            Assert.That(RemoteSession.Current.Status, Is.EqualTo(RemoteStatus.Reconnecting));
            Assert.That(play.Remote.Hud.Notice, Is.EqualTo(L10n.Get("Play", "remote.reconnecting")), "Nothing says that this player is cut off.");
            yield return Press(Key.F);
            Shoot("PlayReconnecting");

            duo.Fall("START_VOIDED", 0);
            duo.Break();
            duo.Mute = false;
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Setup);
            Assert.That(Room.AllText, Does.Contain(Text("failed.START_VOIDED")), "Taken out of a song without a word.");
            Shoot("StartVoided");
            var client = OnlineManager.Instance.Client;
            Assert.That((fixture.AcceptedScores.Count, client.Endpoints.Sum(e => client.PendingCount(e)), SceneSwitcher.Instance.RemoteOutcome), Is.EqualTo((0, 0, (RemoteOutcome)null)));

            // The room stands, and the same song can be begun again.
            duo.PartnerHoldsStart = false;
            yield return BothReady(chart);
            yield return Waits.Until(() => duo.Room.Phase == Phase.Playing, "The play did not start.");
        }

        /// <summary>The game was closed in the middle of a song and opened again: the room is entered without a round of its own.</summary>
        [UnityTest]
        public IEnumerator ARoomComeBackToWhileThePartnerPlaysOn()
        {
            yield return Connect(1);
            yield return OpenFromEntry();
            duo.Before(room =>
            {
                room.Members.Add(new Member { Seat = Seat._1P, UserId = FakeDuo.Partner, Nickname = "Katsu", Connected = true });
                room.Members.Add(new Member { Seat = Seat._2P, UserId = "don", Nickname = "don", Connected = true, LeftPlay = true });
                room.Song = duo.SongOf("fanmade", chart.Id); room.Round = 4; room.Phase = Phase.Playing; room.MatchId = "0123456789abcdef0123456789abcdef";
            });
            Room.Press("join");
            yield return Shows(RemoteView.Code);
            Room.ReadClipboard = () => FakeDuo.Code;
            Room.Press("paste");
            Room.Press("key:ok");
            yield return Shows(RemoteView.PartnerPlaying);
            Assert.That(Room.Controls.Select(c => c.Key), Is.EqualTo(new[] { "leave" }));
            Shoot("PartnerPlaying");
            duo.PartnerFinishes(Stats);
            yield return Shows(RemoteView.Over);
            Shoot("Over");
            Room.Press("again");
            yield return Waits.Until(() => Room.AllText.Contains(Text("again.waiting")));
            duo.PartnerAgain();
            yield return Shows(RemoteView.Choosing);
            Assert.That(Room.AllText, Does.Contain(Text("pick.theirs")));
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
        /// <summary>Where a turn ends: the hall, or Entry in a build without it.</summary>
        static string Hall => Application.CanStreamedLevelBeLoaded(SceneSwitcher.WorldScene) ? SceneSwitcher.WorldScene : SceneSwitcher.EntryScene;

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

        /// <summary>Song select at a cabinet: the time and the songs of the turn are told; the first online song is taken.</summary>
        IEnumerator PickAtCabinet()
        {
            yield return WaitForScene(SceneSwitcher.SongSelectScene);
            string told = Text("pick.yours") + "\n" + Text("idle", (int)(turn.RemainingMs / 1000)) + "　" + Text("cabinet.songs", turn.SongsThisTurn, turn.SongsPerTurn);
            yield return Waits.Until(() => Director.BannerText == told, () => "Song select says " + Director.BannerText, 5);
            yield return FocusOnlineSong();
        }

        static IEnumerator BackInTheHall()
        {
            yield return WaitForScene(Hall);
            yield return Waits.Until(() => RemoteSession.Current == null, "The session was not let go of.", 5);
            Assert.That(SceneSwitcher.Instance.CabinetTurn, Is.Null);
        }

        /// <summary>
        /// Alone at a cabinet, at either drum: single play, its ordinary result and score, and another song. The
        /// second one ends the turn: left in the middle as 1P; as 2P the seat is lost and the song played on.
        /// </summary>
        [UnityTest]
        public IEnumerator ACabinetIsPlayedAloneFromTheHallAndBack([Values(0, 1)] int seat)
        {
            yield return Connect(seat);
            viewpoint = "Cabinet" + viewpoint;
            yield return SitAtCabinet();
            yield return PickAtCabinet();
            Assert.That(duo.Got(m => m.Join).Single().SeatTicket, Is.EqualTo("ticket"));
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(select.Mirrored, Is.EqualTo(seat == 1));
            yield return Waits.Until(() => select.Jacket.Alpha >= 1, "The song's jacket did not come up.");
            yield return LinesAreClearOf(select);
            Shoot("Pick");
            SongSelectManager.Instance.Confirm();
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Setup);
            Assert.That((Room.NameAt(seat), Room.NameAt(1 - seat)), Is.EqualTo((RemoteDirector.OwnPlayer().name, "")));
            Assert.That(Room.AllText, Does.Contain(Text("cabinet.leave")).And.Contain(Text("cabinet.idle", 90)));
            yield return null;
            Shoot("Setup");

            Room.Press("ready");
            yield return WaitForScene(SceneSwitcher.GameScene, 40);
            var play = Object.FindAnyObjectByType<PlayScene>();
            Assert.That((play.Remote != null, play.RemotePair, play.Lanes.Count, play.Remote.Own.Side), Is.EqualTo((true, (RemotePairMode)null, 1, seat)));
            Assert.That(play.pauseButton.gameObject.activeInHierarchy, Is.False);
            Assert.That(play.Remote.Hud.Notice, Is.Empty);
            yield return Waits.Until(() => duo.Room.Phase == Phase.Playing, "The play did not start.");
            yield return null;
            TestCapture.Capture("RemoteUi" + viewpoint + "Play.png");
            yield return PlayToTheEnd();
            var result = Result;
            Assert.That((result.RemoteShown, SceneSwitcher.Instance.RemoteOutcome), Is.EqualTo((false, (RemoteOutcome)null)));
            Assert.That(Object.FindObjectsByType<Chara.DonView>().Select(don => don.Side), Is.EqualTo(new[] { seat }), "At their seat here too.");
            yield return Waits.Until(() => fixture.AcceptedScores.Count > 0, "The score did not go up.");
            Assert.That(fixture.AcceptedScores.Single()["match"], Is.Null, "A play alone.");
            Assert.That((int)fixture.AcceptedScores.Single()["good"] + (int)fixture.AcceptedScores.Single()["ok"], Is.Positive, "The drum was not heard.");
            turn.SongsThisTurn = 1; turn.RemainingMs = 30000;
            yield return new WaitForSecondsRealtime(1);
            TestCapture.Capture("RemoteUi" + viewpoint + "Result.png", 1920, 1080, null, null, Director.GetComponent<Canvas>());
            yield return LeaveOwnResult(result);

            // Another song, or the way out; the wheel is where it was.
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Over);
            Assert.That(Room.Controls.Select(c => c.Key), Is.EqualTo(new[] { "again", "leave" }));
            Shoot("Over");
            Room.Press("again");
            yield return PickAtCabinet();
            SongSelectManager.Instance.Confirm();
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Setup);
            Room.Press("ready");
            yield return WaitForScene(SceneSwitcher.GameScene, 40);
            yield return Waits.Until(() => duo.Room.Phase == Phase.Playing, "The play did not start.");
            turn.SongsThisTurn = 2; turn.MayPlayAgain = false;
            if (seat == 0)
            {
                yield return Press(Key.Escape);
                Assert.That(duo.Got(m => m.Abandon), Is.Empty, "Asked twice.");
                yield return Press(Key.Escape);
                yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
                yield return Shows(RemoteView.Over);
                Assert.That((duo.Got(m => m.Abandon).Count, fixture.AcceptedScores.Count), Is.EqualTo((1, 1)));
                Assert.That(Room.Controls.Select(c => c.Key), Is.EqualTo(new[] { "leave" }), "Somebody else is next.");
                Assert.That(Room.AllText, Does.Contain(Text("cabinet.nextPlayer")));
                Shoot("TurnOver");
                Room.Press("leave");
                yield return BackInTheHall();
                Assert.That(duo.Got(m => m.Leave), Has.Count.EqualTo(1), "There is nothing to be sure of.");
            }
            else
            {
                string lost = Text("cabinet.error.RESUME_REFUSED");
                duo.Close("RESUME_REFUSED");
                yield return Waits.Until(() => Director.ToastText == lost, "It is not said.", 5);
                yield return PlayToTheEnd();
                yield return Waits.Until(() => fixture.AcceptedScores.Count == 2, "What was played to its end is not kept.");
                yield return LeaveOwnResult(Result);
                yield return BackInTheHall();
            }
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
        /// A seat had by its second ticket. The other one is waited for, then two at a cabinet: as 远程双人 until one goes, when the other goes on
        /// alone; then time is up in song select. Another time nobody is waited for to the end.
        /// </summary>
        [UnityTest]
        public IEnumerator ACabinetsPartnerGoesAndThePlayerGoesOnAlone()
        {
            yield return Connect(1);
            viewpoint = "CabinetPair";
            duo.SeatIsOpen = true;
            // The seat's first ticket gets no answer, and the hall gives another: that one is sat down with.
            duo.Mute = true;
            yield return SitAtCabinet();
            var unanswered = RemoteSession.Current;
            yield return Waits.Until(() => duo.Got(m => m.Join).Count == 1, "The first ticket was not tried.");
            duo.Mute = false;
            SceneSwitcher.Instance.PlayAtCabinet(RemoteSession.SeatAt(RemoteSession.Services, "ticket 2"), turn);
            Assert.That((unanswered.Status, RemoteSession.Current != unanswered), Is.EqualTo((RemoteStatus.Closed, true)));
            turn.RemainingMs = 20000;
            yield return WaitsForASecondPlayer();
            Assert.That(duo.Got(m => m.Join).Select(join => join.SeatTicket), Is.EqualTo(new[] { "ticket", "ticket 2" }));
            Assert.That(RemoteSession.SeatAt(RemoteSession.Services, "ticket 3"), Is.SameAs(RemoteSession.Current), "Whoever sits stays seated.");
            Assert.That((Room.NameAt(0), Room.NameAt(1)), Is.EqualTo(("", RemoteDirector.OwnPlayer().name)));
            yield return new WaitForSecondsRealtime(.7f);
            Shoot("Waiting");
            duo.PartnerEnters();
            yield return Shows(RemoteView.Choosing);
            Assert.That(Room.AllText, Does.Contain(Text("greet.first")));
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
            Assert.That(result.RemoteAllText, Does.Contain(Text("cabinet.nextPlayer")));
            TestCapture.Capture("RemoteUi" + viewpoint + "ResultTurnOver.png", 1920, 1080, null, null, Director.GetComponent<Canvas>());
            turn.MayPlayAgain = true;

            duo.PartnerGoes();
            yield return Waits.Until(() => Director.NoticeText == Text("cabinet.partnerLeft") + "　" + Director.TimeText, "They are waited for.", 5);
            yield return Waits.Until(() => result.RemoteControls.Any(c => c.Key == "again"));
            TestCapture.Capture("RemoteUi" + viewpoint + "ResultPartnerLeft.png", 1920, 1080, null, null, Director.GetComponent<Canvas>());
            result.PressRemote("again");
            yield return Waits.Until(() => result.Rating != null && result.Rating.IsOpen, seconds: 5);
            result.Rating.Choose(ChartRatingPrompt.Skip);
            yield return PickAtCabinet();
            Assert.That(RemoteSession.Current.Partner, Is.Null);
            string over = Text("cabinet.error.IDLE");
            duo.Close("IDLE");
            yield return BackInTheHall();
            Assert.That(Director.ToastText, Is.EqualTo(over));

            duo = new FakeDuo(1) { SongOf = duo.SongOf, SeatIsOpen = true };
            yield return SitAtCabinet();
            yield return WaitsForASecondPlayer();
            Room.Press("cancel");
            yield return BackInTheHall();
            Assert.That(duo.Got(m => m.Leave), Has.Count.EqualTo(1));
        }

        /// <summary>The room screen while the other seat is open: whom it waits for, for how long, and the way out; no number to give to a friend.</summary>
        IEnumerator WaitsForASecondPlayer()
        {
            yield return WaitForScene(SceneSwitcher.RemoteRoomScene);
            yield return Shows(RemoteView.Waiting);
            Assert.That(Room.Controls.Select(c => c.Key), Is.EqualTo(new[] { "cancel" }));
            foreach (string text in new[] { Text("cabinet.wait.anyone"), Text("cabinet.wait.anyoneInfo"), Text("cabinet.wait.cancel"), Text("cabinet.idle", (int)(turn.RemainingMs / 1000)) })
                Assert.That(Room.AllText, Does.Contain(text));
        }
    }
}

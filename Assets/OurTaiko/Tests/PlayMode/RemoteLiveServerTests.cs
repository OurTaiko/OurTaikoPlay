using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Remote two-player play over real gRPC, against OurTaikoNet's cmd/duo running on this machine: the one
    /// class that goes through RemoteTransport's HTTP/2 handler and the server's own room. It is skipped
    /// unless the environment names the server, two players' game sessions and a song:
    /// <code>
    ///   OURTAIKO_DUO_URL     e.g. http://127.0.0.1:50062 (DUO=1 scripts/dev.sh in OurTaikoNet)
    ///   OURTAIKO_DUO_TOKENS  two development sessions, separated by a comma (go run ./tools/duo-smoke -do token -player …)
    ///   OURTAIKO_DUO_SONG    source/chartId of a song its site has
    /// </code>
    /// In the first, both players are sessions in this process; no song is downloaded, and what is played is made up.
    /// The others are the game's own screens beside a partner outside it (duo-smoke), over lines good and bad.
    ///
    /// Not in Finished/: it needs that external server; without it the test is skipped.
    /// </summary>
    public sealed class RemoteLiveServerTests
    {
        const double SongSeconds = 4;

        /// <summary>
        /// A gRPC stream that the test can cut, as a lost line would be. With a delay, what the server says
        /// comes in that much later and up to half as much again, in order; the clock's answers do not, so
        /// that the two starts can be told to be the same moment.
        /// </summary>
        sealed class Line : IRemoteStream
        {
            readonly IRemoteStream real;
            readonly TaskCompletionSource<ServerMessage> cut = new TaskCompletionSource<ServerMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            readonly SemaphoreSlim any = new SemaphoreSlim(0);
            readonly ConcurrentQueue<Task<ServerMessage>> ready = new ConcurrentQueue<Task<ServerMessage>>();
            readonly System.Random random = new System.Random(1);
            readonly int delayMs;

            public Line(IRemoteStream real, int delayMs, CancellationToken cancel)
            {
                this.real = real;
                this.delayMs = delayMs;
                if (delayMs > 0) _ = Task.Run(() => PumpAsync(cancel));
            }

            async Task PumpAsync(CancellationToken cancel)
            {
                var before = Task.CompletedTask;
                while (true)
                {
                    var next = real.ReceiveAsync(cancel);
                    try { await next; } catch (Exception) { /* Whoever takes it is told. */ }
                    bool last = next.Status != TaskStatus.RanToCompletion || next.Result == null;
                    if (!last && next.Result.KindCase == ServerMessage.KindOneofCase.Clock) { ready.Enqueue(next); any.Release(); continue; }
                    before = LaterAsync(Task.WhenAll(before, Task.Delay(delayMs + random.Next(delayMs / 2))), next);
                    if (last) return;
                }
            }

            async Task LaterAsync(Task due, Task<ServerMessage> message) { await due; ready.Enqueue(message); any.Release(); }

            async Task<ServerMessage> TakeAsync(CancellationToken cancel)
            {
                if (delayMs == 0) return await real.ReceiveAsync(cancel);
                await any.WaitAsync(cancel);
                ready.TryDequeue(out var next);
                return await next;
            }

            public void Cut() => cut.TrySetException(new RemoteException("CONNECTION_LOST"));
            public Task SendAsync(ClientMessage message) => cut.Task.IsCompleted ? Task.CompletedTask : real.SendAsync(message);
            public async Task<ServerMessage> ReceiveAsync(CancellationToken cancel) => await await Task.WhenAny(cut.Task, TakeAsync(cancel));
            public void Dispose() => real.Dispose();
        }

        /// <summary>One of the two games: its session, and a play that strikes at times of its own.</summary>
        sealed class Player
        {
            public readonly RemoteSession Session;
            public readonly List<string> Notices = new List<string>();
            public readonly List<(double Ms, int Type)> Drum = new List<(double, int)>();
            public RemoteLink Playing;
            /// <summary>No connection can be made before then.</summary>
            public double DownUntil;
            Line line;
            readonly double every;

            public Player(string url, string token, Join join, double every, int delayMs = 0)
            {
                this.every = every;
                Session = new RemoteSession(new RemoteServices
                {
                    FindServer = _ => Task.FromResult((url, RemoteSession.Protocol)),
                    GameSession = (renew, _) => Task.FromResult(token),
                    OpenStream = (address, session, cancel) => GameTimeline.AudioNow < Volatile.Read(ref DownUntil)
                        ? throw new RemoteException("CONNECTION_LOST") : line = new Line(RemoteTransport.OpenGrpc(address, session, cancel), delayMs, cancel),
                }, join);
                Session.Noticed += notice => Notices.Add(notice.Code);
                Session.LoadBegan += match =>
                {
                    Playing = Session.Link;
                    Drum.Clear();
                };
            }

            public void Cut(double seconds)
            {
                Volatile.Write(ref DownUntil, GameTimeline.AudioNow + seconds);
                line.Cut();
            }

            /// <summary>A frame of the play from its lead-in on: a strike every so often, struck a little unevenly.</summary>
            public void Frame()
            {
                if (Playing?.SongZeroAt is not double zero || Playing.Abandoned) return;
                double now = Math.Min(GameTimeline.AudioNow - zero, SongSeconds) * 1000;
                if (now < -1000) return;
                while (Drum.Count * every < now) Drum.Add((Drum.Count * every + Drum.Count % 7 * 0.125, Drum.Count % 4));
                Playing.Report(Drum, now);
                if (now >= SongSeconds * 1000) Playing.Finish(new PlayResult { Score = Drum.Count * 100, Good = Drum.Count, IsClear = true, GaugePoints = 8000 }, now);
            }
        }

        Player first, second;

        IEnumerator Until(Func<bool> condition, string what, float seconds = 15)
        {
            var limit = Stopwatch.StartNew();
            while (!condition())
            {
                foreach (var player in new[] { first, second })
                {
                    if (player == null) continue;
                    player.Session.Update();
                    player.Frame();
                }
                if (limit.Elapsed.TotalSeconds > seconds)
                    Assert.Fail(what + " (" + string.Join("; ", new[] { first, second }.Where(p => p != null)
                        .Select(p => p.Session.Status + " " + p.Session.Phase + " " + p.Session.ClosedCode + " " + string.Join(",", p.Notices))) + ")");
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator ThreeSongsAgainstALocalServer()
        {
            string url = Environment.GetEnvironmentVariable(RemoteServices.ServerEnvironmentVariable);
            string tokens = Environment.GetEnvironmentVariable("OURTAIKO_DUO_TOKENS"), song = Environment.GetEnvironmentVariable("OURTAIKO_DUO_SONG");
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(tokens) || string.IsNullOrWhiteSpace(song))
                Assert.Ignore("No local server is named (OURTAIKO_DUO_URL, OURTAIKO_DUO_TOKENS, OURTAIKO_DUO_SONG).");
            var sessions = tokens.Split(',');
            var picked = song.Split('/');
            url = url.Trim().TrimEnd('/');
            try
            {
                first = new Player(url, sessions[0].Trim(), new Join { CreatePrivate = new CreatePrivate() }, 90, delayMs: 80);
                yield return Until(() => first.Session.Status == RemoteStatus.Connected, "The room was not opened");
                Assert.That(first.Session.Room.Code, Does.Match("^[0-9]{5}$"));
                Assert.That((first.Session.Phase, first.Session.LocalSeat, first.Session.Partner), Is.EqualTo((Phase.Waiting, 0, (Member)null)));

                second = new Player(url, sessions[1].Trim(), new Join { RoomCode = "00000" }, 70);
                yield return Until(() => second.Session.Status == RemoteStatus.Closed, "A room that is not was entered");
                Assert.That(second.Session.ClosedCode, Is.EqualTo("ROOM_NOT_FOUND"));
                second = new Player(url, sessions[1].Trim(), new Join { RoomCode = first.Session.Room.Code }, 70);
                yield return Until(() => second.Session.Phase == Phase.Select && first.Session.Phase == Phase.Select, "The two never met");
                Assert.That((second.Session.LocalSeat, first.Session.IsChooser, second.Session.IsChooser), Is.EqualTo((1, true, false)));
                Assert.That(first.Session.Partner.UserId, Is.EqualTo(second.Session.MyUserId).And.Not.Empty);

                var matches = new HashSet<string>();
                for (int round = 0; round < 3; round++)
                {
                    var chooser = round % 2 == 0 ? first : second;
                    Assert.That(chooser.Session.IsChooser, Is.True, "They choose in turns.");
                    if (round == 0)
                    {
                        chooser.Session.PickSong(picked[0], "ffffffffffffffffffffffffffffffff");
                        yield return Until(() => chooser.Notices.Contains("SONG_UNAVAILABLE"), "A song that is not was not turned down");
                        Assert.That(chooser.Session.IsPicking, Is.False);
                    }
                    chooser.Session.PickSong(picked[0], picked[1]);
                    yield return Until(() => first.Session.Phase == Phase.Setup && second.Session.Phase == Phase.Setup, "The song was not taken");
                    var chart = OnlineChart.From(Json.Parse(first.Session.Room.Song.ChartJson.ToStringUtf8()), "test");
                    Assert.That(chart.Id, Is.EqualTo(picked[1]));
                    int course = Array.FindLastIndex(chart.Difficulties, difficulty => difficulty != null);
                    first.Session.SetSetup(first.Session.SetupFor(chart, course, new PlayOptions { speed = 15 }), true);
                    second.Session.SetSetup(second.Session.SetupFor(chart, course, new PlayOptions { random = RandomMode.Kimagure }), true);
                    yield return Until(() => first.Session.Phase == Phase.Loading && second.Session.Phase == Phase.Loading, "The round did not load");
                    var links = new[] { first.Playing, second.Playing };
                    Assert.That((first.Session.Match.Seats[0].Options.Speed, first.Session.Match.Seats[1].Options.Random), Is.EqualTo((15, (int)RandomMode.Kimagure)));

                    links[0].Prepared("audio", Array.Empty<int>());
                    links[1].Prepared("audio", new[] { 1, 5, 6 });
                    yield return Until(() => links.All(link => link.PartnerFlipped != null), "What the other flipped never came");
                    Assert.That(links[0].PartnerFlipped, Is.EqualTo(new[] { 1, 5, 6 }));
                    // The second song's charts are not the same at first: the round falls back and is loaded again.
                    if (round == 1 && !matches.Contains("fell back"))
                    {
                        matches.Add("fell back");
                        links[0].Loaded("one", "two", 1);
                        links[1].Loaded("one", "other", 1);
                        yield return Until(() => links.All(link => link.Abandoned) && first.Session.Phase == Phase.Setup, "Different charts were let play");
                        Assert.That(first.Notices, Does.Contain("CHART_MISMATCH"));
                        first.Session.SetSetup(first.Session.Me.Setup, true);
                        second.Session.SetSetup(second.Session.Me.Setup, true);
                        yield return Until(() => first.Playing != links[0] && second.Playing != links[1], "The round did not load again");
                        links = new[] { first.Playing, second.Playing };
                        links[0].Prepared("audio", Array.Empty<int>());
                        links[1].Prepared("audio", Array.Empty<int>());
                        yield return Until(() => links.All(link => link.PartnerFlipped != null), "What the other flipped never came");
                    }
                    links[0].Loaded("one", "two", 1);
                    links[1].Loaded("one", "two", 0.5);
                    yield return Until(() => links.All(link => link.SongZeroAt != null), "No start was named");
                    Assert.That(links[0].SongZeroAt.Value, Is.EqualTo(links[1].SongZeroAt.Value).Within(0.005), "Both on one machine: the same moment.");
                    foreach (var link in links) link.AnswerStart(link.SongZeroAt - GameTimeline.AudioNow > 1);
                    yield return Until(() => links.All(link => link.MatchId != null), "The start was not agreed on");
                    Assert.That(links[0].MatchId, Does.Match("^[0-9a-f]{32}$").And.EqualTo(links[1].MatchId));
                    Assert.That(matches.Add(links[0].MatchId), Is.True, "Each play is a new match.");

                    // Into the second song one line is cut for a while, and in the third the other's across its end.
                    double cutAt = round == 1 ? 1 : 3;
                    yield return Until(() => GameTimeline.AudioNow > links[0].SongZeroAt + cutAt, "The song did not go on");
                    var cut = round == 1 ? first : round == 2 ? second : null;
                    cut?.Cut(2.5);
                    if (cut != null)
                    {
                        yield return Until(() => (cut == first ? links[1] : links[0]).PartnerState == RemotePartnerState.Reconnecting, "The other was not told");
                        Assert.That(cut.Session.Status, Is.EqualTo(RemoteStatus.Reconnecting));
                    }
                    yield return Until(() => links.All(link => link.PartnerState == RemotePartnerState.Finished && link.Partner.IsWhole && link.IsFinishAcknowledged), "The ends did not come");
                    Assert.That(links[0].Partner.Inputs, Is.EqualTo(second.Drum));
                    Assert.That(links[1].Partner.Inputs, Is.EqualTo(first.Drum));
                    Assert.That((links[0].PartnerStats.Score, links[1].PartnerStats.Score), Is.EqualTo((second.Drum.Count * 100, first.Drum.Count * 100)));
                    foreach (var link in links) TestContext.WriteLine("Song " + (round + 1) + ": " + link.Delay);
                    Assert.That(links[0].Delay.Ms, Is.InRange(114, 200), "What the slowed line takes, whatever the song before lost.");
                    Assert.That(links[1].Delay.Ms, Is.LessThan(links[0].Delay.Ms));

                    yield return Until(() => first.Session.Phase == Phase.Result && second.Session.Phase == Phase.Result, "No result");
                    first.Session.Again(true);
                    second.Session.Again(true);
                    yield return Until(() => first.Session.Phase == Phase.Select && second.Session.Phase == Phase.Select, "The next song did not begin");
                }
                Assert.That(first.Session.Room.Completed, Is.EqualTo(3));

                second.Session.Leave();
                yield return Until(() => first.Session.Status == RemoteStatus.Closed && second.Session.Status == RemoteStatus.Closed, "The room stayed open");
                Assert.That((first.Session.ClosedCode, second.Session.ClosedCode), Is.EqualTo(("PARTNER_LEFT", "LEFT")));
            }
            finally
            {
                first?.Session.Dispose();
                second?.Session.Dispose();
            }
        }

        // ---------------------------------------------------------------- the game itself

        /// <summary>
        /// A partner that is not a game: OurTaikoNet's duo-smoke, a process of its own, ended by leaving the room as
        /// a player would. What it writes is kept: the number of its room, the songs it began.
        /// </summary>
        sealed class SmokePartner : IDisposable
        {
            readonly Process process;
            readonly List<string> lines = new List<string>();

            public SmokePartner(string arguments)
            {
                string site = Environment.GetEnvironmentVariable("OURTAIKO_DUO_SITE").Trim(), song = Environment.GetEnvironmentVariable("OURTAIKO_DUO_SONG").Trim();
                process = new Process
                {
                    StartInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("OURTAIKO_DUO_PARTNER"),
                        "-site " + site + " -do partner -song " + song + " " + arguments + " " + Environment.GetEnvironmentVariable("OURTAIKO_DUO_PARTNER_ARGS"))
                    { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true },
                };
                DataReceivedEventHandler keep = (_, line) => { if (line.Data != null) lock (lines) lines.Add(line.Data); };
                process.OutputDataReceived += keep;
                process.ErrorDataReceived += keep;
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }

            string Find(string pattern) { lock (lines) return lines.Select(line => System.Text.RegularExpressions.Regex.Match(line, pattern)).LastOrDefault(m => m.Success)?.Groups[1].Value; }
            public bool Said(string text) { lock (lines) return lines.Any(line => line.Contains(text)); }
            public string RoomCode => Find("# room ([0-9]{5})");
            /// <summary>How many strikes the song it began last has.</summary>
            public int Strikes => int.Parse(Find(@"begins in .*: ([0-9]+) strikes") ?? "-1");
            public string Match => Find("# match ([0-9a-f]{32}) begins");
            /// <summary>What it says of itself; the messages are on its own output.</summary>
            public override string ToString() { lock (lines) return string.Join("\n", lines.Where(line => line.Contains("# ") && !line.Contains("->") && !line.Contains("<-") || line.StartsWith("duo-smoke"))); }

            public void Dispose()
            {
                try
                {
                    if (!process.HasExited) Process.Start("/bin/kill", "-INT " + process.Id)?.WaitForExit();
                    if (!process.WaitForExit(3000)) process.Kill();
                }
                finally { process.Dispose(); }
            }
        }

        string[] picked;
        RemoteServices services;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editorBehavior;
        Keyboard keyboard;
        SmokePartner partner;
        /// <summary>The game's own connection as it is now, and until when no other can be made.</summary>
        Line line;
        double downUntil;

        /// <summary>
        /// The game in Entry, signed in as the first of the two players at the local site, over a cache and scores of
        /// the test's own.
        /// </summary>
        IEnumerator OpenGame()
        {
            string site = Environment.GetEnvironmentVariable("OURTAIKO_DUO_SITE"), tokens = Environment.GetEnvironmentVariable("OURTAIKO_DUO_TOKENS");
            string song = Environment.GetEnvironmentVariable("OURTAIKO_DUO_SONG");
            if (new[] { site, tokens, song, Environment.GetEnvironmentVariable("OURTAIKO_DUO_PARTNER") }.Any(string.IsNullOrWhiteSpace))
                Assert.Ignore("No local site is named (OURTAIKO_DUO_SITE, OURTAIKO_DUO_TOKENS, OURTAIKO_DUO_SONG, OURTAIKO_DUO_PARTNER).");
            picked = song.Trim().Split('/');
            services = RemoteSession.Services;
            var input = InputSystem.settings;
            background = input.backgroundBehavior;
            editorBehavior = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("RemoteLiveKeyboard");
            keyboard.MakeCurrent();
            var settings = SettingManager.EnsureInstance().Settings.Clone();
            settings.general.remoteTwoPlayer = true;
            SettingManager.EnsureInstance().UseUnsaved(settings);
            yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            yield return null;
            TestData.Use();
            var online = OnlineManager.Instance;
            online.UseUnsavedSite(TestData.OnlineCache, site.Trim().TrimEnd('/'), ("Fanmade", "https://fanmade.example", "fanmade"), ("Database", "https://database.example", "official"));
            string files = site.Trim().TrimEnd('/') + "/api/v2/files/";
            Distribution.Use(ServerConfig.Site, new FileRoot(files, files));
            online.UseProfiles(new ProfileCenter(site.Trim().TrimEnd('/')));
            yield return TestData.Connect();
            // The development session is no account's of the account center: it is given to the seat as it is.
            var use = typeof(OnlineEndpoint).GetMethod("UseAccount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            foreach (var endpoint in online.Client.Endpoints) use.Invoke(endpoint, new object[] { 0, new GameSession(tokens.Split(',')[0].Trim(), null), "dev", "Dev" });
            downUntil = 0;
            RemoteSession.Services = new RemoteServices
            {
                OpenStream = (address, session, cancel) => GameTimeline.AudioNow < Volatile.Read(ref downUntil)
                    ? throw new RemoteException("CONNECTION_LOST") : line = new Line(RemoteTransport.OpenGrpc(address, session, cancel), 0, cancel),
            };
            SceneSwitcher.Instance.SwitchScene(SceneSwitcher.RemoteRoomScene);
            yield return In(SceneSwitcher.RemoteRoomScene);
        }

        [TearDown]
        public void CloseGame()
        {
            if (keyboard == null) return;
            RemoteSession.Current?.Dispose();
            RemoteSession.Forget();
            RemoteSession.Services = services;
            if (partner != null) TestContext.WriteLine(partner.ToString());
            partner?.Dispose();
            partner = null;
            TestData.UseServers();
            TestData.Restore();
            InputSystem.RemoveDevice(keyboard);
            keyboard = null;
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = editorBehavior;
        }

        static RemoteRoomScene Room => UnityEngine.Object.FindAnyObjectByType<RemoteRoomScene>();
        static IEnumerator In(string scene, float seconds = 40) => Waits.Until(() => SceneSwitcher.CurrentScene == scene && !SceneSwitcher.Instance.IsInputBlocked,
            () => "In " + SceneSwitcher.CurrentScene + ", not " + scene + "; " + RemoteDirector.Instance?.Failure + " " + RemoteSession.Current?.ClosedCode, seconds);
        static IEnumerator Shows(RemoteView view) => Waits.Until(() => Room != null && Room.Shown == view && !SceneSwitcher.Instance.IsInputBlocked,
            () => "The room shows " + Room?.Shown + " " + Room?.Message, 40);
        static void Shoot(string name) => TestCapture.Capture("RemoteLive" + name + ".png", 1920, 1080, null, null, RemoteDirector.Instance.GetComponent<Canvas>());

        /// <summary>How the two find one another; the one who is there first is 1P.</summary>
        public enum Meeting { QuickFirst, QuickSecond, OwnRoom, TheirRoom }

        IEnumerator Meet(Meeting how, string arguments = "")
        {
            switch (how)
            {
                case Meeting.QuickFirst:
                    Room.Press("quick");
                    yield return Shows(RemoteView.Waiting);
                    partner = new SmokePartner(arguments);
                    break;
                case Meeting.QuickSecond:
                    partner = new SmokePartner(arguments);
                    yield return Waits.Until(() => partner.Said("\"phase\":\"WAITING\""), () => partner.ToString(), 10);
                    Room.Press("quick");
                    break;
                case Meeting.OwnRoom:
                    Room.Press("create");
                    yield return Shows(RemoteView.Waiting);
                    partner = new SmokePartner("-room " + RemoteSession.Current.Room.Code + " " + arguments);
                    break;
                case Meeting.TheirRoom:
                    partner = new SmokePartner("-open " + arguments);
                    yield return Waits.Until(() => partner.RoomCode != null, () => partner.ToString(), 10);
                    Room.Press("join");
                    yield return Shows(RemoteView.Code);
                    foreach (char digit in partner.RoomCode) Room.Press("key:" + digit);
                    Room.Press("key:ok");
                    break;
            }
            yield return Waits.Until(() => RemoteSession.Current?.Partner != null, () => "Nobody came: " + partner, 20);
            Assert.That(RemoteSession.Current.LocalSeat, Is.EqualTo(how == Meeting.QuickFirst || how == Meeting.OwnRoom ? 0 : 1));
        }

        /// <summary>From the choosing of a song to its lanes; whoever's turn it is picks it.</summary>
        IEnumerator BeginSong(string picture)
        {
            yield return Waits.Until(() => RemoteSession.Current.Phase == Phase.Select || RemoteSession.Current.Phase == Phase.Setup, seconds: 20);
            if (RemoteSession.Current.IsChooser && RemoteSession.Current.Phase == Phase.Select)
            {
                yield return In(SceneSwitcher.SongSelectScene);
                RemoteSession.Current.PickSong(picked[0], picked[1]);
            }
            yield return Shows(RemoteView.Setup);
            Assert.That(RemoteDirector.Instance.Song().onlineChart.Id, Is.EqualTo(picked[1]));
            yield return null;
            Shoot(picture + "Setup");
            Room.Press("ready");
            yield return In(SceneSwitcher.DoublePlayScene);
        }

        /// <summary>
        /// The song played well: every note struck as it comes to the circle, and drumrolls and balloons ten
        /// times a second. `watch` sees every frame.
        /// </summary>
        IEnumerator PlaySong(Action<PlayScene> watch = null)
        {
            var play = UnityEngine.Object.FindAnyObjectByType<PlayScene>();
            var own = play.Remote.Own;
            var notes = own.Session.Chart.Notes;
            yield return Waits.Until(() => own.RenderedTime < 0);
            int next = 0;
            double struckAt = double.NegativeInfinity, pressedAt = 0;
            bool down = false;
            var limit = Stopwatch.StartNew();
            while (SceneSwitcher.CurrentScene == SceneSwitcher.DoublePlayScene && !play.IsFinished)
            {
                Assert.That(limit.Elapsed.TotalSeconds, Is.LessThan(120), "The song does not end.");
                double time = own.RenderedTime, now = GameTimeline.InputNow;
                while (next < notes.Count && notes[next].IsLong && time >= notes[next].EndTime) next++;
                var note = next < notes.Count ? notes[next] : null;
                if (down) { InputSystem.QueueStateEvent(keyboard, new KeyboardState(), pressedAt += 0.001); down = false; }
                else if (note != null && time >= note.Time && (!note.IsLong || time - struckAt >= 0.1))
                {
                    // Struck when the note was there, not when a slow frame (a picture is taken) comes to it.
                    pressedAt = Math.Max(pressedAt + 0.001, now - (note.IsLong ? 0 : time - note.Time));
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(note.IsLong || note.Kind is NoteKind.Don or NoteKind.BigDon ? Key.F : Key.D), pressedAt);
                    struckAt = time;
                    down = true;
                    if (!note.IsLong) next++;
                }
                watch?.Invoke(play);
                yield return null;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(), GameTimeline.InputNow);
            yield return In(SceneSwitcher.ResultScene, 60);
        }

        /// <summary>
        /// The own result is what was struck whatever the line did, and has gone to the site once; `whole`: so has all
        /// the partner struck come here.
        /// </summary>
        IEnumerator Ended(string picture, bool whole = true)
        {
            var result = UnityEngine.Object.FindAnyObjectByType<ResultScene>();
            var outcome = SceneSwitcher.Instance.RemoteOutcome;
            var online = OnlineManager.Instance;
            if (whole) yield return Waits.Until(() => outcome.Recounted != null && !result.RemoteAllText.Contains(RemoteText.Get("result.waiting")), "The partner's result did not come.");
            yield return null;
            Shoot(picture + "Result");
            yield return Waits.Until(() => online.Client.Endpoints.All(e => online.Client.PendingCount(e) == 0), () => "Not sent: " + online.Client.Status, 20);
            Assert.That(online.Client.Status, Does.EndWith("score uploaded"));
            var record = outcome.OwnRecord;
            var chart = outcome.Match.Seats[outcome.Match.LocalSeat];
            TestContext.WriteLine(picture + " " + (outcome.Match.LocalSeat + 1) + "P " + chart.Course + ", match " + outcome.MatchId + ": " + outcome.Own.Good + "/" + outcome.Own.Ok + "/" + outcome.Own.Bad
                + ", " + outcome.Own.Rolls + " rolls, " + record.Inputs.Count + " inputs; the partner struck " + partner.Strikes + ", here " + outcome.Match.Link.Partner.Inputs.Count
                + (outcome.Recounted == null ? "" : ", counted " + outcome.Recounted.Good + "/" + outcome.Recounted.Ok + "/" + outcome.Recounted.Bad) + "; " + online.Client.Status);
            Assert.That((outcome.Own.Bad, outcome.Own.Ok), Is.EqualTo((0, 0)), "The own judging is nothing of the line's.");
            Assert.That(outcome.Own.Good, Is.Positive);
            Assert.That(outcome.MatchId, Is.EqualTo(partner.Match));
            if (whole) Assert.That(outcome.Match.Link.Partner.Inputs.Count, Is.EqualTo(partner.Strikes));
        }

        static void PressResult(string control)
        {
            var result = UnityEngine.Object.FindAnyObjectByType<ResultScene>();
            result.PressRemote(control);
            if (result.Rating != null && result.Rating.IsOpen) result.Rating.Choose(ChartRatingPrompt.Skip);
        }

        /// <summary>
        /// The game itself, screen by screen, with a partner that is not one: they meet, take turns to pick, download
        /// and play, see both results and go on to the next song. It needs besides the server
        /// <code>
        ///   OURTAIKO_DUO_SITE          the site beside it, e.g. http://127.0.0.1:8090, whose files of the song are there
        ///   OURTAIKO_DUO_PARTNER       the partner, built: go build -o /tmp/duo-smoke ./tools/duo-smoke
        ///   OURTAIKO_DUO_PARTNER_ARGS  what else it is told, e.g. -course Hard -record record.json; may be left out
        /// </code>
        /// and for the tests of bad lines a song of half a minute or more.
        /// </summary>
        [UnityTest]
        public IEnumerator SongAfterSongWithAPartnerOnALocalServer([Values] Meeting how)
        {
            yield return OpenGame();
            yield return Meet(how);
            for (int song = 0; song < (how == Meeting.QuickFirst ? 3 : 2); song++)
            {
                string picture = how.ToString() + song;
                yield return Waits.Until(() => RemoteSession.Current.Phase == Phase.Select || RemoteSession.Current.Phase == Phase.Setup, seconds: 20);
                Assert.That(RemoteSession.Current.IsChooser, Is.EqualTo(RemoteSession.Current.LocalSeat == song % 2), "They pick in turns, 1P first.");
                yield return BeginSong(picture);
                bool shot = false;
                yield return PlaySong(play =>
                {
                    if (shot || play.SongTime < 4) return;
                    shot = true;
                    Shoot(picture + "Play");
                });
                yield return Ended(picture);
                if (song == 0) { var worn = RemoteDirector.Instance.Partner; TestContext.WriteLine("The partner wears " + worn.Don.cos + " and " + worn.Player.title + ", dan " + worn.Player.HasDan); }
                if (song < (how == Meeting.QuickFirst ? 2 : 1)) PressResult("again");
            }
            // Leaving a partner is asked twice.
            PressResult("leave");
            PressResult("leave");
            yield return In(SceneSwitcher.EntryScene);
            yield return Waits.Until(() => RemoteSession.Current == null || RemoteSession.Current.Status == RemoteStatus.Closed, seconds: 10);
        }

        /// <summary>The partner's line is slow, uneven and loses things, and is gone for a while: their strikes all come, late.</summary>
        [UnityTest]
        public IEnumerator APartnerOnABadLine()
        {
            yield return OpenGame();
            yield return Meet(Meeting.OwnRoom, "-delay 120ms -jitter 150ms -loss 0.05 -cut 8s -cut-for 5s");
            yield return BeginSong("BadLine");
            var seen = new List<string>();
            yield return PlaySong(play =>
            {
                var link = play.Remote.Match.Link;
                string now = link.PartnerState + " '" + play.Remote.Hud.Notice + "'";
                if (seen.Count > 0 && seen[seen.Count - 1].EndsWith(now)) return;
                seen.Add(play.SongTime.ToString("0.0") + " s: " + now);
                if (link.PartnerState == RemotePartnerState.Reconnecting) Shoot("BadLineAway");
            });
            TestContext.WriteLine(string.Join("; ", seen) + "; " + ((RemoteLink)SceneSwitcher.Instance.RemoteOutcome.Match.Link).Delay);
            Assert.That(seen.Count(s => s.Contains("Reconnecting")), Is.EqualTo(1));
            Assert.That(seen.FindIndex(s => s.Contains("Playing ''")), Is.Zero);
            Assert.That(seen.Skip(1).Any(s => s.Contains("Playing ''")), Is.True, "The notice stays.");
            yield return Ended("BadLine");
        }

        /// <summary>The own line is lost in the song: for less than the place is kept, and for more. The song goes on as if nothing were.</summary>
        [UnityTest]
        public IEnumerator TheOwnLineLostInTheSong([Values(5, 20)] int seconds)
        {
            yield return OpenGame();
            yield return Meet(Meeting.QuickSecond);
            yield return BeginSong("Cut" + seconds);
            var session = RemoteSession.Current;
            var seen = new List<string>();
            bool cut = false, back = false;
            yield return PlaySong(play =>
            {
                if (!cut && play.SongTime >= 6)
                {
                    cut = true;
                    Volatile.Write(ref downUntil, GameTimeline.AudioNow + seconds);
                    line.Cut();
                }
                var link = play.Remote.Match.Link;
                string now = session.Status + ", notice '" + play.Remote.Hud.Notice + "', toast '" + RemoteDirector.Instance.ToastText + "'";
                if (seen.Count > 0 && seen[seen.Count - 1].EndsWith("| " + now)) return;
                seen.Add(play.SongTime.ToString("0.0") + " s, " + link.Partner.Inputs.Count + " strikes | " + now);
                Shoot("Cut" + seconds + "-" + seen.Count);
                if (cut && session.Status == RemoteStatus.Connected) back = true;
            });
            TestContext.WriteLine(string.Join("\n", seen));
            Assert.That((cut, back), Is.EqualTo((true, seconds < 15)));
            string Notice(string key) => "notice '" + (key == null ? "" : L10n.Get("Play", key)) + "'";
            Assert.That(seen[1], Does.Contain(Notice("remote.reconnecting")), "Nothing says that this player is cut off.");
            Assert.That(seen[seen.Count - 1], Does.Contain(Notice(seconds < 15 ? null : "remote.lost")));
            Assert.That(session.ClosedCode ?? "", Is.EqualTo(seconds < 15 ? "" : "CONNECTION_LOST"));
            yield return Ended("Cut" + seconds, whole: seconds < 15);
        }
    }
}

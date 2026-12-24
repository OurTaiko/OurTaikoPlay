using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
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
    /// World mode from Entry's board to the scores on the site, with nothing pretended: OurTaikoNet, its cmd/world and
    /// the account center run on this machine, the players sign in with accounts, the songs are downloaded, and the
    /// scores are read back from the site's database. The game under test is the screens and a keyboard; the players
    /// beside it are games without a picture (WorldCompanion) and tools/world-sim. Skipped unless the environment
    /// names all of it:
    /// <code>
    ///   OURTAIKO_E2E_SITE      e.g. http://127.0.0.1:18091
    ///   OURTAIKO_E2E_CENTER    the account center it signs in at
    ///   OURTAIKO_E2E_ACCOUNTS  a file with three accounts: [{"username", "password"}, …]
    ///   OURTAIKO_E2E_SONGS     two of its fanmade charts' ids with an audio, separated by a comma: one of a minute or
    ///                          more, a short one; both with Oni and Hard
    ///   OURTAIKO_E2E_STACK     a program that is told "start world", "stop world", "sim PLAYERS SECONDS", "stop sim",
    ///                          and "scores", which prints the site's scores, newest first, a JSON object a line
    /// </code>
    /// All of it on loopback addresses. Tools/world-e2e/stack.sh makes such a stack and prints these variables.
    ///
    /// Not in Finished/: it needs those servers; without them the test is skipped.
    /// </summary>
    public sealed class WorldSiteLiveTests
    {
        string site, center, stack, longSong, shortSong;
        JArray accounts;
        Keyboard keyboard;
        double clock;
        LocalWire wire;
        readonly List<WorldCompanion> companions = new List<WorldCompanion>();
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editorBehavior;
        string test;
        int pictures;

        static WorldLobbyScene Lobby => Object.FindAnyObjectByType<WorldLobbyScene>();
        static RemoteRoomScene Room => Object.FindAnyObjectByType<RemoteRoomScene>();
        static ResultScene Result => Object.FindAnyObjectByType<ResultScene>();
        static WorldSession Hall => WorldSession.Current;

        // ---------------------------------------------------------------- the servers

        static string Setting(string name) => Environment.GetEnvironmentVariable("OURTAIKO_E2E_" + name)?.Trim() ?? "";

        /// <summary>Tells the stack to do something, and waits for it.</summary>
        IEnumerator Tell(string what, List<string> said = null)
        {
            var telling = Task.Run(() =>
            {
                using var process = Process.Start(new ProcessStartInfo(stack, what) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true });
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 ? output : throw new InvalidOperationException(what + " failed: " + process.ExitCode);
            });
            yield return Until(() => telling.IsCompleted, "The stack does not " + what, 30);
            foreach (string line in telling.Result.Split('\n')) if (line.Length > 0) said?.Add(line);
        }

        /// <summary>The newest scores as the site has them.</summary>
        IEnumerator ReadScores(List<JObject> scores)
        {
            var lines = new List<string>();
            yield return Tell("scores", lines);
            scores.Clear();
            scores.AddRange(lines.Select(JObject.Parse));
        }

        static void AssertStored(JObject stored, string player, PlayResult played, string what)
            => Assert.That(((string)stored["user_id"], (int)stored["good"], (int)stored["ok"], (int)stored["bad"], (int)stored["score"], (int)stored["max_combo"], (int)stored["drumroll"]),
                Is.EqualTo((player, played.Good, played.Ok, played.Bad, played.Score, played.MaxCombo, played.Rolls)), what + ": " + stored);

        // ---------------------------------------------------------------- the game

        IEnumerator Until(Func<bool> condition, Func<string> message, float seconds = 25)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (true)
            {
                foreach (var companion in companions) companion.Update();
                if (condition()) yield break;
                if (Time.realtimeSinceStartupAsDouble > deadline) Assert.Fail(message() + Now());
                yield return null;
            }
        }

        IEnumerator Until(Func<bool> condition, string message, float seconds = 25) => Until(condition, () => message, seconds);
        IEnumerator For(float seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            return Until(() => Time.realtimeSinceStartupAsDouble >= until, "", seconds + 5);
        }

        string Now() => " (in " + SceneSwitcher.CurrentScene + "; hall " + Hall?.Status + " " + Hall?.ClosedCode + ", shows " + Lobby?.Shown + "; seat " + RemoteSession.Current?.Status + " " + RemoteSession.Current?.Phase
            + " " + RemoteSession.Current?.ClosedCode + ", " + RemoteDirector.Instance?.ToastText + "; " + string.Join("; ", companions) + ")";

        IEnumerator In(string scene, float seconds = 40)
            => Until(() => SceneSwitcher.CurrentScene == scene && !SceneSwitcher.Instance.IsInputBlocked, "Not in " + scene, seconds);
        IEnumerator Shows(HallPanel panel, float seconds = 20)
            => Until(() => Lobby != null && Lobby.Shown == panel && !SceneSwitcher.Instance.IsInputBlocked, "The hall does not show " + panel, seconds);

        void Hold(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys), clock = Math.Max(clock + 0.001, GameTimeline.InputNow));
        IEnumerator Press(params Key[] keys) { Hold(keys); yield return null; Hold(); yield return null; }

        string Picture(string name) => "WorldSite" + test + (++pictures).ToString("00") + name + ".png";
        IEnumerator ShootHall(string name) => HallPicture.Take(Picture(name));
        void Shoot(string name) => TestCapture.Capture(Picture(name), 1920, 1080, null, null, RemoteDirector.Ensure().GetComponent<Canvas>());
        static void Say(string line) { TestContext.WriteLine(line); File.AppendAllText("TestResults/world-site.txt", DateTime.Now.ToString("HH:mm:ss ") + line + "\n"); }
        static string Spread(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(value => value).ToList();
            return sorted.Count == 0 ? "none" : sorted[sorted.Count / 2].ToString("0") + " (median) / " + sorted[(int)(sorted.Count * 0.95)].ToString("0") + " (95th) / " + sorted[^1].ToString("0") + " (longest), of " + sorted.Count;
        }

        /// <summary>The game signed in as the first account, in Entry, over a cache and scores of the test's own.</summary>
        IEnumerator Open(string name)
        {
            (site, center, stack) = (Setting("SITE").TrimEnd('/'), Setting("CENTER").TrimEnd('/'), Setting("STACK"));
            if (site.Length == 0 || center.Length == 0 || stack.Length == 0 || Setting("ACCOUNTS").Length == 0 || Setting("SONGS").Length == 0)
                Assert.Ignore("No local site is named (OURTAIKO_E2E_SITE, …_CENTER, …_ACCOUNTS, …_SONGS, …_STACK).");
            Assert.That(new Uri(site).IsLoopback && new Uri(center).IsLoopback, Is.True, "Only against servers on this machine.");
            accounts = JArray.Parse(File.ReadAllText(Setting("ACCOUNTS")));
            (longSong, shortSong) = (Setting("SONGS").Split(',')[0], Setting("SONGS").Split(',')[1]);
            (test, pictures) = (name, 0);
            var input = InputSystem.settings;
            background = input.backgroundBehavior;
            editorBehavior = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("WorldSiteKeyboard");
            keyboard.MakeCurrent();
            clock = InputState.currentTime;
            TestData.Use();
            var settings = SettingManager.Instance.Settings.Clone();
            settings.general.worldMode = true;
            SettingManager.Instance.UseUnsaved(settings);
            var online = OnlineManager.Instance;
            online.UseUnsavedSite(TestData.OnlineCache, site, ("Fanmade", "https://fanmade.example", "fanmade"), ("Database", "https://database.example", "official"));
            string files = site + "/api/v2/files/";
            Distribution.Use(ServerConfig.Site, new FileRoot(files, files));
            online.UseAccounts(new AccountStore(null, "test"), new AccountCenter(center));
            online.UseProfiles(new ProfileCenter(site));
            yield return TestData.Connect((string)accounts[0]["username"], (string)accounts[0]["password"]);
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
            // The line is the game's own but for one that can be cut on the way.
            WorldSession.Services = new WorldServices { Open = address => new WorldTransport((wire = new LocalWire(address)).Url) };
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (keyboard == null) yield break;
            // A word to the server: who only vanishes keeps their seat for a while.
            var leaving = companions.Select(companion => companion.Hall).Append(Hall).Where(hall => hall is { Status: WorldStatus.Connected }).ToList();
            foreach (var hall in leaving) hall.Leave();
            double deadline = Time.realtimeSinceStartupAsDouble + 3;
            while (leaving.Any(hall => hall.Status != WorldStatus.Closed) && Time.realtimeSinceStartupAsDouble < deadline) { foreach (var hall in leaving) hall.Update(); yield return null; }
            WorldSession.Current?.Dispose(); WorldSession.Forget();
            RemoteSession.Current?.Dispose(); RemoteSession.Forget();
            WorldSession.Services = new WorldServices();
            foreach (var companion in companions) companion.Dispose();
            companions.Clear();
            wire?.Dispose();
            wire = null;
            yield return Tell("stop sim");
            if (RemoteDirector.Instance != null) Object.Destroy(RemoteDirector.Instance.gameObject);
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            var previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("WorldSiteTearDown" + test));
            yield return SceneManager.UnloadSceneAsync(previous);
            TestData.UseServers();
            TestData.Restore();
            InputSystem.RemoveDevice(keyboard);
            keyboard = null;
            InputSystem.settings.backgroundBehavior = background;
            InputSystem.settings.editorInputBehaviorInPlayMode = editorBehavior;
        }

        IEnumerator Come(int account)
        {
            var coming = WorldCompanion.ComeAsync(site, center, (string)accounts[account]["username"], (string)accounts[account]["password"]);
            yield return Until(() => coming.IsCompleted, "Nobody came", 20);
            companions.Add(coming.GetAwaiter().GetResult());
            yield return Until(() => companions[^1].Hall.IsClockReady, "They are not in the hall", 20);
        }

        /// <summary>Straight into the hall, by a player who has been told who sees them.</summary>
        IEnumerator OpenHall()
        {
            var settings = SettingManager.Instance.Settings.Clone();
            settings.general.worldTold = true;
            SettingManager.Instance.UseUnsaved(settings);
            SceneSwitcher.Instance.SwitchScene(SceneSwitcher.WorldScene);
            yield return Shows(HallPanel.None);
            yield return Until(() => Hall.IsClockReady, "No clock");
        }

        /// <summary>On foot to a cabinet, and its panel open.</summary>
        IEnumerator GoTo(int cabinet)
        {
            Lobby.Go(cabinet);
            yield return Shows(HallPanel.Cabinet, 30);
            Assert.That(Lobby.Cabinet, Is.EqualTo(cabinet));
        }

        static bool IsFree(int cabinet) => Hall.Cabinet((uint)cabinet) is { State: CabinetState.Idle } known && known.Queue.Count == 0;

        /// <summary>By the wheel to one of the site's songs, and don.</summary>
        IEnumerator PickSong(string id)
        {
            yield return In(SceneSwitcher.SongSelectScene);
            var wheel = SongSelectManager.Instance;
            int At() => wheel.Items.ToList().FindIndex(item => item.Kind == SongSelectManager.ItemKind.Song && item.Song.onlineChart?.Id == id);
            for (int folder = 0; At() < 0; folder++)
            {
                Assert.That(folder, Is.LessThan(wheel.Items.Count), "The song is in no folder.");
                if (wheel.Items[folder].Kind != SongSelectManager.ItemKind.Folder) continue;
                wheel.OpenFolderAt(folder);
                yield return For(.4f);
            }
            for (int steps = 0; wheel.Focused != At() && steps < 60; steps++)
            {
                if (At() > wheel.Focused) wheel.Right(); else wheel.Left();
                yield return For(.25f);
            }
            yield return For(1);
            Shoot("Pick");
            wheel.Confirm();
            yield return In(SceneSwitcher.RemoteRoomScene);
            yield return Until(() => Room.Shown == RemoteView.Setup, "No setup");
            Assert.That(RemoteDirector.Instance.Song().onlineChart.Id, Is.EqualTo(id));
        }

        /// <summary>Ready, and the song played to its end on the keyboard; the result is up afterwards.</summary>
        IEnumerator PlaySong(string scene, Action<PlayScene> watch = null)
        {
            yield return null;
            Shoot("Setup");
            Room.Press("ready");
            yield return In(scene);
            bool shot = false;
            yield return KeyboardDrummer.Play(keyboard, scene, 150, play =>
            {
                foreach (var companion in companions) companion.Update();
                watch?.Invoke(play);
                if (shot || play.SongTime < 6) return;
                shot = true;
                Shoot("Play");
            });
            yield return In(SceneSwitcher.ResultScene, 60);
        }

        /// <summary>The own score, sent by the game, as the site stored it.</summary>
        IEnumerator Uploaded(PlayResult played, List<JObject> scores)
        {
            var online = OnlineManager.Instance;
            yield return Until(() => online.Client.Endpoints.All(e => online.Client.PendingCount(e) == 0), () => "Not sent: " + online.Client.Status, 20);
            Assert.That(online.Client.Status, Does.EndWith("score uploaded"));
            yield return ReadScores(scores);
            AssertStored(scores.First(score => (string)score["user_id"] == Hall.MyUserId), Hall.MyUserId, played, "The game's score");
        }

        /// <summary>Out of the usual result, past what they thought of the chart.</summary>
        IEnumerator LeaveResult()
        {
            var result = Result;
            yield return Until(() =>
            {
                if (result.Rating != null && result.Rating.IsOpen) result.Rating.Choose(ChartRatingPrompt.Skip); else result.Don();
                return result.IsLeaving;
            }, "The result was not left", 20);
        }

        /// <summary>Back in the hall, beside the cabinet, where the server and the others have the player too.</summary>
        IEnumerator BackBeside(int cabinet, int seat = 1)
        {
            yield return In(SceneSwitcher.WorldScene);
            yield return Shows(HallPanel.None);
            yield return Until(() => Hall.Me.CabinetId == 0 && RemoteSession.Current == null, "Still at the cabinet", 10);
            yield return For(1);
            var beside = new Vector3(HallPlan.Stand(cabinet, seat).x, 0, HallPlan.Off(cabinet).z);
            Assert.That(Vector3.Distance(Lobby.walker.Position, beside), Is.LessThan(0.3f), "The player is at " + Lobby.walker.Position + ", not at " + beside);
            foreach (var companion in companions)
            {
                var seen = companion.Hall.Players[Hall.MyUserId].PoseAt(companion.Hall.Now);
                Assert.That(Vector2.Distance(new Vector2(seen.X, seen.Z), new Vector2(beside.x, beside.z)), Is.LessThan(0.3f), "They are seen at " + seen);
            }
        }

        // ---------------------------------------------------------------- 1, 2

        /// <summary>
        /// In by Entry's board among others who walk and play; alone at a cabinet, two songs of the site, whose scores
        /// are on it afterwards; and back beside the cabinet. The second song is seen by somebody else, and how long
        /// a press takes to their picture is measured.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator TwoSongsAloneFromEntryAndBack()
        {
            yield return Open("Solo");
            yield return Tell("sim 3 900");
            yield return Come(1);
            var other = companions[0];
            yield return For(.5f);
            var entry = Object.FindAnyObjectByType<EntryScene>();
            entry.Don();
            yield return Until(() => entry.Flow.IsModeReady(entry.Now), "No modes", 5);
            yield return For(1);
            int board = Array.FindIndex(entry.Modes, mode => mode.Scene == SceneSwitcher.WorldScene);
            Assert.That(board, Is.Positive);
            entry.Ka(board);
            yield return For(.8f);
            TestCapture.Capture(Picture("Entry"));
            entry.Don();
            yield return Shows(HallPanel.Intro, 30);
            yield return Press(Key.Enter);
            yield return Shows(HallPanel.None);
            yield return Until(() => Hall.Players.Count == 5, () => "Not everybody is seen: " + Hall.Players.Count, 15);
            yield return For(4);
            Say("In the hall: " + string.Join(", ", Hall.Players.Values.Select(player => player.Nickname)));
            Assert.That(Object.FindObjectsByType<HallPerson>(FindObjectsInactive.Include).Length, Is.EqualTo(5));
            Assert.That(Hall.Players.Values.Select(player => player.Nickname), Does.Contain(other.Client.Endpoints[0].Seats[0].Nickname));
            yield return ShootHall("Hall");

            int cabinet = 0;
            while (cabinet == 0 || Hall.Me.CabinetId == 0)
            {
                yield return Until(() => (cabinet = Enumerable.Range(1, 4).FirstOrDefault(IsFree)) != 0, "Every cabinet is taken", 90);
                yield return GoTo(cabinet);
                if (!IsFree(cabinet)) { Lobby.Close(); continue; }
                yield return ShootHall("Cabinet");
                Lobby.Press("solo");
                yield return For(1.5f);
            }
            other.Hall.Watch.Subscribe((uint)cabinet);
            Assert.That(other.Hall.Players[Hall.MyUserId].CabinetId, Is.EqualTo((uint)cabinet), "The others see them sit.");

            var scores = new List<JObject>();
            var arrived = new List<double>();
            for (int song = 0; song < 2; song++)
            {
                yield return PickSong(song == 0 ? shortSong : longSong);
                CabinetScreen screen = null;
                double liveFrom = double.PositiveInfinity;
                var shown = new List<double>();
                int read = 0;
                double zero = double.NaN;
                yield return PlaySong(SceneSwitcher.GameScene, play =>
                {
                    zero = RemoteSession.Current.Link.SongZeroAt.Value;
                    var watched = other.Hall.Watch.PlayAt((uint)cabinet);
                    if (watched?.Inputs[0] == null || watched.Ended) return;
                    for (double at = GameTimeline.AudioNow; read < watched.Inputs[0].Inputs.Count; read++) arrived.Add((at - zero) * 1000 - watched.Inputs[0].Inputs[read].Ms);
                    // What the other one's cabinet shows, drawn beside the play itself, once that has been photographed.
                    if (song == 0 || liveFrom < double.PositiveInfinity || play.SongTime < 7) return;
                    liveFrom = (play.SongTime + 3) * 1000;
                    screen = CabinetScreen.Create(null);
                    screen.Watch(watched, new Vector2Int(960, 540), 60);
                    screen.Struck += (_, strike) => { if (strike.Ms > liveFrom) shown.Add((GameTimeline.AudioNow - zero) * 1000 - strike.Ms); };
                });
                var result = SceneSwitcher.Instance.ResultOf(0);
                yield return Uploaded(result, scores);
                Assert.That(result.Good, Is.GreaterThan(20), "The drum was heard.");
                Assert.That((string)scores[0]["match_id"], Is.Null, "A play alone.");
                Say("Alone, song " + (song + 1) + ": " + result.Good + "/" + result.Ok + "/" + result.Bad + ", " + result.Score + " points, on the site as " + scores[0]["id"]);
                yield return For(1);
                Shoot("Result");
                if (song == 1)
                {
                    Say("From the press to the other player's game: " + Spread(arrived) + " ms; to their picture: " + Spread(shown) + " ms");
                    Assert.That(shown.Count, Is.GreaterThan(50));
                }
                yield return LeaveResult();
                yield return In(SceneSwitcher.RemoteRoomScene);
                yield return Until(() => Room.Shown == RemoteView.Over, "Not over");
                Shoot("Over");
                if (song == 0) Room.Press("again");
            }
            Room.Press("leave");
            yield return BackBeside(cabinet);
            yield return ShootHall("Back");
            // From there they walk on, and are not taken back.
            Hold(Key.S);
            yield return For(1);
            Hold();
            yield return For(.5f);
            var stands = other.Hall.Players[Hall.MyUserId].PoseAt(other.Hall.Now);
            Assert.That(Vector2.Distance(new Vector2(stands.X, stands.Z), new Vector2(Lobby.walker.Position.x, Lobby.walker.Position.z)), Is.LessThan(0.1f));
            Assert.That(Lobby.walker.Position.z, Is.LessThan(HallPlan.Off(cabinet).z - 0.8f));
        }

        // ---------------------------------------------------------------- 3

        /// <summary>
        /// The game waits at a cabinet for a second player, who comes; they take turns to pick, in both orders of
        /// seats. Both scores of each song are on the site, as one play of two.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator TwoAtOneCabinet([Values(1, 2)] int seat)
        {
            yield return Open("Pair" + seat);
            yield return Come(1);
            var other = companions[0];
            (other.Pick, other.PlaysOn, other.Course) = (shortSong, true, "Hard");
            other.Random = RandomMode.Kimagure;
            yield return OpenHall();
            const int cabinet = 2;
            if (seat == 1)
            {
                yield return GoTo(cabinet);
                Lobby.Press("open");
                yield return In(SceneSwitcher.RemoteRoomScene);
                yield return Until(() => Room.Shown == RemoteView.Waiting, "Nobody is waited for");
                Shoot("Waiting");
                other.Hall.TakeSeat(cabinet);
            }
            else
            {
                other.Hall.Sit(cabinet, open: true);
                yield return Until(() => Hall.Cabinet(cabinet).State == CabinetState.Waiting2P, "The other is not seen to wait");
                yield return GoTo(cabinet);
                yield return ShootHall("Cabinet");
                Lobby.Press("join");
            }
            var scores = new List<JObject>();
            for (int song = 0; song < 2; song++)
            {
                yield return Until(() => RemoteSession.Current?.Partner != null, "They did not meet");
                bool mine = song % 2 == seat - 1;
                yield return Until(() => RemoteSession.Current.Phase is Phase.Select or Phase.Setup, "Nothing to pick");
                if (song == 0 && mine) Assert.That(RemoteSession.Current.IsChooser, Is.True);
                if (RemoteSession.Current.IsChooser && RemoteSession.Current.Phase == Phase.Select) yield return PickSong(shortSong);
                else { yield return In(SceneSwitcher.RemoteRoomScene); yield return Until(() => Room.Shown == RemoteView.Setup, "No setup"); }
                yield return PlaySong(SceneSwitcher.DoublePlayScene);
                var outcome = SceneSwitcher.Instance.RemoteOutcome;
                yield return Until(() => outcome.Recounted != null && outcome.Partner != null, "The partner's result did not come");
                Assert.That(outcome.Differences(), Is.Empty, "The partner's play comes to something else here.");
                yield return Until(() => other.HasUploaded, "The partner's score is not sent");
                yield return Uploaded(outcome.Own, scores);
                yield return null;
                Shoot("Result");
                var pair = scores.Take(2).OrderBy(score => (int)score["match_seat"]).ToList();
                Assert.That(pair.Select(score => ((string)score["match_id"], (int)score["match_seat"], (bool)score["match_remote"])),
                    Is.EqualTo(new[] { (outcome.MatchId, 1, true), (outcome.MatchId, 2, true) }));
                AssertStored(pair[seat - 1], Hall.MyUserId, outcome.Own, "The game's");
                AssertStored(pair[2 - seat], other.UserId, other.Result, "The partner's");
                Say("Two, as " + seat + "P, song " + (song + 1) + ", match " + outcome.MatchId + ": " + outcome.Own.Score + " and " + other.Result.Score + " points; the partner's strikes shown "
                    + (outcome.Match.Link.FeedbackDelay * 1000).ToString("0") + " ms late");
                Assert.That(Hall.Turn.SongsThisTurn, Is.EqualTo(song + 1));
                if (song == 1) break;
                yield return Until(() => Result.RemoteControls.Any(control => control.Key == "again"), "No other song is offered");
                Result.PressRemote("again");
                yield return Until(() => { if (Result != null && Result.Rating != null && Result.Rating.IsOpen) Result.Rating.Choose(ChartRatingPrompt.Skip); return RemoteSession.Current.Phase != Phase.Result; }, "No next song");
            }
            Result.PressRemote("leave");
            yield return Until(() => { if (Result != null && Result.Rating != null && Result.Rating.IsOpen) Result.Rating.Choose(ChartRatingPrompt.Skip); return SceneSwitcher.CurrentScene != SceneSwitcher.ResultScene; }, "The result was not left");
            yield return BackBeside(cabinet, seat);
            yield return ShootHall("Back");
        }

        // ---------------------------------------------------------------- 4

        /// <summary>
        /// Two others play; the game walks up to them in the middle of the song, sees their lanes, goes close with the
        /// music on, and sees them come to what the two have sent to the site.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator APlayIsWatchedFromItsCabinet()
        {
            yield return Open("Watch");
            yield return Come(1);
            yield return Come(2);
            var (first, second) = (companions[0], companions[1]);
            (first.Pick, second.Course, second.Random) = (longSong, "Hard", RandomMode.Detarame);
            yield return OpenHall();
            const uint cabinet = 2;
            first.Hall.Sit(cabinet, open: true);
            yield return Until(() => first.Seat?.Phase == Phase.Waiting, "They do not sit");
            second.Hall.TakeSeat(cabinet);
            yield return Until(() => first.IsPlaying && second.IsPlaying && first.Record.Inputs.Count > 20, "They do not play", 40);
            Assert.That(Hall.Watch.Cabinets, Is.Empty, "From the door nothing is watched.");
            var screen = Lobby.show.ScreenOf(2);
            var late = new List<double>();
            int struck = 0;
            double seenFrom = double.PositiveInfinity;
            screen.Struck += (seat, strike) =>
            {
                struck++;
                if (strike.Ms > seenFrom) late.Add((GameTimeline.AudioNow - first.ZeroAt) * 1000 - strike.Ms);
            };
            Lobby.walker.Send(new Vector3(-1.3f, 0, 0.6f), 0, () => { });
            var walking = Stopwatch.StartNew();
            yield return Until(() => screen.IsLive, "The play is not on the screen", 30);
            Say("The lanes were on the screen " + walking.Elapsed.TotalSeconds.ToString("0.0") + " s after setting out, the chart downloaded on the way, at song time " + screen.ViewTime.ToString("0.0"));
            seenFrom = screen.ViewTime * 1000 + 3000;
            yield return For(3);
            yield return ShootHall("Near");
            Assert.That(Lobby.people.At(2, 1).Figure.PoseByHand && Lobby.people.At(2, 2).Figure.PoseByHand, Is.True, "They drum by their strikes.");
            var play = Hall.Watch.PlayAt(cabinet);
            Lobby.WatchCabinet(2);
            for (int view = 0; view < 4; view++)
            {
                if (view > 0) Lobby.Press("view:" + view);
                yield return For(1.5f);
                yield return ShootHall("View" + view);
            }
            // The music comes from the site too, and goes with the lanes.
            var scene = Object.FindAnyObjectByType<WatchScene>();
            yield return Until(() => scene.music.IsAudioPlaying(), "There is no music", 15);
            yield return Until(() => first.HasUploaded && second.HasUploaded, "They do not finish", 90);
            yield return Until(() => play.Ended, "The play does not end for who watches", 10);
            Assert.That((play.Faults, play.Inputs[0].Inputs.Count, play.Inputs[1].Inputs.Count), Is.EqualTo((0, first.Record.Inputs.Count, second.Record.Inputs.Count)));
            var match = (WatchMatch)typeof(WatchScene).GetField("match", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(scene);
            yield return Until(() => match.Seats.All(seat => seat.Recounted != null), "The view does not get to the end", 10);
            var scores = new List<JObject>();
            yield return ReadScores(scores);
            for (int seat = 0; seat < 2; seat++)
            {
                var player = companions[seat];
                var stored = scores.First(score => (string)score["user_id"] == player.UserId);
                AssertStored(stored, player.UserId, player.Result, "The site's");
                var seen = match.Seats[seat].Recounted;
                Assert.That(RemoteStats.Differences(RemoteOutcome.StatsOf(player.Result), seen), Is.Empty);
                Assert.That((seen.Score, seen.Good, seen.Ok, seen.Bad), Is.EqualTo(((int)stored["score"], (int)stored["good"], (int)stored["ok"], (int)stored["bad"])));
                Say("Watched " + (seat + 1) + "P: " + seen.Score + " points here, " + stored["score"] + " on the site");
            }
            Say("From the strike to the picture on the cabinet: " + Spread(late) + " ms, " + struck + " strikes shown");
            Assert.That(late.Count, Is.GreaterThan(100));
            yield return Until(() => !screen.IsLive, "The lanes stay", 15);
            yield return For(.5f);
            yield return ShootHall("Result");
        }

        // ---------------------------------------------------------------- 5

        /// <summary>Two queue for a cabinet. The game does not answer its turn, which goes to the next; the time after it does, and sits down.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator ATurnIsMissedAndTheNextOneTaken()
        {
            yield return Open("Queue");
            yield return Come(1);
            yield return Come(2);
            var (first, second) = (companions[0], companions[1]);
            yield return OpenHall();
            var events = new List<string>();
            Hall.Noticed += notice => events.Add(notice.Code);
            const int cabinet = 3;
            first.Hall.Sit(cabinet, open: false);
            yield return Until(() => first.Seat?.Phase == Phase.Select, "They do not sit");
            yield return GoTo(cabinet);
            Lobby.Press("queue");
            yield return Until(() => Hall.QueuedAt == cabinet, "Not in the queue");
            Lobby.Close();
            second.Hall.Enqueue(cabinet);
            yield return Until(() => second.Hall.QueuedAt == cabinet, "The next is not in the queue");
            Assert.That((Hall.Ahead, second.Hall.Ahead), Is.EqualTo((0, 1)));
            yield return For(.5f);
            yield return ShootHall("Queued");
            first.Hall.Stand();
            yield return Shows(HallPanel.Offer);
            yield return ShootHall("Turn");
            Assert.That(second.Hall.Offer, Is.Null);
            var asked = Stopwatch.StartNew();
            yield return Until(() => second.Hall.Offer != null, "The turn does not go on to the next", 30);
            Say("A turn nobody answered went on after " + asked.Elapsed.TotalSeconds.ToString("0.0") + " s");
            yield return Shows(HallPanel.None);
            Assert.That((Hall.QueuedAt, events.Single()), Is.EqualTo((0, "TURN_MISSED")), "Who does not answer is not in the queue any more, and is told.");
            Assert.That(RemoteDirector.Instance.ToastText, Is.EqualTo(WorldText.Get("notice.TURN_MISSED")));
            yield return For(.5f);
            yield return ShootHall("Missed");
            second.Hall.Answer(true);
            yield return Until(() => second.Seat?.Phase == Phase.Select && Hall.Cabinet(cabinet).State == CabinetState.Choosing, "The next one does not sit");

            yield return GoTo(cabinet);
            Lobby.Press("queue");
            yield return Until(() => Hall.QueuedAt == cabinet, "Not in the queue again");
            second.Hall.Stand();
            yield return Shows(HallPanel.Offer);
            Lobby.Press("accept");
            yield return In(SceneSwitcher.SongSelectScene);
            Assert.That((Hall.Me.CabinetId, RemoteSession.Current.LocalSeat), Is.EqualTo(((uint)cabinet, 0)));
            yield return For(1);
            Shoot("Seated");
            Hall.Stand();
            yield return BackBeside(cabinet);
        }

        // ---------------------------------------------------------------- 6

        /// <summary>
        /// The line is gone for 3 s in the middle of a song, which is played on, scored and seen whole; for 20 s in the
        /// hall, where the player stays; and the service is started anew, when the game comes back into a new hall.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator LinesAreLostAndTheServiceRestarts()
        {
            yield return Open("Lines");
            yield return Come(1);
            var other = companions[0];
            yield return OpenHall();
            const int cabinet = 1;
            yield return GoTo(cabinet);
            Lobby.Press("solo");
            yield return PickSong(longSong);
            other.Hall.Watch.Subscribe(cabinet);
            WatchedPlay watched = null;
            bool wasLost = false, wasBack = false;
            yield return PlaySong(SceneSwitcher.GameScene, play =>
            {
                watched ??= other.Hall.Watch.PlayAt(cabinet);
                wire.IsDown = play.SongTime is > 12 and < 15;
                wasLost |= RemoteSession.Current.Status == RemoteStatus.Reconnecting;
                if (!wasBack && wasLost && RemoteSession.Current.Status == RemoteStatus.Connected)
                {
                    wasBack = true;
                    Say("The seat's line, gone for 3 s, is back " + (play.SongTime - 15).ToString("0.0") + " s after it can be");
                }
            });
            Assert.That((wasLost, wasBack), Is.EqualTo((true, true)));
            var result = SceneSwitcher.Instance.ResultOf(0);
            var scores = new List<JObject>();
            yield return Uploaded(result, scores);
            Assert.That(result.Bad, Is.Zero, "The own drum is nothing of the line's.");
            yield return Until(() => watched.Ended, "The play does not end for who watches", 15);
            Assert.That((watched.Faults, watched.Inputs[0].Inputs.Count, watched.Stats[0].Stats.Score), Is.EqualTo((0, (int)scores[0]["inputs"], result.Score)));
            Shoot("Result");
            yield return LeaveResult();
            yield return In(SceneSwitcher.RemoteRoomScene);
            yield return Until(() => Room.Shown == RemoteView.Over, "Not over");
            Room.Press("leave");
            yield return BackBeside(cabinet);

            // In the hall.
            var events = new List<string>();
            Hall.Noticed += notice => events.Add(notice.Code);
            var stood = Lobby.walker.Position;
            wire.IsDown = true;
            yield return Until(() => Hall.Status == WorldStatus.Reconnecting, "The loss is not noticed", 20);
            yield return For(1);
            yield return ShootHall("Lost");
            yield return Until(() => other.Hall.Players[Hall.MyUserId].IsAway, "The others do not see them away");
            yield return For(19);
            wire.IsDown = false;
            var back = Stopwatch.StartNew();
            yield return Until(() => Hall.Status == WorldStatus.Connected, "Not back", 20);
            Say("The hall's line, gone for 20 s, is back after " + back.Elapsed.TotalSeconds.ToString("0.0") + " s");
            yield return For(1);
            Assert.That(events, Has.None.EqualTo(WorldSession.EnteredAnew));
            Assert.That(Vector3.Distance(Lobby.walker.Position, stood), Is.LessThan(0.1f));
            Assert.That(other.Hall.Players[Hall.MyUserId].IsAway, Is.False);
            Assert.That(Hall.Players.Count, Is.EqualTo(2));
            yield return ShootHall("BackOnline");

            // The service is another one.
            yield return Tell("stop world");
            yield return Until(() => Hall.Status == WorldStatus.Reconnecting, "The restart is not noticed", 20);
            yield return For(2);
            yield return Tell("start world");
            back.Restart();
            yield return Until(() => Hall.Status == WorldStatus.Connected && other.Hall.Status == WorldStatus.Connected && Hall.Players.Count == 2, "Not in the new hall", 40);
            Say("In the restarted service's hall after " + back.Elapsed.TotalSeconds.ToString("0.0") + " s");
            Assert.That(events, Has.Some.EqualTo(WorldSession.EnteredAnew));
            yield return For(1);
            // At the door, each where nobody else stands, and seen there.
            HallPose mine = Hall.Me.PoseAt(Hall.Now), theirs = other.Hall.Me.PoseAt(other.Hall.Now), seen = other.Hall.Players[Hall.MyUserId].PoseAt(other.Hall.Now);
            Assert.That(Vector3.Distance(Lobby.walker.Position, HallPlan.Entrance), Is.LessThan(2));
            Assert.That(Vector3.Distance(Lobby.walker.Position, new Vector3(mine.X, 0, mine.Z)) + mine.DistanceTo(seen), Is.LessThan(0.1f));
            Assert.That(mine.DistanceTo(theirs), Is.GreaterThan(0.8f));
            yield return ShootHall("NewHall");
            // And everything goes on there.
            yield return GoTo(cabinet);
            Lobby.Press("solo");
            yield return In(SceneSwitcher.SongSelectScene);
            Hall.Stand();
            yield return BackBeside(cabinet);
        }

        // ---------------------------------------------------------------- 7

        /// <summary>Somebody met in the hall is blocked, on the site, and is not seen any more, also in the next visit; and is once they are unblocked.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator SomebodyBlockedIsNotSeen()
        {
            yield return Open("Block");
            yield return Come(1);
            yield return Come(2);
            var other = companions[0];
            yield return OpenHall();
            string id = other.UserId;
            // They walk up to the player.
            var from = other.Hall.Me.PoseAt(other.Hall.Now);
            var to = new Vector2(Lobby.walker.Position.x, Lobby.walker.Position.z + 1.2f);
            double began = Time.realtimeSinceStartupAsDouble;
            yield return Until(() =>
            {
                float part = Mathf.Clamp01((float)(Time.realtimeSinceStartupAsDouble - began) / 2);
                other.Hall.Move(Vector2.Lerp(new Vector2(from.X, from.Z), to, part), 180, part < 1 ? Gait.Walking : Gait.Standing);
                return part >= 1;
            }, "");
            yield return For(1);
            yield return Press(Key.E);
            yield return Shows(HallPanel.Person);
            yield return ShootHall("Person");
            Lobby.Press("block");
            yield return Shows(HallPanel.Block);
            Lobby.Press("yes");
            yield return Until(() => !Hall.Players.ContainsKey(id) && Lobby.people.Of(id) == null, "They are still seen");
            other.Hall.Emote(1);
            yield return For(1);
            Assert.That((Lobby.people.Of(id), Hall.Players.Count), Is.EqualTo(((HallPerson)null, 2)));
            yield return ShootHall("Blocked");

            // The next visit has the list from the site.
            yield return Press(Key.Escape);
            yield return Shows(HallPanel.Menu);
            Lobby.Press("leave");
            yield return In(SceneSwitcher.EntryScene);
            yield return OpenHall();
            yield return Until(() => Hall.Players.Count == 2, "Seen again");
            Assert.That(Hall.IsBlocked(id), Is.True);

            // Nor do they get together at a cabinet: who comes is refused.
            yield return GoTo(4);
            Lobby.Press("open");
            yield return In(SceneSwitcher.RemoteRoomScene);
            other.Hall.TakeSeat(4);
            yield return Until(() => other.Events.Contains("BLOCKED"), "They may sit together");
            Room.Press("cancel");
            yield return BackBeside(4);

            yield return Press(Key.Escape);
            yield return Shows(HallPanel.Menu);
            Lobby.Press("blocks");
            yield return Until(() => Lobby.Controls.Any(control => control.Key == "unblock:0"), "The list does not come");
            yield return ShootHall("Blocks");
            Lobby.Press("unblock:0");
            yield return Until(() => Lobby.people.Of(id) != null, "They did not come back");
        }
    }
}

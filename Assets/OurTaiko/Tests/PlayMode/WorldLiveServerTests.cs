using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World;
using OurTaiko.World.Proto;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// World mode over real gRPC, against OurTaikoNet's cmd/world running on this machine: the one class that goes
    /// through WorldTransport's shared connection and the server's own hall. It is skipped unless the environment
    /// names the server, two players' game sessions and a song:
    /// <code>
    ///   OURTAIKO_WORLD_URL     e.g. http://127.0.0.1:50064 (WORLD=1 scripts/dev.sh in OurTaikoNet)
    ///   OURTAIKO_WORLD_TOKENS  two development sessions, separated by a comma (go run ./tools/duo-smoke -do token -player …)
    ///   OURTAIKO_WORLD_SONG    source/chartId of a song its site has
    /// </code>
    /// Both players are sessions in this process; no song is downloaded, and what is played is made up.
    ///
    /// Not in Finished/: it needs that external server; without it the test is skipped.
    /// </summary>
    public sealed class WorldLiveServerTests
    {
        const double SongSeconds = 6;
        const uint Cabinet = 2;

        /// <summary>The line between one game and the server: it counts the connections made over it, and can be cut.</summary>
        sealed class Wire : IDisposable
        {
            readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            readonly Uri server;
            readonly List<TcpClient> ends = new List<TcpClient>();
            int opened;

            public Wire(string server)
            {
                this.server = new Uri(server);
                listener.Start();
                _ = Task.Run(AcceptAsync);
            }

            public string Url => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
            /// <summary>How many connections there were.</summary>
            public int Opened => Volatile.Read(ref opened);

            async Task AcceptAsync()
            {
                while (true)
                {
                    TcpClient near;
                    try { near = await listener.AcceptTcpClientAsync(); }
                    catch (Exception) { return; /* Disposed. */ }
                    var far = new TcpClient();
                    lock (ends) { ends.Add(near); ends.Add(far); }
                    Interlocked.Increment(ref opened);
                    near.NoDelay = far.NoDelay = true;
                    await far.ConnectAsync(server.Host, server.Port);
                    _ = CarryAsync(near, far);
                    _ = CarryAsync(far, near);
                }
            }

            static async Task CarryAsync(TcpClient from, TcpClient to)
            {
                try { await from.GetStream().CopyToAsync(to.GetStream()); }
                catch (Exception) { /* Cut, or closed at the other end. */ }
                from.Close();
                to.Close();
            }

            public void Cut()
            {
                lock (ends)
                {
                    foreach (var end in ends) end.Close();
                    ends.Clear();
                }
            }

            public void Dispose() { listener.Stop(); Cut(); }
        }

        /// <summary>One of the two games: its hall, and a play that strikes at times of its own.</summary>
        sealed class Game : IDisposable
        {
            public readonly Wire Wire;
            public readonly WorldSession Hall;
            public readonly List<string> Events = new List<string>();
            public readonly List<(double Ms, int Type)> Drum = new List<(double, int)>();
            public RemoteSession Seat;
            public RemoteLink Playing;

            public Game(string url, string token)
            {
                Wire = new Wire(url);
                Hall = new WorldSession(new WorldServices
                {
                    Find = _ => Task.FromResult(new WorldPlace { Url = Wire.Url }),
                    GameSession = (_, _) => Task.FromResult(token),
                    Blocked = _ => Task.FromResult(Enumerable.Empty<string>()),
                });
                Hall.Noticed += notice => Events.Add(notice.Code);
                Hall.Placed += pose => Events.Add("placed " + pose.X + "," + pose.Z);
                Hall.EmoteShown += (_, emote) => Events.Add("emote " + emote);
                Hall.Watch.Refused += (_, code) => Events.Add("refused " + code);
                Hall.SeatGiven += ticket =>
                {
                    Seat = new RemoteSession(Hall.SeatServices, new Join { SeatTicket = ticket.Ticket });
                    Seat.Noticed += notice => Events.Add("seat " + notice.Code);
                    Seat.LoadBegan += _ => Playing = Seat.Link;
                };
            }

            /// <summary>A frame, with one of the play from its lead-in on: a strike every so often, struck a little unevenly.</summary>
            public void Update()
            {
                Hall.Update();
                Seat?.Update();
                if (Playing?.SongZeroAt is not double zero || Playing.Abandoned) return;
                double now = Math.Min(GameTimeline.AudioNow - zero, SongSeconds) * 1000;
                if (now < -1000) return;
                while (Drum.Count * 90 < now) Drum.Add((Drum.Count * 90 + Drum.Count % 7 * 0.125, Drum.Count % 4));
                Playing.Report(Drum, now);
                if (now >= SongSeconds * 1000) Playing.Finish(new PlayResult { Score = Drum.Count * 100, Good = Drum.Count, IsClear = true, GaugePoints = 8000 }, now);
            }

            public override string ToString() => Hall.Status + " " + Hall.ClosedCode + " " + Seat?.Status + " " + Seat?.Phase + " " + Seat?.ClosedCode + " " + string.Join(",", Events);
            public void Dispose()
            {
                Seat?.Dispose();
                Hall.Dispose();
                Wire.Dispose();
            }
        }

        Game watcher, player;

        [TearDown]
        public void TearDown()
        {
            watcher?.Dispose();
            player?.Dispose();
            watcher = player = null;
        }

        IEnumerator Until(Func<bool> condition, string what, float seconds = 15)
        {
            var limit = Stopwatch.StartNew();
            while (!condition())
            {
                watcher.Update();
                player.Update();
                if (limit.Elapsed.TotalSeconds > seconds) Assert.Fail(what + " (" + watcher + "; " + player + ")");
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator ASongIsPlayedAndWatchedAgainstALocalServer()
        {
            string url = Environment.GetEnvironmentVariable(WorldServices.ServerEnvironmentVariable);
            string tokens = Environment.GetEnvironmentVariable("OURTAIKO_WORLD_TOKENS"), song = Environment.GetEnvironmentVariable("OURTAIKO_WORLD_SONG");
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(tokens) || string.IsNullOrWhiteSpace(song))
                Assert.Ignore("No local server is named (OURTAIKO_WORLD_URL, OURTAIKO_WORLD_TOKENS, OURTAIKO_WORLD_SONG).");
            var sessions = tokens.Split(',');
            var picked = song.Trim().Split('/');

            watcher = new Game(url.Trim().TrimEnd('/'), sessions[0].Trim());
            player = new Game(url.Trim().TrimEnd('/'), sessions[1].Trim());
            yield return Until(() => watcher.Hall.IsClockReady && player.Hall.IsClockReady && watcher.Hall.Players.ContainsKey(player.Hall.MyUserId), "The hall was not entered");
            Assert.That(watcher.Hall.ServerMsNow, Is.EqualTo(player.Hall.ServerMsNow).Within(20), "One server, one clock.");
            Assert.That(watcher.Hall.Cabinets.Select(cabinet => cabinet.Id), Is.EqualTo(new[] { 1u, 2u, 3u, 4u }));

            // They walk to the cabinet, where the other sees them come.
            var seen = watcher.Hall.Players[player.Hall.MyUserId];
            var from = player.Hall.Me.PoseAt(player.Hall.Now);
            double began = player.Hall.Now, before = double.NegativeInfinity;
            yield return Until(() =>
            {
                float gone = (float)Math.Min(2.5 * (player.Hall.Now - began), 5);
                player.Hall.Move(new Vector2(from.X, from.Z + gone), 0, gone < 5 ? Gait.Walking : Gait.Standing);
                float z = seen.PoseAt(watcher.Hall.Now).Z;
                Assert.That(z, Is.GreaterThanOrEqualTo(before - 0.001), "They went back.");
                before = z;
                return Math.Abs(z - from.Z - 5) < 0.001;
            }, "They were not seen to come");
            player.Hall.Emote(3);
            yield return Until(() => watcher.Events.Contains("emote 3"), "The emote was not seen");

            // Alone at a cabinet, which the other watches from before the song.
            watcher.Hall.Watch.Subscribe(Cabinet);
            player.Hall.Sit(Cabinet, open: false);
            yield return Until(() => player.Seat?.Phase == Phase.Select, "Never got to choose a song");
            yield return Until(() => seen.CabinetId == Cabinet && watcher.Hall.Cabinet(Cabinet).State == CabinetState.Choosing, "Nobody was seen to sit down");
            Assert.That((player.Seat.LocalSeat, player.Seat.Partner, player.Seat.IsChooser), Is.EqualTo((0, (Member)null, true)));
            Assert.That(player.Hall.Turn.RemainingMs, Is.GreaterThan(0));
            player.Seat.PickSong(picked[0], picked[1]);
            yield return Until(() => player.Seat.Phase == Phase.Setup, "The song was not taken");
            player.Seat.SetSetup(new Setup { Course = "Oni", Side = "single", DifficultyId = 1, ChartHash = "hash", Level = 8, Speed = 10 }, true);
            yield return Until(() => player.Playing != null, "The song did not load");
            player.Playing.Prepared("audio", Array.Empty<int>());
            player.Playing.Loaded("one", "", 1);
            yield return Until(() => player.Playing.SongZeroAt != null, "No start was named");
            player.Playing.AnswerStart(true);
            yield return Until(() => watcher.Hall.Watch.PlayAt(Cabinet) != null, "The play was not shown");
            var play = watcher.Hall.Watch.PlayAt(Cabinet);
            double zeroAt = player.Playing.SongZeroAt.Value;
            Assert.That((play.MatchId, play.Digests[0], play.Inputs[1]), Is.EqualTo((player.Playing.MatchId, "one", (RemoteInputs)null)));
            Assert.That(play.StartServerMs, Is.EqualTo(player.Hall.ServerMsNow + (zeroAt - player.Hall.Now) * 1000).Within(20), "The start by the server's clock.");
            Assert.That((watcher.Wire.Opened, player.Wire.Opened), Is.EqualTo((1, 1)), "A game's streams are on one connection.");

            // The watcher's line is cut, then the player's. Each comes back on one connection, and nothing is missing.
            yield return Until(() => GameTimeline.AudioNow > zeroAt + 1.5, "The song did not go on");
            Assert.That(play.SyncMs, Is.InRange(500, 1600));
            watcher.Wire.Cut();
            yield return Until(() => watcher.Hall.Status == WorldStatus.Reconnecting, "The watcher noticed nothing");
            yield return Until(() => watcher.Hall.Status == WorldStatus.Connected && play.SyncMs > 2000, "The watcher did not come back");
            player.Wire.Cut();
            yield return Until(() => player.Hall.Status == WorldStatus.Reconnecting, "The player noticed nothing");
            yield return Until(() => player.Hall.Status == WorldStatus.Connected && player.Seat.Status == RemoteStatus.Connected, "The player did not come back");
            // Whoever watches from the middle on gets what was before too.
            player.Hall.Watch.Subscribe(Cabinet);
            yield return Until(() => player.Hall.Watch.PlayAt(Cabinet)?.SyncMs > 3000, "What was played before did not come");
            Assert.That((watcher.Wire.Opened, player.Wire.Opened), Is.EqualTo((2, 2)), "Again one for all.");

            var late = player.Hall.Watch.PlayAt(Cabinet);
            yield return Until(() => play.Ended && late.Ended, "The play did not end");
            foreach (var watched in new[] { play, late })
            {
                Assert.That(watched.Inputs[0].Inputs, Is.EqualTo(player.Drum));
                Assert.That((watched.Faults, watched.Inputs[0].IsWhole, watched.Stats[0].Stats.Score), Is.EqualTo((0, true, player.Drum.Count * 100)));
                Assert.That(watched.SyncMs, Is.EqualTo(SongSeconds * 1000).Within(1));
            }
            yield return Until(() => player.Seat.Phase == Phase.Result && player.Hall.Turn.SongsThisTurn == 1, "No result");

            player.Hall.Stand();
            yield return Until(() => player.Seat.Status == RemoteStatus.Closed && player.Hall.Turn == null && watcher.Hall.Cabinet(Cabinet).State == CabinetState.Idle, "The seat was not left");
            yield return Until(() => player.Events.Any(e => e.StartsWith("placed ")), "Nobody was put beside the cabinet");
            Assert.That(player.Events, Has.None.EqualTo(WorldSession.EnteredAnew));
            string id = player.Hall.MyUserId;
            player.Hall.Leave();
            yield return Until(() => player.Hall.Status == WorldStatus.Closed && !watcher.Hall.Players.ContainsKey(id), "They never left");
            Assert.That(player.Hall.ClosedCode, Is.EqualTo("LEFT"));
        }
    }
}

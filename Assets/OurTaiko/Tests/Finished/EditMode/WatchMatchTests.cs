using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World;
using OurTaiko.World.Proto;
using OurTaiko.World.Trial;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A cabinet's play as somebody who watches it sees it: the view follows the server's clock a second behind and never passes
    /// what has come, and however it came the play is judged as it was at the drum.
    /// </summary>
    public sealed class WatchMatchTests
    {
        const string Body = "#START\n1212121211221122,\n3003400450000008,\n6000000850000008,\n#SECTION\n#BRANCHSTART p,60,85\n#N\n1111,\n1010,\n#E\n12121212,\n7008,\n"
            + "#M\n1212121212121212,\n1122,\n#BRANCHEND\n#SECTION\n#BRANCHSTART p,60,85\n#N\n1000,\n#E\n1200,\n#M\n1221,\n#BRANCHEND\n1121211270080000,\n9000000000000008,\nA0B0C0F0,\n1000,\n#END\n";
        const string Tja = "TITLE:Watched\nBPM:150\nCOURSE:Oni\nLEVEL:8\nBALLOON:4,6,8\n" + Body + "COURSE:Hard\nLEVEL:5\nBALLOON:4,6,8\n" + Body;

        static TaikoChart Parse(string course, string side) => TjaParser.Parse(Tja, course);

        static Member Player(int seat, string course, params int[] flipped)
        {
            var member = new Member
            {
                Seat = seat == 0 ? Remote.Proto.Seat._1P : Remote.Proto.Seat._2P, UserId = "u" + seat, Nickname = "P" + seat,
                Setup = new Setup { Course = course, Side = "single", Speed = seat == 0 ? 10 : 15, Inverse = seat == 1, Random = flipped.Length > 0 ? 2 : 0 },
            };
            member.Flipped.AddRange(flipped);
            return member;
        }

        static (Room Room, TaikoChart[] Charts) Table(params Member[] members)
        {
            var room = new Room { MatchId = "0123456789abcdef0123456789abcdef", Phase = Phase.Playing };
            room.Members.AddRange(members);
            var charts = new TaikoChart[2];
            foreach (var member in members)
            {
                var chart = Parse(member.Setup.Course, member.Setup.Side);
                ChartModifiers.Apply(chart, RemoteSeat.Of(member).Options);
                charts[member.Seat == Remote.Proto.Seat._2P ? 1 : 0] = chart;
            }
            return (room, charts);
        }

        static RemoteTrialOptions Line(Action<RemoteTrialOptions> set) { var line = new RemoteTrialOptions(); set(line); return line; }

        static IEnumerable<TestCaseData> Connections()
        {
            yield return new TestCaseData(Line(o => { }), Line(o => { }), double.NegativeInfinity).SetName("ordinary ones");
            yield return new TestCaseData(Line(o => { o.latencyMs = 200; o.jitterMs = 400; o.lossPercent = 30; o.duplicatePercent = 30; }),
                Line(o => { o.batchMs = 700; }), double.NegativeInfinity).SetName("late, lost, doubled and in lumps");
            yield return new TestCaseData(Line(o => { }), Line(o => { o.stallAt = 5; o.stallSeconds = 1.5f; }), double.NegativeInfinity).SetName("a seat both wait for");
            yield return new TestCaseData(Line(o => { }), Line(o => { o.stallAt = 5; o.stallSeconds = 7; }), double.NegativeInfinity).SetName("a stalled seat that comes back");
            yield return new TestCaseData(Line(o => { o.stallAt = 4; o.stallSeconds = 5; }), Line(o => { o.stallAt = 5; o.stallSeconds = 6; }), double.NegativeInfinity).SetName("both stalled");
            yield return new TestCaseData(Line(o => { }), Line(o => { o.stallAt = 14; o.stallSeconds = 9; }), double.NegativeInfinity).SetName("a stall over the end");
            yield return new TestCaseData(Line(o => { }), Line(o => { }), 9000.0).SetName("come to in the middle");
            yield return new TestCaseData(Line(o => { }), Line(o => { }), 60000.0).SetName("come to when it is over");
        }

        /// <summary>Watches a play to its end at a frame rate.</summary>
        static WatchMatch Watch(WatchTrialFeed feed, double startMs, double frameMs, Action<double, WatchMatch, WatchedPlay> each = null)
        {
            var match = WatchMatch.Of(feed.Play, Parse, out string refusal);
            Assert.That(refusal, Is.Null);
            for (double now = startMs - 4000; now < startMs + 90000; now += frameMs)
            {
                feed.Run(now);
                double view = match.Advance();
                if (match.Clock.Started)
                    foreach (var seat in match.Seats) seat.Playout.Advance(seat.TimeAt(view), seat.Session, (_, _) => { });
                each?.Invoke(now, match, feed.Play);
            }
            return match;
        }

        [TestCaseSource(nameof(Connections))]
        public void ItIsJudgedAsItWasAtTheDrum(RemoteTrialOptions first, RemoteTrialOptions second, double joinMs)
        {
            const double start = 500000;
            foreach (int players in new[] { 1, 2 })
                for (int seed = 1; seed <= 3; seed++)
                    foreach (double frame in new[] { 1000 / 60.0, 1000 / 30.0, 310 })
                    {
                        first.seed = seed; second.seed = seed + 10;
                        var (room, charts) = players == 1 ? Table(Player(1, "Oni", 1, 4, 5)) : Table(Player(0, "Oni", 0, 3), Player(1, "Hard"));
                        var feed = new WatchTrialFeed(room, charts, new[] { first, second }, start, joinMs: start + joinMs);
                        double shown = double.NegativeInfinity;
                        var match = Watch(feed, start, frame, (now, watched, play) =>
                        {
                            if (!watched.Clock.Started) return;
                            double view = watched.Clock.Time;
                            Assert.That(view, Is.GreaterThanOrEqualTo(shown));
                            Assert.That(view, Is.LessThanOrEqualTo((now - start - play.DelayMs) / 1000 + 1e-9));
                            shown = view;
                            // Whatever is drawn is here: every seat stands no further than its strikes.
                            foreach (var seat in watched.Seats)
                                if (view > 0 && seat.StateAt(view) == WatchSeatState.Playing && play.Seats[seat.Seat] != SeatStatus.Types.State.Finished)
                                    Assert.That(play.Inputs[seat.Seat].CompleteMs / 1000, Is.GreaterThanOrEqualTo(view));
                        });
                        Assert.That(match.Seats, Has.Count.EqualTo(players));
                        Assert.That(match.Clock.Time, Is.GreaterThan(match.EndsAt));
                        foreach (var seat in match.Seats)
                        {
                            var expected = feed.Expected(seat.Seat);
                            Assert.That(expected.Good * expected.Ok * expected.Bad * expected.Rolls, Is.GreaterThan(0), "The play has something of each.");
                            Assert.That(seat.Recounted, Is.Not.Null);
                            Assert.That(RemoteStats.Differences(expected, seat.Recounted), Is.Empty, $"{players} players, seed {seed}, frame {frame}, seat {seat.Seat}");
                            Assert.That(RemoteStats.Differences(expected, seat.Stats), Is.Empty);
                        }
                    }
        }

        [Test] public void ASeatThatStallsStandsAloneAndIsBroughtLevelWithoutEffects()
        {
            const double start = 0;
            var (room, charts) = Table(Player(0, "Oni"), Player(1, "Oni"));
            var feed = new WatchTrialFeed(room, charts, new[] { Line(o => { }), Line(o => { o.stallAt = 5; o.stallSeconds = 6; }) }, start);
            var states = new List<WatchSeatState>();
            double stoodAt = double.NaN;
            double judged = 0;
            bool silent = false;
            Watch(feed, start, 1000 / 60.0, (now, match, play) =>
            {
                if (!match.Clock.Started) return;
                var (own, other) = (match.Seats[0], match.Seats[1]);
                double view = match.Clock.Time;
                Assert.That(own.StateAt(view), Is.EqualTo(WatchSeatState.Playing));
                var state = other.StateAt(view);
                if (states.Count == 0 || states[^1] != state) states.Add(state);
                if (state == WatchSeatState.Reconnecting)
                {
                    stoodAt = other.TimeAt(view);
                    Assert.That(stoodAt, Is.LessThan(5.01));
                    Assert.That(other.Playout.JudgedTo, Is.EqualTo(stoodAt).Within(1e-6));
                }
                // RemotePlayout: true while it brings the lane level, false for what is shown strike by strike.
                silent |= state == WatchSeatState.Playing && states.Count > 1 && other.Playout.JudgedTo - judged > RemotePlayout.Backlog;
                judged = other.Playout.JudgedTo;
            });
            Assert.That(states, Is.EqualTo(new[] { WatchSeatState.Playing, WatchSeatState.Reconnecting, WatchSeatState.Playing }));
            Assert.That(stoodAt, Is.GreaterThan(4.5));
            Assert.That(silent, Is.True, "Brought level in one frame, seconds at a time.");
        }

        [Test] public void ASeatThatLeftStaysWhereItStopped()
        {
            var (room, charts) = Table(Player(0, "Oni"), Player(1, "Oni"));
            var feed = new WatchTrialFeed(room, charts, new[] { Line(o => { }), Line(o => { o.dropAt = 1; o.dropSeconds = 20; }) }, 0);
            var match = Watch(feed, 0, 1000 / 30.0);
            Assert.That(match.Seats[1].StateAt(match.Clock.Time), Is.EqualTo(WatchSeatState.Left));
            Assert.That(match.Seats[1].TimeAt(match.Clock.Time), Is.LessThan(1.01));
            Assert.That((match.Seats[1].Stats, match.Seats[1].Recounted), Is.EqualTo(((RemoteStats)null, (RemoteStats)null)));
            Assert.That(RemoteStats.Differences(feed.Expected(0), match.Seats[0].Recounted), Is.Empty);
        }

        [Test] public void APlayThatBreaksOffIsOverWhereItCameTo()
        {
            var (room, charts) = Table(Player(0, "Oni"), Player(1, "Oni"));
            var feed = new WatchTrialFeed(room, charts, new[] { Line(o => { }), Line(o => { }) }, 0);
            bool broken = false;
            var match = Watch(feed, 0, 1000 / 30.0, (now, _, _) => { if (now > 8000 && !broken) { broken = true; feed.BreakOff(); } });
            Assert.That(match.EndsAt, Is.EqualTo(feed.Play.SyncMs / 1000));
            Assert.That(match.EndsAt, Is.InRange(7.0, 8.0));
            Assert.That(match.Clock.Time, Is.GreaterThan(match.EndsAt));
            Assert.That(match.Seats.Select(seat => seat.Recounted), Is.All.Null);
        }

        [Test] public void AChartThatIsNotTheirsAndOtherRulesAreRefused()
        {
            var (room, charts) = Table(Player(0, "Oni"));
            var lines = new[] { Line(o => { }), null };
            var play = new WatchTrialFeed(room, charts, lines, 0).Play;
            Assert.That(WatchMatch.Of(play, (_, _) => TjaParser.Parse(Tja.Replace("1212121211221122", "1212121211221121")), out string refusal), Is.Null);
            Assert.That(refusal, Does.StartWith("1P's chart is d1:"));
            play = new WatchTrialFeed(room, charts, lines, 0, rules: RemoteSession.Rules + 1).Play;
            Assert.That(WatchMatch.Of(play, Parse, out refusal), Is.Null);
            Assert.That(refusal, Does.StartWith("rules"));
        }

        [Test] public void TheClockOfTheExampleInThePlan()
        {
            // Two play, D = 1 s; 2P hangs for 0.6 s at 61.2 s.
            var clock = new WatchClock();
            static double Sync(double at) => at < 62.55 ? Math.Min(61.2, at - 0.2) : at - 0.1;
            var seen = new Dictionary<double, (double Time, double Rate)>();
            for (int frame = 3600; frame <= 63.8 * 60; frame++)
            {
                double at = frame / 60.0;
                clock.Advance(at - 1, Sync(at));
                foreach (double moment in new[] { 61.9, 62.4, 62.6, 63.4 })
                    if (Math.Abs(at - moment) < 1e-6) seen[moment] = (clock.Time, clock.Rate);
            }
            void Shown(double at, double time, double rate, string why = "")
            {
                Assert.That(seen[at].Time, Is.EqualTo(time).Within(1e-6), why);
                Assert.That(seen[at].Rate, Is.EqualTo(rate), why);
            }
            Shown(61.9, 60.9, 1.0);
            Shown(62.4, 61.2, 0.0, "Up to the sync point, and there it stands.");
            Assert.That(seen[62.6].Rate, Is.EqualTo(WatchClock.CatchUpRate));
            Assert.That(seen[62.6].Time, Is.InRange(61.2, 61.4));
            Shown(63.4, 62.4, 1.0, "Level again.");
        }

        [Test] public void TheClockGoesForwardOnlyAndJumpsOnlyOverMoreThanTwoSeconds()
        {
            var clock = new WatchClock();
            clock.Advance(4, double.NegativeInfinity);
            Assert.That(clock.Started, Is.False);
            clock.Advance(5, 60);
            Assert.That((clock.Time, clock.Jumped, clock.Rate), Is.EqualTo((5.0, true, 1.0)), "The first frame is there at once.");
            // The server's clock is measured again and lies a little back.
            clock.Advance(4.98, 60);
            Assert.That((clock.Time, clock.Jumped), Is.EqualTo((5.0, false)));
            clock.Advance(7, 5);
            Assert.That((clock.Time, clock.Rate), Is.EqualTo((5.0, 0.0)));
            clock.Advance(7.1, 60);
            Assert.That((clock.Time, clock.Jumped), Is.EqualTo((7.1, true)), "2.1 s behind.");
            clock.Advance(8, 7.1);
            clock.Advance(8.1, 60);
            Assert.That(clock.Time, Is.EqualTo(7.1 + 0.15).Within(1e-9));
            Assert.That((clock.Jumped, clock.Rate), Is.EqualTo((false, 1.5)));
            for (int i = 1; i <= 100; i++) clock.Advance(8.1 + i * 0.02, 60);
            Assert.That(clock.Time, Is.EqualTo(10.1).Within(1e-9));
            Assert.That(clock.Rate, Is.EqualTo(1));
        }
    }
}

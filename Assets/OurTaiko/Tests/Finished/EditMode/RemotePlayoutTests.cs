using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using OurTaiko.Remote;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The partner's half of remote two-player play: their drum comes in batches, late, out of order and with
    /// gaps, and is judged behind the chart. However it came, it counts as ReplayFeed counts the whole record.
    /// </summary>
    public sealed class RemotePlayoutTests
    {
        const string Tja = "TITLE:Remote\nBPM:150\nCOURSE:Oni\nLEVEL:8\nBALLOON:4,6,8\n#START\n"
            + "1212121211221122,\n3003400450000008,\n6000000850000008,\n#SECTION\n#BRANCHSTART p,60,85\n#N\n1111,\n1010,\n#E\n12121212,\n7008,\n#M\n1212121212121212,\n1122,\n#BRANCHEND\n"
            + "#SECTION\n#BRANCHSTART p,60,85\n#N\n1000,\n#E\n1200,\n#M\n1221,\n#BRANCHEND\n1121211270080000,\n9000000000000008,\nA0B0C0F0,\n1000,\n#END";

        static TaikoChart Chart() => TjaParser.Parse(Tja);

        static string State(PlaySession s) => $"{s.Score} {s.Good}/{s.Ok}/{s.Bad} rolls {s.Rolls} combo {s.Combo}/{s.MaxCombo} gauge {s.GaugePoints} "
            + string.Join(",", s.BranchHistory) + " " + string.Join("", s.Resolved.Select(r => r ? '1' : '0')) + " " + string.Join(",", s.LongHits)
            + " " + PlayResult.From(s, "", false).StoredCrown;

        /// <summary>Plays the partner's lane at a frame rate with a made-up connection until all of it is judged.</summary>
        static (PlaySession Session, RemotePlayout Playout, int Struck) Play(List<(double, int)> strikes, double finalMs, RemoteTrialOptions options, double frame,
            Action<double, RemotePlayout, PlaySession, RemoteTrialNetwork> each = null)
        {
            var network = new RemoteTrialNetwork(strikes, -1000, finalMs, options);
            var playout = new RemotePlayout(network.Inputs, options.delayMs / 1000.0);
            var session = new PlaySession(Chart());
            int struck = 0;
            for (double time = -1; time < 120 && !(network.Inputs.IsWhole && playout.HasReached(finalMs / 1000)); time += frame)
            {
                network.Run(time * 1000);
                playout.Advance(time, session, (_, _) => struck++);
                each?.Invoke(time, playout, session, network);
            }
            return (session, playout, struck);
        }

        static IEnumerable<TestCaseData> Connections()
        {
            RemoteTrialOptions With(Action<RemoteTrialOptions> set) { var o = new RemoteTrialOptions(); set(o); return o; }
            yield return new TestCaseData(With(o => { })).SetName("an ordinary one");
            yield return new TestCaseData(With(o => { o.batchMs = 1; o.latencyMs = o.jitterMs = 0; })).SetName("a batch for every strike");
            yield return new TestCaseData(With(o => { o.batchMs = 7000; })).SetName("seconds in one batch");
            yield return new TestCaseData(With(o => { o.latencyMs = 300; o.jitterMs = 400; o.lossPercent = 30; o.duplicatePercent = 30; })).SetName("late, lost, doubled and out of order");
            yield return new TestCaseData(With(o => { o.stallAt = 3; o.stallSeconds = 5; })).SetName("a stall across a branch");
            yield return new TestCaseData(With(o => { o.dropAt = 4; o.dropSeconds = 9; o.delayMs = 100; })).SetName("a reconnection");
            yield return new TestCaseData(With(o => { o.delayMs = 0; o.latencyMs = 0; o.jitterMs = 60; })).SetName("no delay at all");
        }

        [TestCaseSource(nameof(Connections))]
        public void ItCountsAsTheWholeRecordDoes(RemoteTrialOptions options)
        {
            double finalMs = SongEnd.Of(Chart()) * 1000;
            for (int seed = 1; seed <= 4; seed++)
            {
                var strikes = RemoteTrialPartner.Play(Chart(), seed);
                var record = new PlayRecord();
                record.Inputs.AddRange(strikes);
                var whole = new ReplayFeed(record).SessionAt(Chart(), finalMs / 1000);
                Assert.That(whole.Good * whole.Ok * whole.Bad * whole.Rolls, Is.GreaterThan(0), "The play has something of each.");
                options.seed = seed;
                foreach (double frame in new[] { 1 / 144.0, 1 / 60.0, 1 / 30.0, 0.31 })
                {
                    double before = double.NegativeInfinity;
                    var (session, _, struck) = Play(strikes, finalMs, options, frame, (time, playout, _, network) =>
                    {
                        Assert.That(playout.JudgedTo, Is.GreaterThanOrEqualTo(before));
                        Assert.That(playout.JudgedTo, Is.LessThanOrEqualTo(Math.Min(time - playout.Delay, network.Inputs.CompleteMs / 1000)));
                        before = playout.JudgedTo;
                    });
                    Assert.That(struck, Is.EqualTo(strikes.Count));
                    Assert.That(State(session), Is.EqualTo(State(whole)), $"seed {seed}, frame {frame}");
                }
            }
        }

        /// <summary>
        /// A kusudama counts as big in a big-only branch condition (R, RB), a balloon does not: shown as a balloon and
        /// popped alone, it still takes the route it takes alone with its ball.
        /// </summary>
        [Test] public void AKusudamaShownAsABalloonCountsAsAKusudama([Values("R,1,5", "RB,1,5", "R,1,6")] string condition, [Values(5, 1, 0, 40)] int count,
            [Values(3, 5, 9)] int hits)
        {
            TaikoChart Parse() => TjaParser.Parse("TITLE:Remote\nBPM:120\nCOURSE:Oni\nLEVEL:8\nBALLOON:" + count + ",2,2,2\n#START\n3040,\n#SECTION\n9000000000000008,\n0,\n"
                + "#BRANCHSTART " + condition + "\n#N\n9008,\n#E\n9008,\n#M\n9008,\n#BRANCHEND\n1000,\n#END");
            var chart = Parse();
            string hash = ChartHash.Of(chart), digest = ChartDigest.Of(chart);
            var record = new PlayRecord();
            record.Inputs.Add((0, 1)); record.Inputs.Add((1040, 0));
            for (int i = 0; i < hits; i++) record.Inputs.Add((2050 + 100 * i, 1 + i % 2));
            foreach (double ms in new[] { 6000.0, 6100, 6200, 8000 }) record.Inputs.Add((ms, 1));
            double end = SongEnd.Of(chart);

            var own = new PlaySession(chart);
            Kusudama.Separate(own);
            foreach (var (ms, type) in record.Inputs) own.Hit(PlayRecord.IsKa(type), ms / 1000);
            own.Advance(end, false);
            int big = own.LongHits[2], master = condition.EndsWith("6") ? 6 : 5;
            Assert.That(own.BranchHistory.Single(), Is.EqualTo(big >= master ? BranchRoute.Master : big >= 1 ? BranchRoute.Expert : BranchRoute.Normal), "Its hits are big ones.");
            Assert.That(own.LongHits[2], Is.EqualTo(count > 0 ? Math.Min(hits, count) : hits));
            Assert.That(Enumerable.Range(2, 4).Select(own.KindOf), Is.All.EqualTo(NoteKind.Balloon));
            Assert.That(chart.Notes.Skip(2).Take(4).Select(n => (n.Kind, n.Moji)), Is.All.EqualTo((NoteKind.Kusudama, NoteMoji.Kusudama)));
            Assert.That((ChartHash.Of(chart), ChartDigest.Of(chart)), Is.EqualTo((hash, digest)));

            var options = new RemoteTrialOptions();
            var network = new RemoteTrialNetwork(record.Inputs, -1000, end * 1000, options);
            var playout = new RemotePlayout(network.Inputs, options.delayMs / 1000.0);
            var partner = new PlaySession(Parse());
            Kusudama.Separate(partner);
            for (double time = -1; time < end + 5; time += 1 / 60.0) { network.Run(time * 1000); playout.Advance(time, partner, (_, _) => { }); }
            Assert.That(State(partner), Is.EqualTo(State(own)));

            // Alone, as anyone plays it back: with a ball of its own.
            var alone = new ReplayFeed(record).SessionAt(Parse(), end);
            Assert.That(alone.KindOf(2), Is.EqualTo(NoteKind.Kusudama));
            Assert.That(State(alone), Is.EqualTo(State(own)));

            var (shown, ball) = (new PlaySession(Parse()), new PlaySession(Parse()));
            Kusudama.Separate(shown);
            for (double time = 0; time < end; time += 1 / 60.0) { shown.Advance(time, true); ball.Advance(time, true); Assert.That(State(shown), Is.EqualTo(State(ball)), $"オート at {time}"); }
        }

        [Test] public void AnInputJudgedOutOfOrderKeepsItsPlace()
        {
            // The sender's music resynced 30 ms back between the two.
            var record = new PlayRecord();
            record.Inputs.Add((20, 1)); record.Inputs.Add((-10, 0)); record.Inputs.Add((195, 0));
            var whole = new ReplayFeed(record).SessionAt(Chart(), 30);
            var inputs = new RemoteInputs();
            inputs.Add(1, new List<(double, int)> { (20, 1) }, 25);
            inputs.Add(2, new List<(double, int)> { (-10, 0), (195, 0) }, 30000);
            var playout = new RemotePlayout(inputs, 0.1);
            var session = new PlaySession(Chart());
            for (double time = -1; time < 31; time += 1 / 60.0) playout.Advance(time, session, (_, _) => { });
            Assert.That(State(session), Is.EqualTo(State(whole)));
        }

        [Test] public void WhatHasNotArrivedIsNotAMiss()
        {
            var inputs = new RemoteInputs();
            var playout = new RemotePlayout(inputs, 0.2);
            var session = new PlaySession(Chart());
            inputs.Add(1, new List<(double, int)>(), 100);
            inputs.Add(3, new List<(double, int)>(), 9000);
            for (double time = -1; time < 5; time += 1 / 60.0) playout.Advance(time, session, (_, _) => { });
            Assert.That(playout.JudgedTo, Is.EqualTo(0.1).Within(1e-9), "Batch 2 is missing.");
            Assert.That(playout.IsStarved, Is.True);
            Assert.That(session.Bad, Is.EqualTo(0));
            inputs.Add(2, new List<(double, int)>(), 200);
            Assert.That(playout.Advance(5, session, (_, _) => { }), Is.True, "Seconds late: brought level at once.");
            Assert.That(playout.JudgedTo, Is.EqualTo(4.8).Within(1e-9));
            Assert.That(session.Bad, Is.GreaterThan(10));
        }

        [Test] public void ALateBatchIsShownInOrderAndALongOneIsCaughtUpInParts()
        {
            var inputs = new RemoteInputs();
            var playout = new RemotePlayout(inputs, 0.1);
            var session = new PlaySession(Chart());
            for (int i = 0; i < 70; i++) playout.Advance(-1 + i / 60.0, session, (_, _) => { });
            // 100 ms late: the strikes of that time follow each other, none dropped into one frame.
            playout.Advance(0.2, session, (_, _) => { });
            inputs.Add(1, Enumerable.Range(0, 10).Select(i => (i * 10.0, 1)).ToList(), 100);
            inputs.Add(2, new List<(double, int)>(), 60000);
            playout.Advance(0.2 + 1 / 60.0, session, (_, _) => { });
            // Nothing was judged before the first batch: that is a catch-up.
            Assert.That(playout.JudgedTo, Is.EqualTo(0.1 + 1 / 60.0).Within(1e-9));

            var flood = new RemoteInputs();
            flood.Add(1, new List<(double, int)>(), 1000);
            var slow = new RemotePlayout(flood, 0);
            var other = new PlaySession(Chart());
            slow.Advance(1, other, (_, _) => { });
            flood.Add(2, Enumerable.Range(0, 1000).Select(i => (1000.0 + i, 1)).ToList(), 2000);
            int struck = 0, frames = 0;
            do { Assert.That(slow.Advance(2, other, (_, _) => { struck++; Assert.That(slow.Silent, Is.True); }), Is.True); frames++; } while (slow.Silent);
            Assert.That(struck, Is.EqualTo(1000));
            Assert.That(frames, Is.EqualTo(4));
        }

        [Test] public void AJitterOfAFewFramesRunsOnFasterNotAtOnce()
        {
            var inputs = new RemoteInputs();
            var playout = new RemotePlayout(inputs, 0.1);
            var session = new PlaySession(Chart());
            inputs.Add(1, new List<(double, int)>(), 1000);
            const double frame = 1 / 60.0;
            double time = 0.5;
            for (; time < 1.2; time += frame) playout.Advance(time, session, (_, _) => { });
            Assert.That(playout.JudgedTo, Is.EqualTo(1).Within(1e-9));
            inputs.Add(2, new List<(double, int)>(), 9000);
            for (int i = 0; i < 20 && playout.JudgedTo < time - 0.1 - frame - 1e-9; i++, time += frame)
            {
                double from = playout.JudgedTo;
                Assert.That(playout.Advance(time, session, (_, _) => { }), Is.False);
                Assert.That(playout.JudgedTo - from, Is.LessThanOrEqualTo(2 * frame + 1e-9));
            }
            Assert.That(playout.JudgedTo, Is.EqualTo(time - frame - 0.1).Within(1e-9));
        }

        [Test] public void TheDelayFollowsTheLeadInAndStaysFromTheSongsStart()
        {
            var inputs = new RemoteInputs();
            inputs.Add(1, new List<(double, int)>(), 60000);
            var playout = new RemotePlayout(inputs, 0.25);
            var session = new PlaySession(Chart());
            double before = double.NegativeInfinity;
            void Frame(double time, double delay)
            {
                playout.Follow(delay, time);
                playout.Advance(time, session, (_, _) => { });
                Assert.That(playout.JudgedTo, Is.GreaterThanOrEqualTo(before), $"at {time}");
                before = playout.JudgedTo;
            }
            Frame(-1, 0.25);
            Assert.That(playout.JudgedTo, Is.EqualTo(-1.25).Within(1e-9));
            Frame(-0.95, 0.4);
            Assert.That(playout.JudgedTo, Is.EqualTo(-1.25).Within(1e-9), "A longer delay waits; it does not go back.");
            Frame(-0.9, 0.4);
            Assert.That(playout.JudgedTo, Is.EqualTo(-1.25).Within(1e-9));
            for (double time = -0.8; time < -0.01; time += 0.05) Frame(time, 0.4);
            Assert.That(playout.Delay, Is.EqualTo(0.4));
            Frame(0, 0.1);
            for (double time = 0.02; time < 3; time += 0.02) Frame(time, 0.3);
            Assert.That(playout.Delay, Is.EqualTo(0.1), "The value at song time 0 holds.");
            Assert.That(playout.JudgedTo, Is.EqualTo(2.98 - 0.1).Within(1e-6));
        }

        [Test] public void APartnerWhoLeftStopsWhereTheirDrumDid()
        {
            var options = new RemoteTrialOptions { dropAt = 3, dropSeconds = 20 };
            var network = new RemoteTrialNetwork(RemoteTrialPartner.Play(Chart(), 1), -1000, 30000, options);
            for (int ms = -1000; ms < 40000; ms += 16) network.Run(ms);
            Assert.That(network.State, Is.EqualTo(RemotePartnerState.Left));
            Assert.That(network.Inputs.IsWhole, Is.False);
            Assert.That(network.Inputs.CompleteMs, Is.LessThan(3000));
        }

        [Test] public void TheDigestIsTheChartAsItIsPlayed()
        {
            string plain = ChartDigest.Of(Chart());
            Assert.That(plain, Does.StartWith("d1:"));
            Assert.That(ChartDigest.Of(Chart()), Is.EqualTo(plain));
            foreach (var options in new[] { new PlayOptions { speed = 20 }, new PlayOptions { inverse = true }, new PlayOptions { display = true } })
            {
                var chart = Chart();
                ChartModifiers.Apply(chart, options, new Random(1));
                Assert.That(ChartDigest.Of(chart), Is.Not.EqualTo(plain), $"speed {options.speed} inverse {options.inverse} display {options.display}");
            }
            // The same shuffle at both machines, from the flipped notes alone.
            var random = new PlayOptions { random = RandomMode.Detarame };
            var here = Chart();
            ChartModifiers.Apply(here, random, new Random(3));
            var sent = new PlayRecord { Speed = random.speed, Random = (int)random.random };
            sent.Flipped.AddRange(ChartModifiers.FlippedIn(here));
            var there = Chart();
            ChartModifiers.Apply(there, sent);
            Assert.That(ChartDigest.Of(there), Is.EqualTo(ChartDigest.Of(here)));
        }
    }
}

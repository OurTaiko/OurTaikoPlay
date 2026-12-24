using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Remote;

namespace OurTaiko.Tests
{
    /// <summary>Remote two-player play's measuring: the server's clock and how late the partner's drum comes.</summary>
    public sealed class RemoteTimingTests
    {
        /// <summary>A ping leaving at a local second, that takes these ms there and back; the server's clock is 5000 ms ahead.</summary>
        static void Trip(RemoteClock clock, double at, double thereMs, double backMs)
        {
            uint id = clock.NextId();
            clock.Sent(id, at);
            clock.Answered(id, at * 1000 + thereMs + 5000, at + (thereMs + backMs) / 1000);
        }

        [Test]
        public void TheServersClockIsReadFromTheFastestTrips()
        {
            var clock = new RemoteClock();
            Assert.That(clock.IsReady, Is.False);
            // Held up on the way back, each alone would put the clock 50 to 200 ms wrong.
            foreach (double held in new[] { 100.0, 250, 400 }) Trip(clock, held, 20, 20 + held);
            for (int i = 0; i < 4; i++) Trip(clock, 10 + i, 21, 20);
            Assert.That(clock.IsReady, Is.True);
            Assert.That(clock.OffsetMs, Is.EqualTo(5000.5).Within(0.01));
            Assert.That(clock.RoundTripMs, Is.EqualTo(41).Within(0.01));
            Assert.That(clock.ToLocal(65000.5), Is.EqualTo(60).Within(1e-4));

            // An answer nobody waits for: of a closed connection, or a second one.
            clock.Sent(1000, 20);
            clock.Forget();
            clock.Answered(1000, 99999, 20.001);
            clock.Answered(1, 99999, 20.001);
            Assert.That(clock.OffsetMs, Is.EqualTo(5000.5).Within(0.01));
        }

        [Test]
        public void TheClockFollowsTheRecentTripsOnly()
        {
            var clock = new RemoteClock();
            for (int i = 0; i < 10; i++) Trip(clock, i, 5, 5);
            // The line got slower for good; the two clocks went on drifting apart.
            for (int i = 0; i < 32; i++)
            {
                uint id = clock.NextId();
                clock.Sent(id, 100 + i);
                clock.Answered(id, (100 + i) * 1000 + 5003 + 30, 100 + i + 0.06);
            }
            Assert.That(clock.OffsetMs, Is.EqualTo(5003).Within(0.01));
        }

        [Test]
        public void TheFeedbackDelayIsTheLeadInsAndStaysFromTheStartOn()
        {
            var delay = new RemoteDelay();
            Assert.That(delay.Ms, Is.EqualTo(RemoteDelay.DefaultMs));
            // The start's agreement took long: at least that much is allowed for, until something is measured.
            delay.SetStartTrip(500, 60);
            Assert.That(delay.Ms, Is.InRange(280, RemoteDelay.MostMs));
            for (int i = 0; i < 4; i++) delay.BatchArrived(290);
            Assert.That(delay.Ms, Is.InRange(280, RemoteDelay.MostMs), "Four say too little.");
            for (int i = 0; i < 20; i++) delay.BatchArrived(290 + i);
            Assert.That(delay.Ms, Is.InRange(308 + 17, 309 + 50));
            double chosen = delay.Ms;
            delay.Fix();
            for (int i = 0; i < 100; i++) delay.BatchArrived(350);
            Assert.That(delay.Ms, Is.EqualTo(chosen));

            for (int i = 0; i < 8; i++) delay.InputArrived(80);
            delay.InputArrived(chosen + 100); delay.InputArrived(chosen + 200);
            Assert.That(delay.LateRate, Is.EqualTo(0.2).Within(1e-9));
            Assert.That(delay.FeedbackMs(0.5), Is.EqualTo(chosen), "A strike in time is shown the delay after it.");
            Assert.That(delay.FeedbackMs(0.95), Is.EqualTo(chosen + 200), "A late one when it comes.");

            // The room's next song begins with what this one measured.
            var next = new RemoteDelay(delay.Measured);
            Assert.That(next.Ms, Is.InRange(370, RemoteDelay.MostMs));
        }

        [Test]
        public void TheFeedbackDelayKeepsItsBounds()
        {
            var near = new RemoteDelay();
            var far = new RemoteDelay();
            for (int i = 0; i < 10; i++) { near.BatchArrived(3); far.BatchArrived(900); }
            Assert.That(near.Ms, Is.EqualTo(250), "However good the line is.");
            Assert.That(far.Ms, Is.EqualTo(RemoteDelay.MostMs));
        }

        [Test]
        public void ThePartnersBatchesCountOnceAndOnlyWithoutAGap()
        {
            var inputs = new RemoteInputs();
            static IReadOnlyList<(double, int)> At(params double[] times) => times.Select(ms => (ms, 1)).ToArray();
            inputs.Add(2, At(30, 20), 100);
            Assert.That((inputs.LastBatch, inputs.Inputs.Count, inputs.CompleteMs), Is.EqualTo((0u, 0, double.NegativeInfinity)));
            inputs.Add(1, At(10), 15);
            inputs.Add(1, At(10), 15);
            inputs.Add(2, At(30, 20), 100);
            Assert.That(inputs.Inputs.Select(i => i.Ms), Is.EqualTo(new[] { 10.0, 30, 20 }), "In the order they were judged, not by time.");
            Assert.That((inputs.LastBatch, inputs.CompleteMs), Is.EqualTo((2u, 100.0)));
            inputs.End(4, 500);
            inputs.Add(4, At(), 480);
            Assert.That((inputs.IsWhole, inputs.CompleteMs), Is.EqualTo((false, 100.0)), "One is still missing.");
            inputs.Add(3, At(), 300);
            Assert.That((inputs.IsWhole, inputs.CompleteMs, inputs.FinalMs), Is.EqualTo((true, 500.0, 500.0)));
        }
    }
}

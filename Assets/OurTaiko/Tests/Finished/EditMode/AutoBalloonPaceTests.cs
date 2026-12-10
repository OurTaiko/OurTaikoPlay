using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Autoplay strikes a drumroll 30 times a second; a balloon or kusudama is struck evenly so that it
    /// breaks on its tail, up to 60 a second.
    /// </summary>
    public sealed class AutoBalloonPaceTests
    {
        /// <summary>
        /// A chart of `body` with the BALLOON: list `balloon`. At BPM 120 a measure is 2 s: the long
        /// note of "x008," runs 0-1.5 s.
        /// </summary>
        static TaikoChart Parse(string body, string balloon) => TjaParser.Parse(
            "BPM:120\nCOURSE:Oni\nLEVEL:8\nBALLOON:" + balloon + "\n#START\n" + body + "\n#END");

        static void Play(PlaySession session, double from, double to)
        {
            for (double t = from; t < to; t += 1 / 60.0) session.Advance(t, true);
            session.Advance(to, true);
        }

        [Test] public void DrumrollKeepsThirtyASecond()
        {
            var session = new PlaySession(Parse("5008,", "4"));
            Play(session, -0.5, 2);
            Assert.That(session.LongHits[0], Is.EqualTo(46), "1.5 s at 30 a second, plus the hit on the start.");
        }

        [Test] public void EasyBalloonSlowsDownToBreakOnItsTail()
        {
            // 30 a second would break it at 4/30 s; 4/1.5 a second breaks it on the tail.
            var session = new PlaySession(Parse("7008,", "5"));
            Play(session, -0.5, 0.75);
            Assert.That(session.LongHits[0], Is.EqualTo(3), "Hits at 0, 0.375 and 0.75 s.");
            Play(session, 0.75, 1.49);
            Assert.That(session.Resolved[0], Is.False);
            Assert.That(session.LongHits[0], Is.EqualTo(4));
            session.Advance(1.5, true);
            Assert.That(session.Resolved[0], Is.True);
            Assert.That(session.LongHits[0], Is.EqualTo(5));
        }

        [Test] public void BalloonOfOneBreaksOnItsFirstHit()
        {
            var session = new PlaySession(Parse("7008,", "1"));
            session.Advance(0, true);
            Assert.That(session.Resolved[0], Is.True);
            Assert.That(session.LongHits[0], Is.EqualTo(1));
        }

        [Test] public void HardBalloonBreaksOnItsTail()
        {
            // 40 hits need 39/1.5 = 26 a second.
            var session = new PlaySession(Parse("7008,", "40"));
            Play(session, -0.5, 1.49);
            Assert.That(session.Resolved[0], Is.False);
            Assert.That(session.LongHits[0], Is.EqualTo(39));
            session.Advance(1.5, true);
            Assert.That(session.Resolved[0], Is.True);
            Assert.That(session.LongHits[0], Is.EqualTo(40));
        }

        [Test] public void LongHitsAheadFollowTheFasterPace()
        {
            var session = new PlaySession(Parse("7008,", "40"));
            for (double t = -0.5; t < 2; t += 1 / 120.0)
            {
                int ahead = session.AutoLongHitsBy(0, t);
                session.Advance(t, true);
                Assert.That(session.LongHits[0], Is.EqualTo(ahead), "balloon at " + t);
            }
        }

        [Test] public void BalloonPastSixtyASecondStaysUnbroken()
        {
            var session = new PlaySession(Parse("7008,", "100"));
            Play(session, -0.5, 2);
            Assert.That(session.LongHits[0], Is.EqualTo(91), "1.5 s at 60 a second, plus the hit on the start.");
            Assert.That(session.Resolved[0], Is.True, "It ends at its tail.");
        }

        [Test] public void KusudamaBreaksOnItsTail()
        {
            var session = new PlaySession(Parse("9008,", "40"));
            var ball = session.KusudamaOf(0);
            Play(session, -0.5, 1.49);
            Assert.That(ball.IsBroken, Is.False);
            session.Advance(1.5, true);
            Assert.That(ball.IsBroken, Is.True);
            Assert.That(ball.BrokenAt, Is.EqualTo(1.5));
        }

        [Test] public void TwoAutoplaySeatsBreakASharedKusudamaOnItsTail()
        {
            var first = new PlaySession(Parse("9008,", "40"));
            var second = new PlaySession(Parse("9008,", "30"));
            Kusudama.Share(first, second);
            var ball = first.KusudamaOf(0);
            for (double t = -0.5; t < 1.49; t += 1 / 60.0) { first.Advance(t, true); second.Advance(t, true); }
            Assert.That(ball.IsBroken, Is.False);
            first.Advance(1.5, true); second.Advance(1.5, true);
            Assert.That(ball.IsBroken, Is.True);
            Assert.That(new[] { first.Rolls, second.Rolls }, Is.EqualTo(new[] { 40, 30 }));
        }
    }
}

using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The Ad-Lib (F): hidden, hit with either colour within 可 and then judged like a small note (良/可,
    /// combo, gauge), but left out of the note count, so its points are a bonus. Its 良 and 可 are
    /// counted apart (AdLibGood, AdLibOk), not in Good and Ok. Never 不可, never missed.
    /// </summary>
    public sealed class AdLibTests
    {
        static TaikoChart Chart(string body) => TjaParser.Parse("TITLE:Test\nBPM:120\nCOURSE:Oni\n#START\n" + body + "\n#END");
        static PlaySession Session(string body) => new PlaySession(Chart(body));
        /// <summary>A measure of 32 slots that begins with `head`: a note every 62.5 ms.</summary>
        static string Thirtyseconds(string head) => head.PadRight(32, '0') + ",";

        [Test] public void EitherColourJudgesItLikeASmallNote()
        {
            var don = Session("F000,");
            Assert.That(don.Hit(false, 0.01), Is.EqualTo(Judgment.Good));
            Assert.That(don.AdLibGood, Is.EqualTo(1));
            Assert.That(don.Good, Is.Zero);
            Assert.That(don.Combo, Is.EqualTo(1));
            Assert.That(don.Gauge, Is.GreaterThan(0));
            Assert.That(don.TimingOffsetMs(0), Is.EqualTo(10).Within(1e-6));

            var ka = Session("F000,");
            Assert.That(ka.Hit(true, -0.05), Is.EqualTo(Judgment.Ok));
            Assert.That(ka.AdLibOk, Is.EqualTo(1));
            Assert.That(ka.Ok, Is.Zero);
        }

        [Test] public void ItScoresOnTopOfTheNotes()
        {
            var plain = ShinuchiScoring.Of(Chart("1000,"));
            var stats = ShinuchiScoring.Of(Chart("1F00,"));
            Assert.That(stats.JudgeableNotes, Is.EqualTo(1));
            var session = Session("1F00,");
            Assert.That(session.BaseScore, Is.EqualTo(plain.GoodPoints));
            Assert.That(session.KiwamiThreshold, Is.EqualTo(plain.KiwamiThreshold));
            Assert.That(session.Hit(false, 0), Is.EqualTo(Judgment.Good));
            Assert.That(session.Hit(true, 0.5), Is.EqualTo(Judgment.Good));
            Assert.That(session.Score, Is.EqualTo(2 * session.BaseScore));
        }

        [Test] public void LeftAloneItIsNeitherBadNorMissed()
        {
            var session = Session("1F10,");
            Assert.That(session.Hit(false, 0), Is.EqualTo(Judgment.Good));
            session.Advance(0.7, false);
            Assert.That(session.Hit(false, 1), Is.EqualTo(Judgment.Good));
            session.Advance(2, false);
            Assert.That(session.Bad, Is.Zero);
            Assert.That(session.Missed[1], Is.False);
            Assert.That(session.Resolved[1], Is.True);
            Assert.That(session.Combo, Is.EqualTo(2));
        }

        [Test] public void APressInItsBadRangeIgnoresIt()
        {
            var session = Session("F000,");
            Assert.That(session.Hit(false, -0.09), Is.EqualTo(Judgment.None));
            Assert.That(session.Resolved[0], Is.False);
            Assert.That(session.Bad, Is.Zero);

            // A don already 不可, then an Ad-Lib 24 ms ahead: the press goes to the Ad-Lib.
            var late = Session(Thirtyseconds("10F"));
            Assert.That(late.Hit(false, 0.101), Is.EqualTo(Judgment.Good));
            Assert.That(late.Resolved[1], Is.True);
            Assert.That(late.Resolved[0], Is.False);
        }

        /// <summary>OpenTaiko judges an Ad-Lib from the nearest: a press between it and the next note goes to the nearer.</summary>
        [Test] public void APressBetweenItAndTheNextNoteGoesToTheNearer()
        {
            var nearAdLib = Session(Thirtyseconds("F1"));
            Assert.That(nearAdLib.Hit(false, 0.02), Is.EqualTo(Judgment.Good));
            Assert.That(nearAdLib.Resolved[0], Is.True);
            Assert.That(nearAdLib.Resolved[1], Is.False);

            var nearDon = Session(Thirtyseconds("F1"));
            Assert.That(nearDon.Hit(false, 0.04), Is.EqualTo(Judgment.Good));
            Assert.That(nearDon.Resolved[1], Is.True);
            Assert.That(nearDon.Resolved[0], Is.False);
        }

        /// <summary>A note after the Ad-Lib, already passed and within 可, comes first; one before it is hidden by it.</summary>
        [Test] public void PastNotesAroundIt()
        {
            var after = Session(Thirtyseconds("F1"));
            Assert.That(after.Hit(false, 0.07), Is.EqualTo(Judgment.Good));
            Assert.That(after.Resolved[1], Is.True);
            Assert.That(after.Hit(false, 0.072), Is.EqualTo(Judgment.Ok));
            Assert.That(after.Resolved[0], Is.True);

            var before = Session(Thirtyseconds("1F"));
            Assert.That(before.Hit(false, 0.064), Is.EqualTo(Judgment.Good));
            Assert.That(before.Resolved[1], Is.True);
            Assert.That(before.Resolved[0], Is.False);
        }

        [Test] public void AutoplayHitsIt()
        {
            var session = Session("1F2F,");
            Assert.That(ShinuchiScoring.Of(session.Chart).JudgeableNotes, Is.EqualTo(2));
            session.Advance(2, true);
            Assert.That(session.Good, Is.EqualTo(2));
            Assert.That(session.AdLibGood, Is.EqualTo(2));
            Assert.That(session.MaxCombo, Is.EqualTo(4));
            Assert.That(session.Score, Is.EqualTo(4 * session.BaseScore));
        }
    }
}

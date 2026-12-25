using System.Linq;
using NUnit.Framework;
using OurTaiko.Chara;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The backdrop dancers: the troupe's shared playhead (Nijiiro ArcadeDancerGroup's rules) and
    /// each dancer's timeline baked into one .otanim clip.
    /// </summary>
    public sealed class DancerTests
    {
        /// <summary>
        /// A troupe of five at 150 BPM whose playhead is at rig frame `frame`; `time` is the song time
        /// of that frame. 150 BPM is 100 rig frames a second, so the half-second way in is 50 of them
        /// and the playhead starts at 30, landing the opening troupe on 80.
        /// </summary>
        static DancerTroupe TroupeAt(double frame, out double time)
        {
            var troupe = new DancerTroupe(Enumerable.Repeat(new DancerRig(800, 80, 720), 5).ToArray());
            troupe.Advance(0, 150);
            time = (frame - 30) / 100;
            troupe.Advance(time, 150);
            return troupe;
        }

        static int[] Frames(DancerTroupe troupe) => Enumerable.Range(0, troupe.Slots).Select(troupe.FrameOf).ToArray();

        [Test]
        public void ThreeHopInTogetherAndLoopTheDance()
        {
            var troupe = new DancerTroupe(Enumerable.Repeat(new DancerRig(800, 80, 720), 5).ToArray());
            troupe.Advance(10, 150);
            Assert.That(Frames(troupe), Is.EqualTo(new[] { 0, 0, 0, -1, -1 }), "They are on stage from the start.");
            troupe.Advance(10.495, 150);
            Assert.That(Frames(troupe), Is.EqualTo(new[] { 79, 79, 79, -1, -1 }));
            troupe.Advance(10.505, 150);
            Assert.That(Frames(troupe), Is.EqualTo(new[] { 80, 80, 80, -1, -1 }), "Landed on the phrase half a second in.");
            troupe.Advance(16.895, 150);
            Assert.That(troupe.FrameOf(0), Is.EqualTo(719));
            troupe.Advance(17.005, 150);
            Assert.That(troupe.FrameOf(0), Is.EqualTo(90), "The dance loops without replaying the hop in.");
        }

        [Test]
        public void LeavingFinishesThePhraseThenPlaysTheWayOut()
        {
            var troupe = TroupeAt(100, out double time);
            troupe.SetCount(4);
            troupe.Advance(time + 1.505, 150);
            troupe.SetCount(3);
            Assert.That(troupe.Active, Is.EqualTo(3));
            Assert.That(troupe.FrameOf(3), Is.EqualTo(250));
            troupe.Advance(time + 2.195, 150);
            Assert.That(troupe.FrameOf(3), Is.EqualTo(319));
            troupe.Advance(time + 2.305, 150);
            Assert.That(troupe.FrameOf(3), Is.EqualTo(736), "The way out starts on the phrase at 320, half a second for its 80 frames.");
            troupe.Advance(time + 2.695, 150);
            Assert.That(troupe.FrameOf(3), Is.EqualTo(799));
            troupe.Advance(time + 2.705, 150);
            Assert.That(troupe.FrameOf(3), Is.EqualTo(-1));
            Assert.That(troupe.FrameOf(0), Is.EqualTo(370));
        }
    }
}

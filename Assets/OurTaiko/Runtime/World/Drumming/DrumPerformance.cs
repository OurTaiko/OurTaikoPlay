using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace OurTaiko.World
{
    /// <summary>
    /// What someone plays, as it becomes known, and how it looks at a time. A stroke is raised for only once it is
    /// known: told far enough ahead (some 0.7 s) of the time that is shown, a play looks as it does when all of it is
    /// known from the start, which is as OTView shows it. What comes later than that changes nothing already seen: the
    /// hand goes on from where it is and still strikes on time, with a smaller swing.
    /// </summary>
    public sealed class DrumPerformance
    {
        /// <summary>Forward by more than this at once (seconds), or back, is a jump: the hands are where they belong at once.</summary>
        const double Jump = 0.25;
        /// <summary>How long a hand takes to come over to what it has just learnt: until its next hit, within these.</summary>
        const double Shortest = 0.05, Longest = 0.25;

        /// <summary>What a hand was away from where it belonged when it learnt more, and from when until when that goes.</summary>
        struct Lag
        {
            public DrumHand By;
            public double From, Until;
            public DrumHand At(double time) => time >= Until ? default : By * (1 - DrumStrokes.Smooth((float)((time - From) / (Until - From))));
        }

        readonly DrumGeometry g;
        readonly DrumStrokes strokes;
        readonly DrumHand[] shown = new DrumHand[2];
        readonly Lag[] lags = new Lag[2];
        double shownAt, known;
        bool changed;

        public DrumPerformance(DrumGeometry geometry = null)
        {
            g = geometry ?? DrumGeometry.Default;
            strokes = new DrumStrokes(g);
            Clear();
        }

        /// <summary>For another play.</summary>
        public void Clear()
        {
            strokes.Clear();
            shownAt = double.NaN;
            known = double.NegativeInfinity;
            changed = false;
        }

        /// <summary>A hit in chart time (ms), of PlayRecord's type. It is played once Known has reached it.</summary>
        public void Append(double ms, int type)
        {
            strokes.Add(ms / 1000, type);
            changed = true;
        }

        /// <summary>Every hit up to this chart time (ms) has been appended; what is appended beyond it may still have others before it.</summary>
        public void Known(double ms)
        {
            if (ms / 1000 <= known) return;
            known = ms / 1000;
            changed = true;
        }

        /// <summary>A whole play at once.</summary>
        public void Play(IEnumerable<(double Ms, int Type)> inputs)
        {
            Clear();
            foreach (var (ms, type) in inputs) Append(ms, type);
            Known(double.PositiveInfinity);
        }

        /// <summary>Poses the person of `pose` (none for null) as they are at a chart time (ms). Asked frame after frame.</summary>
        public void Pose(double ms, DrumPose pose)
        {
            if (pose == null) return;
            double time = ms / 1000;
            bool learnt = changed && strokes.Make(known);
            changed = false;
            bool jumped = !(time >= shownAt && time - shownAt <= Jump);
            for (int hand = 0; hand < 2; hand++)
            {
                if (jumped) lags[hand] = default;
                else if (learnt) Learn(hand);
                shown[hand] = DrumStick.HandAt(strokes, hand, time, g) + lags[hand].At(time);
                shown[hand].Lift = Math.Max(shown[hand].Lift, 0);
            }
            shownAt = time;
            pose.Body.Stand(shown[0], shown[1], time, pose);
        }

        /// <summary>The hand goes on from where it was last seen, though it would now have been elsewhere.</summary>
        void Learn(int hand)
        {
            var reach = strokes.ReachAt(hand, shownAt);
            var by = shown[hand] - DrumStick.HandAt(strokes, hand, shownAt, g);
            if (IsSame(by, lags[hand].At(shownAt))) return;
            double next = reach.To < 0 ? double.PositiveInfinity : strokes.Of(hand)[reach.To].Time;
            lags[hand] = new Lag { By = by, From = shownAt, Until = Math.Clamp(next, shownAt + Shortest, shownAt + Longest) };
        }

        static bool IsSame(in DrumHand a, in DrumHand b)
        {
            const float Little = 1e-4f;
            var off = a - b;
            return math.all(math.abs(off.At) < Little)
                && Math.Abs(off.Inward) < Little && Math.Abs(off.Lift) < Little && Math.Abs(off.Arm) < Little;
        }
    }
}

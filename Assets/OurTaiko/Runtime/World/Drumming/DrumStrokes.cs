using System;
using System.Collections.Generic;
using OurTaiko.Online;
using Unity.Mathematics;

namespace OurTaiko.World
{
    /// <summary>Two hits from one swing: on one surface as the stick bounces, or from the rim to the face or the other way.</summary>
    public enum DrumRoll : byte { None, Same, KaDon, DonKa }

    /// <summary>
    /// One hand's stroke, at a time in seconds. `N` numbers the hand's swings, for the small differences between them;
    /// `Arm` is how much of it the arm makes: 1 for one on its own, little in a stream, which is played from the
    /// wrists. `Roll` is set on the second hit of a swing that makes two.
    /// </summary>
    public struct DrumStroke
    {
        public double Time;
        public int N;
        public float Arm;
        public bool Rim;
        public DrumRoll Roll;
    }

    /// <summary>A stick at a time.</summary>
    public struct DrumReach
    {
        /// <summary>0 as it touches the drum, 1 at the top of a full stroke.</summary>
        public float Lift;
        /// <summary>The strokes it comes from and goes to, by their place among the hand's; -1 before the first and after the last.</summary>
        public int From, To;
        /// <summary>How far it is from the one's place to the other's, 0–1.</summary>
        public float Across;
        /// <summary>How much the arm moves with the stick (DrumStroke.Arm).</summary>
        public float Arm;
    }

    /// <summary>
    /// What each hand does, from the presses alone: which strokes it makes and, at any time, how far the stick is
    /// raised and between which two places it is. OTView's src/hands/motion.ts, but that the presses may come bit by
    /// bit: only the strokes that a new one can change are made again, and are what all at once would have made.
    /// </summary>
    public sealed class DrumStrokes
    {
        /// <summary>A stroke among both hands' in time order.</summary>
        struct Step
        {
            public int Hand, Index;
            /// <summary>It and the next can be one swing.</summary>
            public bool Swing;
            /// <summary>It comes with the other hand's before it, as one hit.</summary>
            public bool Both;
            /// <summary>How much of a stream's gap is before it, and the stroke's Arm by that, were it no roll.</summary>
            public float Pace, Arm;
        }

        readonly DrumGeometry g;
        /// <summary>Sorted by time; those at one time in the order they came.</summary>
        readonly List<(double Time, int Type)> presses = new List<(double, int)>();
        readonly DrumStroke[][] hands = { new DrumStroke[64], new DrumStroke[64] };
        readonly int[] counts = new int[2];
        Step[] line = new Step[128];
        int lineCount;
        /// <summary>Of the last few hits, as Settle comes along them.</summary>
        readonly float[] paces;
        /// <summary>The strokes are those of the presses up to `made`, but for ones added since from `added` on.</summary>
        double made, added;

        public DrumStrokes(DrumGeometry geometry)
        {
            g = geometry;
            paces = new float[geometry.Settle];
            Clear();
        }

        /// <summary>A hand's strokes in time order. 0 is the left.</summary>
        public ReadOnlySpan<DrumStroke> Of(int hand) => new ReadOnlySpan<DrumStroke>(hands[hand], 0, counts[hand]);

        public void Clear()
        {
            presses.Clear();
            counts[0] = counts[1] = lineCount = 0;
            made = double.NegativeInfinity;
            added = double.PositiveInfinity;
        }

        /// <summary>Takes a press at a time in seconds; what it changes shows after Make.</summary>
        /// <param name="type">PlayRecord's: 0 left ka, 1 left don, 2 right don, 3 right ka.</param>
        public void Add(double time, int type)
        {
            // A record can go back in time by a little, as the game's clock is corrected.
            int at = presses.Count;
            while (at > 0 && presses[at - 1].Time > time) at--;
            presses.Insert(at, (time, type));
            added = math.min(added, time);
        }

        /// <summary>Makes the strokes of the presses up to a time, which only ever goes on; whether there is anything new.</summary>
        public bool Make(double until)
        {
            int next = presses.Count;
            while (next > 0 && (presses[next - 1].Time >= added || presses[next - 1].Time > made)) next--;
            added = double.PositiveInfinity;
            made = until;
            if (next == presses.Count || presses[next].Time > until) return false;

            // What was struck from there on is made anew.
            int kept = lineCount;
            for (; kept > 0 && At(kept - 1).Time >= presses[next].Time; kept--) counts[line[kept - 1].Hand]--;
            int left = counts[0], right = counts[1];
            for (; next < presses.Count && presses[next].Time <= until; next++)
            {
                var (time, type) = presses[next];
                int hand = PlayRecord.IsRight(type) ? 1 : 0, count = counts[hand];
                if (count > 0 && time - hands[hand][count - 1].Time < g.OneStroke) continue;
                if (count == hands[hand].Length) Array.Resize(ref hands[hand], count * 2);
                hands[hand][count] = new DrumStroke { Time = time, Rim = PlayRecord.IsKa(type) };
                counts[hand]++;
            }
            lineCount = counts[0] + counts[1];
            if (line.Length < lineCount) Array.Resize(ref line, math.ceilpow2(lineCount));
            for (int i = kept; i < lineCount; i++)
            {
                bool isLeft = right == counts[1] || (left < counts[0] && hands[0][left].Time <= hands[1][right].Time);
                line[i] = isLeft ? new Step { Hand = 0, Index = left++ } : new Step { Hand = 1, Index = right++ };
            }
            // A swing looks at the ones before and after it, two hits away: so three turns of the hands back, what is
            // new changes nothing any more.
            int first = kept;
            for (int turn = 0; turn < 3 && first > 0; turn++)
            {
                first--;
                while (SameHand(first - 1)) first--;
            }
            FindRolls(first);
            Settle(first);
            return true;
        }

        ref DrumStroke At(int i) => ref hands[line[i].Hand][line[i].Index];
        double Gap(int i) => i >= 0 && i + 1 < lineCount ? At(i + 1).Time - At(i).Time : double.PositiveInfinity;
        bool SameHand(int i) => i >= 0 && i + 1 < lineCount && line[i].Hand == line[i + 1].Hand;
        DrumRoll KindOf(int i) => At(i).Rim == At(i + 1).Rim ? DrumRoll.Same : At(i).Rim ? DrumRoll.KaDon : DrumRoll.DonKa;
        DrumGeometry.RollGaps GapsOf(DrumRoll kind) => kind == DrumRoll.Same ? g.Same : kind == DrumRoll.KaDon ? g.KaDon : g.DonKa;
        bool IsSwing(int i) => i >= 0 && i < lineCount && line[i].Swing;

        /// <summary>The hits i and i + 1 can be one swing.</summary>
        bool Near(int i)
        {
            if (!SameHand(i)) return false;
            var gaps = GapsOf(KindOf(i)).Chained;
            double gap = Gap(i);
            return gap >= gaps.x && gap <= gaps.y;
        }

        /// <summary>
        /// Finds the swings that made two hits. The record has the drum's side, not what struck it: two fingers of one
        /// hand on a keyboard are a roll too. More hits than two on one side are as many swings of two.
        /// </summary>
        void FindRolls(int first)
        {
            for (int i = first; i < lineCount; i++)
            {
                line[i].Swing = false;
                ref var stroke = ref At(i);
                stroke.Roll = DrumRoll.None;
                stroke.N = line[i].Index;
            }
            for (int i = first; i < lineCount;)
            {
                int end = i;
                while (Near(end)) end++;
                // An odd run leaves one hit over: the first with a wider gap after it than the next has, else the last.
                for (; i < end; i += 2)
                {
                    if ((end - i) % 2 == 0 && Gap(i) > Gap(i + 1)) i++;
                    line[i].Swing = true;
                }
                i = math.max(i, end + 1);
            }
            for (int i = first; i < lineCount; i++)
            {
                if (!line[i].Swing) continue;
                var kind = KindOf(i);
                bool chained = (IsSwing(i - 2) && Gap(i - 1) < g.Change) || (IsSwing(i + 2) && Gap(i + 1) < g.Change);
                if (!chained)
                {
                    // On its own it is also quicker than the hands change around it.
                    var alone = GapsOf(kind).Alone;
                    double gap = Gap(i), changes = (SameHand(i - 1) ? gap : Gap(i - 1)) + (SameHand(i + 1) ? gap : Gap(i + 1));
                    if (gap < alone.x || gap > alone.y || gap * 2 > changes) continue;
                }
                ref var second = ref At(i + 1);
                second.Roll = kind;
                second.N = At(i).N;
            }
        }

        /// <summary>Gives every stroke its `Arm`: the more of the last few gaps are a stream's, the less.</summary>
        void Settle(int first)
        {
            Array.Clear(paces, 0, paces.Length);
            for (int i = first - 1, room = paces.Length; i >= 0 && room > 0; i--) if (!line[i].Both) paces[--room] = line[i].Pace;
            float arm = first > 0 ? line[first - 1].Arm : 1;
            for (int i = first, struck = 0; i < lineCount; i++)
            {
                ref var step = ref line[i];
                double gap = Gap(i - 1);
                // Both hands at once are one hit of the line, and move alike.
                step.Both = i > 0 && !SameHand(i - 1) && gap < g.Together;
                if (!step.Both)
                {
                    step.Pace = Smooth((float)((g.Apart - gap) / (g.Apart - g.Stream)));
                    paces[struck++ % paces.Length] = step.Pace;
                    float stream = 0;
                    foreach (float each in paces) stream += each / paces.Length;
                    // A gap ends the stream at once.
                    arm = 1 - (1 - g.LeastArm) * math.min(stream, step.Pace);
                }
                step.Arm = arm;
                ref var stroke = ref At(i);
                stroke.Arm = arm;
                // A roll is one swing; from surface to surface the arm would be far too slow.
                if (stroke.Roll == DrumRoll.None) continue;
                ref var one = ref At(i - 1);
                stroke.Arm = one.Arm = stroke.Roll == DrumRoll.Same ? one.Arm : g.LeastArm;
            }
        }

        /// <summary>The place of a hand's last stroke at or before a time, -1 before all.</summary>
        int LastBefore(int hand, double time)
        {
            int low = 0, high = counts[hand];
            while (low < high)
            {
                int middle = (low + high) >> 1;
                if (hands[hand][middle].Time <= time) low = middle + 1; else high = middle;
            }
            return low - 1;
        }

        public DrumReach ReachAt(int hand, double time)
        {
            int i = LastBefore(hand, time);
            bool hasFrom = i >= 0, hasTo = i + 1 < counts[hand];
            var reach = new DrumReach { From = i, To = hasTo ? i + 1 : -1 };
            DrumStroke from = hasFrom ? hands[hand][i] : default, to = hasTo ? hands[hand][i + 1] : default;
            float fromArm = hasFrom ? from.Arm : 1, waiting = hasFrom ? Rebound((float)(time - from.Time)) : g.Rest;
            if (!hasTo)
            {
                reach.Lift = waiting;
                reach.Arm = fromArm;
                return reach;
            }
            double gap = hasFrom ? to.Time - from.Time : double.PositiveInfinity;
            float u = (float)((time - from.Time) / gap);
            if (hasFrom && to.Roll != DrumRoll.None)
            {
                // Thrown back by the drum, or carried over to the other surface: the hand stays down.
                reach.Lift = math.min(g.HighestBounce, (float)gap * g.Bounce) * 4 * u * (1 - u);
                reach.Across = Smooth(u);
                return reach;
            }
            if (gap <= g.Flowing)
            {
                float off = u < g.UpPart ? 1 - u / g.UpPart : (u - g.UpPart) / (1 - g.UpPart);
                reach.Lift = PeakFor((float)gap) * (1 - off * off);
                reach.Across = Smooth((u - g.OverFrom) / g.OverPart);
                reach.Arm = math.lerp(from.Arm, to.Arm, Smooth(u));
                return reach;
            }
            float left = (float)(to.Time - time), fallen = 1 - left / g.Down;
            reach.Lift = left >= g.Down ? waiting + (1 - waiting) * Smooth(1 - (left - g.Down) / g.Raise) : 1 - fallen * fallen;
            reach.Across = Smooth(1 - (left - g.Down * g.There) / (g.Raise + g.Down * (1 - g.There)));
            reach.Arm = math.lerp(fromArm, to.Arm, reach.Across);
            return reach;
        }

        /// <summary>How high a stroke is raised, by the time there is for it.</summary>
        float PeakFor(float gap) => math.min(1, math.max(g.PeakLeast, math.pow(gap / g.PeakFull, g.PeakPower)));

        /// <summary>Bouncing off the drum and settling to rest, so many seconds after a hit.</summary>
        float Rebound(float since)
        {
            float off = 1 - math.saturate(since / g.ReboundUp);
            return (1 - off * off) * (g.ReboundLift + (g.Rest - g.ReboundLift) * Smooth((since - g.ReboundUp) / g.ReboundSettles));
        }

        internal static float Smooth(float n) => math.smoothstep(0, 1, n);

        /// <summary>A number in -1…1 that is always the same for a stroke: no two are struck quite alike.</summary>
        internal static float Varied(int n, int hand, int what)
        {
            unchecked
            {
                uint h = ((uint)(n + 1) * 0x9e3779b1) ^ ((uint)(hand + 1) * 0x85ebca6b) ^ ((uint)(what + 1) * 0xc2b2ae35);
                h = (h ^ (h >> 15)) * 0x2c1b3c6d;
                h ^= h >> 13;
                return (float)(h / (double)uint.MaxValue * 2 - 1);
            }
        }
    }
}

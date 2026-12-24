using Unity.Mathematics;

namespace OurTaiko.World
{
    /// <summary>
    /// What a hand does with its stick at a time, over the drum's face. All of an arm follows from these few numbers,
    /// so that where they do not jump nothing does.
    /// </summary>
    public struct DrumHand
    {
        /// <summary>Where the stick is above, in the face's own axes: right and up along it, and out of it.</summary>
        public float3 At;
        /// <summary>How far the stick points in from straight up the face as it strikes, in radians.</summary>
        public float Inward;
        /// <summary>DrumReach's.</summary>
        public float Lift, Arm;

        public static DrumHand operator +(in DrumHand a, in DrumHand b) =>
            new DrumHand { At = a.At + b.At, Inward = a.Inward + b.Inward, Lift = a.Lift + b.Lift, Arm = a.Arm + b.Arm };
        public static DrumHand operator *(in DrumHand a, float by) =>
            new DrumHand { At = a.At * by, Inward = a.Inward * by, Lift = a.Lift * by, Arm = a.Arm * by };
        public static DrumHand operator -(in DrumHand a, in DrumHand b) => a + b * -1;
    }

    /// <summary>
    /// Where the sticks strike a drum and how they lie over it: the second half of OTView's src/hands/drum.ts. In the
    /// player's own place, who stands at the origin squarely before their drum; so it is the same at both seats.
    /// </summary>
    public static class DrumStick
    {
        /// <summary>A stick: the middle of the hand on it, and from there to the tip.</summary>
        public struct Line { public float3 Grip, Direction; }

        public static float Side(int hand) => hand == 0 ? -1 : 1;

        public static DrumHand HandAt(DrumStrokes strokes, int hand, double time, DrumGeometry g)
        {
            var reach = strokes.ReachAt(hand, time);
            var all = strokes.Of(hand);
            int from = reach.From >= 0 ? reach.From : reach.To, to = reach.To >= 0 ? reach.To : reach.From;
            var hold = new DrumHand { Lift = reach.Lift, Arm = reach.Arm };
            if (from < 0)
            {
                Land(null, hand, g, out hold.At, out hold.Inward);
                return hold;
            }
            Land(all[from], hand, g, out var fromAt, out float fromInward);
            Land(all[to], hand, g, out var toAt, out float toInward);
            hold.At = math.lerp(fromAt, toAt, reach.Across);
            hold.Inward = math.lerp(fromInward, toInward, reach.Across);
            return hold;
        }

        /// <summary>
        /// Where a stroke lands: on the upper half, left and right; on the rim's upper corners. In a stream (less Arm)
        /// the two are nearer each other and hit after hit is at one spot.
        /// </summary>
        public static void Land(DrumStroke? stroke, int hand, DrumGeometry g, out float3 at, out float inward)
        {
            float side = Side(hand), arm = stroke?.Arm ?? 1, loose = Mix(g.Stray, arm);
            float a = 0, b = 0;
            if (stroke is DrumStroke one)
            {
                a = DrumStrokes.Varied(one.N, hand, 0) * loose;
                b = DrumStrokes.Varied(one.N, hand, 1) * loose;
            }
            if (stroke?.Rim != true)
            {
                at = new float3(side * (Mix(g.DonAside, arm) + a * g.DonStray.x), Mix(g.DonUp, arm) + b * g.DonStray.y, g.DonOff);
                inward = Mix(g.InwardDon, arm);
                return;
            }
            math.sincos(math.radians(Mix(g.KaDegrees, arm) + a * g.KaStray), out float sin, out float cos);
            at = new float3(side * sin * g.RimRadius, cos * g.RimRadius, g.KaOff);
            inward = Mix(g.InwardKa, arm);
        }

        static float Mix(float2 between, float arm) => math.lerp(between.x, between.y, arm);

        /// <summary>The drum's face before someone `away` from it: its middle, and its axes along it and out of it. Across is x.</summary>
        public static void Face(DrumGeometry g, float height, float away, out float3 centre, out float3 along, out float3 outward)
        {
            math.sincos(g.Tilt, out float sin, out float cos);
            centre = new float3(0, height, -away);
            along = new float3(0, cos, -sin);
            outward = new float3(0, sin, cos);
        }

        public static Line Hold(in DrumHand hold, int hand, DrumGeometry g, float3 centre, float3 along, float3 outward)
        {
            float side = Side(hand);
            var across = new float3(1, 0, 0);
            var tip = centre + across * hold.At.x + along * hold.At.y + outward * hold.At.z;
            // As it strikes.
            math.sincos(side * hold.Inward, out float yawSin, out float yawCos);
            math.sincos(g.Strike, out float strikeSin, out float strikeCos);
            var direction = along * (strikeCos * yawCos) - across * (strikeCos * yawSin) - outward * strikeSin;
            var line = new Line { Grip = tip - direction * g.GripToTip };
            // Raised: the hand up and off the drum, the stick turned back and outward by the wrist about the hand.
            line.Grip += outward * (hold.Lift * g.Rise * g.RisingOut);
            line.Grip.y += hold.Lift * g.Rise * g.RisingUp;
            var axis = math.normalize(math.cross(direction, outward));
            direction = math.rotate(quaternion.AxisAngle(axis, hold.Lift * g.Swing), direction);
            line.Direction = math.rotate(quaternion.AxisAngle(outward, -side * hold.Lift * g.Open), direction);
            return line;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Mathematics;

namespace OurTaiko.World
{
    /// <summary>
    /// How a hand holds its stick: OTView's src/hands/grip.ts. The stick crosses the palm from the forefinger's middle
    /// to the heel of the hand; thumb and forefinger pinch it, which is what it turns about, and the other three
    /// fingers lie around it. As the stick is raised those three give and it swings out of the palm, so the wrist has
    /// less to turn. Both holds are found once, from the model's own skin (a tenth of a second or so): the fingers are
    /// bent until their flesh, not their bones, lies on the wood.
    /// </summary>
    sealed class DrumGrip
    {
        /// <summary>A stick in the hand at rest.</summary>
        struct Line { public float3 Through, Direction; }
        /// <summary>And the turns of the fingers' joints that hold it.</summary>
        struct Hold { public Line Stick; public quaternion[] Turns; }

        /// <summary>One finger's three joints and the end of the last, and the skin of each.</summary>
        struct Finger { public float3[] Points; public float3[][] Skin; }

        /// <summary>Out of the palm, at rest.</summary>
        public readonly float3 Palm;
        /// <summary>Held in the closed hand, and with the fingers giving. Lines through the middle of the hand.</summary>
        readonly Hold closed, open;
        /// <summary>Along the stick from the middle of the hand to where thumb and forefinger pinch it.</summary>
        readonly float pinch;

        /// <summary>One OTView has found.</summary>
        internal DrumGrip(JToken said)
        {
            static Hold Read(JToken t) => new Hold
            {
                Stick = new Line { Through = DrumGeometry.Vector(t["through"]), Direction = DrumGeometry.Vector(t["direction"]) },
                Turns = t["turns"].Select(DrumGeometry.Turn).ToArray(),
            };
            Palm = DrumGeometry.Vector(said["palm"]);
            pinch = (float)said["pinch"];
            closed = Read(said["closed"]);
            open = Read(said["open"]);
        }

        internal DrumGrip(DrumModel model, int hand, DrumGeometry g)
        {
            string side = hand == 0 ? "_L" : "_R";
            // From the wrist, which leaves the floats their finest.
            var wrist = model.Bones["wrist" + side].Position;
            float3[] SkinOf(string bone) => model.Skin.TryGetValue(bone + side, out var skin) ? skin.Select(p => p - wrist).ToArray() : Array.Empty<float3>();
            var fingers = Enumerable.Range(1, 5).Select(n =>
            {
                var names = Enumerable.Range(1, 3).Select(joint => $"finger{n}-{joint}").ToArray();
                var points = names.Select(name => model.Bones[name + side].Position - wrist).ToList();
                // Where the last bone ends: said by the model, else as far on as a fingertip is.
                points.Add(points[2] + (model.Bones[names[2] + side].Tail ?? (points[2] - points[1]) * 0.8f));
                return new Finger { Points = points.ToArray(), Skin = names.Select(SkinOf).ToArray() };
            }).ToArray();
            Finger thumb = fingers[0], fore = fingers[1];
            // The hand's own axes: along it, across it towards the thumb, and out of the palm.
            var ahead = math.normalize((fingers[2].Points[0] + fingers[3].Points[0]) / 2);
            var across = fore.Points[0] - fingers[4].Points[0];
            across = math.normalize(across - ahead * math.dot(across, ahead));
            Palm = math.normalize(math.cross(ahead, across)) * (hand == 0 ? 1 : -1);

            var stick = new Line
            {
                Direction = across * math.cos(g.GripLean) + ahead * math.sin(g.GripLean),
                Through = (fore.Points[0] + fingers[2].Points[0]) / 2 + ahead * g.GripAhead + Palm * 0.06f,
            };
            // Down onto the palm until it touches.
            var under = new[] { "metacarpal1", "metacarpal2", "metacarpal3", "metacarpal4", "wrist" }.SelectMany(SkinOf).ToArray();
            for (int i = 0; i < 24 && under.Length > 0; i++)
                stick.Through -= Palm * (math.max(Clearance(under, stick, g) + g.GripPress, 0) * 0.6f);

            // The forefinger's ball is under the stick, against the thumb; the others' go on around it, as far as
            // they are closed.
            quaternion[] Close(int n, in Line line, float round, quaternion[] held)
            {
                bool pinches = n == 1;
                math.sincos(pinches ? 0 : round, out float sin, out float cos);
                return CloseFinger(fingers[n], Palm, line, BackOf(line, Palm, default) * sin + Palm * cos, pinches, held, g);
            }
            Hold HoldOf(in Line line, float round, quaternion[] held)
            {
                var turns = new List<quaternion>(CloseThumb(thumb, Palm, line, pinch, g));
                for (int n = 1; n < 5; n++) turns.AddRange(Close(n, line, round, held?.Skip(3 * n).Take(3).ToArray()));
                return new Hold { Stick = line, Turns = turns.ToArray() };
            }
            // The forefinger's middle bone is what the thumb presses against.
            var first = Close(1, stick, 0, null);
            var bent = math.rotate(first[0], fore.Points[1] - fore.Points[0]) + fore.Points[0];
            var next = math.rotate(math.mul(first[0], first[1]), fore.Points[2] - fore.Points[1]) + bent;
            pinch = math.dot((bent + next) / 2 - stick.Through, stick.Direction);
            closed = HoldOf(stick, 0.8f, null);
            var swung = stick.Direction * math.cos(g.GripGive) - Palm * math.sin(g.GripGive);
            open = HoldOf(new Line { Through = stick.Through + stick.Direction * pinch - swung * pinch, Direction = swung }, 0.3f, closed.Turns);
            closed.Stick.Through += wrist;
            open.Stick.Through += wrist;
        }

        /// <summary>Where the stick is in the hand at rest, the fingers `give` of the way from closed to open.</summary>
        public void Lie(float give, out float3 through, out float3 direction)
        {
            direction = math.normalize(math.lerp(closed.Stick.Direction, open.Stick.Direction, give));
            through = closed.Stick.Through + (closed.Stick.Direction - direction) * pinch;
        }

        /// <summary>The fingers' joints so.</summary>
        public void Close(float give, Span<quaternion> turns)
        {
            for (int i = 0; i < turns.Length; i++) turns[i] = math.slerp(closed.Turns[i], open.Turns[i], give);
        }

        /// <summary>From the nearest of some points to the stick's surface; less than 0 is inside it.</summary>
        static float Clearance(float3[] points, in Line stick, DrumGeometry g)
        {
            float least = float.PositiveInfinity;
            foreach (var point in points)
            {
                var p = point - stick.Through;
                float on = math.dot(p, stick.Direction);
                least = math.min(least, math.lengthsq(p) - on * on);
            }
            return math.sqrt(math.max(least, 0)) - g.StickRadius;
        }

        /// <summary>The same for skin turned with its joint, which has moved: the stick is brought to where the skin is at rest.</summary>
        static float Clearance(float3[] skin, float3 joint, quaternion turn, float3 to, in Line stick, DrumGeometry g)
        {
            var back = math.conjugate(turn);
            return Clearance(skin, new Line { Through = math.rotate(back, stick.Through - to) + joint, Direction = math.rotate(back, stick.Direction) }, g);
        }

        /// <summary>What being off the wood costs, and, much dearer, being in it.</summary>
        static float Misses(float gap, DrumGeometry g)
        {
            float off = gap + g.GripPress;
            return (off > 0 ? 1 : 8) * off * off;
        }

        /// <summary>The least of a cost over three angles, each between two: every so many degrees first, then closer around the best.</summary>
        static float3 Search(float3 low, float3 high, Func<float3, float> cost)
        {
            float3 best = (low + high) / 2, reach = (high - low) / 2;
            float least = float.PositiveInfinity;
            foreach (int steps in new[] { 6, 3, 3, 3 })
            {
                var around = best;
                for (int i = -steps; i <= steps; i++)
                    for (int j = -steps; j <= steps; j++)
                        for (int k = -steps; k <= steps; k++)
                        {
                            var angles = around + reach * new float3(i, j, k) / steps;
                            if (math.any(angles < low - 1e-6f) || math.any(angles > high + 1e-6f)) continue;
                            float c = cost(angles);
                            if (c < least) (least, best) = (c, angles);
                        }
                reach /= steps;
            }
            return best;
        }

        /// <summary>The side of the stick that looks back to the wrist, along the palm.</summary>
        static float3 BackOf(in Line stick, float3 palm, float3 wrist)
        {
            var back = wrist - stick.Through;
            back -= stick.Direction * math.dot(back, stick.Direction);
            return math.normalize(back - palm * math.dot(back, palm));
        }

        /// <summary>
        /// Bends a finger at its joints, about the line across them, until its flesh lies on the stick, its ball on
        /// the given side (how far around it goes). One that pinches does not go around: it lies along the stick and
        /// hooks its end on it. One that already holds the stick only gives a little from there, and does not find
        /// another way to hold it.
        /// </summary>
        static quaternion[] CloseFinger(Finger finger, float3 palm, Line stick, float3 side, bool pinches, quaternion[] held, DrumGeometry g)
        {
            var points = finger.Points;
            var axis = math.normalize(math.cross(points[1] - points[0], palm));
            // Its root leans back a little, for the rest to bend over the stick.
            var low = pinches ? new float3(-0.35f, 0.35f, 0.05f) : new float3(0, 0.1f, 0.05f);
            var high = pinches ? new float3(1.6f, 1, 1.2f) : new float3(1.6f, 1.9f, 1.2f);
            if (held != null)
            {
                var now = new float3(AngleOf(held[0], axis), AngleOf(held[1], axis), AngleOf(held[2], axis));
                low = math.max(low, now - g.GripYield);
                high = math.min(high, now + g.GripYield);
            }
            var angles = Search(low, high, bends =>
            {
                float cost = 0, angle = 0;
                float3 joint = points[0], last = default;
                for (int i = 0; i < 3; i++)
                {
                    angle += bends[i];
                    var turn = quaternion.AxisAngle(axis, angle);
                    // The first joint only has to stay clear; the other two hold.
                    cost += Misses(Clearance(finger.Skin[i], points[i], turn, joint, stick, g), g) * (i > 0 ? 1 : 0.15f);
                    last = joint;
                    joint += math.rotate(turn, points[i + 1] - points[i]);
                }
                var ball = (last + joint) / 2 - stick.Through;
                ball = math.normalize(ball - stick.Direction * math.dot(ball, stick.Direction));
                cost += (pinches ? 3e-5f : 7e-5f) * (1 - math.dot(ball, side));
                // The end does not go into the palm, and a finger's last joint follows its middle one.
                float into = math.min(math.dot(joint - points[0], palm) - 0.02f, 0);
                cost += 4 * into * into;
                if (pinches) return cost;
                float third = bends.z - 0.6f * bends.y, root = bends.x - 0.7f * bends.y;
                return cost + 1.2e-5f * third * third + 2e-6f * root * root;
            });
            return new[] { quaternion.AxisAngle(axis, angles.x), quaternion.AxisAngle(axis, angles.y), quaternion.AxisAngle(axis, angles.z) };
        }

        static float AngleOf(quaternion turn, float3 axis) => 2 * math.atan2(math.dot(turn.value.xyz, axis), turn.value.w);

        /// <summary>Lays the thumb's ball on the stick across from the forefinger, pointing up along the wood.</summary>
        static quaternion[] CloseThumb(Finger finger, float3 palm, Line stick, float pinch, DrumGeometry g)
        {
            var points = finger.Points;
            var goal = stick.Through + stick.Direction * pinch
                + math.normalize(BackOf(stick, palm, points[0]) + palm * 0.35f) * (g.StickRadius + 0.008f);
            var along = math.normalize(points[1] - points[0]);
            var flex = math.normalize(math.cross(along, goal - points[0]));
            var swing = math.normalize(math.cross(flex, along));
            quaternion Base(float3 angles) => math.mul(quaternion.AxisAngle(swing, angles.y), quaternion.AxisAngle(flex, angles.x));
            var found = Search(new float3(-0.7f, -0.8f, 0), new float3(1, 0.8f, 1), angles =>
            {
                // Its two outer joints bend one way only: the way the ball looks.
                float b = angles.z;
                var bend = Base(angles);
                var second = math.rotate(bend, points[1] - points[0]) + points[0];
                var two = math.mul(bend, quaternion.AxisAngle(flex, b));
                var third = math.rotate(two, points[2] - points[1]) + second;
                var three = math.mul(two, quaternion.AxisAngle(flex, b * 0.7f));
                var end = math.rotate(three, points[3] - points[2]) + third;
                float ball = Clearance(finger.Skin[2], points[2], three, third, stick, g);
                float under = math.min(Clearance(finger.Skin[1], points[1], two, second, stick, g), 0);
                float lying = 1 - math.dot(math.normalize(end - third), stick.Direction);
                return math.distancesq((third + end) / 2, goal) + 3 * Misses(ball, g) + 12 * under * under + 6e-5f * lying + 4e-6f * math.lengthsq(angles);
            });
            return new[] { Base(found), quaternion.AxisAngle(flex, found.z), quaternion.AxisAngle(flex, found.z * 0.7f) };
        }
    }
}

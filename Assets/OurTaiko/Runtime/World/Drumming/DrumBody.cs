using System;
using System.Linq;
using Unity.Mathematics;

namespace OurTaiko.World
{
    /// <summary>
    /// A model's body at a drum: the hands are where the sticks are, and the arms are solved back from them to the
    /// shoulders. OTView's src/hands/person.ts, in the person's own place: at the origin, the drum before them. Made
    /// once for a model, on any thread (a model of someone's own takes a while: see DrumGrip); then it only reads.
    /// </summary>
    public sealed class DrumBody
    {
        /// <summary>No one stands nearer to their drum than this, however short their arms are.</summary>
        const float Nearest = 0.3f;

        /// <summary>A bone's place at rest and the bone among DrumPose.Bones that carries it, -1 for none.</summary>
        readonly struct Joint
        {
            public readonly float3 Rest;
            public readonly int Above;
            public Joint(float3 rest, int above) { Rest = rest; Above = above; }
        }

        sealed class Arm
        {
            public Joint Shoulder;
            /// <summary>At rest: shoulder to elbow, elbow to wrist, the axis they bend about, and the wrist.</summary>
            public float3 Upper, Fore, Bend, Wrist;
            public DrumGrip Grip;
            public bool HasSleeve;
            /// <summary>The bone a wide sleeve hangs from.</summary>
            public Joint Sleeve;
        }

        /// <summary>How far a wide sleeve is lifted off the arm.</summary>
        const float Loose = 0.012f;
        static readonly float3 Up = new float3(0, 1, 0);

        readonly DrumGeometry g;
        /// <summary>The spine and the neck.</summary>
        readonly Joint[] trunk = new Joint[DrumPose.Arms];
        readonly Arm[] arms = new Arm[2];
        readonly float eyes;
        readonly float3 centre, along, outward;

        /// <summary>How far they stand from the drum: as far as their model says, or as near as their arms need.</summary>
        public float Away { get; }

        public DrumBody(DrumModel model, DrumGeometry geometry)
        {
            g = geometry;
            var bones = model.Bones;
            var missing = DrumPose.Bones.Where(name => !name.StartsWith("sleeve") && !bones.ContainsKey(name)).ToArray();
            if (missing.Length > 0) throw new ArgumentException($"The person's model lacks the bones {string.Join(", ", missing)}.");

            for (int i = 0; i < trunk.Length; i++)
            {
                trunk[i] = JointOf(model, DrumPose.Bones[i]);
                if (trunk[i].Above >= i) throw new ArgumentException($"The person's bone {DrumPose.Bones[i]} hangs from {DrumPose.Bones[trunk[i].Above]}.");
            }
            eyes = model.Eyes ?? trunk[DrumPose.Arms - 1].Rest.y + g.EyesOverHead;
            for (int hand = 0; hand < 2; hand++)
            {
                string side = hand == 0 ? "_L" : "_R";
                float3 shoulder = bones["upperarm01" + side].Position, elbow = bones["lowerarm01" + side].Position, wrist = bones["wrist" + side].Position;
                float3 upper = elbow - shoulder, fore = wrist - elbow, bend = math.cross(upper, fore);
                // An arm straighter than this does not say which way its elbow bends: then it is forwards, which is where elbows do.
                if (math.length(bend) < g.Straight * math.length(upper) * math.length(fore)) bend = math.cross(wrist - shoulder, new float3(0, 0, -1));
                var arm = arms[hand] = new Arm
                {
                    Shoulder = JointOf(model, "upperarm01" + side), Upper = upper, Fore = fore, Bend = bend, Wrist = wrist,
                    Grip = model.Skin == null ? g.DefaultGrips[hand] : new DrumGrip(model, hand, g),
                };
                if (arm.Shoulder.Above >= DrumPose.Arms) throw new ArgumentException($"The person's bone upperarm01{side} hangs from {DrumPose.Bones[arm.Shoulder.Above]}.");
                arm.HasSleeve = bones.TryGetValue("sleeve01" + side, out var sleeve) && sleeve.Parent != null && bones.ContainsKey("sleeve02" + side);
                if (arm.HasSleeve) arm.Sleeve = new Joint(bones[sleeve.Parent].Position, JointOf(model, "sleeve01" + side).Above);
            }

            Away = NearEnough(model.Away ?? g.Away);
            DrumStick.Face(g, g.Of(1).Centre.y, Away, out centre, out along, out outward);
        }

        static Joint JointOf(DrumModel model, string name)
        {
            var bone = model.Bones[name];
            int above = -1;
            for (string parent = bone.Parent; above < 0 && parent != null; parent = model.Bones[parent].Parent) above = IndexOf(parent);
            return new Joint(bone.Position, above);
        }

        static int IndexOf(string name) => Array.IndexOf((string[])DrumPose.Bones, name);

        /// <summary>Whether an arm has a wide sleeve that goes with it.</summary>
        internal bool HasSleeve(int hand) => arms[hand].HasSleeve;

        /// <summary>What each bone of the neck is turned by at a seat, up and to the left, for them to face their lane; the eyes would go the rest.</summary>
        internal float2 FacingAt(int seat)
        {
            var drum = g.Of(seat);
            var lane = math.rotate(quaternion.RotateY(-drum.Turn), drum.Lane - new float3(drum.Centre.x, 0, drum.Centre.z)) - new float3(0, eyes, Away);
            return new float2(math.atan2(lane.y, math.length(lane.xz)), math.atan2(-lane.x, -lane.z)) * (g.HeadTurns / DrumPose.NeckCount);
        }

        /// <summary>As far from the drum as `said` if both arms get to all of it from there, else nearer.</summary>
        float NearEnough(float said)
        {
            float best = said, least = Short(said);
            for (float away = said - 0.01f; least > 0 && away >= Nearest; away -= 0.01f)
            {
                float left = Short(away);
                if (left < least) (best, least) = (away, left);
            }
            return best;
        }

        /// <summary>How much too short the arms are to strike the drum from so far, wherever strokes land.</summary>
        float Short(float away)
        {
            DrumStick.Face(g, g.Of(1).Centre.y, away, out var middle, out var up, out var off);
            Span<quaternion> turned = stackalloc quaternion[DrumPose.Arms];
            Span<float3> at = stackalloc float3[DrumPose.Arms];
            Bend(default, default, 0, default, turned, at);
            float most = 0, stray = math.cmax(g.DonStray);
            for (int hand = 0; hand < 2; hand++)
            {
                var arm = arms[hand];
                var shoulder = Carried(arm.Shoulder, turned, at);
                for (int each = 0; each < 4; each++)
                {
                    var struck = new DrumHand();
                    DrumStick.Land(new DrumStroke { Rim = each % 2 == 1, Arm = each / 2 }, hand, g, out struck.At, out struck.Inward);
                    var wrist = Hold(arm, struck, hand, middle, up, off).Wrist;
                    most = math.max(most, math.distance(wrist, shoulder) + stray - (math.length(arm.Upper) + math.length(arm.Fore)) * g.Stretch);
                }
            }
            return most;
        }

        /// <summary>Turns the spine and the neck, and says where that has them.</summary>
        void Bend(in DrumHand leftHand, in DrumHand rightHand, double time, float2 facing, Span<quaternion> turned, Span<float3> at, quaternion[] turns = null)
        {
            // The body gives with the arms: down as they strike, towards the one that reaches.
            float left = leftHand.Lift * leftHand.Arm, right = rightHand.Lift * rightHand.Arm;
            float struck = 1 - (left + right) / 2, lean = g.Lean + g.StrikeLean * struck, sway = (right - left) * g.Sway;
            float breath = (float)Math.Sin(time * g.BreathRate) * g.BreathBy;
            for (int i = 0; i < trunk.Length; i++)
            {
                float3 by;
                if (i < DrumPose.Neck)
                    // The chest more than the belly.
                    by = new float3(-lean - breath * (i < 2 ? 1 : g.BreathChest), sway, sway * g.SwayTilt);
                else if (i < DrumPose.Arms - 1)
                    by = new float3(facing.x + lean * g.NeckBack[i - DrumPose.Neck], facing.y - sway * g.NeckSway, 0);
                else
                    by = new float3(facing.x + g.HeadUp - g.HeadNod * struck, facing.y, -sway);
                // About x last, as three.js does: that is what Mathematics calls ZYX.
                var turn = quaternion.EulerZYX(by);
                if (turns != null) turns[i] = turn;
                at[i] = Carried(trunk[i], turned, at);
                turned[i] = trunk[i].Above < 0 ? turn : math.mul(turned[trunk[i].Above], turn);
            }
        }

        /// <summary>Where the bone above a joint has taken it.</summary>
        float3 Carried(in Joint joint, Span<quaternion> turned, Span<float3> at) =>
            joint.Above < 0 ? joint.Rest : at[joint.Above] + math.rotate(turned[joint.Above], joint.Rest - trunk[joint.Above].Rest);

        /// <summary>The body with its hands so, at a time in seconds (it breathes).</summary>
        internal void Stand(in DrumHand left, in DrumHand right, double time, DrumPose pose)
        {
            Span<quaternion> turned = stackalloc quaternion[DrumPose.Arms];
            Span<float3> at = stackalloc float3[DrumPose.Arms];
            Bend(left, right, time, pose.Facing, turned, at, pose.Turns);
            Follow(left, 0, pose, turned, at);
            Follow(right, 1, pose, turned, at);
        }

        struct Held { public float3 Wrist; public quaternion Turn; public DrumStick.Line Stick; }

        /// <summary>The hand closed around the stick where that is: its turn and its wrist.</summary>
        Held Hold(Arm arm, in DrumHand hold, int hand, float3 middle, float3 up, float3 off)
        {
            var stick = DrumStick.Hold(hold, hand, g, middle, up, off);
            // The fingers give as the stick goes up. The palm looks in and down: from above the stick comes out
            // between thumb and forefinger.
            arm.Grip.Lie(hold.Lift, out var through, out var lying);
            var palm = new float3(DrumStick.Side(hand) * g.Palm.x, g.Palm.y, g.Palm.z);
            var turn = Turn(lying, arm.Grip.Palm, stick.Direction, palm);
            return new Held { Turn = turn, Wrist = math.rotate(turn, arm.Wrist - through) + stick.Grip, Stick = stick };
        }

        /// <summary>Puts the stick where the hand has it and the arm behind it; the shoulders are where they are.</summary>
        void Follow(in DrumHand hold, int hand, DrumPose pose, Span<quaternion> turned, Span<float3> at)
        {
            var arm = arms[hand];
            var turns = new Span<quaternion>(pose.Turns, DrumPose.Arms + hand * DrumPose.PerArm, DrumPose.PerArm);
            // Where the wrist is as the stick lies on the drum here, and where it is now.
            var down = hold;
            down.Lift = 0;
            var struck = Hold(arm, down, hand, centre, along, outward).Wrist;
            var held = Hold(arm, hold, hand, centre, along, outward);
            arm.Grip.Close(hold.Lift, turns.Slice(DrumPose.Fingers, DrumPose.FingerCount));
            // What the arm does not make of the stroke the wrist does: it stays, and the hand turns about it.
            var stays = (struck - held.Wrist) * (1 - hold.Arm);

            var shoulder = Carried(arm.Shoulder, turned, at);
            var line = held.Wrist + stays - shoulder;
            float a = math.length(arm.Upper), b = math.length(arm.Fore), far = math.length(line), reach = math.min(far, (a + b) * g.Stretch);
            line /= far;
            // The stick stays in a hand that does not get there.
            pose.StickAt[hand] = held.Stick.Grip + stays + line * (reach - far);
            pose.StickTurn[hand] = FromUp(held.Stick.Direction);

            float bent = (a * a + reach * reach - b * b) / (2 * reach);
            var hang = new float3(DrumStick.Side(hand) * g.Hang.x, g.Hang.y, g.Hang.z);
            hang = math.normalize(hang - line * math.dot(hang, line));
            var upper = line * bent + hang * math.sqrt(math.max(a * a - bent * bent, 0));
            var fore = line * reach - upper;
            var bend = math.cross(upper, fore);
            var upperTurn = Turn(arm.Upper, arm.Bend, upper, bend);
            var foreTurn = Turn(arm.Fore, arm.Bend, fore, bend);
            // The hand's turn about the forearm is the forearm's.
            var twist = TwistAbout(math.mul(math.conjugate(foreTurn), held.Turn), math.normalize(arm.Fore));
            var above = arm.Shoulder.Above < 0 ? quaternion.identity : turned[arm.Shoulder.Above];
            var near = math.slerp(quaternion.identity, twist, g.Twist.x);
            var next = math.slerp(quaternion.identity, twist, g.Twist.y);
            turns[0] = math.mul(math.conjugate(above), upperTurn);
            turns[1] = quaternion.identity;
            turns[2] = math.mul(math.conjugate(upperTurn), math.mul(foreTurn, near));
            turns[3] = math.mul(math.conjugate(near), next);
            turns[DrumPose.Wrist] = math.mul(math.conjugate(math.mul(foreTurn, next)), held.Turn);
            if (!arm.HasSleeve) return;

            // A wide sleeve slides around the arm: what hangs down from it at rest is then under the elbow. The arm,
            // which is not round, has room in it to the side of what hangs, so it is lifted that way.
            var root = arm.Sleeve.Above < 0 ? quaternion.identity : turned[arm.Sleeve.Above];
            var first = Turn(arm.Upper, math.cross(arm.Upper, Up), upper, bend);
            var second = Turn(arm.Fore, math.cross(arm.Fore, Up), fore, bend);
            float3 lift = math.normalize(math.cross(bend, upper)) * Loose, lower = math.normalize(math.cross(bend, fore)) * Loose;
            pose.Sleeves[hand * 2] = math.rotate(math.conjugate(root), shoulder + lift - Carried(arm.Sleeve, turned, at));
            pose.Sleeves[hand * 2 + 1] = math.rotate(math.conjugate(first), upper + lower);
            turns[DrumPose.Sleeve] = math.mul(math.conjugate(root), first);
            turns[DrumPose.Sleeve + 1] = math.mul(math.conjugate(first), second);
        }

        /// <summary>A rotation that takes one direction and one normal beside it to another two.</summary>
        static quaternion Turn(float3 d0, float3 n0, float3 d1, float3 n1) =>
            new quaternion(math.mul(Basis(d1, n1), math.transpose(Basis(d0, n0))));

        static float3x3 Basis(float3 d, float3 n)
        {
            var x = math.normalize(d);
            var z = math.normalize(n - x * math.dot(n, x));
            return new float3x3(x, math.cross(z, x), z);
        }

        /// <summary>The part of a rotation that is about an axis.</summary>
        static quaternion TwistAbout(quaternion q, float3 axis)
        {
            var twist = new float4(axis * math.dot(q.value.xyz, axis), q.value.w);
            if (math.lengthsq(twist) < 1e-9f) return quaternion.identity;
            return new quaternion(math.normalize(twist.w < 0 ? -twist : twist));
        }

        /// <summary>The shortest turn from +y to a direction.</summary>
        static quaternion FromUp(float3 to) =>
            to.y < -0.999999f ? new quaternion(1, 0, 0, 0) : new quaternion(math.normalize(new float4(to.z, 0, -to.x, 1 + to.y)));
    }
}

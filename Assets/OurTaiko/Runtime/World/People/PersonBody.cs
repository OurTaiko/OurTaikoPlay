using System;
using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// A model's measures, and a pose put on its bones. The model's rest says how long everything is and
    /// which way it lies; a pose says where hands and feet are to be, and each limb is turned from the one to
    /// the other. So arms that rest in a T, an A or bent come to the same place, and one set of motions
    /// (PersonMotion) moves every model with MakeHuman's bone names.
    /// </summary>
    sealed class PersonBody
    {
        /// <summary>Where the drum's face is before a person at a cabinet, and how far (drum.json; a model may say otherwise, PersonModel.Away).</summary>
        public const float DrumHeight = 1.025f, DrumAway = 0.565f;
        /// <summary>How a stick lies in the palm: from straight across it to along the hand (OTView's grip.ts, LEAN).</summary>
        const float StickLean = 0.66f;
        /// <summary>A limb is stretched to at most this much of its length.</summary>
        const float Stretch = 0.998f;
        static readonly Vector3 Forward = Vector3.forward, Up = Vector3.up;

        /// <summary>
        /// Two bones in a row and what is at their end: the shoulder's, or the hip's. MakeHuman has each in two
        /// halves, which turn as one but for the twist of the forearm.
        /// </summary>
        struct Limb
        {
            /// <summary>From the chest (or the hips) to the limb's root, that included.</summary>
            public int[] Path;
            public int Upper, Upper2, Lower, Lower2, End;
            public float UpperLength, LowerLength;
            /// <summary>The limb's directions at rest with the axis it bends about, undone.</summary>
            public Quaternion UndoUpper, UndoLower, UndoEnd;
            public float Length => UpperLength + LowerLength;
        }

        struct Hand
        {
            /// <summary>The way along the fingers and the way the palm looks, at rest.</summary>
            public Vector3 Along, Palm;
            /// <summary>From the wrist to the middle of the palm on the stick, and the stick's direction, at rest.</summary>
            public Vector3 Grip, Stick;
            public Quaternion UndoStick;
            /// <summary>Fifteen: joint by joint, the thumb's first; -1 for one the model lacks. And what each bends about.</summary>
            public int[] Fingers;
            public Vector3[] Axes;
            public int Sleeve, Sleeve2;
            public Quaternion UndoSleeve, UndoSleeve2;
        }

        struct Foot
        {
            /// <summary>From the ankle, at rest: the ball and the heel, both on the floor.</summary>
            public Vector3 Ball, Heel;
        }

        readonly PersonModel.Bone[] bones;
        readonly int hips;
        /// <summary>From the top of the skeleton to the chest, and from the chest to the head.</summary>
        readonly int[] trunk, neck;
        /// <summary>How much of the spine's bend, or the head's, each of them takes.</summary>
        readonly float[] trunkShare, neckShare;
        readonly int chest;
        readonly Limb[] arms = new Limb[2], legs = new Limb[2];
        readonly Hand[] hands = new Hand[2];
        readonly Foot[] feet = new Foot[2];
        /// <summary>Bones by index into the model's that Solve gives rotations.</summary>
        public readonly int[] Driven;
        public readonly bool HasLegs;
        /// <summary>From hip to ankle; without legs, about what they would be.</summary>
        public readonly float LegLength;
        /// <summary>Half the way between the hips' joints.</summary>
        readonly float hipHalf;
        readonly Vector3 drum;
        public readonly float Height;

        public int Hips => hips;
        public int Wrist(int side) => arms[side].End;
        /// <summary>How a stick is held, in the wrist bone's space.</summary>
        public (Vector3 Grip, Vector3 Direction) StickIn(int side) => (hands[side].Grip, hands[side].Stick);

        public PersonBody(PersonModel model)
        {
            bones = model.Bones;
            int Of(string name) => model.IndexOf(name);
            Vector3 At(int bone) => bones[bone].Position;
            bool Still(int bone) => bone >= 0 && Mathf.Abs(bones[bone].Rotation.w) >= 0.9999f;

            var driven = new List<int>();
            chest = Of("spine01");
            // Every model has the spine from spine04 up; what it hangs on carries the hips.
            hips = Of("root") >= 0 ? Of("root") : Of("spine05") >= 0 ? Of("spine05") : Of("spine04");
            trunk = Path(-1, chest);
            trunkShare = Shares(trunk, new[] { "spine05", "spine04", "spine03", "spine02", "spine01" }, new[] { 0.8f, 1, 1, 1, 0.8f }, hips);
            neck = Path(chest, Of("head"));
            neckShare = Shares(neck, new[] { "neck01", "neck02", "neck03", "head" }, new[] { 0.8f, 0.8f, 0.8f, 1.6f }, -1);
            driven.Add(hips);
            for (int i = 0; i < trunk.Length; i++) if (trunkShare[i] > 0) driven.Add(trunk[i]);
            for (int i = 0; i < neck.Length; i++) if (neckShare[i] > 0) driven.Add(neck[i]);

            Height = Mathf.Max(At(Of("head")).y + 0.16f, 0.5f);
            for (int side = 0; side < 2; side++)
            {
                string mark = side == 0 ? "_L" : "_R";
                var arm = new Limb
                {
                    Upper = Of("upperarm01" + mark), Upper2 = Of("upperarm02" + mark), Lower = Of("lowerarm01" + mark), Lower2 = Of("lowerarm02" + mark), End = Of("wrist" + mark),
                };
                arm.Path = Path(chest, arm.Upper);
                // An arm that rests straight does not say which way its elbow bends: forward, as elbows do.
                Measure(ref arm, At(arm.Upper), At(arm.Lower), At(arm.End), Forward);
                arms[side] = arm;
                driven.AddRange(arm.Path);
                driven.AddRange(new[] { arm.Upper2, arm.Lower, arm.Lower2, arm.End });
                hands[side] = HandOf(model, side, mark, At(arm.End), At(arm.Upper), At(arm.Lower), out arms[side].UndoEnd);
                driven.AddRange(hands[side].Fingers);
                driven.Add(hands[side].Sleeve);
                driven.Add(hands[side].Sleeve2);
            }

            HasLegs = true;
            for (int side = 0; side < 2; side++)
            {
                string mark = side == 0 ? "_L" : "_R";
                var leg = new Limb
                {
                    Upper = Of("upperleg01" + mark), Upper2 = Of("upperleg02" + mark), Lower = Of("lowerleg01" + mark), Lower2 = Of("lowerleg02" + mark), End = Of("foot" + mark),
                };
                // Legs are nothing the site asks for: a model may hide them in a skirt, or give them bones of its own.
                if (!Still(leg.Upper) || !Still(leg.Lower) || !Still(leg.End) || !Under(leg.Upper, hips)) { HasLegs = false; break; }
                leg.Path = Path(hips, leg.Upper);
                Measure(ref leg, At(leg.Upper), At(leg.Lower), At(leg.End), -Forward);
                leg.UndoEnd = Quaternion.identity;
                legs[side] = leg;
                feet[side] = FootOf(model.SkinOf("foot" + mark), At(leg.End), leg.Length);
            }
            LegLength = HasLegs ? (legs[0].Length + legs[1].Length) / 2 : Height * 0.48f;
            hipHalf = HasLegs ? Mathf.Max((At(legs[1].Upper).x - At(legs[0].Upper).x) / 2, 0.03f) : Height * 0.06f;
            if (HasLegs) foreach (var leg in legs) { driven.AddRange(leg.Path); driven.AddRange(new[] { leg.Upper2, leg.Lower, leg.Lower2, leg.End }); }
            drum = new Vector3(0, DrumHeight, model.Away ?? DrumAway);
            driven.RemoveAll(b => b < 0);
            Driven = new List<int>(new HashSet<int>(driven)).ToArray();
        }

        bool Under(int bone, int above)
        {
            for (; bone >= 0; bone = bones[bone].Parent) if (bone == above) return true;
            return false;
        }

        /// <summary>The bones from below `above` (-1: from the top) down to `to`.</summary>
        int[] Path(int above, int to)
        {
            var path = new List<int>();
            for (int bone = to; bone >= 0 && bone != above; bone = bones[bone].Parent) path.Insert(0, bone);
            return path.ToArray();
        }

        /// <summary>Each path bone's part of the whole bend. One that carries the hips (`not`) has none: its turn is theirs.</summary>
        float[] Shares(int[] path, string[] names, float[] much, int not)
        {
            var shares = new float[path.Length];
            float all = 0;
            for (int i = 0; i < path.Length; i++)
            {
                int which = Array.IndexOf(names, bones[path[i]].Name);
                if (which < 0 || path[i] == not) continue;
                all += shares[i] = much[which];
            }
            for (int i = 0; i < shares.Length; i++) shares[i] /= all;
            return shares;
        }

        static void Measure(ref Limb limb, Vector3 root, Vector3 joint, Vector3 end, Vector3 bends)
        {
            var upper = joint - root;
            var lower = end - joint;
            limb.UpperLength = Mathf.Max(upper.magnitude, 0.01f);
            limb.LowerLength = Mathf.Max(lower.magnitude, 0.01f);
            var axis = Vector3.Cross(upper, lower);
            if (axis.magnitude < 0.26f * limb.UpperLength * limb.LowerLength) axis = Vector3.Cross(end - root, bends);
            limb.UndoUpper = Quaternion.Inverse(Quaternion.LookRotation(upper, axis));
            limb.UndoLower = Quaternion.Inverse(Quaternion.LookRotation(lower, axis));
        }

        Hand HandOf(PersonModel model, int side, string mark, Vector3 wrist, Vector3 shoulder, Vector3 elbow, out Quaternion undoEnd)
        {
            var hand = new Hand { Fingers = new int[15], Axes = new Vector3[15] };
            Vector3? Of(string name) { int bone = model.IndexOf(name + mark); return bone < 0 ? (Vector3?)null : bones[bone].Position; }
            var knuckle = Of("finger3-1") ?? wrist + (wrist - elbow).normalized * 0.09f;
            hand.Along = (knuckle - wrist).normalized;
            // Along the fingers and across the knuckles make the plane of the hand.
            var across = (Of("finger2-1") ?? Vector3.zero) - (Of("finger5-1") ?? Vector3.zero);
            var palm = Vector3.Cross(hand.Along, across) * (side == 1 ? 1 : -1);
            hand.Palm = palm.sqrMagnitude > 1e-8f ? palm.normalized : Vector3.Cross(hand.Along, Forward) * (side == 1 ? 1 : -1);
            undoEnd = Quaternion.Inverse(Quaternion.LookRotation(hand.Along, hand.Palm));
            var thumbward = Vector3.Cross(hand.Along, hand.Palm) * (side == 1 ? -1 : 1);
            float palmLength = (knuckle - wrist).magnitude;
            hand.Grip = hand.Along * (palmLength * 0.86f) + hand.Palm * 0.021f;
            hand.Stick = Mathf.Cos(StickLean) * thumbward + Mathf.Sin(StickLean) * hand.Along;
            hand.UndoStick = Quaternion.Inverse(Quaternion.LookRotation(hand.Stick, hand.Palm));
            for (int finger = 0; finger < 5; finger++)
            for (int joint = 0; joint < 3; joint++)
            {
                int i = finger * 3 + joint;
                string name = "finger" + (finger + 1) + "-" + (joint + 1) + mark;
                hand.Fingers[i] = model.IndexOf(name);
                if (hand.Fingers[i] < 0) continue;
                int first = model.IndexOf("finger" + (finger + 1) + "-1" + mark), second = model.IndexOf("finger" + (finger + 1) + "-2" + mark);
                var along = first >= 0 && second >= 0 ? (bones[second].Position - bones[first].Position).normalized : hand.Along;
                // The thumb closes over the palm: across it, more than towards it.
                var towards = finger == 0 ? (hand.Palm * 0.7f - thumbward).normalized : hand.Palm;
                hand.Axes[i] = Vector3.Cross(along, towards).normalized;
            }
            hand.Sleeve = model.IndexOf("sleeve01" + mark);
            hand.Sleeve2 = model.IndexOf("sleeve02" + mark);
            if (hand.Sleeve < 0 || hand.Sleeve2 < 0 || bones[hand.Sleeve2].Parent != hand.Sleeve) hand.Sleeve = hand.Sleeve2 = -1;
            else
            {
                hand.UndoSleeve = Quaternion.Inverse(Quaternion.LookRotation(elbow - shoulder, Vector3.Cross(elbow - shoulder, Up)));
                hand.UndoSleeve2 = Quaternion.Inverse(Quaternion.LookRotation(wrist - elbow, Vector3.Cross(wrist - elbow, Up)));
            }
            return hand;
        }

        /// <summary>The foot's ends by its skin, or by the leg's length when it has none.</summary>
        static Foot FootOf(IReadOnlyList<Vector3> skin, Vector3 ankle, float leg)
        {
            float toe = ankle.z + 0.22f * leg, heel = ankle.z - 0.07f * leg;
            if (skin.Count > 0)
            {
                toe = float.MinValue; heel = float.MaxValue;
                foreach (var point in skin)
                {
                    if (point.y > ankle.y * 0.6f) continue;
                    toe = Mathf.Max(toe, point.z);
                    heel = Mathf.Min(heel, point.z);
                }
                if (toe <= heel) (toe, heel) = (ankle.z + 0.22f * leg, ankle.z - 0.07f * leg);
            }
            return new Foot { Ball = new Vector3(0, -ankle.y, Mathf.Lerp(ankle.z, toe, 0.7f) - ankle.z), Heel = new Vector3(0, -ankle.y, heel - ankle.z) };
        }

        // ---- a pose on the bones ----

        /// <summary>What Solve writes, by the model's bones: the rotation of each against its parent, and where hips and sleeves are.</summary>
        public sealed class Posed
        {
            public readonly Quaternion[] Local;
            public Vector3 Hips;
            public readonly Vector3[] Sleeves = new Vector3[4];
            internal readonly Quaternion[] Turn;
            internal readonly Vector3[] Place;

            public Posed(PersonBody body)
            {
                int count = body.bones.Length;
                (Local, Turn, Place) = (new Quaternion[count], new Quaternion[count], new Vector3[count]);
                for (int i = 0; i < count; i++) Local[i] = body.bones[i].LocalRotation;
                Hips = body.bones[body.hips].LocalPosition;
            }

            /// <summary>Where a bone is in the person's space, after Solve; of the bones it goes through.</summary>
            public Vector3 At(int bone) => Place[bone];
            public Quaternion TurnOf(int bone) => Turn[bone];
        }

        public (int First, int Second) SleevesOf(int side) => (hands[side].Sleeve, hands[side].Sleeve2);

        /// <summary>Puts a bone where its parent has it, and turns it as it is to be in the person's space.</summary>
        void Set(Posed to, int bone, Quaternion turn)
        {
            Stand(to, bone);
            to.Turn[bone] = turn;
            int parent = bones[bone].Parent;
            to.Local[bone] = parent < 0 ? turn : Quaternion.Inverse(to.Turn[parent]) * turn;
        }

        /// <summary>Puts a bone where its parent has it, unturned against it.</summary>
        void Stand(Posed to, int bone)
        {
            int parent = bones[bone].Parent;
            if (parent < 0) (to.Place[bone], to.Turn[bone]) = (bones[bone].LocalPosition, bones[bone].LocalRotation);
            else
            {
                to.Place[bone] = to.Place[parent] + to.Turn[parent] * bones[bone].LocalPosition;
                to.Turn[bone] = to.Turn[parent] * bones[bone].LocalRotation;
            }
        }

        public void Solve(in BodyPose pose, Posed to)
        {
            float standing = 1 - pose.HipsAtRest;
            // Trunk.
            var bend = Quaternion.identity;
            for (int i = 0; i < trunk.Length; i++)
            {
                int bone = trunk[i];
                Stand(to, bone);
                if (bone == hips)
                {
                    to.Hips = bones[bone].LocalPosition + pose.Hips * (LegLength * standing);
                    to.Place[bone] += pose.Hips * (LegLength * standing);
                    to.Turn[bone] = to.Local[bone] = Quaternion.Euler(pose.HipsTurn * standing);
                }
                else if (trunkShare[i] > 0) Set(to, bone, to.Turn[bones[bone].Parent] * Quaternion.Euler(pose.Spine * trunkShare[i]));
            }
            for (int i = 0; i < neck.Length; i++)
                if (neckShare[i] > 0) Set(to, neck[i], to.Turn[bones[neck[i]].Parent] * Quaternion.Euler(pose.Head * neckShare[i]));
                else Stand(to, neck[i]);
            SolveArm(pose, pose.Left, pose.Sticks.Left, 0, to);
            SolveArm(pose, pose.Right, pose.Sticks.Right, 1, to);
            if (!HasLegs) return;
            SolveLeg(pose.LeftFoot, 0, to);
            SolveLeg(pose.RightFoot, 1, to);
        }

        void SolveArm(in BodyPose whole, in ArmPose pose, in StickHold stick, int side, Posed to)
        {
            ref var arm = ref arms[side];
            ref var hand = ref hands[side];
            float outward = side == 0 ? -1 : 1;
            var chestTurn = to.Turn[chest];
            Vector3 Mine(Vector3 v) => new Vector3(v.x * outward, v.y, v.z);

            // The shoulder goes up with a hand that is held high.
            float raise = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.1f, 1f, pose.Wrist.y)) * 13 * (1 - whole.Holding);
            for (int i = 0; i < arm.Path.Length - 1; i++)
                if (i == 0) Set(to, arm.Path[i], chestTurn * Quaternion.AngleAxis(raise * outward, Forward));
                else Stand(to, arm.Path[i]);
            Stand(to, arm.Upper);
            var shoulder = to.Place[arm.Upper];

            float length = arm.Length;
            var from = shoulder;
            if (pose.Middle > 0)
            {
                float beside = Vector3.Dot(shoulder - to.Place[chest], chestTurn * Vector3.right);
                from -= chestTurn * new Vector3(beside * pose.Middle, 0, 0);
            }
            var wrist = from + chestTurn * (Mine(pose.Wrist) * length);
            var pole = chestTurn * Mine(pose.Elbow);
            Quaternion held = default;
            if (whole.Holding > 0)
            {
                // The hand is where the stick is: the wrist goes behind it.
                held = Quaternion.LookRotation(stick.Direction, new Vector3(-0.82f * outward, -0.55f, -0.05f)) * hand.UndoStick;
                wrist = Vector3.Lerp(wrist, drum + stick.Grip - held * hand.Grip, whole.Holding);
                pole = Vector3.Lerp(pole.normalized, new Vector3(0.1f * outward, -1, -0.25f), whole.Holding);
            }
            var (upper, lower) = Reach(ref arm, shoulder, ref wrist, pole);
            var axis = Vector3.Cross(upper, lower);
            var upperTurn = Quaternion.LookRotation(upper, axis) * arm.UndoUpper;
            var lowerTurn = Quaternion.LookRotation(lower, axis) * arm.UndoLower;
            var along = lower.normalized + chestTurn * Mine(pose.Bend);
            var handTurn = Quaternion.LookRotation(along, chestTurn * Mine(pose.Palm)) * arm.UndoEnd;
            if (whole.Holding > 0) handTurn = Quaternion.Slerp(handTurn, held, whole.Holding);

            // The hand's turn about the forearm is the forearm's, more of it the nearer the wrist.
            var twist = Twist(Quaternion.Inverse(lowerTurn) * handTurn, arm.UndoLower);
            Set(to, arm.Upper, upperTurn);
            if (arm.Upper2 >= 0) Set(to, arm.Upper2, upperTurn);
            Set(to, arm.Lower, lowerTurn * Quaternion.SlerpUnclamped(Quaternion.identity, twist, 0.3f));
            if (arm.Lower2 >= 0) Set(to, arm.Lower2, lowerTurn * Quaternion.SlerpUnclamped(Quaternion.identity, twist, 0.75f));
            Set(to, arm.End, handTurn);
            Close(ref hand, Mathf.Max(pose.Curl, whole.Holding * 0.62f), Mathf.Max(pose.Finger, whole.Holding * 0.55f), to);
            if (hand.Sleeve < 0) return;

            // A wide sleeve goes with the arm, but what hangs from it stays under the elbow (OTView, person.ts).
            var above = bones[hand.Sleeve].Parent;
            var offUpper = Vector3.Cross(axis, upper).normalized * 0.012f;
            var offLower = Vector3.Cross(axis, lower).normalized * 0.012f;
            var first = Quaternion.LookRotation(upper, axis) * hand.UndoSleeve;
            var second = Quaternion.LookRotation(lower, axis) * hand.UndoSleeve2;
            var place = shoulder + offUpper;
            var elbow = shoulder + upper + offUpper + offLower;
            to.Local[hand.Sleeve] = Quaternion.Inverse(to.Turn[above]) * first;
            to.Local[hand.Sleeve2] = Quaternion.Inverse(first) * second;
            to.Sleeves[side * 2] = Quaternion.Inverse(to.Turn[above]) * (place - to.Place[above]);
            to.Sleeves[side * 2 + 1] = Quaternion.Inverse(first) * (elbow - place);
        }

        void SolveLeg(in FootPose pose, int side, Posed to)
        {
            float standing = 1 - pose.AtRest;
            ref var leg = ref legs[side];
            float outward = side == 0 ? -1 : 1;
            for (int i = 0; i < leg.Path.Length; i++) Stand(to, leg.Path[i]);
            var hip = to.Place[leg.Upper];
            var rest = bones[leg.End].Position;
            var turn = Quaternion.Euler(0, pose.Out * outward * standing, 0);
            var tipped = turn * Quaternion.Euler(pose.Roll * standing, 0, 0);
            // The flat foot, then its ankle over the ball or the heel it stands on.
            var about = pose.Roll > 0 ? feet[side].Ball : feet[side].Heel;
            var ankle = new Vector3(pose.At.x * outward * hipHalf, rest.y, rest.z + pose.At.z * LegLength) + turn * about - tipped * about;
            ankle = Vector3.Lerp(rest, ankle, standing) + new Vector3(0, pose.At.y * LegLength, 0);
            var (upper, lower) = Reach(ref leg, hip, ref ankle, turn * Forward);
            var axis = Vector3.Cross(ankle - hip, -(turn * Forward));
            var upperTurn = Quaternion.LookRotation(upper, axis) * leg.UndoUpper;
            var lowerTurn = Quaternion.LookRotation(lower, axis) * leg.UndoLower;
            if (standing < 1 && pose.At.y <= 0)
            {
                // At rest exactly as the model has it, though a solved leg would differ by the bend it lacks.
                upperTurn = Quaternion.Slerp(Quaternion.identity, upperTurn, standing);
                lowerTurn = Quaternion.Slerp(Quaternion.identity, lowerTurn, standing);
            }
            Set(to, leg.Upper, upperTurn);
            if (leg.Upper2 >= 0) Set(to, leg.Upper2, upperTurn);
            Set(to, leg.Lower, lowerTurn);
            if (leg.Lower2 >= 0) Set(to, leg.Lower2, lowerTurn);
            Set(to, leg.End, tipped);
        }

        /// <summary>
        /// The two parts of a limb from its root to `end`, its joint towards `pole`. `end` comes nearer when the
        /// limb does not reach it, and away from a root it is too near to.
        /// </summary>
        static (Vector3 Upper, Vector3 Lower) Reach(ref Limb limb, Vector3 root, ref Vector3 end, Vector3 pole)
        {
            float a = limb.UpperLength, b = limb.LowerLength;
            var line = end - root;
            float far = line.magnitude;
            line = far > 1e-5f ? line / far : Vector3.down;
            far = Mathf.Clamp(far, Mathf.Abs(a - b) + 0.12f * Mathf.Min(a, b), (a + b) * Stretch);
            end = root + line * far;
            float along = (a * a + far * far - b * b) / (2 * far);
            var aside = pole - line * Vector3.Dot(pole, line);
            aside = aside.sqrMagnitude > 1e-8f ? aside.normalized : Vector3.Cross(line, Vector3.right).normalized;
            var upper = line * along + aside * Mathf.Sqrt(Mathf.Max(a * a - along * along, 0));
            return (upper, end - root - upper);
        }

        /// <summary>The part of a rotation, in a rest bone's space, that is about the bone (which `undo` turns to Z).</summary>
        static Quaternion Twist(Quaternion turn, Quaternion undo)
        {
            var axis = Quaternion.Inverse(undo) * Forward;
            float part = turn.x * axis.x + turn.y * axis.y + turn.z * axis.z;
            float size = Mathf.Sqrt(part * part + turn.w * turn.w);
            if (size < 1e-5f) return Quaternion.identity;
            if (turn.w < 0) size = -size;
            return new Quaternion(axis.x * part / size, axis.y * part / size, axis.z * part / size, turn.w / size);
        }

        /// <summary>Degrees each joint of a finger bends when it is closed, the thumb's first.</summary>
        static readonly float[] Closed = { 22, 30, 38, 74, 96, 62, 78, 98, 62, 82, 98, 62, 86, 96, 62 };

        void Close(ref Hand hand, float curl, float finger, Posed to)
        {
            for (int i = 0; i < 15; i++)
            {
                int bone = hand.Fingers[i];
                if (bone >= 0) to.Local[bone] = Quaternion.AngleAxis(Closed[i] * (i >= 3 && i < 6 ? finger : curl), hand.Axes[i]);
            }
        }
    }
}

using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// Where one arm is, for either side: X is outward, away from the body, Y up, Z forward, all turned with
    /// the chest. Places are in arm lengths, so that a pose fits long and short arms alike, and the arm is
    /// solved back from the wrist (PersonBody): elbows never bend the wrong way, whatever is mixed with what.
    /// </summary>
    struct ArmPose
    {
        /// <summary>The wrist from the shoulder.</summary>
        public Vector3 Wrist;
        /// <summary>1: the wrist's X is from the middle of the body instead, for hands that meet; between, a mix.</summary>
        public float Middle;
        /// <summary>Which way the elbow points.</summary>
        public Vector3 Elbow;
        /// <summary>Added to the forearm's direction gives the hand's; 0 is a straight wrist.</summary>
        public Vector3 Bend;
        /// <summary>Which way the palm looks.</summary>
        public Vector3 Palm;
        /// <summary>How closed the fingers are, 0 to 1, and the forefinger, which points.</summary>
        public float Curl, Finger;

        public static ArmPose Mix(in ArmPose a, in ArmPose b, float t) => new ArmPose
        {
            Wrist = Vector3.LerpUnclamped(a.Wrist, b.Wrist, t),
            Middle = Mathf.LerpUnclamped(a.Middle, b.Middle, t),
            Elbow = Vector3.LerpUnclamped(a.Elbow, b.Elbow, t),
            Bend = Vector3.LerpUnclamped(a.Bend, b.Bend, t),
            Palm = Vector3.LerpUnclamped(a.Palm, b.Palm, t),
            Curl = Mathf.LerpUnclamped(a.Curl, b.Curl, t),
            Finger = Mathf.LerpUnclamped(a.Finger, b.Finger, t),
        };
    }

    /// <summary>
    /// Where one foot is. It rolls: heel up it turns about its ball, toes up about its heel, and what it turns
    /// about stays where the flat foot has it, so a foot that is moved back as fast as the person walks does
    /// not slip.
    /// </summary>
    struct FootPose
    {
        /// <summary>
        /// The flat foot from where it stands below the hip: X outward in half the hips' breadth from the
        /// middle, Y up and Z forward in leg lengths.
        /// </summary>
        public Vector3 At;
        /// <summary>Degrees: the heel up (above 0) or the toes (below).</summary>
        public float Roll;
        /// <summary>Degrees the toes look outward.</summary>
        public float Out;
        /// <summary>1: the leg is as the model has it at rest, but for At's Y.</summary>
        public float AtRest;

        public static FootPose Mix(in FootPose a, in FootPose b, float t) => new FootPose
        {
            At = Vector3.LerpUnclamped(a.At, b.At, t),
            Roll = Mathf.LerpUnclamped(a.Roll, b.Roll, t),
            Out = Mathf.LerpUnclamped(a.Out, b.Out, t),
            AtRest = Mathf.LerpUnclamped(a.AtRest, b.AtRest, t),
        };
    }

    /// <summary>
    /// How a body stands at one moment, in its own measures: the same for every model, and mixed as plain
    /// numbers. PersonBody puts it on a model's bones. Angles are degrees: X bends forward, Y turns to the
    /// right, Z tips to the left.
    /// </summary>
    struct BodyPose
    {
        /// <summary>The hips from where they are at rest, in leg lengths, and their turn.</summary>
        public Vector3 Hips, HipsTurn;
        /// <summary>The whole spine from the hips to the chest, and the neck and head from the chest.</summary>
        public Vector3 Spine, Head;
        public ArmPose Left, Right;
        public FootPose LeftFoot, RightFoot;
        /// <summary>1: the hips are as the model has them at rest. With the feet's AtRest it is how OTView's players stand at a drum.</summary>
        public float HipsAtRest;
        /// <summary>1: the hands hold their sticks where Sticks says, in place of Wrist, Bend and Palm.</summary>
        public float Holding;
        public (StickHold Left, StickHold Right) Sticks;

        public static BodyPose Mix(in BodyPose a, in BodyPose b, float t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            var mixed = new BodyPose
            {
                Hips = Vector3.LerpUnclamped(a.Hips, b.Hips, t),
                HipsTurn = Vector3.LerpUnclamped(a.HipsTurn, b.HipsTurn, t),
                Spine = Vector3.LerpUnclamped(a.Spine, b.Spine, t),
                Head = Vector3.LerpUnclamped(a.Head, b.Head, t),
                Left = ArmPose.Mix(a.Left, b.Left, t),
                Right = ArmPose.Mix(a.Right, b.Right, t),
                LeftFoot = FootPose.Mix(a.LeftFoot, b.LeftFoot, t),
                RightFoot = FootPose.Mix(a.RightFoot, b.RightFoot, t),
                HipsAtRest = Mathf.LerpUnclamped(a.HipsAtRest, b.HipsAtRest, t),
                Holding = Mathf.LerpUnclamped(a.Holding, b.Holding, t),
            };
            // Of a body that holds none there is nothing to mix the sticks' places with.
            mixed.Sticks = a.Holding <= 0 ? b.Sticks : b.Holding <= 0 ? a.Sticks
                : (StickHold.Mix(a.Sticks.Left, b.Sticks.Left, t), StickHold.Mix(a.Sticks.Right, b.Sticks.Right, t));
            return mixed;
        }
    }

    /// <summary>
    /// A stick over a drum: the middle of the hand on it, from the middle of the drum's face in metres, and the
    /// way it points; both in the person's space (X right, Y up, Z forward).
    /// </summary>
    struct StickHold
    {
        public Vector3 Grip, Direction;

        public static StickHold Mix(in StickHold a, in StickHold b, float t) => new StickHold
        {
            Grip = Vector3.LerpUnclamped(a.Grip, b.Grip, t),
            Direction = Vector3.LerpUnclamped(a.Direction, b.Direction, t),
        };
    }
}

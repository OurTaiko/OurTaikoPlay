using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;

namespace OurTaiko.World
{
    /// <summary>
    /// Someone at their drum at one time: how each bone is turned against the one above it, from how it is at rest, and
    /// where the sticks are. In glTF's axes and the person's own place (DrumGeometry); DrumPoser puts it on.
    /// </summary>
    public sealed class DrumPose
    {
        internal const int Spine = 0, SpineCount = 4, Neck = 4, NeckCount = 3, Arms = 7;
        /// <summary>In an arm's bones: its fingers' from the thumb's root on, and its sleeve's.</summary>
        internal const int Wrist = 4, Fingers = 5, FingerCount = 15, Sleeve = 20, PerArm = 22;

        /// <summary>The bones that move, in the order of Turns. The last two of each arm, a wide sleeve's, a model may lack.</summary>
        public static readonly IReadOnlyList<string> Bones = new[] { "spine04", "spine03", "spine02", "spine01", "neck01", "neck02", "head" }
            .Concat(new[] { "L", "R" }.SelectMany(side => new[] { "upperarm01", "upperarm02", "lowerarm01", "lowerarm02", "wrist" }
                .Concat(Enumerable.Range(0, FingerCount).Select(i => $"finger{i / 3 + 1}-{i % 3 + 1}"))
                .Concat(new[] { "sleeve01", "sleeve02" })
                .Select(name => $"{name}_{side}")))
            .ToArray();

        public readonly quaternion[] Turns = Enumerable.Repeat(quaternion.identity, Bones.Count).ToArray();
        /// <summary>Where the sleeves' bones are from the ones above them: left 01, 02, right 01, 02.</summary>
        public readonly float3[] Sleeves = new float3[4];
        /// <summary>Left, right: the middle of the hand on the stick, and the turn that takes +y to where its tip points.</summary>
        public readonly float3[] StickAt = new float3[2];
        public readonly quaternion[] StickTurn = { quaternion.identity, quaternion.identity };

        /// <summary>Whose pose it is, and at which seat.</summary>
        internal readonly DrumBody Body;
        /// <summary>What each bone of the neck is turned by to face their lane, up and to the left.</summary>
        internal readonly float2 Facing;

        /// <param name="seat">1 or 2.</param>
        public DrumPose(DrumBody body, int seat) { Body = body; Facing = body.FacingAt(seat); }
    }
}

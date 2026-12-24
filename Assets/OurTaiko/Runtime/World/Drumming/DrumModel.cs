using System.Collections.Generic;
using Unity.Mathematics;

namespace OurTaiko.World
{
    /// <summary>
    /// What the drumming has to know of a person's model at rest, in glTF's axes (DrumGeometry), the feet at the
    /// origin. The bones named in DrumPose.Bones, sleeves aside, and metacarpal1–4 of both hands have to be there.
    /// </summary>
    public sealed class DrumModel
    {
        public readonly struct Bone
        {
            /// <summary>The bone above it, null for a root.</summary>
            public readonly string Parent;
            public readonly float3 Position;
            /// <summary>Where the bone ends, from its place; only a finger's last says it, and need not.</summary>
            public readonly float3? Tail;
            public Bone(string parent, float3 position, float3? tail = null) { Parent = parent; Position = position; Tail = tail; }
        }

        public readonly Dictionary<string, Bone> Bones = new Dictionary<string, Bone>();
        /// <summary>
        /// The vertices of the hands by the bone that moves each the most, from which it is found how they hold the
        /// sticks; null for the game's own person, of whom drum.json says it.
        /// </summary>
        public Dictionary<string, float3[]> Skin;
        /// <summary>The scene's extras: how far from the drum they stand and how high their eyes are, in metres.</summary>
        public float? Away, Eyes;
    }
}

using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// The measures of the hall "arcade-1", which the server keeps to as well. Metres and degrees, x right, z forward,
    /// the middle of the floor at the origin. The four cabinets stand along the far wall, facing the door; cabinets
    /// count from 1, left to right, and seats are 1 and 2.
    /// </summary>
    public static class HallPlan
    {
        public const float HalfWidth = 9, HalfDepth = 6, Height = 4;
        /// <summary>As far as somebody's middle gets.</summary>
        public const float WalkX = 8.6f, WalkZ = 5.6f;
        public const int Cabinets = 4;
        /// <summary>The middle of a cabinet's foot.</summary>
        public const float CabinetZ = 5.15f;
        /// <summary>How near a cabinet somebody has to be to use it, from the middle of its two places.</summary>
        public const float Reach = 2;
        /// <summary>How near a cabinet its screen shows the song going on.</summary>
        public const float ScreenReach = 6;

        const float StandZ = 4.594f, StandAside = 0.483f;

        public static float CabinetX(int cabinet) => -3.9f + 2.6f * (cabinet - 1);
        public static Vector3 Cabinet(int cabinet) => new Vector3(CabinetX(cabinet), 0, CabinetZ);
        /// <summary>Where a player stands to play, before one of the two drums.</summary>
        public static Vector3 Stand(int cabinet, int seat) => new Vector3(CabinetX(cabinet) + (seat == 1 ? -StandAside : StandAside), 0, StandZ);
        public static float StandYaw(int seat) => seat == 1 ? 10 : -10;
        /// <summary>The middle of the two places, from which the reach is measured.</summary>
        public static Vector3 Front(int cabinet) => new Vector3(CabinetX(cabinet), 0, StandZ);
        /// <summary>A step back from a cabinet, where the list of cabinets sends somebody. Who leaves a drum is a step behind their own (the server says where).</summary>
        public static Vector3 Off(int cabinet) => new Vector3(CabinetX(cabinet), 0, 3.4f);
        /// <summary>The middle of the face of the board over a cabinet, which says who plays and who queues.</summary>
        public static Vector3 Board(int cabinet) => new Vector3(CabinetX(cabinet), 2.62f, 5.25f);
        public const float BoardWidth = 1.6f, BoardHeight = 0.4f;
        public static readonly Vector3 Entrance = new Vector3(0, 0, -4.8f);
    }
}

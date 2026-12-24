using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// Where in the hall one can stand, as squares, and the way from one place to another: for a player who only
    /// has a drum and picks a cabinet from a list, and is walked there.
    /// </summary>
    public sealed class HallGrid
    {
        const float Step = 0.2f;
        /// <summary>A little more room than HallWalker.Radius, so that the way does not scrape along things.</summary>
        const float Room = HallWalker.Radius + 0.06f;
        readonly int width = Mathf.RoundToInt(HallPlan.WalkX * 2 / Step) + 1, depth = Mathf.RoundToInt(HallPlan.WalkZ * 2 / Step) + 1;
        readonly bool[] free;

        /// <summary>Reads the open scene's colliders.</summary>
        public HallGrid()
        {
            free = new bool[width * depth];
            for (int i = 0; i < free.Length; i++)
            {
                var at = Place(i);
                free[i] = !Physics.CheckCapsule(at + Vector3.up * (Room + 0.08f), at + Vector3.up * 1.5f, Room, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            }
        }

        Vector3 Place(int square) => new Vector3(-HallPlan.WalkX + square % width * Step, 0, -HallPlan.WalkZ + square / width * Step);

        int Square(Vector3 at)
            => Mathf.Clamp(Mathf.RoundToInt((at.x + HallPlan.WalkX) / Step), 0, width - 1) + width * Mathf.Clamp(Mathf.RoundToInt((at.z + HallPlan.WalkZ) / Step), 0, depth - 1);

        /// <summary>The nearest square one can stand on.</summary>
        int Free(Vector3 at)
        {
            int wanted = Square(at), best = -1;
            if (free[wanted]) return wanted;
            float least = float.MaxValue;
            for (int i = 0; i < free.Length; i++)
            {
                if (!free[i]) continue;
                float away = (Place(i) - at).sqrMagnitude;
                if (away < least) { least = away; best = i; }
            }
            return best;
        }

        public bool IsFree(Vector3 at) => free[Square(at)];

        /// <summary>The corners of a way, its end last; empty when there is none.</summary>
        public List<Vector3> Way(Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int start = Free(from), end = Free(to);
            if (start < 0 || end < 0) return way;
            var cost = new Dictionary<int, float> { [start] = 0 };
            var before = new Dictionary<int, int>();
            var open = new SortedSet<(float Guess, int Square)> { (0, start) };
            while (open.Count > 0)
            {
                var next = open.Min;
                open.Remove(next);
                int here = next.Square;
                if (here == end) break;
                int x = here % width, z = here / width;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, nz = z + dz;
                        if (dx == 0 && dz == 0 || nx < 0 || nz < 0 || nx >= width || nz >= depth) continue;
                        int there = nx + nz * width;
                        // Not across a corner.
                        if (!free[there] || !free[nx + z * width] || !free[x + nz * width]) continue;
                        float total = cost[here] + (dx != 0 && dz != 0 ? 1.41421f : 1);
                        if (cost.TryGetValue(there, out float known) && known <= total) continue;
                        cost[there] = total; before[there] = here;
                        open.Add((total + (Place(there) - Place(end)).magnitude / Step, there));
                    }
            }
            if (start != end && !before.ContainsKey(end)) return way;
            var squares = new List<int> { end };
            while (squares[^1] != start) squares.Add(before[squares[^1]]);
            squares.Reverse();
            // Only the corners: as far as one can go straight each time.
            for (int at = 0; at < squares.Count - 1;)
            {
                int far = at + 1;
                while (far + 1 < squares.Count && Straight(squares[at], squares[far + 1])) far++;
                way.Add(Place(squares[far]));
                at = far;
            }
            if (Square(to) == end) { if (way.Count > 0) way.RemoveAt(way.Count - 1); way.Add(new Vector3(to.x, 0, to.z)); }
            return way;
        }

        bool Straight(int from, int to)
        {
            Vector3 a = Place(from), b = Place(to);
            int steps = Mathf.CeilToInt((b - a).magnitude / (Step * 0.4f));
            for (int i = 1; i < steps; i++) if (!free[Square(Vector3.Lerp(a, b, (float)i / steps))]) return false;
            return true;
        }
    }
}

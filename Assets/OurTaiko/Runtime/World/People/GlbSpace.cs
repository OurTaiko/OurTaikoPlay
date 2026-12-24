using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// From glTF's space (right-handed, +Y up; the people of OTView look to -Z and its cabinet to +Z) to
    /// Unity's (left-handed, +Y up): Z is turned over, so X stays right, the people look to +Z and the
    /// cabinet to -Z. Everything read from a glb of the world mode, and every number OTView exports beside
    /// one (drum.json), goes through here. A mirror turns triangles over too: Triangles.
    /// </summary>
    public static class GlbSpace
    {
        /// <summary>A position or a direction.</summary>
        public static Vector3 Point(Vector3 v) => new Vector3(v.x, v.y, -v.z);

        /// <summary>A rotation (of glTF's x, y, z, w).</summary>
        public static Quaternion Turn(Quaternion q) => new Quaternion(-q.x, -q.y, q.z, q.w);

        public static Matrix4x4 Matrix(Matrix4x4 m)
        {
            // M' = F M F, F = diag(1, 1, -1, 1).
            m.m02 = -m.m02; m.m12 = -m.m12; m.m32 = -m.m32;
            m.m20 = -m.m20; m.m21 = -m.m21; m.m23 = -m.m23;
            return m;
        }

        /// <summary>A picture's place: glTF's starts at the top left, Unity's at the bottom left.</summary>
        public static Vector2 Uv(Vector2 uv) => new Vector2(uv.x, 1 - uv.y);

        /// <summary>Turns a list of triangles over, in place.</summary>
        public static void Triangles(int[] indices)
        {
            for (int i = 0; i + 2 < indices.Length; i += 3) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
        }
    }
}

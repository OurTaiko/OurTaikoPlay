using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>What people have besides their bodies: a soft round shadow under them, and drumsticks. One mesh and material of each for all.</summary>
    static class PersonProps
    {
        /// <summary>The sticks of OTView's people (drum.json): from the grip to the tip, the whole, half its thickness.</summary>
        const float GripToTip = 0.262f, StickLength = 0.385f, StickRadius = 0.0105f;
        const float ShadowSize = 0.86f;

        static Mesh stick, quad;
        static Material wood;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            GlbAssets.Discard(stick);
            GlbAssets.Discard(quad);
            GlbAssets.Discard(wood);
        }

        /// <summary>A shadow on the floor the person stands on, just far enough above it not to flicker through.</summary>
        public static void Shadow(Transform person)
        {
            if (quad == null)
            {
                quad = new Mesh { name = "Person shadow", hideFlags = HideFlags.DontSave };
                float half = ShadowSize / 2;
                quad.vertices = new[] { new Vector3(-half, 0, -half), new Vector3(-half, 0, half), new Vector3(half, 0, half), new Vector3(half, 0, -half) };
                quad.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
                quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            }
            var shadow = Make("Shadow", person, quad, Resources.Load<Material>("World/PersonShadow"));
            shadow.transform.localPosition = new Vector3(0, 0.012f, 0);
        }

        /// <summary>A stick in a hand, hidden until it is drummed with.</summary>
        public static GameObject Stick(Transform wrist, (Vector3 Grip, Vector3 Direction) held)
        {
            if (stick == null) stick = StickMesh();
            if (wood == null)
            {
                wood = new Material(Resources.Load<Material>(GlbAssets.Opaque)) { name = "Drumstick", hideFlags = HideFlags.DontSave };
                wood.SetColor("_BaseColor", new Color32(0xE2, 0xB8, 0x78, 255));
            }
            var made = Make("Stick", wrist, stick, wood);
            made.transform.SetLocalPositionAndRotation(held.Grip, Quaternion.LookRotation(held.Direction));
            made.SetActive(false);
            return made;
        }

        static GameObject Make(string name, Transform parent, Mesh mesh, Material material)
        {
            var made = new GameObject(name) { layer = parent.gameObject.layer };
            made.transform.SetParent(parent, false);
            made.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = made.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return made;
        }

        /// <summary>Along Z, the hand at the origin: eight sides, a little thinner at the tip, its ends rounded off.</summary>
        static Mesh StickMesh()
        {
            const int Sides = 8;
            float end = GripToTip - StickLength;
            var rings = new (float Z, float Radius)[] { (end, 0.6f), (end + 0.004f, 1.08f), (GripToTip - 0.009f, 0.84f), (GripToTip - 0.002f, 0.62f), (GripToTip, 0.2f) };
            var positions = new Vector3[rings.Length * Sides];
            var normals = new Vector3[positions.Length];
            var triangles = new List<int>();
            for (int r = 0; r < rings.Length; r++)
            for (int s = 0; s < Sides; s++)
            {
                float angle = s * 2 * Mathf.PI / Sides;
                var outward = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                positions[r * Sides + s] = outward * (rings[r].Radius * StickRadius) + new Vector3(0, 0, rings[r].Z);
                normals[r * Sides + s] = (outward + new Vector3(0, 0, r == 0 ? -1 : r >= 3 ? 1 : 0)).normalized;
                int last = positions.Length - Sides;
                if (r == 0 && s >= 2) triangles.AddRange(new[] { 0, s, s - 1, last, last + s - 1, last + s });
                if (r == 0) continue;
                int a = (r - 1) * Sides + s, b = (r - 1) * Sides + (s + 1) % Sides;
                triangles.AddRange(new[] { a, b, a + Sides, b, b + Sides, a + Sides });
            }
            var mesh = new Mesh { name = "Drumstick", hideFlags = HideFlags.DontSave };
            mesh.vertices = positions;
            mesh.normals = normals;
            mesh.SetTriangles(triangles, 0);
            return mesh;
        }
    }
}

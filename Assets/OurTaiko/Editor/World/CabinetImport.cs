using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OurTaiko.Chara;
using OurTaiko.World;
using UnityEditor;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Makes the cabinet's meshes from OTView's export (World/Cabinet: cabinet.glb, cabinet_far.glb and the picture
    /// they share), so that nothing of it is read or worked out while the game runs: one mesh for all but the
    /// screen, its parts told apart by the vertices (Cabinet.shader), with the shade of its corners in it. Run again
    /// after a new export.
    /// </summary>
    public static class CabinetImport
    {
        public const string Folder = "Assets/OurTaiko/World/Cabinet/";
        public const string Near = Folder + "Cabinet.asset", Away = Folder + "CabinetFar.asset", Screen = Folder + "CabinetScreen.asset";
        static readonly string[] Parts = { "skin_1p", "skin_2p", "rim_1p", "rim_2p" };

        [MenuItem("OurTaiko/World/Import Cabinet")]
        public static void Import()
        {
            Convert("cabinet.glb", Near, true);
            Convert("cabinet_far.glb", Away, false);
            AssetDatabase.SaveAssets();
        }

        static void Convert(string source, string target, bool withScreen)
        {
            var glb = Glb.Parse(File.ReadAllBytes(Folder + source));
            var places = new List<Vector3>(); var normals = new List<Vector3>(); var uvs = new List<Vector2>();
            var colors = new List<Color32>(); var extras = new List<Vector3>(); var triangles = new List<int>();
            foreach (var node in glb.Array("nodes").Cast<JObject>())
            {
                string name = (string)node["name"];
                bool isScreen = name == "screen";
                if (isScreen && !withScreen) continue;
                int part = Array.IndexOf(Parts, name);
                if (part < 0 && name != "body" && name != "lamps" && name != "sticks" && !isScreen) throw new InvalidDataException(source + ": " + name + " is no part of a cabinet");
                foreach (var primitive in glb.Array("meshes")[(int)node["mesh"]]["primitives"])
                {
                    float[] at = glb.Floats((int)primitive["attributes"]["POSITION"]), up = glb.Floats((int)primitive["attributes"]["NORMAL"]), uv = glb.Floats((int)primitive["attributes"]["TEXCOORD_0"]);
                    var p = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<Vector2>();
                    for (int i = 0; i < at.Length / 3; i++)
                    {
                        p.Add(GlbSpace.Point(new Vector3(at[i * 3], at[i * 3 + 1], at[i * 3 + 2])));
                        n.Add(GlbSpace.Point(new Vector3(up[i * 3], up[i * 3 + 1], up[i * 3 + 2])));
                        t.Add(GlbSpace.Uv(new Vector2(uv[i * 2], uv[i * 2 + 1])));
                    }
                    int[] corners = glb.Ints((int)primitive["indices"]);
                    GlbSpace.Triangles(corners);
                    if (isScreen)
                    {
                        var screen = new Mesh { name = "CabinetScreen" };
                        screen.SetVertices(p); screen.SetNormals(n); screen.SetUVs(0, t); screen.SetTriangles(corners, 0);
                        Save(screen, Screen);
                        continue;
                    }
                    int start = places.Count;
                    places.AddRange(p); normals.AddRange(n); uvs.AddRange(t);
                    byte Is(int which) => (byte)(part == which ? 255 : 0);
                    for (int i = 0; i < p.Count; i++) { colors.Add(new Color32(Is(0), Is(1), Is(2), Is(3))); extras.Add(new Vector3(name == "lamps" ? 1 : 0, name == "sticks" ? 1 : 0, 1)); }
                    triangles.AddRange(corners.Select(corner => corner + start));
                }
            }
            var mesh = new Mesh { name = Path.GetFileNameWithoutExtension(target) };
            mesh.SetVertices(places); mesh.SetNormals(normals); mesh.SetTriangles(triangles, 0);
            Shade(mesh, places, normals, extras);
            mesh.SetUVs(0, uvs); mesh.SetColors(colors); mesh.SetUVs(1, extras);
            MeshUtility.Optimize(mesh);
            Save(mesh, target);
        }

        /// <summary>How much of the hall each corner sees, with the floor under the cabinet.</summary>
        static void Shade(Mesh mesh, List<Vector3> places, List<Vector3> normals, List<Vector3> extras)
        {
            const int rays = 64;
            const float reach = 1.2f;
            var body = new GameObject("Cabinet", typeof(MeshCollider)); var floor = new GameObject("Floor", typeof(BoxCollider));
            body.GetComponent<MeshCollider>().sharedMesh = mesh;
            floor.GetComponent<BoxCollider>().size = new Vector3(8, 1, 8); floor.transform.position = Vector3.down * 0.5f;
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = false;
            Physics.SyncTransforms();
            try
            {
                for (int i = 0; i < places.Count; i++)
                {
                    var turn = Quaternion.FromToRotation(Vector3.up, normals[i]);
                    float open = 0;
                    for (int k = 0; k < rays; k++)
                    {
                        // Evenly over the half sphere, weighed by the slant.
                        float r = Mathf.Sqrt((k + 0.5f) / rays), a = k * 2.39996323f;
                        var way = turn * new Vector3(r * Mathf.Cos(a), Mathf.Sqrt(1 - r * r), r * Mathf.Sin(a));
                        open += Physics.Raycast(places[i] + normals[i] * 0.004f, way, out var hit, reach) ? Mathf.Clamp01(hit.distance / reach) : 1;
                    }
                    var extra = extras[i];
                    extra.z = Mathf.Lerp(0.25f, 1, open / rays);
                    extras[i] = extra;
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = backfaces;
                UnityEngine.Object.DestroyImmediate(body); UnityEngine.Object.DestroyImmediate(floor);
            }
        }

        /// <summary>Writes a mesh over the one of before, whose references stay.</summary>
        public static Mesh Save(Mesh mesh, string path)
        {
            mesh.RecalculateBounds();
            var former = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (former == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            EditorUtility.CopySerialized(mesh, former);
            EditorUtility.SetDirty(former);
            UnityEngine.Object.DestroyImmediate(mesh);
            return former;
        }
    }
}

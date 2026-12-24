using System;
using System.Collections.Generic;
using System.Threading;
using Newtonsoft.Json.Linq;
using OurTaiko.Chara;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// A .glb of the world mode (a person, a cabinet, the hall) as plain arrays in Unity's space (GlbSpace),
    /// its WebP pictures decoded: everything that needs no main thread. PersonModel and GlbObject make
    /// Unity's objects from it. Read refuses with a FormatException, whatever is wrong with the file and
    /// however it was made: people upload these.
    /// </summary>
    sealed class GlbContent
    {
        /// <summary>What the server takes (internal/playermodel); a file from elsewhere is held to it too.</summary>
        public const int MostTriangles = 150_000, MostImages = 32, LargestImage = 4096;
        const int MostNodes = 4096, MostVertices = 3 * MostTriangles;
        /// <summary>The pictures of one file have together no more texels than this many of the largest one it may keep.</summary>
        const int FullImages = 4;

        public enum Blending { Opaque, Cutout, Transparent }

        public sealed class Material
        {
            public string Name = "";
            /// <summary>Into Images; -1 for none.</summary>
            public int Image = -1;
            public Color Color = Color.white;
            /// <summary>Added light, as much of the material's own colour.</summary>
            public Color Glow = Color.black;
            public Blending Blending;
            public float Cutoff = 0.5f;
            public bool TwoSided, Unlit;
        }

        /// <summary>A node; Parent is an index into Nodes that is less than its own, or -1.</summary>
        public sealed class Node
        {
            public string Name = "";
            public int Parent = -1, Mesh = -1, Skin = -1;
            public Vector3 Position;
            public Quaternion Rotation = Quaternion.identity;
            public Vector3 Scale = Vector3.one;
            /// <summary>To the file's space.</summary>
            public Matrix4x4 World = Matrix4x4.identity;
            /// <summary>What the file says of it besides; may be null.</summary>
            public JObject Extras;
        }

        /// <summary>Some triangles of one material, with the vertices they use and no others.</summary>
        public sealed class Part
        {
            public int Material = -1;
            public Vector3[] Positions, Normals;
            /// <summary>Null when the file gives none.</summary>
            public Vector2[] Uv;
            public Color32[] Colors;
            /// <summary>Four to a vertex, into the skin's joints; null when it has none.</summary>
            public int[] Joints;
            public float[] Weights;
            /// <summary>How far each vertex goes as the eyes close; null when they do not.</summary>
            public Vector3[] Blink;
            public int[] Indices;
        }

        public sealed class Mesh
        {
            public string Name = "";
            public readonly List<Part> Parts = new List<Part>();
        }

        public sealed class Skin
        {
            /// <summary>Into Nodes.</summary>
            public int[] Joints;
            public Matrix4x4[] InverseBind;
        }

        /// <summary>A picture: its Pixels when it was a WebP, else the file's bytes, which only Unity decodes.</summary>
        public sealed class Image
        {
            public Pictures.Pixels Pixels;
            public byte[] Encoded;
            /// <summary>The longest side it is to have.</summary>
            public int Longest;
            public TextureWrapMode WrapU = TextureWrapMode.Repeat, WrapV = TextureWrapMode.Repeat;
        }

        public Node[] Nodes = Array.Empty<Node>();
        public readonly List<Mesh> Meshes = new List<Mesh>();
        public readonly List<Skin> Skins = new List<Skin>();
        public readonly List<Material> Materials = new List<Material>();
        /// <summary>The pictures the materials use; the others of the file (normal maps) are not read.</summary>
        public readonly List<Image> Images = new List<Image>();
        /// <summary>What the scene says of itself; may be null.</summary>
        public JObject Extras;

        GlbContent() { }

        /// <param name="maxTexture">The longest side a picture may have; larger ones are made smaller.</param>
        public static GlbContent Read(byte[] file, int maxTexture, CancellationToken cancel = default)
        {
            try { return new Reader(file, maxTexture, cancel).Read(); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (FormatException) { throw; }
            // Whatever a broken file makes the reading of it stumble over (an index out of its array, a
            // number where a text should be, JSON that ends early).
            catch (Exception error) { throw new FormatException("glb: " + error.Message, error); }
        }

        sealed class Reader
        {
            readonly Glb glb;
            readonly int maxTexture;
            readonly CancellationToken cancel;
            readonly GlbContent content = new GlbContent();
            /// <summary>By a material's place: how its picture lies on the mesh.</summary>
            readonly List<(int Set, Vector2 Offset, Vector2 Scale, float Turn)> laid = new List<(int, Vector2, Vector2, float)>();
            int triangles, vertices;

            public Reader(byte[] file, int maxTexture, CancellationToken cancel)
            {
                glb = Glb.Parse(file);
                this.maxTexture = maxTexture;
                this.cancel = cancel;
            }

            public GlbContent Read()
            {
                foreach (var buffer in glb.Array("buffers"))
                    if (buffer["uri"] != null) throw new FormatException("glb: its data are not in the file");
                ReadMaterials();
                ReadNodes();
                foreach (var mesh in glb.Array("meshes")) ReadMesh((JObject)mesh);
                foreach (var node in content.Nodes)
                    if (node.Mesh >= content.Meshes.Count || node.Skin >= content.Skins.Count) throw new FormatException("glb: a node without its mesh or skin");
                ReadImages();
                return content;
            }

            // ---- materials ----

            void ReadMaterials()
            {
                var images = new Dictionary<(int, TextureWrapMode, TextureWrapMode), int>();
                foreach (var m in glb.Array("materials"))
                {
                    var material = new Material { Name = (string)m["name"] ?? "", TwoSided = (bool?)m["doubleSided"] ?? false, Unlit = m["extensions"]?["KHR_materials_unlit"] != null };
                    var pbr = m["pbrMetallicRoughness"];
                    var texture = pbr?["baseColorTexture"] as JObject;
                    material.Image = ImageOf(texture, images);
                    if (pbr?["baseColorFactor"] is JArray f && f.Count == 4) material.Color = Shown((float)f[0], (float)f[1], (float)f[2], (float)f[3]);
                    material.Blending = (string)m["alphaMode"] switch { "MASK" => Blending.Cutout, "BLEND" => Blending.Transparent, _ => Blending.Opaque };
                    material.Cutoff = (float?)m["alphaCutoff"] ?? 0.5f;
                    // A glow is drawn when it is the material's own picture, or plain on a plain one.
                    if (m["emissiveFactor"] is JArray e && e.Count == 3 && ImageOf(m["emissiveTexture"] as JObject, images) == material.Image)
                        material.Glow = Shown((float)e[0], (float)e[1], (float)e[2], 1);
                    content.Materials.Add(material);
                    var transform = texture?["extensions"]?["KHR_texture_transform"];
                    laid.Add(((int?)transform?["texCoord"] ?? (int?)texture?["texCoord"] ?? 0, Pair(transform?["offset"], Vector2.zero), Pair(transform?["scale"], Vector2.one), (float?)transform?["rotation"] ?? 0));
                }
            }

            /// <summary>glTF's factors are linear; a material's colour in Unity is as it is shown.</summary>
            static Color Shown(float r, float g, float b, float a) => new Color(Mathf.LinearToGammaSpace(r), Mathf.LinearToGammaSpace(g), Mathf.LinearToGammaSpace(b), a);

            static Vector2 Pair(JToken two, Vector2 without) => two is JArray a && a.Count == 2 ? new Vector2((float)a[0], (float)a[1]) : without;

            /// <summary>The picture of a texture as an index into content.Images, a new one the first time.</summary>
            int ImageOf(JObject use, Dictionary<(int, TextureWrapMode, TextureWrapMode), int> known)
            {
                if (use == null) return -1;
                var texture = glb.Array("textures")[(int)use["index"]];
                int source = (int?)texture["extensions"]?["EXT_texture_webp"]?["source"] ?? (int?)texture["source"] ?? -1;
                if (source < 0) return -1;
                var sampler = texture["sampler"] == null ? null : glb.Array("samplers")[(int)texture["sampler"]];
                var key = (source, Wrap((int?)sampler?["wrapS"]), Wrap((int?)sampler?["wrapT"]));
                if (known.TryGetValue(key, out int at)) return at;
                if (content.Images.Count == MostImages) throw new FormatException("glb: more than " + MostImages + " pictures");
                content.Images.Add(new Image { Encoded = glb.ImageBytes(source) ?? throw new FormatException("glb: a picture is not in the file"), WrapU = key.Item2, WrapV = key.Item3 });
                return known[key] = content.Images.Count - 1;
            }

            static TextureWrapMode Wrap(int? mode) => mode switch { 33071 => TextureWrapMode.Clamp, 33648 => TextureWrapMode.Mirror, _ => TextureWrapMode.Repeat };

            /// <summary>
            /// Decodes the WebP ones, each as large as it is kept. A file with many large pictures has them all
            /// smaller: a phone holds several people at once.
            /// </summary>
            void ReadImages()
            {
                var sizes = new List<(int Width, int Height)>();
                foreach (var image in content.Images)
                {
                    var (width, height) = Pictures.SizeOf(image.Encoded);
                    if (width <= 0 || height <= 0 || width > LargestImage || height > LargestImage) throw new FormatException("glb: a picture of " + width + "x" + height);
                    image.Longest = Math.Min(maxTexture, Math.Max(width, height));
                    sizes.Add((width, height));
                }
                double Texels(int i) => (double)sizes[i].Width * sizes[i].Height * content.Images[i].Longest * content.Images[i].Longest / Math.Pow(Math.Max(sizes[i].Width, sizes[i].Height), 2);
                while (true)
                {
                    double all = 0;
                    int most = 0;
                    for (int i = 0; i < sizes.Count; i++)
                    {
                        all += Texels(i);
                        if (Texels(i) > Texels(most)) most = i;
                    }
                    if (all <= (double)FullImages * maxTexture * maxTexture) break;
                    content.Images[most].Longest /= 2;
                }
                foreach (var image in content.Images)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!Pictures.IsWebP(image.Encoded)) continue;
                    image.Pixels = Pictures.ReadWebP(image.Encoded, LargestImage, image.Longest);
                    if (image.Pixels.Bytes == null) throw new FormatException("glb: a picture cannot be read");
                    image.Encoded = null;
                }
            }

            // ---- nodes ----

            void ReadNodes()
            {
                var nodes = glb.Array("nodes");
                if (nodes.Count > MostNodes) throw new FormatException("glb: more than " + MostNodes + " nodes");
                var scenes = glb.Array("scenes");
                var scene = scenes.Count > 0 ? scenes[(int?)glb.Json["scene"] ?? 0] : null;
                content.Extras = scene?["extras"] as JObject;
                var read = new List<Node>();
                var place = new int[nodes.Count];
                for (int i = 0; i < place.Length; i++) place[i] = -1;
                var next = new Queue<(int Node, int Parent)>();
                foreach (var root in scene?["nodes"] as JArray ?? new JArray()) next.Enqueue(((int)root, -1));
                while (next.Count > 0)
                {
                    var (at, parent) = next.Dequeue();
                    if (place[at] >= 0) throw new FormatException("glb: its nodes are no tree");
                    place[at] = read.Count;
                    var source = (JObject)nodes[at];
                    var (local, position, rotation, scale) = PlaceOf(source);
                    var node = new Node
                    {
                        Name = (string)source["name"] ?? "", Parent = parent, Mesh = (int?)source["mesh"] ?? -1, Skin = (int?)source["skin"] ?? -1,
                        World = parent < 0 ? local : read[parent].World * local, Extras = source["extras"] as JObject,
                        Position = position, Rotation = rotation, Scale = scale,
                    };
                    read.Add(node);
                    foreach (var child in source["children"] as JArray ?? new JArray()) next.Enqueue(((int)child, read.Count - 1));
                }
                content.Nodes = read.ToArray();
                foreach (var skin in glb.Array("skins"))
                {
                    var joints = (JArray)skin["joints"];
                    var made = new Skin { Joints = new int[joints.Count], InverseBind = new Matrix4x4[joints.Count] };
                    var bind = skin["inverseBindMatrices"] == null ? null : glb.Floats((int)skin["inverseBindMatrices"]);
                    if (bind != null && bind.Length < 16 * joints.Count) throw new FormatException("glb: a skin lacks matrices");
                    for (int i = 0; i < joints.Count; i++)
                    {
                        made.Joints[i] = place[(int)joints[i]];
                        if (made.Joints[i] < 0) throw new FormatException("glb: a joint is not in the scene");
                        made.InverseBind[i] = bind == null ? Matrix4x4.identity : GlbSpace.Matrix(Glb.Matrix(bind, i));
                    }
                    content.Skins.Add(made);
                }
            }

            /// <summary>How a node lies against its parent, in Unity's space.</summary>
            static (Matrix4x4 Local, Vector3 Position, Quaternion Rotation, Vector3 Scale) PlaceOf(JObject node)
            {
                if (node["matrix"] is JArray)
                {
                    var local = GlbSpace.Matrix(Glb.NodeMatrix(node));
                    if (!local.ValidTRS()) throw new FormatException("glb: a node's matrix is no move, turn and scale");
                    return (local, local.GetColumn(3), local.rotation, local.lossyScale);
                }
                var (t, r, s) = Glb.NodeTrs(node);
                float turn = r.x * r.x + r.y * r.y + r.z * r.z + r.w * r.w;
                // Written so that what is no number fails too.
                if (!(t.sqrMagnitude < 1e8f && s.sqrMagnitude < 1e8f && turn > 1e-6f && turn < 1e6f)) throw new FormatException("glb: a node nowhere");
                (t, r) = (GlbSpace.Point(t), GlbSpace.Turn(r.normalized));
                return (Matrix4x4.TRS(t, r, s), t, r, s);
            }

            // ---- meshes ----

            void ReadMesh(JObject source)
            {
                var mesh = new Mesh { Name = (string)source["name"] ?? "" };
                var names = source["extras"]?["targetNames"] as JArray;
                int blink = -1;
                for (int i = 0; names != null && i < names.Count; i++) if ((string)names[i] == "blink") blink = i;
                foreach (var primitive in (JArray)source["primitives"])
                {
                    cancel.ThrowIfCancellationRequested();
                    if (((int?)primitive["mode"] ?? 4) != 4) throw new FormatException("glb: a mesh that is not of triangles");
                    mesh.Parts.Add(ReadPart((JObject)primitive, blink));
                }
                content.Meshes.Add(mesh);
            }

            Part ReadPart(JObject primitive, int blink)
            {
                var attributes = (JObject)primitive["attributes"];
                int Of(string name, int components)
                {
                    if (attributes[name] == null) return -1;
                    int accessor = (int)attributes[name];
                    if (glb.Width(accessor) != components) throw new FormatException("glb: " + name + " of " + glb.Width(accessor));
                    return accessor;
                }
                int positions = Of("POSITION", 3);
                if (positions < 0) throw new FormatException("glb: a mesh without positions");
                int all = glb.Count(positions);
                int[] indices;
                if (primitive["indices"] != null) indices = Counted((int)primitive["indices"]);
                else
                {
                    if (all / 3 > MostTriangles) throw new FormatException("glb: too many triangles");
                    indices = new int[all];
                    for (int i = 0; i < all; i++) indices[i] = i;
                }
                if (indices.Length % 3 != 0) Array.Resize(ref indices, indices.Length / 3 * 3);
                triangles += indices.Length / 3;
                if (triangles > MostTriangles) throw new FormatException("glb: more than " + MostTriangles + " triangles");
                GlbSpace.Triangles(indices);

                // Primitives may share one long list of vertices: each part keeps those it uses.
                var place = new Dictionary<int, int>();
                var used = new List<int>();
                for (int i = 0; i < indices.Length; i++)
                {
                    int vertex = indices[i];
                    if (vertex < 0 || vertex >= all) throw new FormatException("glb: a triangle without its vertex");
                    if (!place.TryGetValue(vertex, out int to)) { place[vertex] = to = used.Count; used.Add(vertex); }
                    indices[i] = to;
                }
                vertices += used.Count;
                if (vertices > MostVertices) throw new FormatException("glb: too many vertices");

                var part = new Part { Material = (int?)primitive["material"] ?? -1, Indices = indices };
                if (part.Material >= content.Materials.Count) throw new FormatException("glb: a mesh without its material");
                part.Positions = Points(positions, used);
                int normals = Of("NORMAL", 3);
                part.Normals = normals >= 0 ? Points(normals, used) : NormalsOf(part.Positions, indices);

                var lies = part.Material >= 0 ? laid[part.Material] : (Set: 0, Offset: Vector2.zero, Scale: Vector2.one, Turn: 0f);
                int uv = Of("TEXCOORD_" + lies.Set, 2);
                if (uv >= 0)
                {
                    var values = glb.Floats(uv);
                    float cos = Mathf.Cos(lies.Turn), sin = Mathf.Sin(lies.Turn);
                    part.Uv = new Vector2[used.Count];
                    for (int i = 0; i < used.Count; i++)
                    {
                        float u = values[used[i] * 2] * lies.Scale.x, v = values[used[i] * 2 + 1] * lies.Scale.y;
                        part.Uv[i] = GlbSpace.Uv(new Vector2(cos * u + sin * v, -sin * u + cos * v) + lies.Offset);
                    }
                }
                if (attributes["COLOR_0"] != null)
                {
                    int accessor = (int)attributes["COLOR_0"], width = glb.Width(accessor);
                    var values = glb.Floats(accessor);
                    part.Colors = new Color32[used.Count];
                    for (int i = 0; i < used.Count; i++)
                    {
                        int at = used[i] * width;
                        part.Colors[i] = new Color(values[at], values[at + 1], values[at + 2], width > 3 ? values[at + 3] : 1);
                    }
                }
                int joints = Of("JOINTS_0", 4), weights = Of("WEIGHTS_0", 4);
                if (joints >= 0 && weights >= 0)
                {
                    var which = glb.Ints(joints);
                    var much = glb.Floats(weights);
                    part.Joints = new int[used.Count * 4];
                    part.Weights = new float[used.Count * 4];
                    for (int i = 0; i < used.Count; i++)
                    {
                        float sum = 0;
                        for (int k = 0; k < 4; k++) sum += Mathf.Max(much[used[i] * 4 + k], 0);
                        for (int k = 0; k < 4; k++)
                        {
                            part.Joints[i * 4 + k] = which[used[i] * 4 + k];
                            part.Weights[i * 4 + k] = sum > 0 ? Mathf.Max(much[used[i] * 4 + k], 0) / sum : k == 0 ? 1 : 0;
                        }
                    }
                }
                if (blink >= 0 && primitive["targets"] is JArray targets && blink < targets.Count && targets[blink]["POSITION"] != null)
                    part.Blink = Points((int)targets[blink]["POSITION"], used);
                return part;
            }

            /// <summary>An accessor of indices, once there are not too many.</summary>
            int[] Counted(int accessor)
            {
                if (glb.Count(accessor) / 3 > MostTriangles) throw new FormatException("glb: too many triangles");
                return glb.Ints(accessor);
            }

            Vector3[] Points(int accessor, List<int> used)
            {
                var values = glb.Floats(accessor);
                var result = new Vector3[used.Count];
                for (int i = 0; i < used.Count; i++)
                {
                    int at = used[i] * 3;
                    result[i] = GlbSpace.Point(new Vector3(values[at], values[at + 1], values[at + 2]));
                    if (!(result[i].sqrMagnitude < 1e8f)) throw new FormatException("glb: a point at " + result[i]);
                }
                return result;
            }

            /// <summary>Of a file that gives none: each vertex looks where its triangles do, the larger the more.</summary>
            static Vector3[] NormalsOf(Vector3[] positions, int[] indices)
            {
                var normals = new Vector3[positions.Length];
                for (int i = 0; i < indices.Length; i += 3)
                {
                    var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
                    var normal = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                    normals[a] += normal; normals[b] += normal; normals[c] += normal;
                }
                for (int i = 0; i < normals.Length; i++) normals[i] = normals[i].sqrMagnitude > 0 ? normals[i].normalized : Vector3.up;
                return normals;
            }
        }
    }
}

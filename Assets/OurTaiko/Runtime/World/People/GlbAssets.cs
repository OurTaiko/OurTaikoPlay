using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// The textures and materials of a glb of the world mode. The materials are copies of three under
    /// Resources/World (opaque, cut out, transparent), so their shader is in every build.
    /// </summary>
    sealed class GlbAssets : IDisposable
    {
        public const string Opaque = "World/Person", Cutout = "World/PersonCutout", Transparent = "World/PersonTransparent";
        static readonly int BaseMap = Shader.PropertyToID("_BaseMap"), BaseColor = Shader.PropertyToID("_BaseColor"), Glow = Shader.PropertyToID("_Glow"),
            Cutoff = Shader.PropertyToID("_Cutoff"), Cull = Shader.PropertyToID("_Cull"), Unlit = Shader.PropertyToID("_Unlit");

        /// <summary>One for each of the content's materials that is used, and one more, plain, for a mesh that names none.</summary>
        public readonly Material[] Materials;
        readonly Texture2D[] textures;

        GlbAssets(GlbContent content)
        {
            textures = new Texture2D[content.Images.Count];
            Materials = new Material[content.Materials.Count + 1];
        }

        /// <summary>All of it at once: for a file that comes with the game.</summary>
        public static GlbAssets Make(GlbContent content)
        {
            var assets = new GlbAssets(content);
            try
            {
                for (int i = 0; i < content.Images.Count; i++)
                {
                    var image = content.Images[i];
                    if (image.Encoded == null) assets.textures[i] = Texture(image.Pixels, image);
                    else
                    {
                        var whole = Pictures.Decode(image.Encoded, GlbContent.LargestImage, image.Longest);
                        if (whole == null) throw new FormatException("glb: a picture cannot be read");
                        // Not its raw data: Unity reads a PNG as ARGB and a JPEG as RGB.
                        var pixels = MemoryMarshal.AsBytes(whole.GetPixels32().AsSpan()).ToArray();
                        assets.textures[i] = Texture(new Pictures.Pixels(pixels, whole.width, whole.height), image);
                        Discard(whole);
                    }
                    image.Pixels = default;
                }
                for (int i = 0; i < assets.Materials.Length; i++) assets.MakeMaterial(content, i);
                return assets;
            }
            catch { assets.Dispose(); throw; }
        }

        /// <summary>How many materials are made in a frame.</summary>
        const int MaterialsAtOnce = 32;

        /// <summary>A texture a frame, so that nobody walks into a halt when a person comes.</summary>
        public static async Task<GlbAssets> MakeAsync(GlbContent content, CancellationToken cancel)
        {
            var assets = new GlbAssets(content);
            try
            {
                for (int i = 0; i < content.Images.Count; i++)
                {
                    var image = content.Images[i];
                    var pixels = image.Encoded == null ? image.Pixels : await Pictures.ReadAsync(image.Encoded, GlbContent.LargestImage, image.Longest, cancel);
                    if (pixels.Bytes == null) throw new FormatException("glb: a picture cannot be read");
                    assets.textures[i] = Texture(pixels, image);
                    image.Pixels = default;
                    image.Encoded = null;
                    await Task.Yield();
                    cancel.ThrowIfCancellationRequested();
                }
                for (int i = 0; i < assets.Materials.Length; i++)
                {
                    assets.MakeMaterial(content, i);
                    if (i % MaterialsAtOnce != MaterialsAtOnce - 1) continue;
                    await Task.Yield();
                    cancel.ThrowIfCancellationRequested();
                }
                return assets;
            }
            catch { assets.Dispose(); throw; }
        }

        /// <summary>With mipmaps, compressed where the graphics card can and the sides allow it, on the GPU only.</summary>
        static Texture2D Texture(Pictures.Pixels pixels, GlbContent.Image image)
        {
            var texture = new Texture2D(pixels.Width, pixels.Height, TextureFormat.RGBA32, true)
            {
                name = "World glb", wrapModeU = image.WrapU, wrapModeV = image.WrapV, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave,
            };
            texture.SetPixelData(pixels.Bytes, 0);
            texture.Apply(true, false);
            if (pixels.Width % 4 == 0 && pixels.Height % 4 == 0) texture.Compress(false);
            texture.Apply(false, true);
            return texture;
        }

        void MakeMaterial(GlbContent content, int i)
        {
            var source = i < content.Materials.Count ? content.Materials[i] : new GlbContent.Material();
            if (source == null) return;
            string from = source.Blending switch { GlbContent.Blending.Cutout => Cutout, GlbContent.Blending.Transparent => Transparent, _ => Opaque };
            var material = new Material(Resources.Load<Material>(from)) { name = source.Name, hideFlags = HideFlags.DontSave };
            if (source.Image >= 0) material.SetTexture(BaseMap, textures[source.Image]);
            material.SetColor(BaseColor, source.Color);
            material.SetColor(Glow, source.Glow);
            material.SetFloat(Cutoff, source.Cutoff);
            material.SetFloat(Unlit, source.Unlit ? 1 : 0);
            material.SetFloat(Cull, (float)(source.TwoSided ? UnityEngine.Rendering.CullMode.Off : UnityEngine.Rendering.CullMode.Back));
            Materials[i] = material;
        }

        public void Dispose()
        {
            foreach (var material in Materials) Discard(material);
            foreach (var texture in textures) Discard(texture);
        }

        public static void Discard(UnityEngine.Object thing)
        {
            if (thing == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(thing);
            else UnityEngine.Object.DestroyImmediate(thing);
        }

        /// <summary>
        /// Parts as one mesh, a submesh for each material (which: the parts' materials
        /// in that order). Their skin is the caller's to set.
        /// </summary>
        public static Mesh Join(string name, IReadOnlyList<GlbContent.Part> parts, out List<int> which)
        {
            int count = 0;
            bool anyUv = false, anyColor = false;
            which = new List<int>();
            foreach (var part in parts)
            {
                count += part.Positions.Length;
                anyUv |= part.Uv != null;
                anyColor |= part.Colors != null;
                if (!which.Contains(part.Material)) which.Add(part.Material);
            }
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var uv = anyUv ? new Vector2[count] : null;
            var colors = anyColor ? new Color32[count] : null;
            if (anyColor) Array.Fill(colors, new Color32(255, 255, 255, 255));
            var triangles = new List<int>[which.Count];
            for (int i = 0; i < triangles.Length; i++) triangles[i] = new List<int>();
            int first = 0;
            foreach (var part in parts)
            {
                part.Positions.CopyTo(positions, first);
                part.Normals.CopyTo(normals, first);
                part.Uv?.CopyTo(uv, first);
                part.Colors?.CopyTo(colors, first);
                var into = triangles[which.IndexOf(part.Material)];
                foreach (int index in part.Indices) into.Add(first + index);
                first += part.Positions.Length;
            }
            var mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave, indexFormat = count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            if (anyUv) mesh.SetUVs(0, uv);
            if (anyColor) mesh.SetColors(colors);
            mesh.subMeshCount = triangles.Length;
            for (int i = 0; i < triangles.Length; i++) mesh.SetTriangles(triangles[i], i, false);
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>
    /// A glb that stands still (a cabinet, the hall) as GameObjects: one for each of the file's nodes, by its
    /// name, with a renderer where the node has a mesh, which keeps its name too. Destroying the GameObject
    /// frees what was made for it.
    /// </summary>
    public sealed class GlbObject : MonoBehaviour
    {
        GlbAssets assets;
        readonly List<Mesh> meshes = new List<Mesh>();

        /// <summary>
        /// The file's scene under `parent`; FormatException when it cannot be read. Main thread, all at once:
        /// for files that come with the game.
        /// </summary>
        /// <param name="readable">Keeps the meshes readable, for a collider or a baked light.</param>
        public static GlbObject Read(byte[] glb, Transform parent, int maxTexture = 2048, bool readable = false)
        {
            var content = GlbContent.Read(glb, maxTexture);
            var top = new GameObject("Glb").AddComponent<GlbObject>();
            top.transform.SetParent(parent, false);
            top.assets = GlbAssets.Make(content);
            var made = new Transform[content.Nodes.Length];
            var joined = new Dictionary<int, (Mesh Mesh, Material[] Materials)>();
            for (int i = 0; i < made.Length; i++)
            {
                var node = content.Nodes[i];
                made[i] = new GameObject(node.Name.Length > 0 || node.Mesh < 0 ? node.Name : content.Meshes[node.Mesh].Name).transform;
                made[i].SetParent(node.Parent < 0 ? top.transform : made[node.Parent], false);
                made[i].SetLocalPositionAndRotation(node.Position, node.Rotation);
                made[i].localScale = node.Scale;
                if (node.Mesh < 0) continue;
                if (!joined.TryGetValue(node.Mesh, out var both))
                {
                    var source = content.Meshes[node.Mesh];
                    var mesh = GlbAssets.Join(source.Name, source.Parts, out var which);
                    mesh.UploadMeshData(!readable);
                    top.meshes.Add(mesh);
                    joined[node.Mesh] = both = (mesh, which.ConvertAll(m => top.assets.Materials[m < 0 ? top.assets.Materials.Length - 1 : m]).ToArray());
                }
                made[i].gameObject.AddComponent<MeshFilter>().sharedMesh = both.Mesh;
                made[i].gameObject.AddComponent<MeshRenderer>().sharedMaterials = both.Materials;
            }
            return top;
        }

        /// <summary>The node of that name; null when the file has none.</summary>
        public Transform Find(string name)
        {
            foreach (var each in GetComponentsInChildren<Transform>(true)) if (each != transform && each.name == name) return each;
            return null;
        }

        void OnDestroy()
        {
            assets?.Dispose();
            foreach (var mesh in meshes) GlbAssets.Discard(mesh);
        }
    }
}

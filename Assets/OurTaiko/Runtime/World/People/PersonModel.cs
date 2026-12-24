using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// A person's model as the site takes them (OTView's hands/README.md): one skinned mesh, its materials,
    /// and the skeleton at rest, shared by everybody who looks like it (WorldPerson). In metres, feet at the
    /// origin, facing +Z; the bones are not turned at rest, whatever way the arms lie.
    /// Whoever read it disposes it. It goes once nobody wears it any more: disposing it earlier is no harm.
    /// </summary>
    public sealed class PersonModel : IDisposable
    {
        /// <summary>How large a texture of a person is at most, where there are many.</summary>
        public const int HallTexture = 1024;
        const string DefaultFile = "World/player", DefaultLowFile = "World/player_low";

        /// <summary>A bone, or a node that holds some. Parent is less than its own index, or -1.</summary>
        internal struct Bone
        {
            public string Name;
            public int Parent;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation;
            public Vector3 LocalScale;
            /// <summary>In the model's space.</summary>
            public Vector3 Position;
            public Quaternion Rotation;
        }

        internal Bone[] Bones;
        /// <summary>The bones the mesh is bound to, as the mesh counts them: indices into Bones.</summary>
        internal int[] Joints;
        internal Mesh Mesh;
        internal Material[] Materials;
        /// <summary>What of the model reaches how far, at rest.</summary>
        internal Bounds Bounds;
        internal PersonBody Body;
        /// <summary>The blend shape that closes the eyes; -1 for none.</summary>
        internal int Blink = -1;

        readonly Dictionary<string, int> places = new Dictionary<string, int>();
        readonly Dictionary<string, Vector3> tails = new Dictionary<string, Vector3>();
        readonly Dictionary<string, Vector3[]> skin = new Dictionary<string, Vector3[]>();
        GlbAssets assets;
        int wearers;
        bool disposed;

        PersonModel() { }

        // ---- what is known of the body, for who moves it by hand ----

        /// <summary>How far from the drum the person stands (metres), when the model says so.</summary>
        public float? Away { get; private set; }
        /// <summary>How high the eyes are (metres), when the model says so.</summary>
        public float? Eyes { get; private set; }

        /// <summary>Whether the model has a bone of that name (MakeHuman's, "upperarm01_L").</summary>
        public bool Has(string bone) => places.ContainsKey(bone);

        /// <summary>
        /// All bones and what holds them by name, a parent before its children. Of several with one name (hair,
        /// or none at all) the first has it, here and wherever a bone is asked for; the others are not known.
        /// </summary>
        public IEnumerable<string> BoneNames { get { for (int i = 0; i < Bones.Length; i++) if (places[Bones[i].Name] == i) yield return Bones[i].Name; } }

        /// <summary>Where a bone is at rest, in the model's space; its rotation there is none.</summary>
        public Vector3 RestPosition(string bone) => Bones[places[bone]].Position;

        /// <summary>The nearest bone, or other node, of BoneNames that a bone hangs on; null at the top.</summary>
        public string ParentOf(string bone)
        {
            int parent = Bones[places[bone]].Parent;
            while (parent >= 0 && places[Bones[parent].Name] != parent) parent = Bones[parent].Parent;
            return parent < 0 ? null : Bones[parent].Name;
        }

        /// <summary>Where a bone ends, from its own place, when the model says so: the tip of a finger's last joint.</summary>
        public Vector3? Tail(string bone) => tails.TryGetValue(bone, out var tail) ? tail : (Vector3?)null;

        /// <summary>
        /// The skin of hands and feet at rest, in the model's space, by the bone that moves it most: of wrist_*,
        /// metacarpal*, finger* and foot_* only. Empty for another bone, or one without skin.
        /// </summary>
        public IReadOnlyList<Vector3> SkinOf(string bone) => skin.TryGetValue(bone, out var points) ? points : Array.Empty<Vector3>();

        internal int IndexOf(string bone) => places.TryGetValue(bone, out int at) ? at : -1;

        // ---- the ones that come with the game ----

        static PersonModel standard, standardLow;

        /// <summary>
        /// The person who comes with the game, as large and in few triangles. Read when first asked for, which
        /// takes a moment: ReadDefaultsAsync before the hall opens. Nobody disposes them but UnloadDefaults.
        /// </summary>
        public static PersonModel Default => standard ??= Shipped(DefaultFile);
        public static PersonModel DefaultLow => standardLow ??= Shipped(DefaultLowFile);

        /// <summary>Whether it is one of those two; asking reads neither.</summary>
        internal bool IsShipped => this == standard || this == standardLow;

        public static async Task ReadDefaultsAsync(CancellationToken cancel)
        {
            if (standard == null)
            {
                var read = await ReadAsync(FileOf(DefaultFile), HallTexture, cancel);
                if (standard == null) standard = read; else read.Dispose();
            }
            if (standardLow == null)
            {
                var read = await ReadAsync(FileOf(DefaultLowFile), HallTexture, cancel);
                if (standardLow == null) standardLow = read; else read.Dispose();
            }
        }

        /// <summary>Lets go of the two: the hall has closed. The next use reads them again.</summary>
        public static void UnloadDefaults()
        {
            standard?.Dispose();
            standardLow?.Dispose();
            standard = standardLow = null;
        }

        /// <summary>Statics outlive a Play session in the Editor here; the objects made in it do not.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => UnloadDefaults();

        static byte[] FileOf(string resource)
        {
            var asset = Resources.Load<GlbAsset>(resource);
            var bytes = asset.bytes;
            Resources.UnloadAsset(asset);
            return bytes;
        }

        static PersonModel Shipped(string resource) => Read(FileOf(resource), HallTexture);

        // ---- reading ----

        /// <summary>
        /// Reads a model: a worker does the most of it, the main thread makes a texture a frame and then the
        /// mesh. A file that is no person is a FormatException, whatever is wrong with it. Called on the main thread.
        /// </summary>
        /// <param name="maxTexture">The longest side of a texture; larger ones are made smaller.</param>
        public static async Task<PersonModel> ReadAsync(byte[] glb, int maxTexture, CancellationToken cancel)
        {
            var (content, model) = await Task.Run(() =>
            {
                var read = GlbContent.Read(glb, maxTexture, cancel);
                return (read, Skeleton(read));
            }, cancel);
            var assets = await GlbAssets.MakeAsync(content, cancel);
            return Make(content, model, assets);
        }

        /// <summary>The same on the main thread and all at once: for a file that comes with the game.</summary>
        public static PersonModel Read(byte[] glb, int maxTexture)
        {
            var content = GlbContent.Read(glb, maxTexture);
            return Make(content, Skeleton(content), GlbAssets.Make(content));
        }

        /// <summary>The bones a person cannot do without here; the site asks for more of them (internal/playermodel).</summary>
        static readonly string[] Needed =
        {
            "spine04", "spine03", "spine02", "spine01", "neck01", "neck02", "head",
            "upperarm01_L", "lowerarm01_L", "wrist_L", "upperarm01_R", "lowerarm01_R", "wrist_R",
        };

        /// <summary>The model without anything of Unity's: any thread.</summary>
        static PersonModel Skeleton(GlbContent content)
        {
            try { return Known(content); }
            catch (FormatException) { throw; }
            // As in GlbContent.Read: a vertex on a joint that is not there, a text for a number.
            catch (Exception error) { throw new FormatException("person: " + error.Message, error); }
        }

        static PersonModel Known(GlbContent content)
        {
            var model = new PersonModel();
            // Kept are the joints, what they hang on, and the nodes of meshes that no joint moves (glasses
            // that hang on the head).
            var kept = new bool[content.Nodes.Length];
            void Keep(int node) { for (; node >= 0 && !kept[node]; node = content.Nodes[node].Parent) kept[node] = true; }
            foreach (var each in content.Skins) foreach (int joint in each.Joints) Keep(joint);
            for (int i = 0; i < kept.Length; i++) if (content.Nodes[i].Mesh >= 0 && content.Nodes[i].Skin < 0) Keep(i);
            var place = new int[kept.Length];
            var bones = new List<Bone>();
            for (int i = 0; i < kept.Length; i++)
            {
                if (!kept[i]) continue;
                var node = content.Nodes[i];
                place[i] = bones.Count;
                bool first = model.places.TryAdd(node.Name, bones.Count);
                bones.Add(new Bone
                {
                    Name = node.Name, Parent = node.Parent < 0 ? -1 : place[node.Parent],
                    LocalPosition = node.Position, LocalRotation = node.Rotation, LocalScale = node.Scale,
                    Position = node.World.GetColumn(3), Rotation = node.World.rotation,
                });
                if (!first || !(node.Extras?["tail"] is JArray t) || t.Count != 3) continue;
                var tail = GlbSpace.Point(new Vector3((float)t[0], (float)t[1], (float)t[2]));
                if (tail.magnitude < LongestTail) model.tails[node.Name] = tail;
            }
            model.Bones = bones.ToArray();
            foreach (string name in Needed)
            {
                if (!model.Has(name)) throw new FormatException("person: no bone " + name);
                var bone = model.Bones[model.places[name]];
                if (Mathf.Abs(bone.Rotation.w) < 0.9999f) throw new FormatException("person: the bone " + name + " is turned at rest");
            }
            float head = model.RestPosition("head").y;
            if (!(head >= 0.3f && head <= 2.5f)) throw new FormatException("person: the head is " + head + " m up");
            if (model.RestPosition("wrist_R").x <= model.RestPosition("wrist_L").x) throw new FormatException("person: it looks the wrong way");
            model.Away = Said(content, "away", 0.2f, 1.5f);
            model.Eyes = Said(content, "eyes", 0.2f, Tallest);

            model.Gather(content, place);
            model.Body = new PersonBody(model);
            model.Fit();
            return model;
        }

        /// <summary>
        /// How large a person may be, in metres: up from the floor, below it, and to every side from the middle.
        /// One smaller than Ordinary is held to it as if they were as tall, so that a tiny skeleton is not the way
        /// round it.
        /// </summary>
        const float Tallest = 3, Deepest = 0.5f, Broadest = 1.5f, Ordinary = 1.64f;
        /// <summary>A finger's end is not further from its last joint.</summary>
        const float LongestTail = 0.2f;

        /// <summary>A number the scene says of the person; null when it says none, or one that cannot be.</summary>
        static float? Said(GlbContent content, string what, float least, float most)
            => (float?)content.Extras?[what] is float said && said >= least && said <= most ? said : (float?)null;

        /// <summary>Refuses who would hide the others: nothing of them may be far from where they stand, nor what it turns about.</summary>
        void Fit()
        {
            var all = Bounds;
            foreach (int bone in Body.Driven) all.Encapsulate(Bones[bone].Position);
            float scale = Mathf.Max(1, Ordinary / Body.Height);
            Vector3 low = all.min * scale, high = all.max * scale;
            if (!(high.y <= Tallest && low.y >= -Deepest && low.x >= -Broadest && high.x <= Broadest && low.z >= -Broadest && high.z <= Broadest))
                throw new FormatException("person: reaches from " + low + " to " + high);
        }

        /// <summary>All parts of the model in its space, and what each vertex hangs on.</summary>
        readonly List<GlbContent.Part> parts = new List<GlbContent.Part>();
        BoneWeight[] weights;
        Matrix4x4[] binds;

        /// <summary>
        /// Brings the meshes of all nodes together as parts of one, bound to one list of joints. A mesh without
        /// a skin is bound to its node.
        /// </summary>
        void Gather(GlbContent content, int[] place)
        {
            var joints = new List<int>();
            var bindings = new List<Matrix4x4>();
            var known = new Dictionary<(int Bone, Matrix4x4 Bind), int>();
            int Joint(int bone, Matrix4x4 bind)
            {
                if (known.TryGetValue((bone, bind), out int at)) return at;
                joints.Add(bone);
                bindings.Add(bind);
                return known[(bone, bind)] = joints.Count - 1;
            }
            var bound = new List<BoneWeight>();
            var hands = new Dictionary<int, List<Vector3>>();
            int triangles = 0;
            bool first = true;
            void Reaches(Vector3 point)
            {
                if (!(point.sqrMagnitude < 900)) throw new FormatException("person: a part of them is at " + point);
                if (first) Bounds = new Bounds(point, Vector3.zero);
                else Bounds.Encapsulate(point);
                first = false;
            }
            // By skin: its joints as the mesh counts them, once a vertex hangs on them (-1 before); and from where
            // the file has a vertex to where that joint has it at rest: a compressed file's are not in metres.
            var skins = new Dictionary<int, (int[] Map, Matrix4x4[] Stands)>();
            (int[] Map, Matrix4x4[] Stands) Of(int which)
            {
                if (skins.TryGetValue(which, out var known)) return known;
                var source = content.Skins[which];
                var made = (Map: new int[source.Joints.Length], Stands: new Matrix4x4[source.Joints.Length]);
                for (int i = 0; i < made.Map.Length; i++)
                {
                    made.Map[i] = -1;
                    made.Stands[i] = content.Nodes[source.Joints[i]].World * source.InverseBind[i];
                }
                return skins[which] = made;
            }
            for (int n = 0; n < content.Nodes.Length; n++)
            {
                var node = content.Nodes[n];
                if (node.Mesh < 0) continue;
                var skinned = node.Skin < 0 ? null : content.Skins[node.Skin];
                foreach (var part in content.Meshes[node.Mesh].Parts)
                {
                    // One mesh may be on many nodes, and is counted for each.
                    if ((triangles += part.Indices.Length / 3) > GlbContent.MostTriangles) throw new FormatException("person: more than " + GlbContent.MostTriangles + " triangles");
                    parts.Add(part);
                    if (skinned == null || part.Joints == null)
                    {
                        int only = Joint(place[n], Matrix4x4.identity);
                        for (int i = 0; i < part.Positions.Length; i++)
                        {
                            bound.Add(new BoneWeight { boneIndex0 = only, weight0 = 1 });
                            Reaches(node.World.MultiplyPoint3x4(part.Positions[i]));
                            if (part.Blink != null) Reaches(node.World.MultiplyPoint3x4(part.Positions[i] + part.Blink[i]));
                        }
                        continue;
                    }
                    var (map, stands) = Of(node.Skin);
                    for (int i = 0; i < part.Positions.Length; i++)
                    {
                        int at = i * 4, most = at;
                        // Every joint's own opinion of where the vertex is counts: once they turn, each has its way a little.
                        for (int k = at; k < at + 4; k++)
                        {
                            if (part.Weights[k] <= 0) continue;
                            int joint = part.Joints[k];
                            if (map[joint] < 0) map[joint] = Joint(place[skinned.Joints[joint]], skinned.InverseBind[joint]);
                            Reaches(stands[joint].MultiplyPoint3x4(part.Positions[i]));
                            if (part.Blink != null) Reaches(stands[joint].MultiplyPoint3x4(part.Positions[i] + part.Blink[i]));
                            if (part.Weights[k] > part.Weights[most]) most = k;
                        }
                        int With(int k) => part.Weights[k] > 0 ? map[part.Joints[k]] : 0;
                        bound.Add(new BoneWeight
                        {
                            boneIndex0 = With(at), boneIndex1 = With(at + 1), boneIndex2 = With(at + 2), boneIndex3 = With(at + 3),
                            weight0 = part.Weights[at], weight1 = part.Weights[at + 1], weight2 = part.Weights[at + 2], weight3 = part.Weights[at + 3],
                        });
                        int bone = place[skinned.Joints[part.Joints[most]]];
                        string name = Bones[bone].Name;
                        if (!name.StartsWith("wrist_", StringComparison.Ordinal) && !name.StartsWith("metacarpal", StringComparison.Ordinal)
                            && !name.StartsWith("finger", StringComparison.Ordinal) && !name.StartsWith("foot_", StringComparison.Ordinal)) continue;
                        if (!hands.TryGetValue(bone, out var points)) hands[bone] = points = new List<Vector3>();
                        points.Add(stands[part.Joints[most]].MultiplyPoint3x4(part.Positions[i]));
                    }
                }
            }
            if (parts.Count == 0) throw new FormatException("person: no mesh");
            weights = bound.ToArray();
            Joints = joints.ToArray();
            binds = bindings.ToArray();
            foreach (var each in hands) if (places[Bones[each.Key].Name] == each.Key) skin[Bones[each.Key].Name] = each.Value.ToArray();
        }

        static PersonModel Make(GlbContent content, PersonModel model, GlbAssets assets)
        {
            model.assets = assets;
            var mesh = model.Mesh = GlbAssets.Join("Person", model.parts, out var which);
            mesh.boneWeights = model.weights;
            mesh.bindposes = model.binds;
            model.Materials = which.ConvertAll(m => assets.Materials[m < 0 ? assets.Materials.Length - 1 : m]).ToArray();
            if (model.parts.Exists(p => p.Blink != null))
            {
                var moves = new Vector3[mesh.vertexCount];
                int first = 0;
                foreach (var part in model.parts)
                {
                    part.Blink?.CopyTo(moves, first);
                    first += part.Positions.Length;
                }
                mesh.AddBlendShapeFrame("blink", 100, moves, null, null);
                model.Blink = 0;
            }
            mesh.UploadMeshData(true);
            model.parts.Clear();
            model.weights = null;
            model.binds = null;
            return model;
        }

        // ---- who wears it ----

        /// <summary>Whether it still has its mesh and textures.</summary>
        public bool Alive => assets != null;
        internal bool Worn => wearers > 0;

        internal void PutOn() => wearers++;

        internal void TakeOff()
        {
            wearers--;
            if (disposed) Free();
        }

        public void Dispose()
        {
            disposed = true;
            Free();
        }

        void Free()
        {
            if (wearers > 0 || assets == null) return;
            GlbAssets.Discard(Mesh);
            assets.Dispose();
            assets = null;
        }
    }
}

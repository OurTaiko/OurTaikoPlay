using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A person's model as the site takes them (OTView's hands/README.md), made of one little triangle for each
    /// bone: MakeHuman's bone names, unturned, facing -Z in glTF's space. What a real one may be like and the
    /// game's own is not can be asked for: arms at rest otherwise, compressed numbers, no legs.
    /// </summary>
    public sealed class PersonGlb
    {
        public enum Arms { T, A, Hanging }

        public Arms Rest = Arms.A;
        /// <summary>Positions, normals and weights as small normalized integers (KHR_mesh_quantization).</summary>
        public bool Quantized;
        public bool Legs = true;
        public float Size = 1;
        /// <summary>The picture of its one material; null for none.</summary>
        public byte[] Picture;
        public string PictureType = "image/png";
        /// <summary>A last word on the JSON before it is written.</summary>
        public Action<JObject> Change;

        /// <summary>The compressed positions are parts of this many metres.</summary>
        const float Range = 2.5f;

        readonly List<(string Name, int Parent, Vector3 At)> bones = new List<(string, int, Vector3)>();

        int Bone(string name, string parent, float x, float y, float z)
        {
            bones.Add((name, bones.FindIndex(b => b.Name == parent), new Vector3(x, y, z) * Size));
            return bones.Count - 1;
        }

        void Skeleton()
        {
            Bone("root", "", 0, 0.88f, 0);
            Bone("spine04", "root", 0, 0.96f, 0);
            Bone("spine03", "spine04", 0, 1.03f, 0);
            Bone("spine02", "spine03", 0, 1.1f, 0);
            Bone("spine01", "spine02", 0, 1.2f, 0);
            Bone("neck01", "spine01", 0, 1.4f, 0);
            Bone("neck02", "neck01", 0, 1.44f, 0);
            Bone("head", "neck02", 0, 1.48f, 0);
            foreach (var (mark, side) in new[] { ("_L", -1), ("_R", 1) })
            {
                // Along the arm: out, half down and out with a bent elbow, or down with it a little bent.
                Vector3 upper = Rest == Arms.T ? new Vector3(side, 0, 0) : Rest == Arms.A ? new Vector3(side * 0.7f, -0.71f, 0) : new Vector3(side * 0.1f, -1, 0);
                Vector3 lower = Rest == Arms.T ? upper : Rest == Arms.A ? new Vector3(side * 0.5f, -0.5f, -0.7f) : new Vector3(side * 0.1f, -0.9f, -0.4f);
                upper.Normalize(); lower.Normalize();
                Vector3 shoulder = new Vector3(side * 0.18f, 1.36f, 0), elbow = shoulder + upper * 0.27f, wrist = elbow + lower * 0.24f;
                void Arm(string name, string parent, Vector3 at) => Bone(name + mark, parent == "spine01" ? parent : parent + mark, at.x, at.y, at.z);
                Arm("clavicle", "spine01", new Vector3(side * 0.03f, 1.36f, 0));
                Arm("upperarm01", "clavicle", shoulder);
                Arm("upperarm02", "upperarm01", Vector3.Lerp(shoulder, elbow, 0.5f));
                Arm("lowerarm01", "upperarm02", elbow);
                Arm("lowerarm02", "lowerarm01", Vector3.Lerp(elbow, wrist, 0.5f));
                Arm("wrist", "lowerarm02", wrist);
                // The palm looks down, or in; the thumb is in front.
                Vector3 before = new Vector3(0, 0, -1) - lower * Vector3.Dot(new Vector3(0, 0, -1), lower);
                before.Normalize();
                for (int finger = 1; finger <= 5; finger++)
                {
                    var root = wrist + lower * (finger == 1 ? 0.03f : 0.09f) + before * (finger == 1 ? 0.04f : 0.05f - finger * 0.015f);
                    string above = "wrist";
                    if (finger > 1) Arm(above = "metacarpal" + (finger - 1), "wrist", wrist + lower * 0.03f);
                    for (int joint = 1; joint <= 3; joint++)
                    {
                        string name = "finger" + finger + "-" + joint;
                        Arm(name, above, root + lower * (0.03f * (joint - 1)));
                        above = name;
                    }
                }
                if (!Legs) continue;
                Bone("upperleg01" + mark, "root", side * 0.09f, 0.86f, 0);
                Bone("upperleg02" + mark, "upperleg01" + mark, side * 0.1f, 0.78f, 0);
                Bone("lowerleg01" + mark, "upperleg02" + mark, side * 0.12f, 0.46f, -0.01f);
                Bone("lowerleg02" + mark, "lowerleg01" + mark, side * 0.13f, 0.26f, 0);
                Bone("foot" + mark, "lowerleg02" + mark, side * 0.14f, 0.08f, 0);
            }
        }

        public byte[] Make()
        {
            bones.Clear();
            Skeleton();
            var bin = new MemoryStream();
            var writer = new BinaryWriter(bin);
            var views = new JArray();
            var accessors = new JArray();
            int View(Action write)
            {
                while (bin.Length % 4 != 0) writer.Write((byte)0);
                long at = bin.Length;
                write();
                writer.Flush();
                views.Add(new JObject { ["buffer"] = 0, ["byteOffset"] = at, ["byteLength"] = bin.Length - at });
                return views.Count - 1;
            }
            int Accessor(int view, int type, int count, string shape, bool normalized = false)
            {
                var a = new JObject { ["bufferView"] = view, ["componentType"] = type, ["count"] = count, ["type"] = shape };
                if (normalized) a["normalized"] = true;
                accessors.Add(a);
                return accessors.Count - 1;
            }

            var positions = new List<Vector3>();
            for (int i = 0; i < bones.Count; i++)
            {
                var at = bones[i].At;
                if (bones[i].Name.StartsWith("foot"))
                    positions.AddRange(new[] { new Vector3(at.x, 0, at.z + 0.06f * Size), new Vector3(at.x - 0.03f * Size, 0, at.z - 0.18f * Size), new Vector3(at.x + 0.03f * Size, 0, at.z - 0.18f * Size) });
                else positions.AddRange(new[] { at, at + new Vector3(0.01f, 0, 0) * Size, at + new Vector3(0, 0.01f, 0) * Size });
            }
            int count = positions.Count;
            void Small(float value) => writer.Write((short)Mathf.RoundToInt(value / Range * 32767));
            int position = Quantized
                ? Accessor(View(() => { foreach (var p in positions) { Small(p.x); Small(p.y); Small(p.z); writer.Write((short)0); } }), 5122, count, "VEC3", true)
                : Accessor(View(() => { foreach (var p in positions) { writer.Write(p.x); writer.Write(p.y); writer.Write(p.z); } }), 5126, count, "VEC3");
            if (Quantized) views[(int)accessors[position]["bufferView"]]["byteStride"] = 8;
            int normal = Accessor(View(() => { for (int i = 0; i < count; i++) writer.Write(new byte[] { 0, 0, 0x81, 0 }); }), 5120, count, "VEC3", true);
            views[(int)accessors[normal]["bufferView"]]["byteStride"] = 4;
            int uv = Accessor(View(() => { for (int i = 0; i < count; i++) { writer.Write(i % 3 == 1 ? 1f : 0); writer.Write(i % 3 == 2 ? 1f : 0); } }), 5126, count, "VEC2");
            int joints = Accessor(View(() => { for (int i = 0; i < count; i++) writer.Write(new byte[] { (byte)(i / 3), 0, 0, 0 }); }), 5121, count, "VEC4");
            int weights = Quantized
                ? Accessor(View(() => { for (int i = 0; i < count; i++) writer.Write(new byte[] { 255, 0, 0, 0 }); }), 5121, count, "VEC4", true)
                : Accessor(View(() => { for (int i = 0; i < count; i++) { writer.Write(1f); writer.Write(0f); writer.Write(0f); writer.Write(0f); } }), 5126, count, "VEC4");
            int indices = Accessor(View(() => { for (int i = 0; i < count; i++) writer.Write((ushort)i); }), 5123, count, "SCALAR");
            // The eyes close by moving one vertex: a sparse accessor over nothing.
            int moved = View(() => writer.Write((ushort)5)), by = View(() => { writer.Write(0f); writer.Write(-0.01f); writer.Write(0f); });
            accessors.Add(new JObject
            {
                ["componentType"] = 5126, ["count"] = count, ["type"] = "VEC3",
                ["sparse"] = new JObject { ["count"] = 1, ["indices"] = new JObject { ["bufferView"] = moved, ["componentType"] = 5123 }, ["values"] = new JObject { ["bufferView"] = by } },
            });
            int blink = accessors.Count - 1;
            float scale = Quantized ? Range : 1;
            int bind = Accessor(View(() =>
            {
                foreach (var bone in bones)
                    foreach (float m in new[] { scale, 0, 0, 0, 0, scale, 0, 0, 0, 0, scale, 0, -bone.At.x, -bone.At.y, -bone.At.z, 1 }) writer.Write(m);
            }), 5126, bones.Count, "MAT4");

            var nodes = new JArray();
            for (int i = 0; i < bones.Count; i++)
            {
                var from = bones[i].Parent < 0 ? Vector3.zero : bones[bones[i].Parent].At;
                var node = new JObject { ["name"] = bones[i].Name, ["translation"] = Numbers(bones[i].At - from) };
                var children = new JArray();
                for (int k = 0; k < bones.Count; k++) if (bones[k].Parent == i) children.Add(k);
                if (children.Count > 0) node["children"] = children;
                if (bones[i].Name == "finger2-3_R") node["extras"] = new JObject { ["tail"] = new JArray(0.01f, -0.02f, -0.03f) };
                nodes.Add(node);
            }
            var skinned = new JArray();
            for (int i = 0; i < bones.Count; i++) skinned.Add(i);
            nodes.Add(new JObject { ["name"] = "person-body", ["mesh"] = 0, ["skin"] = 0 });
            var material = new JObject { ["name"] = "all", ["pbrMetallicRoughness"] = new JObject() };
            var json = new JObject
            {
                ["asset"] = new JObject { ["version"] = "2.0" },
                ["scene"] = 0,
                ["scenes"] = new JArray(new JObject { ["nodes"] = new JArray(0, bones.Count), ["extras"] = new JObject { ["away"] = 0.5f, ["eyes"] = 1.55f * Size } }),
                ["nodes"] = nodes,
                ["skins"] = new JArray(new JObject { ["joints"] = skinned, ["inverseBindMatrices"] = bind }),
                ["meshes"] = new JArray(new JObject
                {
                    ["name"] = "body",
                    ["extras"] = new JObject { ["targetNames"] = new JArray("blink") },
                    ["primitives"] = new JArray(new JObject
                    {
                        ["material"] = 0, ["indices"] = indices, ["targets"] = new JArray(new JObject { ["POSITION"] = blink }),
                        ["attributes"] = new JObject { ["POSITION"] = position, ["NORMAL"] = normal, ["TEXCOORD_0"] = uv, ["JOINTS_0"] = joints, ["WEIGHTS_0"] = weights },
                    }),
                }),
                ["materials"] = new JArray(material),
                ["accessors"] = accessors,
            };
            if (Picture != null)
            {
                material["pbrMetallicRoughness"]["baseColorTexture"] = new JObject { ["index"] = 0 };
                json["images"] = new JArray(new JObject { ["mimeType"] = PictureType, ["bufferView"] = View(() => writer.Write(Picture)) });
                json["textures"] = new JArray(PictureType == "image/webp"
                    ? new JObject { ["extensions"] = new JObject { ["EXT_texture_webp"] = new JObject { ["source"] = 0 } } } : new JObject { ["source"] = 0 });
            }
            json["bufferViews"] = views;
            json["buffers"] = new JArray(new JObject { ["byteLength"] = bin.Length });
            Change?.Invoke(json);
            return Write(json, bin.ToArray());
        }

        /// <summary>For Change: hangs the mesh once more on a bone, unskinned and in small, by `between` nodes in a row; `at` is in glTF's axes.</summary>
        public static void Hang(JObject json, string bone, Vector3 at, float size = 0.05f, int between = 0)
        {
            var nodes = (JArray)json["nodes"];
            JToken above = null;
            foreach (var node in nodes) if ((string)node["name"] == bone) above = node;
            for (int i = 0; i <= between; i++)
            {
                if (above["children"] == null) above["children"] = new JArray();
                ((JArray)above["children"]).Add(nodes.Count);
                nodes.Add(above = new JObject { ["name"] = "hair" });
            }
            above["mesh"] = 0;
            above["translation"] = Numbers(at);
            above["scale"] = new JArray(size, size, size);
        }

        static JArray Numbers(Vector3 v) => new JArray(v.x, v.y, v.z);

        static byte[] Write(JObject json, byte[] bin)
        {
            var text = Encoding.UTF8.GetBytes(json.ToString(Newtonsoft.Json.Formatting.None));
            Array.Resize(ref text, (text.Length + 3) / 4 * 4);
            for (int i = text.Length - 1; text[i] == 0; i--) text[i] = (byte)' ';
            Array.Resize(ref bin, (bin.Length + 3) / 4 * 4);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(0x46546C67u); writer.Write(2u); writer.Write((uint)(28 + text.Length + bin.Length));
            writer.Write((uint)text.Length); writer.Write(0x4E4F534Au); writer.Write(text);
            writer.Write((uint)bin.Length); writer.Write(0x004E4942u); writer.Write(bin);
            writer.Flush();
            return stream.ToArray();
        }
    }
}

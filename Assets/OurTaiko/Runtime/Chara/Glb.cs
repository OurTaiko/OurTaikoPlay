using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OurTaiko.Chara
{
    /// <summary>
    /// The parts of glTF 2.0 binary (.glb) the Don models use: the JSON chunk, the BIN chunk, and
    /// accessors read out as floats or ints. Everything stays in glTF's own space (right-handed,
    /// +Y up, UV origin at the top left); Chara3D draws in that space, as YataiDON does.
    /// The JSON's long arrays (accessors, bufferViews, animations: animations.glb has some half a
    /// million values in them) are read an item at a time into what is used of them (JsonItems),
    /// not kept as JSON.
    /// </summary>
    public sealed class Glb
    {
        /// <summary>One "animations" item: its name, and what each channel moves from which sampler.</summary>
        public sealed class Animation
        {
            /// <summary>"" when the file gives none.</summary>
            public string Name = "";
            /// <summary>Node: -1 when the target names none. Sampler: an index into Samplers (-1: none given).</summary>
            public (int Node, string Path, int Sampler)[] Channels = System.Array.Empty<(int, string, int)>();
            /// <summary>Input and Output are accessors (-1: none given).</summary>
            public (int Input, int Output, string Interpolation)[] Samplers = System.Array.Empty<(int, int, string)>();
        }

        /// <summary>The JSON chunk without "accessors", "bufferViews" and "animations".</summary>
        public readonly JObject Json;
        /// <summary>The "animations", in the file's order; none when it has none.</summary>
        public IReadOnlyList<Animation> Animations => animations;
        readonly List<Animation> animations = new List<Animation>();
        /// <summary>An accessor; View -1 when it names no buffer view.</summary>
        readonly List<(int View, int Offset, int ComponentType, int Count, string Type, bool Normalized)> accessors
            = new List<(int, int, int, int, string, bool)>();
        /// <summary>A buffer view; Stride 0 when it gives none (the elements are packed).</summary>
        readonly List<(int Offset, int Length, int Stride)> views = new List<(int, int, int)>();
        readonly byte[] data;
        readonly int binStart;

        Glb(byte[] data, int jsonLength, int binStart)
        {
            this.data = data; this.binStart = binStart;
            using var reader = new JsonTextReader(new StreamReader(new MemoryStream(data, 20, jsonLength, false), new UTF8Encoding(false), false));
            Json = JsonItems.Read(reader, Apart) as JObject ?? throw new FormatException("glb: the JSON chunk is not an object");
        }

        /// <summary>
        /// What takes the items of a top-level array that is not kept as JSON. Nothing is refused
        /// here: a value an item lacks fails when the accessor or channel is read, as a file's other
        /// faults do.
        /// </summary>
        Action<JToken> Apart(string path)
        {
            switch (path)
            {
                case "accessors":
                    return a => accessors.Add(((int?)a["bufferView"] ?? -1, (int?)a["byteOffset"] ?? 0, (int?)a["componentType"] ?? 0,
                        (int?)a["count"] ?? 0, (string)a["type"], (bool?)a["normalized"] ?? false));
                case "bufferViews":
                    return v => views.Add(((int?)v["byteOffset"] ?? 0, (int?)v["byteLength"] ?? 0, (int?)v["byteStride"] ?? 0));
                case "animations":
                    return a => animations.Add(ReadAnimation(a));
                default:
                    return null;
            }
        }

        static Animation ReadAnimation(JToken a)
        {
            var channels = a["channels"] as JArray ?? new JArray();
            var samplers = a["samplers"] as JArray ?? new JArray();
            var animation = new Animation
            {
                Name = (string)a["name"] ?? "",
                Channels = new (int, string, int)[channels.Count],
                Samplers = new (int, int, string)[samplers.Count],
            };
            for (int i = 0; i < channels.Count; i++)
            {
                var target = channels[i]["target"];
                // Interned: the channels of a file with many motions have three paths between them.
                animation.Channels[i] = ((int?)target["node"] ?? -1, string.Intern((string)target["path"] ?? ""), (int?)channels[i]["sampler"] ?? -1);
            }
            for (int i = 0; i < samplers.Count; i++)
                animation.Samplers[i] = ((int?)samplers[i]["input"] ?? -1, (int?)samplers[i]["output"] ?? -1, string.Intern((string)samplers[i]["interpolation"] ?? ""));
            return animation;
        }

        /// <summary>
        /// Reads a .glb's header and finds its JSON and BIN chunks; FormatException when the bytes are
        /// not a glb with a JSON chunk. A file without a BIN chunk parses, and fails when an accessor is read.
        /// </summary>
        public static Glb Parse(byte[] data)
        {
            if (data == null || data.Length < 20) throw new FormatException("glb: too short");
            if (BitConverter.ToUInt32(data, 0) != 0x46546C67u) throw new FormatException("glb: bad magic");
            int jsonLength = BitConverter.ToInt32(data, 12);
            if (BitConverter.ToUInt32(data, 16) != 0x4E4F534Au || 20 + jsonLength > data.Length) throw new FormatException("glb: no JSON chunk");
            if (jsonLength < 0) throw new FormatException("glb: no JSON chunk");
            int bin = -1;
            int next = 20 + jsonLength;
            if (next + 8 <= data.Length && BitConverter.ToUInt32(data, next + 4) == 0x004E4942u) bin = next + 8;
            return new Glb(data, jsonLength, bin);
        }

        /// <summary>A top-level array of Json ("nodes", "skins", "images"…), empty when absent.</summary>
        public JArray Array(string name) => Json[name] as JArray ?? new JArray();

        static int Components(string type) => type switch
        {
            "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT2" => 4, "MAT3" => 9, "MAT4" => 16,
            _ => throw new FormatException("glb: accessor type " + type),
        };

        static int ComponentSize(int componentType) => componentType switch
        {
            5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4,
            _ => throw new FormatException("glb: component type " + componentType),
        };

        /// <summary>Where an accessor's elements are and what they are: first byte, stride, count, components per element, component type, whether normalized.</summary>
        (int start, int stride, int count, int width, int componentType, bool normalized) Layout(int accessor)
        {
            if (binStart < 0) throw new FormatException("glb: no BIN chunk");
            var a = accessors[accessor];
            if (a.View < 0) throw new FormatException("glb: accessor without a buffer view");
            int width = Components(a.Type);
            var view = views[a.View];
            int start = binStart + view.Offset + a.Offset;
            int stride = view.Stride > 0 ? view.Stride : width * ComponentSize(a.ComponentType);
            return (start, stride, a.Count, width, a.ComponentType, a.Normalized);
        }

        public int Count(int accessor) => accessors[accessor].Count;

        /// <summary>Every component as a float; normalized integers come out in [0, 1] (or [-1, 1]).</summary>
        public float[] Floats(int accessor)
        {
            var (start, stride, count, width, type, normalized) = Layout(accessor);
            var result = new float[count * width];
            int size = ComponentSize(type);
            for (int i = 0; i < count; i++)
            for (int c = 0; c < width; c++)
            {
                int at = start + i * stride + c * size;
                float value = type switch
                {
                    5126 => BitConverter.ToSingle(data, at),
                    5121 => normalized ? data[at] / 255f : data[at],
                    5120 => normalized ? Math.Max((sbyte)data[at] / 127f, -1f) : (sbyte)data[at],
                    5123 => normalized ? BitConverter.ToUInt16(data, at) / 65535f : BitConverter.ToUInt16(data, at),
                    5122 => normalized ? Math.Max(BitConverter.ToInt16(data, at) / 32767f, -1f) : BitConverter.ToInt16(data, at),
                    _ => BitConverter.ToUInt32(data, at),
                };
                result[i * width + c] = value;
            }
            return result;
        }

        /// <summary>Every component as an int (indices, joints); normalization is not applied.</summary>
        public int[] Ints(int accessor)
        {
            var (start, stride, count, width, type, _) = Layout(accessor);
            var result = new int[count * width];
            int size = ComponentSize(type);
            for (int i = 0; i < count; i++)
            for (int c = 0; c < width; c++)
            {
                int at = start + i * stride + c * size;
                result[i * width + c] = type switch
                {
                    5121 => data[at],
                    5120 => (sbyte)data[at],
                    5123 => BitConverter.ToUInt16(data, at),
                    5122 => BitConverter.ToInt16(data, at),
                    5125 => (int)BitConverter.ToUInt32(data, at),
                    _ => (int)BitConverter.ToSingle(data, at),
                };
            }
            return result;
        }

        /// <summary>An image's encoded bytes (PNG/JPEG) from its buffer view.</summary>
        public byte[] ImageBytes(int image)
        {
            var img = (JObject)Array("images")[image];
            if (img["bufferView"] == null || binStart < 0) return null;
            var view = views[(int)img["bufferView"]];
            var bytes = new byte[view.Length];
            Buffer.BlockCopy(data, binStart + view.Offset, bytes, 0, view.Length);
            return bytes;
        }

        /// <summary>A node's local transform (matrix, or translation/rotation/scale).</summary>
        public static Matrix4x4 NodeMatrix(JObject node)
        {
            if (node["matrix"] is JArray m && m.Count == 16)
            {
                var r = new Matrix4x4();
                for (int i = 0; i < 16; i++) r[i % 4, i / 4] = (float)m[i];
                return r;
            }
            var (t, q, s) = NodeTrs(node);
            return Matrix4x4.TRS(t, q, s);
        }

        /// <summary>A node's translation, rotation and scale, glTF's defaults where it gives none.</summary>
        public static (Vector3 t, Quaternion r, Vector3 s) NodeTrs(JObject node)
        {
            var t = node["translation"] is JArray tr ? new Vector3((float)tr[0], (float)tr[1], (float)tr[2]) : Vector3.zero;
            var r = node["rotation"] is JArray ro ? new Quaternion((float)ro[0], (float)ro[1], (float)ro[2], (float)ro[3]) : Quaternion.identity;
            var s = node["scale"] is JArray sc ? new Vector3((float)sc[0], (float)sc[1], (float)sc[2]) : Vector3.one;
            return (t, r, s);
        }

        /// <summary>A column-major glTF matrix at element i of a MAT4 accessor's floats.</summary>
        public static Matrix4x4 Matrix(float[] values, int i)
        {
            var m = new Matrix4x4();
            for (int k = 0; k < 16; k++) m[k % 4, k / 4] = values[i * 16 + k];
            return m;
        }
    }
}

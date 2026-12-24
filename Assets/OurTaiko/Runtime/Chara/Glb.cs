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
    /// The parts of glTF 2.0 binary (.glb) the Don models and the people of the world mode use: the
    /// JSON chunk, the BIN chunk, and accessors (sparse ones too) read out as floats or ints.
    /// Everything stays in glTF's own space (right-handed, +Y up, UV origin at the top left); Chara3D
    /// draws in that space, as YataiDON does, and World.GlbSpace turns it into Unity's.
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
        /// <summary>An accessor; View -1 when it names no buffer view (all zero, but for its Sparse).</summary>
        readonly List<(int View, int Offset, int ComponentType, int Count, string Type, bool Normalized)> accessors
            = new List<(int, int, int, int, string, bool)>();
        /// <summary>
        /// What sparse accessors have in place of some of their elements, by accessor: which (an
        /// unsigned integer each) and what (packed, of the accessor's own type).
        /// </summary>
        readonly Dictionary<int, (int Count, int IndexView, int IndexOffset, int IndexType, int ValueView, int ValueOffset)> sparse
            = new Dictionary<int, (int, int, int, int, int, int)>();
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
                    return a =>
                    {
                        if (a["sparse"] is JObject s)
                            sparse[accessors.Count] = ((int?)s["count"] ?? 0,
                                (int?)s["indices"]?["bufferView"] ?? -1, (int?)s["indices"]?["byteOffset"] ?? 0, (int?)s["indices"]?["componentType"] ?? 0,
                                (int?)s["values"]?["bufferView"] ?? -1, (int?)s["values"]?["byteOffset"] ?? 0);
                        accessors.Add(((int?)a["bufferView"] ?? -1, (int?)a["byteOffset"] ?? 0, (int?)a["componentType"] ?? 0,
                            (int?)a["count"] ?? 0, (string)a["type"], (bool?)a["normalized"] ?? false));
                    };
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

        /// <summary>
        /// Where `count` elements of `size` bytes are: the first byte and the stride. Elements that are not
        /// within the file are refused here, before anything is made for them.
        /// </summary>
        (int start, int stride) Span(int viewIndex, int offset, int count, int size)
        {
            if (binStart < 0) throw new FormatException("glb: no BIN chunk");
            if (viewIndex < 0 || viewIndex >= views.Count) throw new FormatException("glb: no buffer view " + viewIndex);
            var view = views[viewIndex];
            int stride = view.Stride > 0 ? view.Stride : size;
            long start = (long)binStart + view.Offset + offset;
            if (view.Offset < 0 || offset < 0 || count < 0 || stride < size || start + (count - 1L) * stride + size > data.Length && count > 0)
                throw new FormatException("glb: an accessor reaches out of the file");
            return ((int)start, stride);
        }

        /// <summary>
        /// The elements of an accessor one at a time: `read` is given the element's first component's index in
        /// the result and its first byte. What a sparse accessor has instead of some comes after them, over them.
        /// </summary>
        void Each(int accessor, Action<int> begin, Action<int, int> read)
        {
            var a = accessors[accessor];
            int width = Components(a.Type), size = width * ComponentSize(a.ComponentType);
            bool some = sparse.TryGetValue(accessor, out var s);
            var (start, stride) = a.View >= 0 ? Span(a.View, a.Offset, a.Count, size) : (-1, 0);
            // Zeros take no room in the file, so nothing there says how many there may be.
            if (a.View < 0 && (a.Count < 0 || (long)a.Count * size > MostZeros)) throw new FormatException("glb: an accessor of " + a.Count + " zeros");
            begin(a.Count * width);
            if (start >= 0)
                for (int i = 0; i < a.Count; i++) read(i * width, start + i * stride);
            if (!some) return;
            var (indices, indexStride) = Span(s.IndexView, s.IndexOffset, s.Count, ComponentSize(s.IndexType));
            var (values, valueStride) = Span(s.ValueView, s.ValueOffset, s.Count, size);
            for (int i = 0; i < s.Count; i++)
            {
                int element = Int(indices + i * indexStride, s.IndexType);
                if (element < 0 || element >= a.Count) throw new FormatException("glb: a sparse element out of its accessor");
                read(element * width, values + i * valueStride);
            }
        }

        /// <summary>The most bytes an accessor without a buffer view may stand for.</summary>
        const long MostZeros = 32 << 20;

        public int Count(int accessor) => accessors[accessor].Count;

        /// <summary>How many components an element of an accessor has.</summary>
        public int Width(int accessor) => Components(accessors[accessor].Type);

        /// <summary>Every component as a float; normalized integers come out in [0, 1] (or [-1, 1]).</summary>
        public float[] Floats(int accessor)
        {
            var (_, _, type, _, elements, normalized) = accessors[accessor];
            int width = Components(elements), size = ComponentSize(type);
            float[] result = null;
            Each(accessor, count => result = new float[count], (to, at) =>
            {
                for (int c = 0; c < width; c++, at += size)
                    result[to + c] = type switch
                    {
                        5126 => BitConverter.ToSingle(data, at),
                        5121 => normalized ? data[at] / 255f : data[at],
                        5120 => normalized ? Math.Max((sbyte)data[at] / 127f, -1f) : (sbyte)data[at],
                        5123 => normalized ? BitConverter.ToUInt16(data, at) / 65535f : BitConverter.ToUInt16(data, at),
                        5122 => normalized ? Math.Max(BitConverter.ToInt16(data, at) / 32767f, -1f) : BitConverter.ToInt16(data, at),
                        _ => BitConverter.ToUInt32(data, at),
                    };
            });
            return result;
        }

        int Int(int at, int type) => type switch
        {
            5121 => data[at],
            5120 => (sbyte)data[at],
            5123 => BitConverter.ToUInt16(data, at),
            5122 => BitConverter.ToInt16(data, at),
            5125 => (int)BitConverter.ToUInt32(data, at),
            _ => (int)BitConverter.ToSingle(data, at),
        };

        /// <summary>Every component as an int (indices, joints); normalization is not applied.</summary>
        public int[] Ints(int accessor)
        {
            var (_, _, type, _, elements, _) = accessors[accessor];
            int width = Components(elements), size = ComponentSize(type);
            int[] result = null;
            Each(accessor, count => result = new int[count], (to, at) =>
            {
                for (int c = 0; c < width; c++) result[to + c] = Int(at + c * size, type);
            });
            return result;
        }

        /// <summary>An image's encoded bytes (PNG, JPEG, WebP) from its buffer view.</summary>
        public byte[] ImageBytes(int image)
        {
            var img = (JObject)Array("images")[image];
            if (img["bufferView"] == null || binStart < 0) return null;
            int at = (int)img["bufferView"];
            if (at < 0 || at >= views.Count) throw new FormatException("glb: no buffer view " + at);
            var (start, _) = Span(at, 0, views[at].Length, 1);
            var bytes = new byte[views[at].Length];
            Buffer.BlockCopy(data, start, bytes, 0, bytes.Length);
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

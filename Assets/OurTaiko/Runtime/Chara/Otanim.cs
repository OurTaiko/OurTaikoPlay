using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Unity.Profiling;
using UnityEngine;

namespace OurTaiko.Chara
{
    /// <summary>
    /// An .otanim file: baked 2D cut-out animation (spine2otanim, in the otanim folder beside this
    /// repository, makes them from Spine). One
    /// texture, parts (triangles with fixed texture coordinates) and clips whose frames give every
    /// drawn part's vertex positions. Format: SPEC.md in that otanim folder, whose Go package
    /// (ourtaiko.org/otanim) is its reference.
    /// </summary>
    public sealed class Otanim
    {
        public const int Version = 1;
        static readonly ProfilerMarker SampleMarker = new ProfilerMarker("Otanim.Sample");
        public static readonly byte[] Magic = { (byte)'O', (byte)'T', (byte)'A', (byte)'N' };

        public enum Blend : byte { Normal = 0, Additive = 1, Multiply = 2, Screen = 3 }

        /// <summary>A piece of the picture: triangles over fixed texture coordinates, moved by the clips.</summary>
        public sealed class Part
        {
            public string Name;
            public Blend Blend;
            public Vector2[] UVs; // 0..1, v down from the image's top
            public int[] Indices;
        }

        /// <summary>One part as a frame draws it: its colour and where its vertex positions are.</summary>
        public struct Draw
        {
            public int Part;
            public Color32 Color;
            public int Offset; // into Clip.Points, 2 numbers per vertex; draws of the same shape share them
        }

        public sealed class Frame
        {
            public Draw[] Draws;
        }

        public sealed class Clip
        {
            public string Name;
            public float Fps;
            public bool Loop;
            /// <summary>The frame a loop goes back to: the frames before it are an intro played once.</summary>
            public int LoopStart;
            public Frame[] Frames;
            /// <summary>
            /// The vertices the draws point into, x, y (y up), as the file has them: 16-bit steps of
            /// Unit. Each shape is there once, however many frames draw it. At gives them in units.
            /// </summary>
            public short[] Points;
            public float Unit;

            /// <summary>Points[index] in view units.</summary>
            public float At(int index) => (float)(Points[index] * Unit);

            /// <summary>
            /// The clip's length in seconds. A loop's frames cover [0, n/fps) the first time, then wrap
            /// to LoopStart; a one-shot's last frame is its end.
            /// </summary>
            public float Duration => Loop ? Frames.Length / Fps : Math.Max(0, Frames.Length - 1) / Fps;
        }

        public string Name;
        public bool Premultiplied;
        public Rect View; // units, y up
        public float Unit;
        public byte[] Texture; // PNG
        public Part[] Parts;
        public Clip[] Clips;

        public static bool IsOtanim(byte[] bytes) =>
            bytes != null && bytes.Length >= 4 && bytes[0] == Magic[0] && bytes[1] == Magic[1] && bytes[2] == Magic[2] && bytes[3] == Magic[3];

        public Clip Find(string name)
        {
            foreach (var c in Clips) if (c.Name == name) return c;
            return null;
        }

        /// <summary>
        /// Reads little-endian numbers out of a run of bytes, or out of a deflated one as it is
        /// inflated: a long clip is many times its file's size and is never whole in memory.
        /// </summary>
        sealed class Reader : IDisposable
        {
            // Holds the longest thing read in one go, a string of 65535 bytes.
            const int BufferSize = 1 << 16;
            readonly byte[] b;
            readonly Stream inflated;
            int p, end;

            public Reader(byte[] bytes) : this(bytes, 0, bytes.Length) { }
            Reader(byte[] bytes, int start, int length) { b = bytes; p = start; end = start + length; }
            Reader(Stream from) { b = new byte[BufferSize]; inflated = from; }

            public bool AtEnd => p >= end;

            void Need(int n)
            {
                if (n >= 0 && n <= end - p) return;
                if (inflated != null && n >= 0 && n <= b.Length)
                {
                    Buffer.BlockCopy(b, p, b, 0, end - p);
                    end -= p;
                    p = 0;
                    while (end < n)
                    {
                        int read = inflated.Read(b, end, b.Length - end);
                        if (read <= 0) break;
                        end += read;
                    }
                    if (n <= end) return;
                }
                throw new InvalidDataException("the otanim file ends early");
            }

            public byte U8() { Need(1); return b[p++]; }
            public ushort U16() { Need(2); var v = (ushort)(b[p] | b[p + 1] << 8); p += 2; return v; }
            public short I16() => (short)U16();
            public uint U32() { Need(4); var v = (uint)(b[p] | b[p + 1] << 8 | b[p + 2] << 16 | b[p + 3] << 24); p += 4; return v; }
            public float F32() => BitConverter.Int32BitsToSingle((int)U32());
            public byte[] Bytes(int n) { Need(n); var v = new byte[n]; Buffer.BlockCopy(b, p, v, 0, n); p += n; return v; }
            /// <summary>A copy of the bytes that are left.</summary>
            public byte[] Rest() => Bytes(end - p);
            public string Str() => Encoding.UTF8.GetString(Bytes(U16()));

            /// <summary>The next n bytes as a reader of their own, not copied; this one goes on after them.</summary>
            public Reader Slice(int n) { Need(n); var slice = new Reader(b, p, n); p += n; return slice; }

            /// <summary>What is left of these bytes, inflated.</summary>
            public Reader Inflated() => new Reader(new DeflateStream(new MemoryStream(b, p, end - p, false), CompressionMode.Decompress));

            public void Dispose() => inflated?.Dispose();
        }

        /// <summary>
        /// Collects a clip's shapes (a draw's vertices), each kept once: an animation that goes back
        /// and forth or moves in whole steps draws the same ones over and over.
        /// </summary>
        sealed class Shapes
        {
            short[] points = new short[256];
            int count;
            // Open addressing, at most half full: where a shape starts plus one (0 is free), and its hash.
            int[] slots = new int[64], hashes = new int[64];
            int used;

            public short this[int index] => points[index];

            /// <summary>Where the first n numbers of `shape` are, put there if they were not.</summary>
            public int Add(short[] shape, int n)
            {
                uint mixed = 2166136261;
                for (int i = 0; i < n; i++) mixed = unchecked((mixed ^ (ushort)shape[i]) * 16777619);
                int hash = unchecked((int)(mixed ^ mixed >> 15));
                int slot = hash & slots.Length - 1;
                for (; slots[slot] != 0; slot = slot + 1 & slots.Length - 1)
                    if (hashes[slot] == hash && Is(slots[slot] - 1, shape, n)) return slots[slot] - 1;

                int start = count;
                if (points.Length - count < n) Array.Resize(ref points, Math.Max(points.Length * 2, count + n));
                Array.Copy(shape, 0, points, start, n);
                count += n;
                slots[slot] = start + 1;
                hashes[slot] = hash;
                if (++used * 2 > slots.Length) Grow();
                return start;
            }

            bool Is(int start, short[] shape, int n)
            {
                if (n > count - start) return false;
                for (int i = 0; i < n; i++) if (points[start + i] != shape[i]) return false;
                return true;
            }

            void Grow()
            {
                int[] oldSlots = slots, oldHashes = hashes;
                slots = new int[oldSlots.Length * 2];
                hashes = new int[slots.Length];
                for (int i = 0; i < oldSlots.Length; i++)
                {
                    if (oldSlots[i] == 0) continue;
                    int slot = oldHashes[i] & slots.Length - 1;
                    while (slots[slot] != 0) slot = slot + 1 & slots.Length - 1;
                    slots[slot] = oldSlots[i];
                    hashes[slot] = oldHashes[i];
                }
            }

            public short[] ToArray()
            {
                var all = new short[count];
                Array.Copy(points, all, count);
                return all;
            }
        }

        /// <summary>
        /// The file with its picture taken out: an imported .otanim keeps the picture as a texture
        /// asset beside it (OtanimAsset), not as PNG bytes to decode again when it is shown.
        /// </summary>
        public static byte[] WithoutTexture(byte[] bytes)
        {
            if (!IsOtanim(bytes) || bytes.Length < 8) throw new InvalidDataException("not an otanim file");
            var head = new Reader(bytes);
            using var output = new MemoryStream();
            output.Write(head.Bytes(8), 0, 8);
            while (!head.AtEnd)
            {
                byte[] tag = head.Bytes(4);
                byte[] payload = head.Bytes((int)head.U32());
                if (Encoding.ASCII.GetString(tag) == "TEXR") payload = Array.Empty<byte>();
                output.Write(tag, 0, 4);
                output.Write(BitConverter.GetBytes((uint)payload.Length), 0, 4);
                output.Write(payload, 0, payload.Length);
            }
            return output.ToArray();
        }

        /// <summary>
        /// Reads a whole file: INFO, TEXR, PART and every CLIP.
        /// Unknown chunks are skipped. InvalidDataException when it is not an otanim of this Version,
        /// lacks a chunk or contradicts itself.
        /// </summary>
        public static Otanim Parse(byte[] bytes)
        {
            if (!IsOtanim(bytes) || bytes.Length < 8) throw new InvalidDataException("not an otanim file");
            var head = new Reader(bytes);
            head.Bytes(4);
            int version = head.U16();
            if (version != Version) throw new InvalidDataException("otanim version " + version + " is not supported");
            var file = new Otanim { Premultiplied = (head.U16() & 1) != 0 };
            int partCount = -1, clipCount = 0;
            var clips = new List<Clip>();
            while (!head.AtEnd)
            {
                string tag = Encoding.ASCII.GetString(head.Bytes(4));
                var payload = head.Slice((int)head.U32());
                switch (tag)
                {
                    case "INFO":
                    {
                        var r = payload;
                        float x0 = r.F32(), y0 = r.F32(), x1 = r.F32(), y1 = r.F32();
                        file.View = Rect.MinMaxRect(x0, y0, x1, y1);
                        file.Unit = r.F32();
                        partCount = r.U16();
                        clipCount = r.U16();
                        file.Name = r.Str();
                        break;
                    }
                    case "TEXR":
                        file.Texture = payload.Rest();
                        break;
                    case "PART":
                    {
                        if (partCount < 0) throw new InvalidDataException("PART before INFO");
                        using var r = payload.Inflated();
                        file.Parts = new Part[partCount];
                        for (int i = 0; i < partCount; i++)
                        {
                            var part = new Part { Name = r.Str(), Blend = (Blend)r.U8() };
                            int vc = r.U16(), ic = r.U16();
                            part.UVs = new Vector2[vc];
                            for (int j = 0; j < vc; j++) part.UVs[j] = new Vector2(r.U16() / 65535f, r.U16() / 65535f);
                            part.Indices = new int[ic];
                            for (int j = 0; j < ic; j++)
                            {
                                part.Indices[j] = r.U16();
                                if (part.Indices[j] >= vc) throw new InvalidDataException("part " + part.Name + " indexes past its vertices");
                            }
                            file.Parts[i] = part;
                        }
                        break;
                    }
                    case "CLIP":
                        if (file.Parts == null) throw new InvalidDataException("CLIP before PART");
                        using (var r = payload.Inflated()) clips.Add(ReadClip(r, file));
                        break;
                    // Unknown chunks are skipped: later versions may add some.
                }
            }
            if (file.Texture == null || file.Parts == null || clips.Count != clipCount || clipCount == 0)
                throw new InvalidDataException("the otanim file is missing INFO, TEXR, PART or a CLIP");
            if (file.View.width <= 0 || file.View.height <= 0) throw new InvalidDataException("the otanim view is empty");
            file.Clips = clips.ToArray();
            return file;
        }

        /// <summary>
        /// One CLIP chunk (inflated): every frame's draws, their 16-bit positions taken back out of
        /// the changes against the frame before where a draw is stored as one.
        /// </summary>
        static Clip ReadClip(Reader r, Otanim file)
        {
            var clip = new Clip { Name = r.Str(), Fps = r.F32(), Unit = file.Unit };
            clip.Loop = (r.U8() & 1) != 0;
            uint frameCount = r.U32();
            uint loopStart = r.U32();
            if (frameCount == 0 || frameCount > 1_000_000 || !(clip.Fps > 0)) throw new InvalidDataException("clip " + clip.Name + " has no frames or no rate");
            if (loopStart >= frameCount || (!clip.Loop && loopStart != 0)) throw new InvalidDataException("clip " + clip.Name + " loops back to a frame it does not have");
            clip.LoopStart = (int)loopStart;
            clip.Frames = new Frame[frameCount];
            var shapes = new Shapes();
            int most = 0;
            foreach (var part in file.Parts) most = Math.Max(most, part.UVs.Length * 2);
            var shape = new short[most];
            // Where each part's shape is in the frame before and in this one; -1 where it is not drawn.
            int[] previous = new int[file.Parts.Length], now = new int[file.Parts.Length];
            Array.Fill(previous, -1);
            for (int f = 0; f < frameCount; f++)
            {
                var draws = new Draw[r.U16()];
                Array.Fill(now, -1);
                for (int d = 0; d < draws.Length; d++)
                {
                    int part = r.U16();
                    if (part >= file.Parts.Length) throw new InvalidDataException("clip " + clip.Name + " draws a part that is not there");
                    bool delta = (r.U8() & 1) != 0;
                    var color = new Color32(r.U8(), r.U8(), r.U8(), r.U8());
                    int n = file.Parts[part].UVs.Length * 2;
                    int before = previous[part];
                    if (delta && before < 0)
                        throw new InvalidDataException("clip " + clip.Name + " frame " + f + " is a change of a part the frame before does not draw");
                    for (int i = 0; i < n; i++)
                    {
                        shape[i] = r.I16();
                        if (delta) shape[i] = unchecked((short)(shape[i] + shapes[before + i]));
                    }
                    now[part] = shapes.Add(shape, n);
                    draws[d] = new Draw { Part = part, Color = color, Offset = now[part] };
                }
                (previous, now) = (now, previous);
                clip.Frames[f] = new Frame { Draws = draws };
            }
            clip.Points = shapes.ToArray();
            return clip;
        }

        /// <summary>
        /// The frame at t seconds into the clip and how far toward the next (0..1); next is -1 when
        /// there is none to ease toward (a one-shot's end).
        /// </summary>
        public static void FrameAt(Clip clip, double seconds, out int frame, out int next, out float toward)
        {
            int n = clip.Frames.Length;
            double at = Math.Max(0, seconds) * clip.Fps;
            if (clip.Loop)
            {
                // The intro (frames before LoopStart) once, then LoopStart..n-1 over and over.
                int start = clip.LoopStart;
                if (at >= n) at = start + (at - start) % (n - start);
                frame = Math.Min(n - 1, (int)at);
                next = frame + 1 < n ? frame + 1 : start;
            }
            else
            {
                frame = Math.Min(n - 1, (int)at);
                next = frame + 1 < n ? frame + 1 : -1;
            }
            toward = next < 0 ? 0 : (float)(at - Math.Floor(at));
        }

        /// <summary>
        /// How many times the clip has come round by `seconds`: a loop's first pass (its intro and
        /// its loop) is 0, each loop after it one more; a one-shot plays whole each time.
        /// </summary>
        public static int Pass(Clip clip, double seconds)
        {
            int n = clip.Frames.Length;
            double at = Math.Max(0, seconds) * clip.Fps;
            if (clip.Loop) return at < n ? 0 : 1 + (int)Math.Floor((at - n) / (n - clip.LoopStart));
            return n > 1 ? (int)Math.Floor(at / (n - 1)) : (int)Math.Floor(at);
        }

        /// <summary>What the clip draws at t seconds, back to front.</summary>
        public static Draw[] DrawsAt(Clip clip, double seconds)
        {
            FrameAt(clip, seconds, out int f, out _, out _);
            return clip.Frames[f].Draws;
        }

        /// <summary>
        /// Marks the columns (one a view unit, from View.xMin) in which a frame draws something
        /// opaque between `bottom` and `top` (view units, y up): normal-blend parts only, a texel
        /// counting where its alpha times its draw's is at least `opacity`, sampled at each unit's
        /// centre.
        /// </summary>
        /// <param name="pixels">The file's picture, rows bottom up as Unity gives them.</param>
        public void MarkOpaqueColumns(Clip clip, int frame, Color32[] pixels, int width, int height, float bottom, float top, bool[] columns,
            float opacity = 0.5f)
        {
            foreach (var draw in clip.Frames[frame].Draws)
            {
                var part = Parts[draw.Part];
                if (part.Blend != Blend.Normal || draw.Color.a == 0) continue;
                for (int t = 0; t + 2 < part.Indices.Length; t += 3)
                {
                    int a = part.Indices[t], b = part.Indices[t + 1], c = part.Indices[t + 2];
                    Vector2 pa = Position(clip, draw, a), pb = Position(clip, draw, b), pc = Position(clip, draw, c);
                    float area = (pb.x - pa.x) * (pc.y - pa.y) - (pc.x - pa.x) * (pb.y - pa.y);
                    if (Mathf.Abs(area) < 1e-6f) continue;
                    int c0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, Mathf.Min(pb.x, pc.x)) - View.xMin));
                    int c1 = Mathf.Min(columns.Length - 1, Mathf.FloorToInt(Mathf.Max(pa.x, Mathf.Max(pb.x, pc.x)) - View.xMin));
                    float y0 = Mathf.Max(bottom, Mathf.Min(pa.y, Mathf.Min(pb.y, pc.y)));
                    float y1 = Mathf.Min(top, Mathf.Max(pa.y, Mathf.Max(pb.y, pc.y)));
                    for (int column = c0; column <= c1; column++)
                    {
                        if (columns[column]) continue;
                        float x = View.xMin + column + 0.5f;
                        for (float y = Mathf.Floor(y0) + 0.5f; y <= y1; y++)
                        {
                            // Barycentric weights of (x, y): all three non-negative inside the triangle.
                            float wb = ((x - pa.x) * (pc.y - pa.y) - (pc.x - pa.x) * (y - pa.y)) / area;
                            float wc = ((pb.x - pa.x) * (y - pa.y) - (x - pa.x) * (pb.y - pa.y)) / area;
                            float wa = 1 - wb - wc;
                            if (wa < 0 || wb < 0 || wc < 0) continue;
                            var uv = part.UVs[a] * wa + part.UVs[b] * wb + part.UVs[c] * wc;
                            int px = Mathf.Clamp((int)(uv.x * width), 0, width - 1);
                            int py = Mathf.Clamp((int)((1 - uv.y) * height), 0, height - 1);
                            if (pixels[py * width + px].a * draw.Color.a >= opacity * 255 * 255) { columns[column] = true; break; }
                        }
                    }
                }
            }
        }

        static Vector2 Position(Clip clip, Draw draw, int vertex) =>
            new Vector2(clip.At(draw.Offset + 2 * vertex), clip.At(draw.Offset + 2 * vertex + 1));

        /// <summary>
        /// Values Sample writes in place and gives a list in one copy (List.AddRange copies a
        /// collection with its CopyTo): adding a frame's vertices one by one, some hundred bytes
        /// each, took most of a sample's time. Nothing else is asked of it.
        /// </summary>
        sealed class Block<T> : ICollection<T>
        {
            T[] items = new T[256];

            public int Count { get; private set; }
            public bool IsReadOnly => true;

            /// <summary>Room for `more` values after the ones it has: the array to write them into, from `at`.</summary>
            public T[] Reserve(int more, out int at)
            {
                at = Count;
                Count += more;
                if (Count > items.Length) Array.Resize(ref items, Math.Max(items.Length * 2, Count));
                return items;
            }

            public void Clear() => Count = 0;
            public void CopyTo(T[] array, int index) => Array.Copy(items, 0, array, index, Count);
            public void Add(T item) => throw new NotSupportedException();
            public bool Contains(T item) => throw new NotSupportedException();
            public bool Remove(T item) => throw new NotSupportedException();
            public IEnumerator<T> GetEnumerator() => throw new NotSupportedException();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => throw new NotSupportedException();
        }

        /// <summary>
        /// What a sample works in, kept from one to the next so that none allocates: its vertices and
        /// indices, and for each part the first draw of it in the frame being eased toward
        /// (firstDraw, good where firstDrawOf holds the sample's number). Samples are taken on the
        /// main thread, by graphics filling their meshes.
        /// </summary>
        static readonly Block<UIVertex> sampledVertices = new Block<UIVertex>();
        static readonly Block<int> sampledIndices = new Block<int>();
        static int[] firstDraw = Array.Empty<int>(), firstDrawOf = Array.Empty<int>();
        static int sampleNumber;

        /// <summary>Notes each part's first draw in `frame`; the number firstDrawOf has for those parts.</summary>
        int MarkFirstDraws(Frame frame)
        {
            if (firstDraw.Length < Parts.Length)
            {
                firstDraw = new int[Parts.Length];
                firstDrawOf = new int[Parts.Length];
                sampleNumber = 0;
            }
            else if (sampleNumber == int.MaxValue)
            {
                Array.Clear(firstDrawOf, 0, firstDrawOf.Length);
                sampleNumber = 0;
            }
            int number = ++sampleNumber;
            var draws = frame.Draws;
            for (int n = draws.Length - 1; n >= 0; n--)
            {
                firstDraw[draws[n].Part] = n;
                firstDrawOf[draws[n].Part] = number;
            }
            return number;
        }

        /// <summary>
        /// Writes the clip at t seconds as triangles into a mesh fitting `box` (layout units, y up),
        /// keeping the view's aspect; frames are eased into each other where the same part is in
        /// both (toward the next frame's first draw of it). Additive parts get 2 added to u (the
        /// shader takes it back off). first and count pick a run of the frame's draws, for a player
        /// that gives each blend its own mesh. The triangles are added after what the lists hold.
        /// </summary>
        public void Sample(Clip clip, double seconds, Rect box, bool mirror, Color32 tint, List<UIVertex> vertices, List<int> indices,
            int first = 0, int count = int.MaxValue)
        {
            using var marker = SampleMarker.Auto();
            FrameAt(clip, seconds, out int f, out int nf, out float t);
            var frame = clip.Frames[f];
            var next = nf >= 0 && t > 0 ? clip.Frames[nf] : null;
            float scale = Mathf.Min(box.width / View.width, box.height / View.height);
            float ox = box.center.x - View.center.x * scale;
            float oy = box.center.y - View.center.y * scale;
            float cx = box.center.x;
            int end = (int)Math.Min(frame.Draws.Length, (long)first + count);
            int marked = next != null ? MarkFirstDraws(next) : 0;
            sampledVertices.Clear();
            sampledIndices.Clear();
            var points = clip.Points;
            float unit = clip.Unit;
            int before = vertices.Count;
            for (int n = first; n < end; n++)
            {
                var draw = frame.Draws[n];
                var part = Parts[draw.Part];
                int nextOffset = -1;
                Color32 nextColor = draw.Color;
                if (next != null && firstDrawOf[draw.Part] == marked)
                {
                    var d = next.Draws[firstDraw[draw.Part]];
                    nextOffset = d.Offset;
                    nextColor = d.Color;
                }
                var c = draw.Color;
                if (c.r != nextColor.r || c.g != nextColor.g || c.b != nextColor.b || c.a != nextColor.a)
                    c = Color32.Lerp(c, nextColor, t);
                c = new Color32((byte)(c.r * tint.r / 255), (byte)(c.g * tint.g / 255), (byte)(c.b * tint.b / 255), (byte)(c.a * tint.a / 255));
                float uShift = part.Blend == Blend.Additive ? 2f : 0f;
                var uvs = part.UVs;
                // Only these three fields are ever written: the rest of a vertex stays as a new one has it.
                var corners = sampledVertices.Reserve(uvs.Length, out int corner);
                int start = before + corner;
                bool moving = nextOffset >= 0 && nextOffset != draw.Offset;
                for (int i = 0; i < uvs.Length; i++)
                {
                    int atPoint = draw.Offset + 2 * i;
                    float x = points[atPoint] * unit, y = points[atPoint + 1] * unit;
                    if (moving)
                    {
                        int to = nextOffset + 2 * i;
                        x += (points[to] * unit - x) * t;
                        y += (points[to + 1] * unit - y) * t;
                    }
                    x = ox + x * scale;
                    if (mirror) x = 2 * cx - x;
                    ref var vertex = ref corners[corner + i];
                    vertex.position.x = x;
                    vertex.position.y = oy + y * scale;
                    vertex.color = c;
                    vertex.uv0.x = uvs[i].x + uShift;
                    vertex.uv0.y = 1 - uvs[i].y;
                }
                var order = part.Indices;
                var triangles = sampledIndices.Reserve(order.Length, out int at);
                for (int i = 0; i < order.Length; i++) triangles[at + i] = start + order[i];
            }
            vertices.AddRange(sampledVertices);
            indices.AddRange(sampledIndices);
        }
    }
}

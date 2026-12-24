using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace OurTaiko.Editor
{
    /// <summary>How a face of the hall looks: a picture of the atlas, its tint, how far it shines by itself, its polish.</summary>
    public readonly struct Finish
    {
        public readonly string Picture;
        public readonly Color Tint;
        public readonly float Shine, Polish, Phase;
        public Finish(string picture, Color tint, float shine = 0, float polish = 0, float phase = 0)
        {
            Picture = picture; Tint = tint; Shine = shine; Polish = polish; Phase = phase;
        }
        public Finish(string picture, float shine = 0, float polish = 0) : this(picture, Color.white, shine, polish) { }
        public Finish Tinted(Color tint) => new Finish(Picture, tint, Shine, Polish, Phase);
        public Finish Shining(float shine, float phase = 0) => new Finish(Picture, Tint, shine, Polish, phase);
    }

    /// <summary>
    /// A mesh being drawn from faces, boxes and turned shapes, each with a picture of the hall's atlas
    /// (Documentation/world-hall-art.swift). Metres; a face is seen from the side its corners run clockwise on.
    /// </summary>
    public sealed class HallDraft
    {
        readonly Dictionary<string, Rect> pictures = new Dictionary<string, Rect>();
        readonly List<Vector3> places = new List<Vector3>(), normals = new List<Vector3>();
        readonly List<Vector2> uvs = new List<Vector2>(), finishes = new List<Vector2>();
        readonly List<Color32> colors = new List<Color32>();
        readonly List<int> triangles = new List<int>();
        /// <summary>What nobody walks through, as boxes.</summary>
        public readonly List<Bounds> Solids = new List<Bounds>();

        public HallDraft(string atlasList, int atlasSize)
        {
            foreach (string line in File.ReadAllLines(atlasList))
            {
                var parts = line.Split(' ');
                float At(int i) => float.Parse(parts[i], CultureInfo.InvariantCulture) / atlasSize;
                pictures[parts[0]] = new Rect(At(1), 1 - At(2) - At(4), At(3), At(4));
            }
        }

        int Add(Vector3 at, Vector3 normal, Vector2 part, in Finish finish)
        {
            var picture = pictures[finish.Picture];
            places.Add(at); normals.Add(normal);
            uvs.Add(new Vector2(picture.x + picture.width * part.x, picture.y + picture.height * part.y));
            var tint = finish.Tint; tint.a = finish.Shine;
            colors.Add(tint); finishes.Add(new Vector2(finish.Polish, finish.Phase));
            return places.Count - 1;
        }

        /// <summary>A triangle, turned so that it is seen from the side its corners' normals point to.</summary>
        void Triangle(int a, int b, int c)
        {
            bool faces = Vector3.Dot(Vector3.Cross(places[b] - places[a], places[c] - places[a]), normals[a] + normals[b] + normals[c]) >= 0;
            triangles.Add(a); triangles.Add(faces ? b : c); triangles.Add(faces ? c : b);
        }

        /// <summary>A face by its corners: low left, low right, high right, high left as it is looked at.</summary>
        /// <param name="part">The part of the picture on it; null: all of it.</param>
        public void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, in Finish finish, Rect? part = null)
        {
            var normal = Vector3.Cross(d - a, c - a).normalized;
            var p = part ?? new Rect(0, 0, 1, 1);
            int first = Add(a, normal, new Vector2(p.xMin, p.yMin), finish);
            Add(b, normal, new Vector2(p.xMax, p.yMin), finish);
            Add(c, normal, new Vector2(p.xMax, p.yMax), finish);
            Add(d, normal, new Vector2(p.xMin, p.yMax), finish);
            Triangle(first, first + 3, first + 2); Triangle(first, first + 2, first + 1);
        }

        /// <summary>A flat sheet from its low left corner, with the picture laid side by side every `tile` metres; 0: once over all.</summary>
        public void Sheet(Vector3 from, Vector3 right, Vector3 up, float width, float height, in Finish finish, float tile = 0, float tileUp = 0)
        {
            if (tile <= 0) { Face(from, from + right * width, from + right * width + up * height, from + up * height, finish); return; }
            if (tileUp <= 0) tileUp = tile;
            for (float y = 0; y < height - 1e-4f; y += tileUp)
                for (float x = 0; x < width - 1e-4f; x += tile)
                {
                    float w = Mathf.Min(tile, width - x), h = Mathf.Min(tileUp, height - y);
                    var at = from + right * x + up * y;
                    Face(at, at + right * w, at + right * w + up * h, at + up * h, finish, new Rect(0, 0, w / tile, h / tileUp));
                }
        }

        [Flags] public enum Faces { West = 1, East = 2, Down = 4, Up = 8, South = 16, North = 32, All = 63, Round = 51 }

        /// <summary>A box; `turn` turns it about the upright through its middle, in degrees.</summary>
        public void Box(Vector3 middle, Vector3 size, in Finish finish, float tile = 0, Faces sides = Faces.All & ~Faces.Down, float turn = 0)
        {
            var q = Quaternion.Euler(0, turn, 0);
            var h = size / 2;
            void Side(Faces side, Vector3 from, Vector3 right, Vector3 up, float w, float t, in Finish f)
            {
                if ((sides & side) != 0) Sheet(middle + q * from, q * right, q * up, w, t, f, tile);
            }
            Side(Faces.South, new Vector3(-h.x, -h.y, -h.z), Vector3.right, Vector3.up, size.x, size.y, finish);
            Side(Faces.North, new Vector3(h.x, -h.y, h.z), Vector3.left, Vector3.up, size.x, size.y, finish);
            Side(Faces.West, new Vector3(-h.x, -h.y, h.z), Vector3.back, Vector3.up, size.z, size.y, finish);
            Side(Faces.East, new Vector3(h.x, -h.y, -h.z), Vector3.forward, Vector3.up, size.z, size.y, finish);
            Side(Faces.Up, new Vector3(-h.x, h.y, -h.z), Vector3.right, Vector3.forward, size.x, size.z, finish);
            Side(Faces.Down, new Vector3(-h.x, -h.y, h.z), Vector3.right, Vector3.back, size.x, size.z, finish);
        }

        /// <summary>A straight bar between two points, square in section.</summary>
        public void Bar(Vector3 from, Vector3 to, float thick, in Finish finish)
        {
            var way = (to - from).normalized;
            var side = Vector3.Cross(Mathf.Abs(way.y) > 0.9f ? Vector3.forward : Vector3.up, way).normalized * (thick / 2);
            var over = Vector3.Cross(way, side).normalized * (thick / 2);
            var ring = new[] { -side - over, side - over, side + over, -side + over };
            for (int i = 0; i < 4; i++) Face(from + ring[(i + 1) % 4], from + ring[i], to + ring[i], to + ring[(i + 1) % 4], finish);
            Face(from + ring[0], from + ring[1], from + ring[2], from + ring[3], finish);
            Face(to + ring[1], to + ring[0], to + ring[3], to + ring[2], finish);
        }

        /// <summary>
        /// A shape turned about an axis: its outline as (radius, height along the axis), from the low end up. The
        /// picture goes round once, or `repeats` times, and over the outline's length.
        /// </summary>
        public void Turned(Vector3 at, Vector3 axis, int segments, Finish finish, int repeats, params Vector2[] outline)
        {
            var q = Quaternion.FromToRotation(Vector3.up, axis);
            float length = 0;
            var along = new float[outline.Length];
            for (int i = 1; i < outline.Length; i++) along[i] = length += (outline[i] - outline[i - 1]).magnitude;
            for (int k = 0; k + 1 < outline.Length; k++)
            {
                Vector2 low = outline[k], high = outline[k + 1], way = (high - low).normalized;
                Vector2 Bend(int at0, int at1) => at0 < 0 || at1 >= outline.Length ? way : (outline[at1] - outline[at0]).normalized;
                // A soft edge where the outline turns little, a hard one elsewhere.
                Vector2 Tangent(int point) { var t = Bend(point - 1, point + 1); return Vector2.Dot(t, way) > 0.8f ? t : way; }
                Vector2 tl = Tangent(k), th = Tangent(k + 1);
                for (int s = 0; s < segments; s++)
                {
                    float u0 = (float)s / segments, u1 = (float)(s + 1) / segments;
                    Vector3 Out(float u) => new Vector3(Mathf.Cos(u * Mathf.PI * 2), 0, Mathf.Sin(u * Mathf.PI * 2));
                    int Corner(float u, Vector2 p, Vector2 t, float v)
                    {
                        float f = u * repeats, local = f - Mathf.Floor((float)s * repeats / segments + 1e-4f);
                        return Add(at + q * (Out(u) * p.x + Vector3.up * p.y), q * (Out(u) * t.y - Vector3.up * t.x).normalized, new Vector2(local, v / length), finish);
                    }
                    int a = Corner(u0, low, tl, along[k]), b = Corner(u1, low, tl, along[k]), c = Corner(u1, high, th, along[k + 1]), d = Corner(u0, high, th, along[k + 1]);
                    if (high.x > 1e-4f) Triangle(a, d, c);
                    if (low.x > 1e-4f) Triangle(a, c, b);
                }
            }
        }

        /// <summary>A flat round, its picture's middle in its middle; `up` is the way the picture's top points.</summary>
        public void Disc(Vector3 at, Vector3 normal, Vector3 up, float radius, int segments, in Finish finish)
        {
            up = Vector3.ProjectOnPlane(up, normal).normalized;
            var right = Vector3.Cross(up, -normal);
            int middle = Add(at, normal, new Vector2(0.5f, 0.5f), finish);
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments;
                Add(at + (right * Mathf.Sin(a) + up * Mathf.Cos(a)) * radius, normal, new Vector2(0.5f + 0.497f * Mathf.Sin(a), 0.5f + 0.497f * Mathf.Cos(a)), finish);
            }
            for (int i = 1; i <= segments; i++) Triangle(middle, middle + i, middle + i + 1);
        }

        public void Solid(Vector3 middle, Vector3 size) => Solids.Add(new Bounds(middle, size));

        /// <summary>The mesh so far, the coordinates for the baked light still to be laid out.</summary>
        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name, indexFormat = places.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(places); mesh.SetNormals(normals); mesh.SetUVs(0, uvs); mesh.SetColors(colors); mesh.SetUVs(2, finishes);
            mesh.SetTriangles(triangles, 0);
            return mesh;
        }

        // ---------------------------------------------------------------- the haze about lamps (HallGlow.shader)

        readonly List<Vector3> hazePlaces = new List<Vector3>();
        readonly List<Vector2> hazeUvs = new List<Vector2>(), hazeCores = new List<Vector2>(), hazeAway = new List<Vector2>();
        readonly List<Color32> hazeColors = new List<Color32>();

        /// <summary>Haze about a lamp of a size, `reach` metres around it: on its wall, or turned to the eye without `right`.</summary>
        public void Haze(Vector3 middle, Vector3? right, Vector2 lamp, float reach, Color color, float strength)
        {
            var half = lamp / 2 + Vector2.one * reach;
            color.a = strength;
            foreach (var corner in new[] { new Vector2(-1, -1), new Vector2(-1, 1), new Vector2(1, 1), new Vector2(1, -1) })
            {
                var off = Vector2.Scale(corner, half);
                hazePlaces.Add(right.HasValue ? middle + right.Value * off.x + Vector3.up * off.y : middle);
                hazeAway.Add(right.HasValue ? Vector2.zero : off);
                hazeUvs.Add(corner); hazeCores.Add(new Vector2(lamp.x / 2 / half.x, lamp.y / 2 / half.y)); hazeColors.Add(color);
            }
        }

        public Mesh HazeToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(hazePlaces); mesh.SetColors(hazeColors); mesh.SetUVs(0, hazeUvs); mesh.SetUVs(1, hazeCores); mesh.SetUVs(2, hazeAway);
            var corners = new List<int>();
            for (int i = 0; i < hazePlaces.Count; i += 4) corners.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            mesh.SetTriangles(corners, 0);
            return mesh;
        }

        public int Triangles => triangles.Count / 3;
    }
}

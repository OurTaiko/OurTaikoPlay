using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Animated puchichara (.otanim): the file reads back as written, frames ease into each other,
    /// loops wrap and one-shots hold, the Don's motion picks the clip, and a downloaded .otanim
    /// puchichara is told apart from a two-frame picture by its bytes.
    /// </summary>
    public sealed class OtanimTests
    {
        static Otanim Fixture() => Otanim.Parse(OtanimFixture.Build(
            OtanimFixture.Make("idle", true, 10, 0, 50, 100),
            OtanimFixture.Make("gogo", false, 4, 0, 100)));

        [Test]
        public void AFileReadsBackAsWritten()
        {
            var file = Fixture();
            Assert.That(file.Name, Is.EqualTo("fixture"));
            Assert.That(file.Premultiplied, Is.False);
            Assert.That(file.View, Is.EqualTo(Rect.MinMaxRect(-10, -10, 210, 110)));
            Assert.That(file.Parts.Length, Is.EqualTo(1));
            Assert.That(file.Parts[0].Indices, Is.EqualTo(new[] { 0, 1, 2, 2, 3, 0 }));
            Assert.That(file.Parts[0].UVs[1], Is.EqualTo(new Vector2(0, 0)));
            Assert.That(file.Clips.Length, Is.EqualTo(2));
            var idle = file.Find("idle");
            Assert.That(idle.Loop, Is.True);
            Assert.That(idle.Frames.Length, Is.EqualTo(3));
            // Frames after the first are stored as changes; they read back whole.
            Assert.That(idle.At(idle.Frames[2].Draws[0].Offset), Is.EqualTo(100f));
            Assert.That(idle.At(idle.Frames[2].Draws[0].Offset + 5), Is.EqualTo(100f));
            Assert.That(idle.Duration, Is.EqualTo(0.3f).Within(1e-6));
            Assert.That(file.Find("gogo").Duration, Is.EqualTo(0.25f).Within(1e-6));
        }

        /// <summary>The longest stage animations draw a few hundred thousand shapes over and over.</summary>
        [Test]
        public void AShapeDrawnAgainIsKeptOnce()
        {
            var clip = Otanim.Parse(OtanimFixture.Build(OtanimFixture.Make("idle", true, 10, 0, 50, 0, 50, 50))).Find("idle");
            int[] at = clip.Frames.Select(frame => frame.Draws[0].Offset).ToArray();
            Assert.That(at, Is.EqualTo(new[] { at[0], at[1], at[0], at[1], at[1] }));
            Assert.That(at[1], Is.Not.EqualTo(at[0]));
            Assert.That(clip.Points.Length, Is.EqualTo(16), "two squares of four corners");
            Assert.That(clip.Frames.Select(frame => clip.At(frame.Draws[0].Offset)), Is.EqualTo(new[] { 0f, 50f, 0f, 50f, 50f }));
        }

        /// <summary>A clip is read as it is inflated, a piece at a time, and its shapes outgrow what they were first given.</summary>
        [Test]
        public void ALongClipReadsBackWhole()
        {
            // 1500 places, each drawn eight times: 300 KB inflated.
            float[] lefts = Enumerable.Range(0, 12000).Select(i => i % 1500 - 700f).ToArray();
            var clip = Otanim.Parse(OtanimFixture.Build(OtanimFixture.Make("idle", true, 60, lefts))).Find("idle");
            Assert.That(clip.Frames.Select(frame => clip.At(frame.Draws[0].Offset)), Is.EqualTo(lefts));
            Assert.That(clip.Frames.Select(frame => clip.At(frame.Draws[0].Offset + 4)), Is.EqualTo(lefts.Select(left => left + 100)));
            Assert.That(clip.Points.Length, Is.EqualTo(1500 * 8));
        }

        /// <summary>
        /// SongSelectSavedLayoutTests copies a scene whose plates are drawn: the copy of a shown view
        /// must still build its meshes (it logged "Failed setting triangles" when the indices were
        /// copied without their vertices).
        /// </summary>
        [Test]
        public void ACopyOfAShownViewDrawsNothingUntilItIsShown()
        {
            var canvas = new GameObject("Canvas", typeof(Canvas));
            OtanimAsset asset = null;
            try
            {
                asset = OtanimAsset.FromBytes(OtanimFixture.Build(OtanimFixture.Make("idle", true, 10, 0, 50)), "fixture");
                var go = new GameObject("View", typeof(RectTransform), typeof(OtanimView));
                go.transform.SetParent(canvas.transform, false);
                var view = go.GetComponent<OtanimView>();
                view.Use(asset, "idle");
                view.Show(0);
                Canvas.ForceUpdateCanvases();

                // An error logged while the copy's meshes are built fails the test.
                var copy = Object.Instantiate(go, canvas.transform);
                Canvas.ForceUpdateCanvases();
                copy.GetComponent<OtanimView>().Show(0);
                Canvas.ForceUpdateCanvases();
                Assert.That(copy.GetComponent<OtanimView>().RunCount, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(canvas);
                if (asset != null) { Object.DestroyImmediate(asset.texture); Object.DestroyImmediate(asset); }
            }
        }

        [Test]
        public void MovingTheMeshOnlyRefreshesMaterialWhenItsPictureOrBlendChanges()
        {
            var canvas = new GameObject("Canvas", typeof(Canvas));
            var bytes = OtanimFixture.Build(OtanimFixture.Make("idle", true, 10, 0, 50));
            var a = OtanimAsset.FromBytes(bytes, "a");
            var b = OtanimAsset.FromBytes(bytes, "b");
            try
            {
                var go = new GameObject("View", typeof(RectTransform), typeof(OtanimView));
                go.transform.SetParent(canvas.transform, false);
                var view = go.GetComponent<OtanimView>();
                view.Use(a, "idle");
                view.Show(0);
                Canvas.ForceUpdateCanvases();
                var run = go.GetComponentInChildren<UnityEngine.UI.Graphic>();
                int materials = 0, meshes = 0;
                run.RegisterDirtyMaterialCallback(() => materials++);
                run.RegisterDirtyVerticesCallback(() => meshes++);
                view.Show(0.05, 0.5f);
                Assert.That(meshes, Is.Positive);
                Assert.That(materials, Is.Zero);

                b.File.Premultiplied = true;
                view.Use(b, "idle");
                view.Show(0);
                Assert.That(materials, Is.Positive);
                Assert.That(run.mainTexture, Is.SameAs(b.texture));
                Assert.That(run.material.GetFloat("_Premultiplied"), Is.EqualTo(1f));
                var normal = run.material;
                materials = 0;
                b.File.Parts[0].Blend = Otanim.Blend.Screen;
                view.Show(0);
                Assert.That(materials, Is.Positive);
                Assert.That(run.material, Is.Not.SameAs(normal));
                view.Show(0, 0);
                Assert.That(run.gameObject.activeSelf, Is.False);
                view.Use(a, "idle");
                view.Show(0);
                Assert.That(run.gameObject.activeSelf, Is.True);
                Assert.That(run.material, Is.SameAs(normal));
                Assert.That(normal.GetFloat("_Premultiplied"), Is.Zero);
                Assert.That(run.mainTexture, Is.SameAs(a.texture));
            }
            finally
            {
                Object.DestroyImmediate(canvas);
                Object.DestroyImmediate(a.texture);
                Object.DestroyImmediate(b.texture);
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
            }
        }

        [Test]
        public void AStillPictureKeepsItsMeshUntilItsAppearanceChanges()
        {
            var canvas = new GameObject("Canvas", typeof(Canvas));
            var asset = OtanimAsset.FromBytes(OtanimFixture.Build(
                OtanimFixture.Make("still", true, 10, 0), OtanimFixture.Make("moving", true, 10, 0, 50)), "footer");
            try
            {
                var go = new GameObject("View", typeof(RectTransform), typeof(OtanimView));
                go.transform.SetParent(canvas.transform, false);
                var view = go.GetComponent<OtanimView>();
                view.Use(asset, "still");
                view.Show(0);
                Canvas.ForceUpdateCanvases();
                var run = go.GetComponentInChildren<UnityEngine.UI.Graphic>();
                int changes = 0;
                run.RegisterDirtyVerticesCallback(() => changes++);
                view.Show(0.04);
                Assert.That(changes, Is.Zero);
                view.Show(0.05, 0.5f);
                Assert.That(changes, Is.Positive);
                changes = 0;
                view.Show(0.06, 0.5f, 0.6f);
                Assert.That(changes, Is.Positive);
                ((RectTransform)go.transform).sizeDelta += new Vector2(25, 10);
                changes = 0;
                view.Show(0.07, 0.5f, 0.6f);
                Assert.That(changes, Is.Positive);
                view.Show(asset.File.Find("moving"), 0.05);
                changes = 0;
                view.Show(0.08, 0.5f, 0.6f);
                Assert.That(changes, Is.Positive);
                view.Show(0, 0);
                view.Show(0.09);
                Assert.That(run.gameObject.activeSelf, Is.True);
                changes = 0;
                view.Use(asset, "still");
                view.Show(0.1);
                Assert.That(changes, Is.Positive);
            }
            finally
            {
                Object.DestroyImmediate(canvas);
                Object.DestroyImmediate(asset.texture);
                Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void SomethingElseIsNotAnOtanim()
        {
            Assert.That(Otanim.IsOtanim(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }), Is.False);
            Assert.Throws<InvalidDataException>(() => Otanim.Parse(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
            var bytes = OtanimFixture.Build(OtanimFixture.Make("idle", true, 10, 0));
            Assert.Throws<InvalidDataException>(() => Otanim.Parse(System.MemoryExtensions.AsSpan(bytes, 0, bytes.Length - 40).ToArray()), "a file cut short");
            bytes[4] = 9;
            Assert.Throws<InvalidDataException>(() => Otanim.Parse(bytes), "a later version");
        }

        [Test]
        public void LoopsWrapAndOneShotsHold()
        {
            var file = Fixture();
            Otanim.FrameAt(file.Find("idle"), 0.25, out int f, out int next, out float t);
            Assert.That((f, next), Is.EqualTo((2, 0)));
            Assert.That(t, Is.EqualTo(0.5f).Within(1e-4));
            Otanim.FrameAt(file.Find("idle"), 0.35, out f, out next, out _);
            Assert.That((f, next), Is.EqualTo((0, 1)), "past the end it starts over");
            Otanim.FrameAt(file.Find("gogo"), 5, out f, out next, out t);
            Assert.That((f, next, t), Is.EqualTo((1, -1, 0f)), "a one-shot holds its last frame");
        }

        [Test]
        public void AnIntroPlaysOnceThenTheRestLoops()
        {
            var clip = OtanimFixture.Make("gogo", true, 10, 0, 10, 20, 30, 40);
            clip.LoopStart = 2;
            var file = Otanim.Parse(OtanimFixture.Build(clip));
            var c = file.Find("gogo");
            Assert.That(c.LoopStart, Is.EqualTo(2));
            Otanim.FrameAt(c, 0.15, out int f, out int next, out _);
            Assert.That((f, next), Is.EqualTo((1, 2)), "the intro the first time");
            Otanim.FrameAt(c, 0.45, out f, out next, out _);
            Assert.That((f, next), Is.EqualTo((4, 2)), "the last frame eases back to the loop's start, not the intro's");
            Otanim.FrameAt(c, 0.55, out f, out _, out _);
            Assert.That(f, Is.EqualTo(2), "past the end it goes on from the loop's start");
            Otanim.FrameAt(c, 0.85, out f, out _, out _);
            Assert.That(f, Is.EqualTo(2), "and never back into the intro");

            var bad = OtanimFixture.Make("x", false, 10, 0, 10);
            bad.LoopStart = 1;
            Assert.Throws<InvalidDataException>(() => Otanim.Parse(OtanimFixture.Build(bad)), "a one-shot has no loop start");
        }

        /// <summary>The vertices of a clip drawn white at a time; the fixture's clips draw one quad.</summary>
        static List<UIVertex> Sample(Otanim file, string clip, double seconds, Rect box, bool mirror = false)
        {
            var vertices = new List<UIVertex>();
            var indices = new List<int>();
            file.Sample(file.Find(clip), seconds, box, mirror, new Color32(255, 255, 255, 255), vertices, indices);
            Assert.That(indices, Is.EqualTo(new[] { 0, 1, 2, 2, 3, 0 }));
            return vertices;
        }

        [Test]
        public void FramesEaseAndFitTheBox()
        {
            var file = Fixture();
            // The view (220 × 120 units) fits 440 × 240 at twice the size, centred.
            var box = new Rect(-220, -120, 440, 240);
            var v = Sample(file, "idle", 0, box);
            Assert.That(v[0].position.x, Is.EqualTo(-200f).Within(1e-3));
            Assert.That(v[0].position.y, Is.EqualTo(-100f).Within(1e-3));
            Assert.That(v[2].position.x, Is.EqualTo(0f).Within(1e-3));
            Assert.That(v[2].position.y, Is.EqualTo(100f).Within(1e-3));
            // A quarter of the way to the next frame (50 units on): 12.5 units, 25 in the box.
            v = Sample(file, "idle", 0.025, box);
            Assert.That(v[0].position.x, Is.EqualTo(-175f).Within(1e-2));
            // Mirrored about the box's middle.
            v = Sample(file, "idle", 0, box, true);
            Assert.That(v[0].position.x, Is.EqualTo(200f).Within(1e-3));
            // The texture's top (v 0 in the file) is Unity's v 1.
            Assert.That(v[1].uv0.y, Is.EqualTo(1f).Within(1e-4));
        }

        /// <summary>
        /// Sample as it was first written, kept here as what it must go on giving: every draw looks
        /// through the next frame for the first draw of its part, and adds its vertices one at a time.
        /// </summary>
        static void PlainSample(Otanim file, Otanim.Clip clip, double seconds, Rect box, bool mirror, Color32 tint,
            List<UIVertex> vertices, List<int> indices, int first, int count)
        {
            Otanim.FrameAt(clip, seconds, out int f, out int nf, out float t);
            var frame = clip.Frames[f];
            var next = nf >= 0 && t > 0 ? clip.Frames[nf] : null;
            float scale = Mathf.Min(box.width / file.View.width, box.height / file.View.height);
            float ox = box.center.x - file.View.center.x * scale;
            float oy = box.center.y - file.View.center.y * scale;
            float cx = box.center.x;
            int end = (int)System.Math.Min(frame.Draws.Length, (long)first + count);
            for (int n = first; n < end; n++)
            {
                var draw = frame.Draws[n];
                var part = file.Parts[draw.Part];
                int nextOffset = -1;
                Color32 nextColor = draw.Color;
                if (next != null)
                    foreach (var d in next.Draws)
                        if (d.Part == draw.Part) { nextOffset = d.Offset; nextColor = d.Color; break; }
                var c = nextOffset >= 0 ? Color32.Lerp(draw.Color, nextColor, t) : draw.Color;
                c = new Color32((byte)(c.r * tint.r / 255), (byte)(c.g * tint.g / 255), (byte)(c.b * tint.b / 255), (byte)(c.a * tint.a / 255));
                int start = vertices.Count;
                float uShift = part.Blend == Otanim.Blend.Additive ? 2f : 0f;
                for (int i = 0; i < part.UVs.Length; i++)
                {
                    float x = clip.At(draw.Offset + 2 * i), y = clip.At(draw.Offset + 2 * i + 1);
                    if (nextOffset >= 0)
                    {
                        x += (clip.At(nextOffset + 2 * i) - x) * t;
                        y += (clip.At(nextOffset + 2 * i + 1) - y) * t;
                    }
                    x = ox + x * scale;
                    if (mirror) x = 2 * cx - x;
                    var uv = part.UVs[i];
                    vertices.Add(new UIVertex { position = new Vector3(x, oy + y * scale), color = c, uv0 = new Vector4(uv.x + uShift, 1 - uv.y) });
                }
                foreach (int i in part.Indices) indices.Add(start + i);
            }
        }

        /// <summary>
        /// A file no artist would draw: parts of three to five corners in every blend, frames that
        /// draw a part several times, in another order than the frame before, or not at all, shapes
        /// drawn again, and a frame that draws nothing.
        /// </summary>
        static Otanim Jumble(int seed)
        {
            var random = new System.Random(seed);
            var parts = new Otanim.Part[6];
            for (int p = 0; p < parts.Length; p++)
            {
                int corners = 3 + p % 3;
                parts[p] = new Otanim.Part
                {
                    Name = "part" + p,
                    Blend = (Otanim.Blend)(p % 4),
                    UVs = Enumerable.Range(0, corners).Select(_ => new Vector2((float)random.NextDouble(), (float)random.NextDouble())).ToArray(),
                    Indices = Enumerable.Range(1, corners - 2).SelectMany(i => new[] { 0, i, i + 1 }).ToArray(),
                };
            }
            Otanim.Clip Clip(string name, bool loop, int loopStart)
            {
                var points = new List<short>();
                var shapes = new List<int>[parts.Length];
                var frames = new Otanim.Frame[9];
                for (int f = 0; f < frames.Length; f++)
                {
                    var draws = new Otanim.Draw[f == 4 ? 0 : random.Next(1, 12)];
                    for (int n = 0; n < draws.Length; n++)
                    {
                        int p = random.Next(parts.Length);
                        shapes[p] ??= new List<int>();
                        int offset;
                        if (shapes[p].Count > 0 && random.Next(3) == 0) offset = shapes[p][random.Next(shapes[p].Count)];
                        else
                        {
                            offset = points.Count;
                            shapes[p].Add(offset);
                            for (int i = 0; i < 2 * parts[p].UVs.Length; i++) points.Add((short)random.Next(-3000, 3000));
                        }
                        draws[n] = new Otanim.Draw
                        {
                            Part = p,
                            Offset = offset,
                            Color = new Color32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)),
                        };
                    }
                    frames[f] = new Otanim.Frame { Draws = draws };
                }
                return new Otanim.Clip { Name = name, Fps = 10, Loop = loop, LoopStart = loopStart, Frames = frames, Points = points.ToArray(), Unit = OtanimFixture.Unit };
            }
            return new Otanim
            {
                Name = "jumble",
                View = Rect.MinMaxRect(-190, -60, 190, 190),
                Unit = OtanimFixture.Unit,
                Parts = parts,
                Clips = new[] { Clip("loop", true, 2), Clip("once", false, 0) },
            };
        }

        /// <summary>
        /// A sample gives the vertices, colours, texture coordinates and triangles the plain reading
        /// of its two frames gives, to the bit: for the stage's own files and for a jumble of
        /// repeated, reordered and missing parts; whole or as the runs a view draws; mirrored, tinted,
        /// and added after what the lists already hold.
        /// </summary>
        [Test]
        public void ASampleIsThePlainReadingOfItsFrames()
        {
            var files = Resources.LoadAll<OtanimAsset>("Stage").Select(asset => asset.File).ToList();
            Assert.That(files.Count, Is.GreaterThan(10), "The stage's own files are in Resources/Stage.");
            files.Add(Jumble(1));
            files.Add(Jumble(2));
            var box = new Rect(-900, -100, 1920, 276);
            var tints = new[] { new Color32(255, 255, 255, 255), new Color32(140, 140, 140, 90) };
            var vertices = new List<UIVertex>();
            var indices = new List<int>();
            var plainVertices = new List<UIVertex>();
            var plainIndices = new List<int>();
            int samples = 0;
            foreach (var file in files)
                foreach (var clip in file.Clips)
                {
                    // Every frame of a short clip, some two hundred of a long one; on a frame, and between two.
                    int stride = System.Math.Max(1, clip.Frames.Length / 200);
                    for (int f = 0; f < clip.Frames.Length; f += stride)
                        foreach (double into in new[] { 0, 0.37 })
                        {
                            double seconds = (f + into) / clip.Fps;
                            bool mirror = samples % 3 == 1;
                            var tint = tints[samples % 2];
                            int draws = clip.Frames[f].Draws.Length, cut = samples % 4 == 0 ? draws / 2 : draws;
                            vertices.Clear(); indices.Clear(); plainVertices.Clear(); plainIndices.Clear();
                            file.Sample(clip, seconds, box, mirror, tint, vertices, indices, 0, cut);
                            file.Sample(clip, seconds, box, mirror, tint, vertices, indices, cut);
                            PlainSample(file, clip, seconds, box, mirror, tint, plainVertices, plainIndices, 0, cut);
                            PlainSample(file, clip, seconds, box, mirror, tint, plainVertices, plainIndices, cut, int.MaxValue);
                            samples++;
                            string where = $"{file.Name} {clip.Name} at frame {f} + {into}";
                            if (!indices.SequenceEqual(plainIndices)) Assert.Fail($"{where}: the triangles differ.");
                            if (vertices.Count != plainVertices.Count) Assert.Fail($"{where}: {vertices.Count} vertices, not {plainVertices.Count}.");
                            for (int i = 0; i < vertices.Count; i++)
                            {
                                UIVertex a = vertices[i], b = plainVertices[i];
                                // Equals compares the numbers themselves; == on vectors lets close ones pass.
                                bool same = a.position.Equals(b.position) && a.uv0.Equals(b.uv0) && a.normal.Equals(b.normal) && a.tangent.Equals(b.tangent)
                                    && a.uv1.Equals(b.uv1) && a.uv2.Equals(b.uv2) && a.uv3.Equals(b.uv3)
                                    && a.color.r == b.color.r && a.color.g == b.color.g && a.color.b == b.color.b && a.color.a == b.color.a;
                                if (!same)
                                    Assert.Fail($"{where}: vertex {i} is {a.position} {a.color} {a.uv0}, not {b.position} {b.color} {b.uv0}.");
                            }
                        }
                }
            Assert.That(samples, Is.GreaterThan(1000));
        }

        [Test]
        public void TheDonsMotionPicksTheClip()
        {
            var go = new GameObject("puchi", typeof(RectTransform), typeof(CanvasRenderer), typeof(PuchiAnimGraphic));
            try
            {
                var graphic = go.GetComponent<PuchiAnimGraphic>();
                var file = Fixture();
                graphic.Show(file, null);
                Assert.That(graphic.PickClip(DonAnim.Normal).Name, Is.EqualTo("idle"));
                Assert.That(graphic.PickClip(DonAnim.Sabi).Name, Is.EqualTo("gogo"));
                Assert.That(graphic.PickClip(DonAnim.SabiStart + (int)DonAnim.MirrorOffset).Name, Is.EqualTo("gogo"), "a mirrored motion too");
                Assert.That(graphic.PickClip(DonAnim.Miss6Mirror).Name, Is.EqualTo("idle"), "no miss clip: idle");

                graphic.Advance(DonAnim.Normal, 1000);
                graphic.Advance(DonAnim.Normal, 1200);
                Assert.That(graphic.ClipName, Is.EqualTo("idle"));
                Assert.That(graphic.ClipSeconds, Is.EqualTo(0.2).Within(1e-9));
                graphic.Advance(DonAnim.Sabi, 1500);
                Assert.That(graphic.ClipName, Is.EqualTo("gogo"));
                Assert.That(graphic.ClipSeconds, Is.EqualTo(0), "a new clip starts from its beginning");
            }
            finally { Object.DestroyImmediate(go); }
        }

        /// <summary>
        /// Every clip loops; only the resting one is cut; the rest play to the end of their pass (the
        /// Don's one-beat COMBO must not cut the puchichara's reaction). The website's OtanimPlayer
        /// test has the same steps.
        /// </summary>
        [Test]
        public void ClipsLoopAndOnlyTheRestingOneIsCut()
        {
            var happy = OtanimFixture.Make("happy", false, 10, 0, 10, 20, 30, 40);
            var gogo = OtanimFixture.Make("gogo", true, 10, 0, 10, 20, 30, 40, 50);
            gogo.LoopStart = 2;
            var file = Otanim.Parse(OtanimFixture.Build(OtanimFixture.Make("idle", true, 10, 0, 10, 20, 30), happy, gogo));
            var go = new GameObject("puchi", typeof(RectTransform), typeof(CanvasRenderer), typeof(PuchiAnimGraphic));
            try
            {
                var g = go.GetComponent<PuchiAnimGraphic>();
                g.Show(file, null);
                g.Advance(DonAnim.Normal, 0);
                Assert.That(g.ClipName, Is.EqualTo("idle"));
                g.Advance(DonAnim.FullCombo, 150);
                Assert.That((g.ClipName, g.PlaySeconds), Is.EqualTo(("happy", 0.0)), "idle gives way at once");
                g.Advance(DonAnim.Normal, 400);
                Assert.That(g.ClipName, Is.EqualTo("happy"), "the reaction plays on to its end");
                g.Advance(DonAnim.FullCombo, 500);
                Assert.That(g.PlaySeconds, Is.EqualTo(0.35).Within(1e-9), "asked again, it went round");
                g.Advance(DonAnim.FullCombo, 600);
                Assert.That(g.PlaySeconds, Is.EqualTo(0.05).Within(1e-9), "and starts over instead of holding");
                g.Advance(DonAnim.Normal, 950);
                Assert.That(g.ClipName, Is.EqualTo("idle"));
                g.Advance(DonAnim.Sabi, 1000);
                Assert.That(g.ClipName, Is.EqualTo("gogo"));
                g.Advance(DonAnim.Normal, 1300);
                g.Advance(DonAnim.Normal, 1550);
                Assert.That(g.ClipName, Is.EqualTo("gogo"), "GOGO's intro and first loop play out");
                g.Advance(DonAnim.Normal, 1650);
                Assert.That(g.ClipName, Is.EqualTo("idle"));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ADownloadedOtanimPuchiIsAnimated()
        {
            string path = OtanimFixture.WriteFile("puchi9101", OtanimFixture.Build(OtanimFixture.Make("idle", true, 10, 0, 50)));
            DonLibrary.UseFile("puchi", 9101, path);
            var texture = DonLibrary.Puchi(9101);
            Assert.That(texture, Is.Not.Null);
            Assert.That((texture.width, texture.height), Is.EqualTo((4, 4)), "the animation's own texture");
            Assert.That(DonLibrary.PuchiAnim(9101), Is.Not.Null);

            var picture = new Texture2D(4, 8);
            string png = OtanimFixture.WriteFile("puchi9102", picture.EncodeToPNG());
            Object.DestroyImmediate(picture);
            DonLibrary.UseFile("puchi", 9102, png);
            Assert.That(DonLibrary.Puchi(9102), Is.Not.Null);
            Assert.That(DonLibrary.PuchiAnim(9102), Is.Null, "a two-frame picture is not animated");

            var look = DonLook.Default();
            look.puchi = 9101;
            var chara = new Chara3D(look);
            try
            {
                Assert.That(chara.PuchiAnim, Is.Not.Null);
                chara.SetPuchi(9102);
                Assert.That(chara.PuchiAnim, Is.Null);
                Assert.That(chara.PuchiTexture, Is.Not.Null);
            }
            finally { chara.Dispose(); }
        }
    }
}

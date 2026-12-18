using System;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The 3D Don ported from YataiDON: its glb parts and motions load from Resources/Chara, the
    /// motion and face logic follows Chara3D::set_anim/update, and it draws something.
    /// </summary>
    public sealed class Chara3DTests
    {
        /// <summary>
        /// A copy of the built-in costume 0 as a downloaded file would be (Resources/Chara keeps
        /// only the plain Don; the rest come from the public bucket).
        /// </summary>
        internal static string CopyOfPlainDon(string name)
        {
            var asset = Resources.Load<GlbAsset>(DonLibrary.Root + "cos/0");
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OurTaikoDonTests", name + ".glb");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, asset.bytes);
            return path;
        }

        [Test]
        public void ThePlainDonIsBuiltInAndTheRestAreFiles()
        {
            var costume = DonLibrary.Part("cos", 0);
            Assert.That(costume, Is.Not.Null);
            Assert.That(costume.Primitives, Is.Not.Empty);
            Assert.That(costume.JointNames.Length, Is.EqualTo(40));
            Assert.That(costume.JointNames.Count(n => DonLibrary.Motions.Joints.ContainsKey(n)), Is.GreaterThan(30));
            Assert.That(costume.Materials.Count(m => m.Recolor), Is.GreaterThan(0));
            Assert.That(costume.FaceMaterial, Is.GreaterThanOrEqualTo(0));
            Assert.That(DonLibrary.Part("cos", 30), Is.Null, "not built in");
            Assert.That(DonLibrary.Part("head", 0, true), Is.Null, "not built in");
            DonLibrary.UseFile("head", 9001, CopyOfPlainDon("head9001"));
            var head = DonLibrary.Part("head", 9001, true);
            Assert.That(head, Is.Not.Null, "read from its file");
            // A head's face plate is always brought to the standard size, and drawn a third larger.
            var face = head.Primitives.First(p => p.Material == head.FaceMaterial);
            float w = face.Positions.Max(v => v.x) - face.Positions.Min(v => v.x);
            float h = face.Positions.Max(v => v.y) - face.Positions.Min(v => v.y);
            Assert.That(Math.Max(w, h), Is.EqualTo(DonPart.FacePlaneSize * DonPart.FacePlateScale).Within(0.001f));
        }

        [Test]
        public void OneShotReturnsToTheLoopItInterrupted()
        {
            var chara = new Chara3D(DonLook.Default());
            try
            {
                chara.Bpm = 600;
                chara.SetAnim(DonAnim.Sabi);
                chara.SetAnim(DonAnim.Combo);
                Assert.That(chara.Anim, Is.EqualTo(DonAnim.Combo));
                for (double ms = 1; ms < 5000 && chara.Anim == DonAnim.Combo; ms += 1) chara.Update(ms);
                Assert.That(chara.Anim, Is.EqualTo(DonAnim.Sabi));
            }
            finally { chara.Dispose(); }
        }

        [Test]
        public void AnimatedPuchiKeepsPaceWithTheDonsTempo()
        {
            var chara = new Chara3D(DonLook.Default());
            try
            {
                chara.Bpm = Chara3D.PuchiAnimBpm;
                chara.Update(1000);
                chara.Update(2000);
                Assert.That(chara.PuchiAnimMs, Is.EqualTo(1000).Within(1e-6), "at its tempo, as authored");
                chara.Bpm = Chara3D.PuchiAnimBpm * 2;
                chara.Update(2500);
                Assert.That(chara.PuchiAnimMs, Is.EqualTo(2000).Within(1e-6), "twice the tempo, twice as fast");
                chara.Bpm = Chara3D.PuchiAnimBpm / 2;
                chara.Update(1500);
                Assert.That(chara.PuchiAnimMs, Is.EqualTo(2000).Within(1e-6), "never backwards");
                chara.Update(2500);
                Assert.That(chara.PuchiAnimMs, Is.EqualTo(2500).Within(1e-6), "half the tempo, half as fast, from where it was");
                Assert.That(chara.PuchiMs, Is.EqualTo(2500), "the two-frame picture keeps the plain clock");
            }
            finally { chara.Dispose(); }
        }

        [Test]
        public void MirroredDonUsesTheMirrorMotions()
        {
            var chara = new Chara3D(DonLook.Default(1), mirror: true);
            try
            {
                chara.SetAnim(DonAnim.Normal);
                Assert.That((int)chara.Anim, Is.EqualTo((int)DonAnim.Normal + (int)DonAnim.MirrorOffset));
                chara.SetAnim(DonAnim.Miss);
                Assert.That(chara.Anim, Is.EqualTo(DonAnim.MissMirror));
                chara.SetMirror(false);
                Assert.That(chara.Anim, Is.EqualTo(DonAnim.Miss));
            }
            finally { chara.Dispose(); }
        }

        /// <summary>
        /// YataiDON two_player_of: a later motion with a 2P version plays that on a mirrored Don,
        /// the others their turned copy; either way it is the motion that was asked for.
        /// </summary>
        [Test]
        public void MirroredDonPlaysTheTwoPlayerMotions()
        {
            Assert.That(DonLibrary.Motions.Count, Is.EqualTo(168));
            Assert.That(DonLibrary.Motions.Names[(int)DonAnim.Kusu1PIn], Is.EqualTo("don_kusu1P_in"));
            Assert.That(DonLibrary.Motions.Names[(int)DonAnim.ExtraMirrorStart], Does.EndWith("_mirror"));
            var chara = new Chara3D(DonLook.Default(1), mirror: true);
            try
            {
                chara.SetAnim(DonAnim.Kusu1PIn);
                Assert.That(chara.Anim, Is.EqualTo(DonAnim.Kusu2PIn));
                Assert.That(chara.Requested, Is.EqualTo(DonAnim.Kusu1PIn));
                chara.SetAnim(DonAnim.ResultClear);
                Assert.That((int)chara.Anim, Is.EqualTo((int)DonAnim.ExtraMirrorStart + DonAnim.ResultClear - DonAnim.ExtraStart));
                Assert.That(Chara3D.BaseOf(chara.Anim), Is.EqualTo(DonAnim.ResultClear));
                chara.SetMirror(false);
                Assert.That(chara.Anim, Is.EqualTo(DonAnim.ResultClear));
            }
            finally { chara.Dispose(); }
        }

        /// <summary>
        /// The motions a play calls for are baked when its Don asks for them ahead (Prepare),
        /// whichever copy of each this Don plays: the frame that first plays one does not stop to
        /// bake it (the first clear of a play took 5 ms for its two).
        /// </summary>
        [Test]
        public void APreparedMotionIsBakedBeforeItPlays()
        {
            var motions = DonLibrary.Motions;
            foreach (bool mirror in new[] { false, true })
            {
                var chara = new Chara3D(DonLook.Default(1), mirror);
                try
                {
                    chara.Prepare(DonLaneDriver.PlayAnims);
                    var baked = Enumerable.Range(0, motions.Count).Where(motions.IsBaked).ToHashSet();
                    foreach (var anim in DonLaneDriver.PlayAnims)
                    {
                        chara.SetAnim(anim);
                        Assert.That(baked, Does.Contain((int)chara.Anim), $"{anim}{(mirror ? ", mirrored" : "")}");
                    }
                }
                finally { chara.Dispose(); }
            }
        }

        /// <summary>
        /// YataiDON Chara3D::update: a loop of the first motions follows the chart's beat while it
        /// moves on (DON_NORMAL over four beats), whatever the clock does.
        /// </summary>
        [Test]
        public void ALoopFollowsTheChartBeat()
        {
            var chara = new Chara3D(DonLook.Default());
            try
            {
                chara.Bpm = 120;
                chara.SetAnim(DonAnim.Normal);
                int loopFrames = DonLibrary.Motions.FrameCounts[(int)DonAnim.Normal] - 1;
                var frame = typeof(Chara3D).GetField("animFrame", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                chara.SetBeat(0);
                chara.SetBeat(5); // a beat into the second loop
                chara.Update(10);
                Assert.That((int)frame.GetValue(chara), Is.EqualTo(loopFrames / 4));
                chara.SetBeat(7);
                chara.Update(11);
                Assert.That((int)frame.GetValue(chara), Is.EqualTo(loopFrames * 3 / 4));
            }
            finally { chara.Dispose(); }
        }

        /// <summary>
        /// A one-shot lasts its beat however rarely it is updated: missed frames are caught up, and
        /// a motion just started (its clock from long ago) begins with one frame, not a burst.
        /// </summary>
        [Test]
        public void AOneShotLastsABeatAtAnyFrameRate()
        {
            var chara = new Chara3D(DonLook.Default());
            try
            {
                chara.Bpm = 150; // a beat is 400 ms
                chara.SetAnim(DonAnim.Sabi);
                chara.SetAnim(DonAnim.Combo);
                double start = 100000, ms = start;
                for (; ms < start + 2000 && chara.Anim == DonAnim.Combo; ms += 33) chara.Update(ms);
                Assert.That(chara.Anim, Is.EqualTo(DonAnim.Sabi));
                Assert.That(ms - start, Is.EqualTo(400).Within(50));
            }
            finally { chara.Dispose(); }
        }

        /// <summary>
        /// The later motions play at the 60 frames a second they were made at, whatever the tempo;
        /// the ones that end a screen stay on their last frame.
        /// </summary>
        [Test]
        public void LaterMotionsKeepTheirOwnSpeed()
        {
            foreach (float bpm in new[] { 60f, 600f })
            {
                var chara = new Chara3D(DonLook.Default());
                try
                {
                    chara.Bpm = bpm;
                    chara.SetAnim(DonAnim.Kusu1PNoBeat);
                    chara.SetAnim(DonAnim.Kusu1PIn);
                    double length = (DonLibrary.Motions.FrameCounts[(int)DonAnim.Kusu1PIn] - 1) * 1000.0 / DonMotions.FrameRate;
                    double ms = 0;
                    for (; ms < 5000 && chara.Anim == DonAnim.Kusu1PIn; ms += 1) chara.Update(ms);
                    Assert.That(chara.Anim, Is.EqualTo(DonAnim.Kusu1PNoBeat), $"at {bpm} BPM");
                    Assert.That(ms, Is.EqualTo(length).Within(length * 0.15), $"at {bpm} BPM");

                    chara.SetAnim(DonAnim.Select1POut);
                    for (ms = 0; ms < 5000; ms += 16) chara.Update(ms);
                    Assert.That(chara.Anim, Is.EqualTo(DonAnim.Select1POut), "it holds its last frame");
                }
                finally { chara.Dispose(); }
            }
        }

        /// <summary>YataiDON read_glb_faces: each motion carries its faces on the EXTRA joint, frame by frame.</summary>
        [Test]
        public void AMotionChangesTheFaceAsItPlays()
        {
            var chara = new Chara3D(DonLook.Default());
            try
            {
                chara.Bpm = 120;
                chara.SetAnim(DonAnim.Sabi);
                chara.SetAnim(DonAnim.Combo);
                Assert.That(chara.Face, Is.EqualTo(4));
                var seen = new System.Collections.Generic.HashSet<int> { chara.Face };
                for (double ms = 1; ms < 2000 && chara.Anim == DonAnim.Combo; ms += 1)
                {
                    chara.Update(ms);
                    if (chara.Anim == DonAnim.Combo) seen.Add(chara.Face);
                }
                Assert.That(seen, Is.EquivalentTo(new[] { 0, 4, 7 }));
                chara.SetAnim(DonAnim.BalloonFailure);
                Assert.That(chara.Face, Is.EqualTo(11));
                Assert.That(chara.IsBalloonResult, Is.True);
            }
            finally { chara.Dispose(); }
        }

        /// <summary>The revive motions show one face all through.</summary>
        [Test]
        public void FukkatuHoldsTheReviveFace()
        {
            var chara = new Chara3D(DonLook.Default());
            try
            {
                chara.SetAnim(DonAnim.FukkatuLoop);
                Assert.That(chara.Face, Is.EqualTo(8));
            }
            finally { chara.Dispose(); }
        }

        [Test]
        public void IdlePartsAreFreedBeyondAFew()
        {
            var worn = new Chara3D(DonLook.Default());
            try
            {
                for (int i = 1; i <= 14; i++)
                {
                    DonLibrary.UseFile("cos", 9100 + i, CopyOfPlainDon("cos" + (9100 + i)));
                    var look = DonLook.Default(); look.cos = 9100 + i;
                    new Chara3D(look).Dispose();
                }
                Assert.That(DonLibrary.CachedParts, Is.LessThanOrEqualTo(DonLibrary.IdlePartsKept + 1));
                Assert.That(worn.IsEmpty, Is.False);
            }
            finally { worn.Dispose(); }
        }

        /// <summary>
        /// The Editor keeps statics between Play sessions and destroys the textures a session made
        /// when it stops: a Don made after that must not wear a cached part's destroyed images (it
        /// came out white, its colour textures missing).
        /// </summary>
        [Test]
        public void ADonAfterItsCachedTexturesWereDestroyedStillHasItsColours()
        {
            var first = new Chara3D(DonLook.Default());
            first.Dispose();
            foreach (var image in DonLibrary.Part("cos", 0).Images)
                if (image != null) UnityEngine.Object.DestroyImmediate(image);
            var again = new Chara3D(DonLook.Default());
            try
            {
                var parts = (System.Collections.IList)typeof(Chara3D)
                    .GetField("parts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(again);
                var materials = (Material[])parts[0].GetType().GetField("Materials").GetValue(parts[0]);
                Assert.That(materials.All(m => m.mainTexture != null), Is.True, "every material has its texture");
            }
            finally { again.Dispose(); }
        }

        [Test]
        public void PuchiLoads()
        {
            Assert.That(DonLibrary.Puchi(0), Is.Null);
            Assert.That(DonLibrary.Puchi(9001), Is.Null, "not downloaded");
            var picture = new Texture2D(4, 8);
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OurTaikoDonTests", "puchi9001.png");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, picture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(picture);
            DonLibrary.UseFile("puchi", 9001, path);
            Assert.That(DonLibrary.Puchi(9001), Is.Not.Null);
            Assert.That(DonLibrary.FaceCount, Is.EqualTo(12));
        }

        /// <summary>The face plate as drawn (posed): the largest side of its box.</summary>
        static float FacePlateSize(Chara3D chara)
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var parts = (System.Collections.IList)typeof(Chara3D).GetField("parts", flags).GetValue(chara);
            var part = parts[0];
            var data = (DonPart)part.GetType().GetField("Data").GetValue(part);
            var meshes = (Mesh[])part.GetType().GetField("Meshes").GetValue(part);
            int p = data.Primitives.FindIndex(prim => prim.Material == data.FaceMaterial);
            var bounds = meshes[p].vertices;
            Vector3 min = bounds[0], max = bounds[0];
            foreach (var v in bounds) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
            return Math.Max(max.x - min.x, Math.Max(max.y - min.y, max.z - min.z));
        }

        /// <summary>
        /// YataiDON set_paint: makeup swaps the face sheet on the same plate (every face is drawn on
        /// a plate a third larger); 0 brings back the plain face; makeup not downloaded changes nothing.
        /// </summary>
        [Test]
        public void MakeupSwapsTheFaceSheet()
        {
            var sheet = new Texture2D(16, 16 * 12);
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OurTaikoDonTests", "paint9001.png");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, sheet.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(sheet);
            Assert.That(DonLibrary.Paint(0), Is.Null);
            Assert.That(DonLibrary.Paint(9001), Is.Null, "not downloaded");
            DonLibrary.UseFile("paint", 9001, path);

            var chara = new Chara3D(DonLook.Default());
            try
            {
                chara.SetAnim(DonAnim.Sabi);
                chara.SetAnimProgress(0.3f);
                float plain = FacePlateSize(chara);
                int face = chara.Face;
                chara.SetPaint(9002);
                Assert.That(chara.PaintIndex, Is.EqualTo(0), "not downloaded: unchanged");
                chara.SetPaint(9001);
                Assert.That(chara.PaintIndex, Is.EqualTo(9001));
                Assert.That(chara.FaceSheet, Is.SameAs(DonLibrary.Paint(9001)));
                Assert.That(chara.Face, Is.EqualTo(face), "the face of the sheet stays");
                Assert.That(FacePlateSize(chara), Is.EqualTo(plain).Within(plain * 0.01f), "the same plate");
                chara.SetPaint(0);
                Assert.That(chara.FaceSheet, Is.SameAs(DonLibrary.FaceSheet));
                Assert.That(FacePlateSize(chara), Is.EqualTo(plain).Within(plain * 0.01f));
            }
            finally { chara.Dispose(); }

            var look = DonLook.Default(); look.paint = 9001;
            var dressed = new Chara3D(look);
            try { Assert.That(dressed.PaintIndex, Is.EqualTo(9001), "a look's makeup is worn from the start"); }
            finally { dressed.Dispose(); }
        }

        [Test]
        public void DrawsAnOutlinedDon()
        {
            var shot = new Editor.DonPreview.Shot("t", DonLook.Default(), DonAnim.Normal);
            var picture = Editor.DonPreview.Render(shot, 320, 400, 0.5f, 0.15f);
            try
            {
                var pixels = picture.GetPixels32();
                var back = pixels[0]; // the corner: the grey the Don was put on
                int grey = pixels.Count(p => p.r == back.r && p.g == back.g && p.b == back.b);
                int dark = pixels.Count(p => p.r < 30 && p.g < 30 && p.b < 30);
                int red = pixels.Count(p => p.r > 200 && p.g < 110 && p.b < 90);
                Assert.That(grey, Is.LessThan(pixels.Length), "nothing drawn");
                Assert.That(dark, Is.GreaterThan(200), "no outline");
                Assert.That(red, Is.GreaterThan(200), "no red face colour");
            }
            finally { UnityEngine.Object.DestroyImmediate(picture); }
        }

        /// <summary>
        /// The canvas draws only the part of the Don's area the Don is in (DonView.ShownPart), since
        /// the rim pass costs twenty texture reads a pixel: in every motion that part must hold all
        /// of the Don and its rim, and be a small share of the 640 × 640 a lane gives it.
        /// </summary>
        [Test]
        public void TheShownPartOfItsAreaHoldsTheWholeDonInEveryMotion()
        {
            const int Width = 640, Height = 640;
            var options = new Editor.DonPreview.Options { Screen = 0, Supersample = 1, Msaa = 1, Footprint = true };
            foreach (bool mirror in new[] { false, true })
            {
                var chara = new Chara3D(DonLook.Default(), mirror, useSkinPose: true);
                try
                {
                    chara.SetFrozen(true);
                    float largest = 0;
                    // The first 26 motions, and the later ones play uses (the kusudama's).
                    var played = Enumerable.Range(0, (int)DonAnim.MirrorOffset)
                        .Concat(Enumerable.Range((int)DonAnim.Kusu1PFailure, 4));
                    foreach (int anim in played)
                    foreach (float progress in new[] { 0f, 0.3f, 0.6f, 0.9f })
                    {
                        chara.SetAnim((DonAnim)anim);
                        chara.SetAnimProgress(progress);
                        var picture = Editor.DonPreview.Render(chara, Width, Height, 0.5f, 0.2f, 1, options);
                        try
                        {
                            var shown = DonView.ShownPart(chara.Covered, Width, Height, 1, 1);
                            largest = Mathf.Max(largest, shown.width * shown.height);
                            var pixels = picture.GetPixels32();
                            var back = pixels[0];
                            int drawn = 0, outside = 0;
                            for (int i = 0; i < pixels.Length; i++)
                            {
                                var p = pixels[i];
                                if (p.r == back.r && p.g == back.g && p.b == back.b) continue;
                                drawn++;
                                float x = (i % picture.width + 0.5f) / picture.width, y = (i / picture.width + 0.5f) / picture.height;
                                if (!shown.Contains(new Vector2(x, y))) outside++;
                            }
                            Assert.That(drawn, Is.GreaterThan(1000), $"{(DonAnim)anim} at {progress}: nothing drawn");
                            Assert.That(outside, Is.Zero, $"{(DonAnim)anim} at {progress} (mirror {mirror}): part of the Don is outside what the canvas draws ({shown})");
                        }
                        finally { UnityEngine.Object.DestroyImmediate(picture); }
                    }
                    Assert.That(largest, Is.LessThan(0.35f), "The canvas draws most of the area whatever the Don covers.");
                }
                finally { chara.Dispose(); }
            }
        }

        /// <summary>How many pixels of the Don's own render target (what Chara3D.Render draws) are drawn on.</summary>
        static int PixelsOfTheDon(Chara3D chara)
        {
            var target = new RenderTexture(320, 320, 24, RenderTextureFormat.ARGB32);
            var cmd = new UnityEngine.Rendering.CommandBuffer();
            var read = new Texture2D(320, 320, TextureFormat.RGBA32, false);
            var active = RenderTexture.active;
            try
            {
                chara.Render(cmd, target, 640, 640, 320, 512, Chara3D.Scale720 * DonView.LayoutScale, 1.25f);
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = target;
                read.ReadPixels(new Rect(0, 0, 320, 320), 0, 0);
                return read.GetPixels32().Count(p => p.a > 0);
            }
            finally
            {
                RenderTexture.active = active;
                cmd.Release();
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(read);
            }
        }

        /// <summary>What Render or RenderBackground draws into a target made from `desc`, read through a plain copy.</summary>
        static Color32[] Picture(Chara3D chara, bool background, RenderTextureDescriptor desc)
        {
            var target = new RenderTexture(desc);
            var plain = new RenderTexture(desc.width, desc.height, 0, RenderTextureFormat.ARGB32);
            var read = new Texture2D(desc.width, desc.height, TextureFormat.RGBA32, false);
            var cmd = new UnityEngine.Rendering.CommandBuffer();
            var active = RenderTexture.active;
            try
            {
                // Twice: the second time there is a picture, samples and depth to begin from.
                for (int i = 0; i < 2; i++)
                {
                    cmd.Clear();
                    float size = Chara3D.Scale720 * DonView.LayoutScale;
                    if (background) chara.RenderBackground(cmd, target, 640, 640, 320, 512, size, 2.5f);
                    else chara.Render(cmd, target, 640, 640, 320, 512, size, 2.5f);
                    Graphics.ExecuteCommandBuffer(cmd);
                }
                Graphics.Blit(target, plain);
                RenderTexture.active = plain;
                read.ReadPixels(new Rect(0, 0, desc.width, desc.height), 0, 0);
                return read.GetPixels32();
            }
            finally
            {
                RenderTexture.active = active;
                cmd.Release();
                foreach (var texture in new[] { target, plain }) { texture.Release(); UnityEngine.Object.DestroyImmediate(texture); }
                UnityEngine.Object.DestroyImmediate(read);
            }
        }

        /// <summary>
        /// The samples and the depth of a Don's target are not kept where the device can do without
        /// (they are most of its memory), and the Don and its background come out the same.
        /// </summary>
        [Test]
        public void ATargetWithoutKeptSamplesShowsTheSameDon()
        {
            var desc = DonView.TargetDescriptor(640, 640);
            Assert.That(desc.memoryless, Is.EqualTo(SystemInfo.supportsMemorylessTextures
                ? RenderTextureMemoryless.MSAA | RenderTextureMemoryless.Depth : RenderTextureMemoryless.None));
            var kept = new RenderTexture(640, 640, 24, RenderTextureFormat.ARGB32) { antiAliasing = desc.msaaSamples };
            var plain = kept.descriptor;
            UnityEngine.Object.DestroyImmediate(kept);
            Assert.That((desc.graphicsFormat, desc.depthStencilFormat), Is.EqualTo((plain.graphicsFormat, plain.depthStencilFormat)));
            Assert.That(plain.memoryless, Is.EqualTo(RenderTextureMemoryless.None));

            DonLibrary.UseFile("background", 9004, DonFixture.WallBackground("background9004", 0f));
            var walled = DonLook.Default(); walled.background = 9004;
            foreach (bool mirror in new[] { false, true })
            foreach (var (look, background) in new[] { (DonLook.Default(), false), (walled, false), (walled, true) })
            {
                var chara = new Chara3D(look, mirror);
                try
                {
                    chara.SetAnim(DonAnim.Sabi);
                    chara.SetAnimProgress(0.3f);
                    var expected = Picture(chara, background, plain);
                    Assert.That(expected.Count(p => p.a > 0), Is.GreaterThan(1000), "nothing drawn");
                    Assert.That(Picture(chara, background, desc).SequenceEqual(expected), Is.True,
                        $"mirror {mirror}, background {look.background}, the background's own picture {background}");
                }
                finally { chara.Dispose(); }
            }
        }

        /// <summary>
        /// A look's background is a still model in the Don's space that is not drawn with the Don:
        /// it is a picture of its own under the Don's (RenderBackground, which DonView keeps), and
        /// in the Don's picture it only hides what stands behind it. So the part of its area the
        /// canvas runs the rim pass over stays the Don's, whatever the background covers.
        /// </summary>
        [Test]
        public void ABackgroundIsAPictureOfItsOwnThatHidesTheDonBehindIt()
        {
            DonLibrary.UseFile("background", 9001, DonFixture.WallBackground("background9001", -0.3f));
            DonLibrary.UseFile("background", 9002, DonFixture.WallBackground("background9002", 0.3f));
            var behind = DonLook.Default(); behind.background = 9001;
            var inFront = DonLook.Default(); inFront.background = 9002;
            var missing = DonLook.Default(); missing.background = 9003;
            Chara3D plain = new Chara3D(DonLook.Default()), a = new Chara3D(behind), b = new Chara3D(inFront), c = new Chara3D(missing);
            var cmd = new UnityEngine.Rendering.CommandBuffer();
            var target = new RenderTexture(320, 320, 24, RenderTextureFormat.ARGB32);
            try
            {
                Assert.That(plain.HasBackground, Is.False);
                Assert.That(a.HasBackground && b.HasBackground, Is.True);
                Assert.That(c.HasBackground, Is.False, "a background that was not downloaded is none");

                int alone = PixelsOfTheDon(plain);
                Assert.That(alone, Is.GreaterThan(1000));
                Assert.That(PixelsOfTheDon(a), Is.EqualTo(alone), "a background behind the Don is not in the Don's picture");
                Assert.That(PixelsOfTheDon(b), Is.Zero, "a background in front of the Don hides it");
                Assert.That(a.Covered, Is.EqualTo(plain.Covered), "the area the rim pass runs over is the Don's alone");

                Assert.That(a.BackgroundDirty, Is.True, "its picture is still to be made");
                a.RenderBackground(cmd, target, 640, 640, 320, 512, Chara3D.Scale720 * DonView.LayoutScale, 1.25f);
                Graphics.ExecuteCommandBuffer(cmd);
                Assert.That(a.BackgroundDirty, Is.False);
                Assert.That(a.BackgroundCovered.width, Is.GreaterThan(a.Covered.width * 2), "the wall is far larger than the Don");
                a.SetAnim(DonAnim.Sabi);
                a.SetAnimProgress(0.3f);
                Assert.That(a.BackgroundDirty, Is.False, "a motion does not move the background");
                a.SetMirror(true);
                Assert.That(a.BackgroundDirty, Is.True, "turning the Don round turns its background");

                // On the canvas (DonPreview composes as DonImage does): the wall everywhere, and the
                // Don's red face on it only when the wall is behind.
                foreach (var (chara, shows) in new[] { (a, true), (b, false) })
                {
                    chara.SetMirror(false);
                    chara.SetAnim(DonAnim.Normal);
                    var picture = Editor.DonPreview.Render(chara, 320, 400, 0.5f, 0.15f, 1, Editor.DonPreview.Options.Target);
                    try
                    {
                        var pixels = picture.GetPixels32();
                        Assert.That(pixels.Count(p => p.r > 240 && p.g > 240 && p.b > 240), Is.GreaterThan(pixels.Length / 2), "no wall");
                        int red = pixels.Count(p => p.r > 200 && p.g < 110 && p.b < 90);
                        if (shows) Assert.That(red, Is.GreaterThan(200), "the Don is not on its background");
                        else Assert.That(red, Is.Zero, "the Don shows through the wall in front of it");
                    }
                    finally { UnityEngine.Object.DestroyImmediate(picture); }
                }
            }
            finally
            {
                cmd.Release();
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                plain.Dispose(); a.Dispose(); b.Dispose(); c.Dispose();
            }
        }
    }
}

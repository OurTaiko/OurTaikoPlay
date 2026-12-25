using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// People's models read from a glb: the one that comes with the game, ones made as differently as the site
    /// allows, and files that are broken, which are refused and nothing else.
    /// </summary>
    public sealed class PersonModelTests
    {
        [TearDown]
        public void TearDown() => PersonModel.UnloadDefaults();

        static float Off(Vector3 a, Vector3 b) => Vector3.Distance(a, b);

        /// <summary>A mesh is on the GPU only, so what a person looks like is asked of the renderer: its vertices as the bones have them.</summary>
        static Vector3[] Drawn(WorldPerson person)
        {
            var mesh = new Mesh();
            person.GetComponentInChildren<SkinnedMeshRenderer>().BakeMesh(mesh, true);
            var vertices = mesh.vertices;
            UnityEngine.Object.DestroyImmediate(mesh);
            return vertices;
        }

        [Test]
        public void TheOnesThatComeWithTheGameStandOnTheFloorFacingForward()
        {
            foreach (var model in new[] { PersonModel.Default, PersonModel.DefaultLow })
            {
                Assert.That(model.RestPosition("head").y, Is.InRange(1.4f, 1.6f));
                Assert.That(model.RestPosition("wrist_R").x, Is.GreaterThan(0.3f), "The right hand is on the right.");
                Assert.That(model.RestPosition("finger3-1_R").z, Is.GreaterThan(model.RestPosition("wrist_R").z), "Forward is +Z.");
                Assert.That(model.ParentOf("lowerarm01_L"), Is.EqualTo("upperarm02_L"));
            }
        }

        /// <summary>The same body, its numbers whole and compressed, comes to the same places.</summary>
        [Test]
        public void ACompressedMeshIsAsLargeAsAnother()
        {
            var plain = PersonModel.Read(new PersonGlb().Make(), 64);
            var small = PersonModel.Read(new PersonGlb { Quantized = true }.Make(), 64);
            var one = WorldPerson.Create(null, plain);
            var two = WorldPerson.Create(null, small);
            try
            {
                foreach (string name in plain.BoneNames) if (plain.SkinOf(name).Count > 0)
                    for (int i = 0; i < 3; i++) Assert.That(Off(plain.SkinOf(name)[i], small.SkinOf(name)[i]), Is.LessThan(2e-4f), name);
                one.PoseByHand = two.PoseByHand = true;
                Vector3[] a = Drawn(one), b = Drawn(two);
                Assert.That(b.Length, Is.EqualTo(a.Length));
                for (int i = 0; i < a.Length; i++) Assert.That(Off(a[i], b[i]), Is.LessThan(2e-4f), "vertex " + i);
                Assert.That(a.Max(v => v.y), Is.EqualTo(1.49f).Within(0.01f));
                Assert.That((small.Away, small.Eyes), Is.EqualTo(((float?)0.5f, (float?)1.55f)));
                Assert.That(Off(small.Tail("finger2-3_R").Value, new Vector3(0.01f, -0.02f, 0.03f)), Is.LessThan(1e-5f));
                Assert.That(small.Tail("finger2-2_R"), Is.Null);
                // A sparse target of one vertex, which is all that says how the eyes close.
                Assert.That(one.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh.GetBlendShapeName(0), Is.EqualTo("blink"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(one.gameObject);
                UnityEngine.Object.DestroyImmediate(two.gameObject);
                plain.Dispose();
                small.Dispose();
            }
        }

        static Texture PictureOf(PersonModel model)
        {
            var person = WorldPerson.Create(null, model);
            var texture = person.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial.GetTexture("_BaseMap");
            // Off with it: OnDestroy, which would do so, does not come without a game running.
            person.SetModel(PersonModel.Default);
            UnityEngine.Object.DestroyImmediate(person.gameObject);
            return texture;
        }

        /// <summary>From below, left first: a red, a green, a blue, and one half seen through. None is full, so that one read as if linear is off.</summary>
        static readonly Color32[] Squares = { new Color32(200, 20, 20, 255), new Color32(20, 160, 20, 255), new Color32(20, 20, 220, 255), new Color32(200, 160, 90, 128) };

        /// <summary>Four squares of their colours as a PNG.</summary>
        static byte[] FourSquares(int width, int height)
        {
            var picture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = Squares[(i < pixels.Length / 2 ? 0 : 2) + (i % width < width / 2 ? 0 : 1)];
            picture.SetPixels32(pixels);
            byte[] png = picture.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(picture);
            return png;
        }

        /// <summary>A picture of any kind the site takes comes the right way up and no larger than it may be, on either way of reading.</summary>
        [UnityTest]
        public IEnumerator PicturesAreMadeSmallAndKeepTheirWayUp()
        {
            var webp = new PersonGlb { Picture = File.ReadAllBytes("Assets/OurTaiko/Tests/Fixtures/playlist-cover.webp"), PictureType = "image/webp" }.Make();
            var png = new PersonGlb { Picture = FourSquares(512, 256) }.Make();
            foreach (var (file, width, height) in new[] { (webp, 256, 160), (png, 256, 128) })
            {
                var reading = PersonModel.ReadAsync(file, 256, CancellationToken.None);
                yield return Waits.Until(() => reading.IsCompleted, "The model was not read.");
                if (reading.IsFaulted) throw reading.Exception.GetBaseException();
                var direct = PersonModel.Read(file, 256);
                foreach (var model in new[] { reading.Result, direct })
                {
                    var texture = (Texture2D)PictureOf(model);
                    Assert.That((texture.width, texture.height), Is.EqualTo((width, height)));
                    Assert.That(texture.isReadable, Is.False);
                    Assert.That(texture.mipmapCount, Is.GreaterThan(1));
                    if (file == png)
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            Color32 got = At(texture, i % 2 == 0 ? 0.25f : 0.75f, i < 2 ? 0.25f : 0.75f), want = Squares[i];
                            for (int c = 0; c < 4; c++) Assert.That(got[c], Is.EqualTo(want[c]).Within(8), got + ", not " + want);
                        }
                    }
                    model.Dispose();
                    Assert.That(texture == null, Is.True, "Nobody wears it: its texture goes with it.");
                }
            }
        }

        static Color At(Texture texture, float x, float y)
        {
            var target = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(texture, target, Vector2.zero, new Vector2(x, y));
            RenderTexture.active = target;
            var read = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            read.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            RenderTexture.active = null;
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
            var color = read.GetPixel(0, 0);
            UnityEngine.Object.DestroyImmediate(read);
            return color;
        }

        static void Refused(byte[] file, string why)
        {
            try { PersonModel.Read(file, 64).Dispose(); }
            catch (FormatException) { return; }
            Assert.Fail(why + " was taken.");
        }

        [Test]
        public void WhatIsNoPersonIsRefused()
        {
            Refused(new PersonGlb { Change = j => j["nodes"][3]["name"] = "spine" }.Make(), "A person without a bone");
            Refused(new PersonGlb { Change = j => j["buffers"][0]["uri"] = "https://example.com/a.bin" }.Make(), "Data from elsewhere");
        }

        static JArray Parts(JObject json) => (JArray)json["meshes"][0]["primitives"];

        /// <summary>The one part of the mesh so many times over, all of the same accessors.</summary>
        static void Repeat(JObject json, int times)
        {
            for (int i = 1; i < times; i++) Parts(json).Add(Parts(json)[0].DeepClone());
        }

        /// <summary>As if the vertices went on, a million of them: 12 MB of how the eyes close.</summary>
        static JObject Eyes(JObject json)
        {
            var eyes = (JObject)json["accessors"][(int)Parts(json)[0]["targets"][0]["POSITION"]];
            eyes["count"] = 1_000_000;
            return eyes;
        }

        /// <summary>A small file may ask for a great deal of work, which everyone near its wearer would do.</summary>
        [Test]
        public void WhatTakesTooMuchIsRefused()
        {
            void Taken(Action<JObject> change) => PersonModel.Read(new PersonGlb { Change = change }.Make(), 64).Dispose();
            void Materials(JObject json, int count) { while (((JArray)json["materials"]).Count < count) ((JArray)json["materials"]).Add(new JObject()); }
            Taken(json => Materials(json, 256));
            Refused(new PersonGlb { Change = json => Materials(json, 257) }.Make(), "A material too many");
            // Every part shares the long accessor, which is read once: read for each it would be 12 GB.
            Taken(json => { Eyes(json); Repeat(json, 1024); });
            Refused(new PersonGlb { Change = json => Repeat(json, 1025) }.Make(), "A primitive too many");
            Refused(new PersonGlb { Change = json => { Repeat(json, 600); PersonGlb.Hang(json, "head", Vector3.zero); } }.Make(), "A mesh on two nodes, too many together");
            Refused(new PersonGlb
            {
                Change = json =>
                {
                    var eyes = Eyes(json);
                    Repeat(json, 8);
                    for (int i = 1; i < 8; i++)
                    {
                        Parts(json)[i]["targets"][0]["POSITION"] = ((JArray)json["accessors"]).Count;
                        ((JArray)json["accessors"]).Add(eyes.DeepClone());
                    }
                },
            }.Make(), "96 MB of numbers");
        }
    }
}

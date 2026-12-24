using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Chara;

namespace OurTaiko.Tests
{
    /// <summary>
    /// JSON with long arrays is read without them as a tree (JsonItems): the rest reads as
    /// JToken.ReadFrom reads it, and a glb's accessors, buffer views and animations read the same
    /// values as before.
    /// </summary>
    public sealed class JsonItemsTests
    {
        const string Text = "{\"a\":1,\"charts\":[{\"id\":1},{\"id\":2}],\"sources\":[{\"catalog\":{\"charts\":[{\"id\":3}],\"n\":[1,[2,3]]}},{\"charts\":\"none\"}],\"z\":null}";

        static JToken Read(string text, Func<string, Action<JToken>> apart) =>
            JsonItems.Read(new JsonTextReader(new StringReader(text)), apart);

        [Test]
        public void WithNothingTakenApartItReadsWhatJTokenReads()
        {
            Assert.That(JToken.DeepEquals(Read(Text, path => null), JToken.Parse(Text)), Is.True);
            Assert.That(JToken.DeepEquals(Read("[1,{\"b\":[2]}]", path => null), JToken.Parse("[1,{\"b\":[2]}]")), Is.True);
            Assert.That((long)Read("7", path => null), Is.EqualTo(7));
        }

        [Test]
        public void AnArrayTakenApartGivesItsItemsInOrderAndIsLeftOut()
        {
            var asked = new List<string>();
            var given = new List<string>();
            var tree = Read(Text, path =>
            {
                asked.Add(path);
                if (path != "charts" && path != "sources[0].catalog.charts") return null;
                return item =>
                {
                    // Each item is a tree of its own: nothing of the answer hangs on it.
                    Assert.That(item.Parent, Is.Null);
                    given.Add(path + "=" + (long)item["id"]);
                };
            });
            Assert.That(given, Is.EqualTo(new[] { "charts=1", "charts=2", "sources[0].catalog.charts=3" }));
            // Only arrays that are an object's member are asked about, by their path.
            Assert.That(asked, Is.EqualTo(new[] { "charts", "sources", "sources[0].catalog.charts", "sources[0].catalog.n" }));
            var expected = JToken.Parse(Text);
            ((JObject)expected).Remove("charts");
            ((JObject)expected["sources"][0]["catalog"]).Remove("charts");
            Assert.That(JToken.DeepEquals(tree, expected), Is.True, tree.ToString(Formatting.None));
        }

        [TestCase("{\"charts\":[{\"id\":1},")]
        [TestCase("{\"a\":")]
        [TestCase("{\"a\":[1,2")]
        [TestCase("")]
        [TestCase("{\"charts\":[}]}")]
        public void TextThatEndsEarlyOrIsNotJsonIsRefused(string text)
        {
            Assert.Throws<JsonReaderException>(() => Read(text, path => path == "charts" ? item => { } : (Action<JToken>)null));
        }

        /// <summary>A glb of this JSON and BIN chunk (glTF 2.0 §4.4: each chunk padded to four bytes).</summary>
        static byte[] GlbOf(string json, byte[] bin)
        {
            var text = Encoding.UTF8.GetBytes(json);
            int jsonLength = (text.Length + 3) / 4 * 4, binLength = (bin.Length + 3) / 4 * 4;
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(0x46546C67u); writer.Write(2u); writer.Write((uint)(12 + 8 + jsonLength + 8 + binLength));
            writer.Write((uint)jsonLength); writer.Write(0x4E4F534Au);
            writer.Write(text);
            for (int i = text.Length; i < jsonLength; i++) writer.Write((byte)' ');
            writer.Write((uint)binLength); writer.Write(0x004E4942u);
            writer.Write(bin);
            for (int i = bin.Length; i < binLength; i++) writer.Write((byte)0);
            writer.Flush();
            return stream.ToArray();
        }

        [Test]
        public void AGlbReadsItsAccessorsViewsAndAnimationsWithoutKeepingThemAsJson()
        {
            var bin = new byte[4 + 16 + 6];
            bin[0] = 2;
            Buffer.BlockCopy(new[] { 0.5f, 1.5f, 2.5f, 3.5f }, 0, bin, 4, 16);
            Buffer.BlockCopy(new ushort[] { 7, 8, 9 }, 0, bin, 20, 6);
            var glb = Glb.Parse(GlbOf(
                "{\"asset\":{\"version\":\"2.0\"},\"nodes\":[{\"name\":\"root\"}]," +
                "\"bufferViews\":[{\"buffer\":0,\"byteOffset\":4,\"byteLength\":16,\"byteStride\":8},{\"buffer\":0,\"byteOffset\":20,\"byteLength\":6},{\"buffer\":0,\"byteOffset\":0,\"byteLength\":1}]," +
                "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":2,\"type\":\"SCALAR\"}," +
                "{\"bufferView\":1,\"byteOffset\":2,\"componentType\":5123,\"count\":2,\"type\":\"SCALAR\"},{\"componentType\":5126,\"count\":1,\"type\":\"SCALAR\"}," +
                "{\"componentType\":5126,\"count\":3,\"type\":\"SCALAR\",\"sparse\":{\"count\":1,\"indices\":{\"bufferView\":2,\"componentType\":5121},\"values\":{\"bufferView\":0,\"byteOffset\":4}}}," +
                "{\"bufferView\":0,\"componentType\":5126,\"count\":4,\"type\":\"SCALAR\"},{\"componentType\":5126,\"count\":2000000000,\"type\":\"MAT4\"}," +
                "{\"componentType\":5126,\"type\":\"SCALAR\"},{\"componentType\":5126,\"count\":1},{\"count\":1,\"type\":\"SCALAR\"}]," +
                "\"animations\":[{\"name\":\"wave\",\"channels\":[{\"sampler\":0,\"target\":{\"node\":0,\"path\":\"rotation\"}},{\"sampler\":1,\"target\":{\"path\":\"weights\"}}]," +
                "\"samplers\":[{\"input\":0,\"output\":1,\"interpolation\":\"STEP\"},{\"input\":1,\"output\":0}]},{\"channels\":[],\"samplers\":[]}]}", bin));

            Assert.That(glb.Json["accessors"], Is.Null);
            Assert.That(glb.Json["bufferViews"], Is.Null);
            Assert.That(glb.Json["animations"], Is.Null);
            Assert.That((string)glb.Array("nodes")[0]["name"], Is.EqualTo("root"));

            // The view's stride (8) steps over every other float; a view without one is packed.
            Assert.That(glb.Floats(0), Is.EqualTo(new[] { 0.5f, 2.5f }));
            Assert.That(glb.Ints(1), Is.EqualTo(new[] { 8, 9 }));
            Assert.That(glb.Count(1), Is.EqualTo(2));
            // Without a view the elements are zeros, but for those a sparse accessor names.
            Assert.That(glb.Floats(2), Is.EqualTo(new[] { 0f }));
            Assert.That(glb.Floats(3), Is.EqualTo(new[] { 0, 0, 1.5f }));
            // Refused before room is made for them: more than the file has, or than anybody needs.
            Assert.Throws<FormatException>(() => glb.Floats(4));
            Assert.Throws<FormatException>(() => glb.Floats(5));
            // Neither a view nor what there would be of it: no count, no type, no component type.
            for (int i = 6; i < 9; i++) Assert.Throws<FormatException>(() => glb.Floats(i), "accessor " + i);

            Assert.That(glb.Animations.Count, Is.EqualTo(2));
            var wave = glb.Animations[0];
            Assert.That(wave.Name, Is.EqualTo("wave"));
            Assert.That(wave.Channels, Is.EqualTo(new[] { (0, "rotation", 0), (-1, "weights", 1) }));
            Assert.That(wave.Samplers, Is.EqualTo(new[] { (0, 1, "STEP"), (1, 0, "") }));
            Assert.That(glb.Animations[1].Name, Is.EqualTo(""));
            Assert.That(glb.Animations[1].Channels, Is.Empty);
        }
    }
}

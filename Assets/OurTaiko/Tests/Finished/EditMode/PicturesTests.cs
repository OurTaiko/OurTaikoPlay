using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The servers' pictures: WebP decoded by unity.webp (scaled down on request), anything else
    /// by Unity, and nothing for what is not a picture or is too big.
    /// </summary>
    public sealed class PicturesTests
    {
        static readonly byte[] Cover = File.ReadAllBytes("Assets/OurTaiko/Tests/Fixtures/playlist-cover.webp");

        [Test]
        public void AWebPIsDecodedAndScaledDownWithItsProportions()
        {
            Assert.That(Pictures.IsWebP(Cover), Is.True);
            var whole = Pictures.Decode(Cover, 2048);
            Assert.That((whole.width, whole.height), Is.EqualTo((1600, 1000)));
            // The checkerboard's first square: (230, 51, 77), lossy.
            Color32 corner = whole.GetPixel(10, 10);
            Assert.That(corner.r, Is.InRange(220, 240));
            Assert.That(corner.g, Is.InRange(40, 62));
            Assert.That(corner.b, Is.InRange(66, 88));
            Object.DestroyImmediate(whole);

            var small = Pictures.Decode(Cover, 2048, 512, readable: false);
            Assert.That((small.width, small.height), Is.EqualTo((512, 320)));
            Assert.That(small.isReadable, Is.False);
            Object.DestroyImmediate(small);
            // Smaller than `longest` stays as it is.
            var kept = Pictures.Decode(Cover, 2048, 4096);
            Assert.That((kept.width, kept.height), Is.EqualTo((1600, 1000)));
            Object.DestroyImmediate(kept);
        }

        [Test]
        public void OtherFormatsTooBigAndNotPicturesAreHandled()
        {
            var source = new Texture2D(30, 20, TextureFormat.RGBA32, false);
            byte[] png = source.EncodeToPNG();
            Object.DestroyImmediate(source);
            Assert.That(Pictures.IsWebP(png), Is.False);
            var decoded = Pictures.Decode(png, 2048);
            Assert.That((decoded.width, decoded.height), Is.EqualTo((30, 20)));
            Object.DestroyImmediate(decoded);

            // Another format is scaled down too, once Unity has read it.
            var large = new Texture2D(1200, 600, TextureFormat.RGBA32, false);
            large.SetPixels32(Enumerable.Repeat(new Color32(40, 120, 230, 255), 1200 * 600).ToArray());
            byte[] largePng = large.EncodeToPNG();
            Object.DestroyImmediate(large);
            var shrunk = Pictures.Decode(largePng, 2048, 512);
            Assert.That((shrunk.width, shrunk.height), Is.EqualTo((512, 256)));
            Color32 middle = shrunk.GetPixel(256, 128);
            Assert.That((middle.r, middle.g, middle.b, middle.a), Is.EqualTo(((byte)40, (byte)120, (byte)230, (byte)255)));
            Object.DestroyImmediate(shrunk);
            var hidden = Pictures.Decode(largePng, 2048, 512, readable: false);
            Assert.That((hidden.width, hidden.height, hidden.isReadable), Is.EqualTo((512, 256, false)));
            Object.DestroyImmediate(hidden);

            Assert.That(Pictures.Decode(Cover, 1024), Is.Null, "Wider than the limit.");
            Assert.That(Pictures.Decode(null, 2048), Is.Null);
            Assert.That(Pictures.Decode(new byte[64], 2048), Is.Null);
        }
    }
}

using NUnit.Framework;
using OurTaiko.Editor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// How an .otanim's picture becomes a texture: BC7 takes only sides that are whole multiples of
    /// four, so a picture of any other size is widened to them and drawn from the same pixels.
    /// </summary>
    public sealed class OtanimImporterTests
    {
        static byte[] Png(int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            byte[] png = texture.EncodeToPNG();
            Object.DestroyImmediate(texture);
            return png;
        }

        [Test]
        public void EachFormatGetsATextureItTakes()
        {
            byte[] png = Png(10, 7);
            (TextureFormat format, int width, int height, Vector2 share) Made(TextureFormat asked)
            {
                var texture = OtanimImporter.Picture(png, asked, out var share);
                try { return (texture.format, texture.width, texture.height, share); }
                finally { Object.DestroyImmediate(texture); }
            }
            // Uncompressed, as the PNG was read (Unity reads one as ARGB32).
            Assert.That(Made(TextureFormat.RGBA32), Is.EqualTo((TextureFormat.ARGB32, 10, 7, Vector2.one)));
            Assert.That(Made(TextureFormat.ASTC_6x6), Is.EqualTo((TextureFormat.ASTC_6x6, 10, 7, Vector2.one)), "ASTC takes any size.");
            Assert.That(Made(TextureFormat.BC7), Is.EqualTo((TextureFormat.BC7, 12, 8, new Vector2(10 / 12f, 7 / 8f))),
                "BC7 is refused for a size that is not whole blocks, and leaves the texture uncompressed without saying so.");
        }
    }
}

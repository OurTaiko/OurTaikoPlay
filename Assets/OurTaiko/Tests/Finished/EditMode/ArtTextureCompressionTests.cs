using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The game's art is compressed in the build (BC7 on desktop, ASTC on phones), a quarter of the
    /// memory of raw RGBA. Only small pictures stay raw: under 128×128 compression saves almost
    /// nothing, and on digits and icons that small its blocks can be seen.
    /// </summary>
    public sealed class ArtTextureCompressionTests
    {
        const string ArtRoot = "Assets/OurTaiko/DefaultSkin/Graphics";
        const int SmallestCompressed = 128 * 128;
        static readonly string[] Platforms = { "Standalone", "iPhone", "Android" };

        [Test]
        public void ArtPicturesFrom128x128AreCompressedOnEveryPlatform()
        {
            var raw = new List<string>();
            int checkedCount = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { ArtRoot }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) continue;
                importer.GetSourceTextureWidthAndHeight(out int width, out int height);
                if (width * height < SmallestCompressed) continue;
                checkedCount++;
                if (importer.textureCompression == TextureImporterCompression.Uncompressed)
                    raw.Add(path + " (default)");
                foreach (string platform in Platforms)
                {
                    var settings = importer.GetPlatformTextureSettings(platform);
                    if (settings.overridden && settings.textureCompression == TextureImporterCompression.Uncompressed)
                        raw.Add(path + " (" + platform + ")");
                }
            }
            Assert.That(checkedCount, Is.GreaterThan(0), "No art found under " + ArtRoot);
            Assert.That(raw, Is.Empty, "Art left uncompressed:\n" + string.Join("\n", raw));
        }
    }
}

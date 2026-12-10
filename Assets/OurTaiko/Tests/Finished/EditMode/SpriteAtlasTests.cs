using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.U2D;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The art's sprite atlases feed UI Images, which draw a sprite's rectangle: a rotated or
    /// tightly packed sprite would show its neighbours. Every atlas goes into the build.
    /// </summary>
    public sealed class SpriteAtlasTests
    {
        const string ArtRoot = "Assets/OurTaiko/Atlases";

        [Test]
        public void ArtAtlasesAreBuiltWithoutRotationOrTightPacking()
        {
            var paths = AssetDatabase.FindAssets("t:SpriteAtlas", new[] { ArtRoot }).Select(AssetDatabase.GUIDToAssetPath).ToList();
            Assert.That(paths, Is.Not.Empty);
            foreach (string path in paths)
            {
                var importer = (SpriteAtlasImporter)AssetImporter.GetAtPath(path);
                Assert.That(importer.includeInBuild, Is.True, path);
                Assert.That(importer.packingSettings.enableRotation, Is.False, path);
                Assert.That(importer.packingSettings.enableTightPacking, Is.False, path);
                Assert.That(importer.GetPlatformSettings("DefaultTexturePlatform").textureCompression,
                    Is.Not.EqualTo(TextureImporterCompression.Uncompressed), path);
            }
        }
    }
}

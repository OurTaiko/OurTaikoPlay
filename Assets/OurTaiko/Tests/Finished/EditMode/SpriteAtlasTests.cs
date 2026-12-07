using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace OurTaiko.Tests
{
    // The art's sprite atlases feed UI Images, which draw a sprite's rectangle: a rotated or
    // tightly packed sprite would show its neighbours. Every atlas goes into the build.
    public sealed class SpriteAtlasTests
    {
        const string ArtRoot = "Assets/OurTaiko/Art";
        const string GogoExplosionAtlas = ArtRoot + "/game/gogo_time/GogoExplosion.spriteatlasv2";
        const string GogoExplosionClip = "Assets/OurTaiko/Generated/Clips/GogoExplosion.anim";

        [Test]
        public void ArtAtlasesAreBuiltWithoutRotationOrTightPacking()
        {
            var paths = AssetDatabase.FindAssets("t:SpriteAtlas", new[] { ArtRoot }).Select(AssetDatabase.GUIDToAssetPath).ToList();
            Assert.That(paths, Does.Contain(GogoExplosionAtlas));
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

        [Test]
        public void EveryGogoExplosionFrameIsInItsAtlas()
        {
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(GogoExplosionAtlas);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(GogoExplosionClip);
            var frames = AnimationUtility.GetObjectReferenceCurveBindings(clip)
                .SelectMany(b => AnimationUtility.GetObjectReferenceCurve(clip, b))
                .Select(k => (Sprite)k.value).Distinct().ToList();
            Assert.That(frames, Has.Count.EqualTo(30));
            foreach (var frame in frames)
                Assert.That(atlas.CanBindTo(frame), Is.True, frame.name);
        }
    }
}

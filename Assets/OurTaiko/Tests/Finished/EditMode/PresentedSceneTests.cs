using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class PresentedSceneTests
    {
        [Test]
        public void ContributorsSkipBlankAndCommentLines()
        {
            Assert.That(PresentedScene.ReadContributors("# heading\r\nDon\r\n\n  Katsu  \n#x\n"), Is.EqualTo(new[] { "Don", "Katsu" }));
            Assert.That(PresentedScene.ReadContributors(null), Is.Empty);
        }

        [Test]
        public void TheContributorsFileListsSomeone()
        {
            var file = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/OurTaiko/Branding/Contributors.txt");
            Assert.That(file, Is.Not.Null);
            Assert.That(PresentedScene.ReadContributors(file.text), Is.Not.Empty);
        }
    }
}

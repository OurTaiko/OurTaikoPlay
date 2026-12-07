using NUnit.Framework;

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
    }
}

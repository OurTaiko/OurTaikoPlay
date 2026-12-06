using System.Net.Http;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    // The repository's star count (GitHubProject): read from GitHub's answer, asked once while
    // fresh, kept when a later question fails, and shortened for display.
    public sealed class GitHubProjectTests
    {
        System.Func<Task<string>> ask;

        [SetUp]
        public void SetUp()
        {
            ask = GitHubProject.Ask;
            GitHubProject.Forget();
        }

        [TearDown]
        public void TearDown()
        {
            GitHubProject.Ask = ask;
            GitHubProject.Forget();
        }

        [TestCase("{\"full_name\":\"OurTaiko/OurTaikoPlay\",\"stargazers_count\":19}", 19)]
        [TestCase("{\"stargazers_count\":0}", 0)]
        public void ReadsTheCount(string json, int stars) => Assert.That(GitHubProject.ParseStars(json), Is.EqualTo(stars));

        [TestCase(null)]
        [TestCase("")]
        [TestCase("<html>rate limited</html>")]
        [TestCase("[1,2]")]
        [TestCase("{\"message\":\"API rate limit exceeded\"}")]
        [TestCase("{\"stargazers_count\":\"19\"}")]
        [TestCase("{\"stargazers_count\":-1}")]
        [TestCase("{\"stargazers_count\":1.5}")]
        public void AnAnswerWithoutACountGivesNone(string json) => Assert.That(GitHubProject.ParseStars(json), Is.Null);

        [TestCase(0, "0")]
        [TestCase(19, "19")]
        [TestCase(999, "999")]
        [TestCase(1000, "1k")]
        [TestCase(1234, "1.2k")]
        [TestCase(1299, "1.2k")]
        [TestCase(34567, "34.5k")]
        [TestCase(999999, "999.9k")]
        [TestCase(1250000, "1.2M")]
        public void ShortensTheCount(int count, string shown) => Assert.That(GitHubProject.Abbreviate(count), Is.EqualTo(shown));

        [Test]
        public void AsksOnceWhileTheCountIsFresh()
        {
            int asked = 0;
            GitHubProject.Ask = () => { asked++; return Task.FromResult("{\"stargazers_count\":42}"); };
            Assert.That(GitHubProject.Stars, Is.Null);
            Assert.That(GitHubProject.RefreshStars().Result, Is.EqualTo(42));
            Assert.That(GitHubProject.RefreshStars().Result, Is.EqualTo(42));
            Assert.That(asked, Is.EqualTo(1));
            Assert.That(GitHubProject.Stars, Is.EqualTo(42));
        }

        [Test]
        public void AFailedQuestionLeavesNoCount()
        {
            GitHubProject.Ask = () => Task.FromException<string>(new HttpRequestException("offline"));
            Assert.That(GitHubProject.RefreshStars().Result, Is.Null);
            GitHubProject.Forget();
            GitHubProject.Ask = () => Task.FromResult<string>(null);
            Assert.That(GitHubProject.RefreshStars().Result, Is.Null);
            Assert.That(GitHubProject.Stars, Is.Null);
        }
    }
}

using System.Net.Http;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The repository's star count (GitHubProject): read from GitHub's answer, asked once while
    /// fresh, and none when the question fails.
    /// </summary>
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
            Assert.That(GitHubProject.Stars, Is.Null);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Where public files come from (Distribution): the root the site names for this player, asked
    /// once, joined to the paths the API gives, and the canonical root to fall back on.
    /// </summary>
    public sealed class DistributionTests
    {
        OnlineFixture site;

        static T Run<T>(Func<Task<T>> body) => Task.Run(body).GetAwaiter().GetResult();

        [SetUp] public void SetUp() => site = new OnlineFixture();

        [TearDown]
        public void TearDown()
        {
            site.Dispose();
            Distribution.Forget();
        }

        [Test]
        public void TheRootIsAskedOnceAndJoinedToPaths()
        {
            site.FilesRoot = site.BaseUrl + "/mirror/ourtaiko/";
            site.Mirror = true;
            var root = Run(() => Distribution.RootAsync(site.BaseUrl + "/"));
            Assert.That((root.Base, root.Canonical, root.Mirror), Is.EqualTo((site.BaseUrl + "/mirror/ourtaiko/", site.BaseUrl + "/", true)));
            Assert.That(Run(() => Distribution.RootAsync(site.BaseUrl)), Is.SameAs(root), "Asked once, whatever the spelling of the site.");
            Assert.That(site.Requests.Count(r => r == "GET /api/v2/distribution/source"), Is.EqualTo(1));
            var address = root.Locate("fanmade/" + new string('a', 64) + ".ogg");
            Assert.That(address.Url, Is.EqualTo(site.BaseUrl + "/mirror/ourtaiko/fanmade/" + new string('a', 64) + ".ogg"));
            Assert.That(address.Fallback, Is.EqualTo(site.BaseUrl + "/fanmade/" + new string('a', 64) + ".ogg"));
            Assert.That(Distribution.CanonicalRoot.Locate("3dchara/cos/0.glb").Url, Is.EqualTo("https://distrib.ourtaiko.org/3dchara/cos/0.glb"));
            Assert.That(Distribution.CanonicalRoot.Locate("3dchara/cos/0.glb").Fallback, Is.Null, "Nothing else to try.");
            Assert.That(Assert.Throws<OnlineException>(() => root.Locate("../x")).Message, Is.EqualTo("RESOURCE_PATH_INVALID"));
        }

        [Test]
        public void ASiteThatCannotSayLeavesTheCanonicalRoot()
        {
            site.FilesRoot = null;
            Assert.That(Run(() => Distribution.RootAsync(site.BaseUrl)), Is.SameAs(Distribution.CanonicalRoot));
            Assert.That(Run(() => Distribution.RootAsync("http://127.0.0.1:9")), Is.SameAs(Distribution.CanonicalRoot), "Nothing listens there.");
        }

        [Test]
        public void OnlyAnHttpsRootIsUsed()
        {
            const string net = "https://net.ourtaiko.org";
            JObject Answer(string baseUrl) => new JObject { ["mirror"] = true, ["baseUrl"] = baseUrl, ["canonicalBaseUrl"] = Distribution.CanonicalBase };
            var mirror = Distribution.Read(Answer("https://mirror.example/ourtaiko/"), net);
            Assert.That((mirror.Base, mirror.Canonical, mirror.Mirror), Is.EqualTo(("https://mirror.example/ourtaiko/", Distribution.CanonicalBase, true)));
            Assert.That(Distribution.Read(Answer("http://mirror.example/ourtaiko/"), net), Is.SameAs(Distribution.CanonicalRoot));
            // A site on this machine may name a plain-HTTP root on this machine (development, tests).
            Assert.That(Distribution.Read(Answer("http://127.0.0.1:8096/api/v2/files/"), "http://127.0.0.1:8096").Base, Is.EqualTo("http://127.0.0.1:8096/api/v2/files/"));
        }

        /// <summary>
        /// HttpClient reports its own timeout as a cancellation (TaskCanceledException). A mirror
        /// that hangs times out, and that is tried again from the canonical root; only the caller's
        /// own cancellation is not.
        /// </summary>
        [Test]
        public void AMirrorThatTimesOutIsTriedOnceMoreFromTheCanonicalRoot()
        {
            var tried = new List<string>();
            Task<string> Fetch(string url)
            {
                lock (tried) tried.Add(url);
                if (url.StartsWith("https://mirror.example/", StringComparison.Ordinal)) throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");
                return Task.FromResult("bytes of " + url);
            }
            var root = new FileRoot("https://mirror.example/", Distribution.CanonicalBase, true);
            using var waiting = new CancellationTokenSource();
            Assert.That(Run(() => Distribution.FetchAsync(root.Locate("a/b"), Fetch, waiting.Token)), Is.EqualTo("bytes of https://distrib.ourtaiko.org/a/b"));
            Assert.That(tried, Is.EqualTo(new[] { "https://mirror.example/a/b", "https://distrib.ourtaiko.org/a/b" }));
        }
    }
}

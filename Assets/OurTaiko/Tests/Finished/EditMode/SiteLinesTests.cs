using System;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Which of the site's two addresses is asked (SiteLines): two fixtures stand in for them. The
    /// site says the same of a player at both.
    /// </summary>
    public sealed class SiteLinesTests
    {
        OnlineFixture origin, mainland;

        [SetUp]
        public void SetUp() { origin = new OnlineFixture(); mainland = new OnlineFixture(); }

        [TearDown]
        public void TearDown()
        {
            origin.Dispose(); mainland.Dispose();
            SiteLines.ChooseAsync(ServerLine.Origin).GetAwaiter().GetResult();
            Distribution.Forget();
        }

        (ServerLine Line, FileRoot Root) Pick(bool inMainland)
        {
            origin.Mirror = mainland.Mirror = inMainland;
            return Task.Run(() => SiteLines.PickAsync(origin.BaseUrl, mainland.BaseUrl, TimeSpan.FromSeconds(5))).GetAwaiter().GetResult();
        }

        [Test]
        public void AutomaticGoesByWhereThePlayerIs()
        {
            var home = Pick(true);
            Assert.That((home.Line, home.Root.Mirror), Is.EqualTo((ServerLine.MainlandChina, true)));
            var abroad = Pick(false);
            Assert.That((abroad.Line, abroad.Root.Mirror), Is.EqualTo((ServerLine.Origin, false)));
        }

        [Test]
        public void TheOtherLineIsUsedWhenTheWantedOneDoesNotAnswer()
        {
            string files = mainland.FilesRoot;
            mainland.FilesRoot = null;
            Assert.That(Pick(true).Line, Is.EqualTo(ServerLine.Origin));
            mainland.FilesRoot = files; origin.FilesRoot = null;
            Assert.That(Pick(false).Line, Is.EqualTo(ServerLine.MainlandChina));
            mainland.FilesRoot = null;
            Assert.That(Pick(true).Root, Is.Null, "Neither answers.");
        }

        [Test]
        public void OnlyTheSitesOwnAddressesMoveToTheLineInUse()
        {
            const string path = "/api/v2/sources/fanmade/game/catalog";
            Assert.That(SiteLines.Address(ServerConfig.Site + path), Is.EqualTo(ServerConfig.Site + path));
            int changes = 0;
            void Count() => changes++;
            SiteLines.Changed += Count;
            try
            {
                SiteLines.ChooseAsync(ServerLine.MainlandChina).GetAwaiter().GetResult();
                SiteLines.ChooseAsync(ServerLine.MainlandChina).GetAwaiter().GetResult();
            }
            finally { SiteLines.Changed -= Count; }
            Assert.That((SiteLines.Current, changes), Is.EqualTo((ServerLine.MainlandChina, 1)));
            Assert.That(SiteLines.Address(ServerConfig.Site), Is.EqualTo(SiteLines.MainlandSite));
            Assert.That(SiteLines.Address(ServerConfig.Site + path), Is.EqualTo(SiteLines.MainlandSite + path));
            foreach (string other in new[] { ServerConfig.Site + ".example/api", AccountCenter.DefaultIssuer + "/api/v1/game/tokens", Distribution.CanonicalBase, "http://127.0.0.1:9/api", null })
                Assert.That(SiteLines.Address(other), Is.EqualTo(other));
            // What a player has is kept under the same names on either line.
            var server = new OnlineEndpoint(new ServerConfig { baseUrl = ServerConfig.BuiltIn[0].Url, api = ServerConfig.BuiltIn[0].Api, site = ServerConfig.Site });
            Assert.That(server.Config.site, Is.EqualTo(ServerConfig.Site));
        }
    }
}

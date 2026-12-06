using System;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Story;

namespace OurTaiko.Tests
{
    public sealed class StoryScriptTests
    {
        [Test]
        public void AScriptIsReadAsWritten()
        {
            var script = StoryScript.Parse(@"{ ""id"": ""s"", ""kind"": ""chat"", ""title"": { ""en"": ""T"" }, ""backdrop"": ""bg"", ""bubble"": ""bub"",
                ""borders"": { ""bub"": 40 }, ""lines"": [
                  { ""left"": ""a"", ""speaker"": ""left"", ""text"": { ""en"": ""Hello"", ""ja"": ""やあ"" } },
                  { ""right"": """", ""text"": { ""ja"": ""…"" } } ] }");
            Assert.That((script.Id, script.Kind, script.Backdrop, script.Bubble), Is.EqualTo(("s", "chat", "bg", "bub")));
            Assert.That(script.Lines.Count, Is.EqualTo(2));
            // A side a line does not name is null (keep), not "" (clear).
            Assert.That((script.Lines[0].Left, script.Lines[0].Right, script.Lines[0].Speaker), Is.EqualTo(("a", (string)null, "left")));
            Assert.That((script.Lines[1].Left, script.Lines[1].Right, script.Lines[1].Speaker), Is.EqualTo(((string)null, "", "")));
            Assert.That(script.Pictures().OrderBy(p => p), Is.EqualTo(new[] { "a", "bg", "bub" }));
        }

        [Test]
        public void ATextIsThePlayersLanguageThenEnglishThenJapanese()
        {
            var script = StoryScript.Parse(@"{ ""id"": ""s"", ""kind"": ""chat"", ""lines"": [
                { ""text"": { ""en"": ""Hello"", ""ja"": ""やあ"", ""zh"": ""你好"" } }, { ""text"": { ""ja"": ""だけ"" } }, { ""text"": {} } ] }");
            Assert.That(StoryScript.Pick(script.Lines[0].Text, "zh"), Is.EqualTo("你好"));
            Assert.That(StoryScript.Pick(script.Lines[0].Text, "ko"), Is.EqualTo("Hello"));
            Assert.That(StoryScript.Pick(script.Lines[1].Text, "zh"), Is.EqualTo("だけ"));
            Assert.That(StoryScript.Pick(script.Lines[2].Text, "en"), Is.EqualTo(""));
            Assert.That(StoryScript.Pick(null, "en"), Is.EqualTo(""));
        }

        [TestCase("not json")]
        [TestCase(@"{ ""kind"": ""chat"", ""lines"": [ { ""text"": {} } ] }")]
        [TestCase(@"{ ""id"": ""s"", ""kind"": ""battle"", ""lines"": [ { ""text"": {} } ] }")]
        [TestCase(@"{ ""id"": ""s"", ""kind"": ""chat"", ""lines"": [] }")]
        [TestCase(@"{ ""id"": ""s"", ""kind"": ""chat"", ""lines"": [ { ""speaker"": ""middle"" } ] }")]
        public void AScriptNoPlayerCanShowIsRefused(string json)
        {
            Assert.Throws<FormatException>(() => StoryScript.Parse(json));
        }

        // Which kinds have players of their own is a series' to say; any other plays as its pages.
        [Test]
        public void APresentationOfAnyKindIsReadButItMustNameOne()
        {
            const string Presentation = @"{ ""id"": ""s"", ""kind"": ""KIND"", ""visual"": ""pytaiko-green"", ""pages"": [ { ""hold"": 5 } ] }";
            var script = StoryScript.Parse(Presentation.Replace("KIND", "lantern"));
            Assert.That((script.Kind, script.Presentation.Pages.Count), Is.EqualTo(("lantern", 1)));
            Assert.Throws<FormatException>(() => StoryScript.Parse(Presentation.Replace("KIND", "")));
        }

        [Test]
        public void TheSitesListingIsRead()
        {
            var listing = StoryService.ParseListing(@"{ ""stories"": [
                { ""id"": ""a"", ""title"": { ""en"": ""A"" }, ""seen"": true, ""bundle"": { ""url"": ""/b/a"", ""hash"": ""00ff"", ""size"": 7 } },
                { ""id"": ""b"", ""title"": { ""ja"": ""び"" }, ""seen"": false, ""bundle"": null } ], ""due"": [] }", "https://site.example");
            Assert.That(listing.Stories.Select(s => s.Id), Is.EqualTo(new[] { "a", "b" }));
            Assert.That((listing.Stories[0].Seen, listing.Stories[0].BundleUrl, listing.Stories[0].BundleHash, listing.Stories[0].BundleSize),
                Is.EqualTo((true, "https://site.example/b/a", "00ff", 7L)));
            Assert.That(listing.Stories[1].HasBundle, Is.False);
            Assert.That(listing.Due, Is.Empty);
        }

        // Every story folder in the project can be built: its script reads and names only
        // pictures the folder has. Each Stories folder belongs to a series the game has.
        [Test]
        public void TheStoriesInTheProjectCanBeBuilt()
        {
            var sources = OurTaiko.Editor.StoryBundles.Sources();
            Assert.That(sources, Is.Not.Empty);
            foreach (var source in sources)
                Assert.That(OurTaiko.Battle.BattleSeriesCatalog.Get(source.Series), Is.Not.Null, source.Root);
            var ids = sources.SelectMany(source => source.StoryIds().Select(id => (source, id))).ToList();
            Assert.That(ids, Has.Count.EqualTo(54));
            Assert.That(ids.Select(story => story.id), Does.Contain("prologue"));
            foreach (var (source, id) in ids) Assert.That(source.Problems(id), Is.Empty, source.Series + "/" + id);
        }
    }
}

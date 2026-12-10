using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Battle;
using OurTaiko.Story;

namespace OurTaiko.Tests
{
    public sealed class StoryScriptTests
    {
        [Test]
        public void AScriptIsReadAsWritten()
        {
            var script = StoryScript.Parse(@"{ ""id"": ""s"", ""kind"": ""chat"", ""title"": { ""en"": ""T"" }, ""backdrop"": ""bg"", ""bubble"": ""bub"", ""lines"": [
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

        /// <summary>Which kinds have players of their own is a series' to say; any other plays as its pages.</summary>
        [Test]
        public void APresentationOfAnyKindIsReadButItMustNameOne()
        {
            const string Presentation = @"{ ""id"": ""s"", ""kind"": ""KIND"", ""visual"": ""pytaiko-green"", ""pages"": [ { ""hold"": 5 } ] }";
            var script = StoryScript.Parse(Presentation.Replace("KIND", "lantern"));
            Assert.That((script.Kind, script.Presentation.Pages.Count), Is.EqualTo(("lantern", 1)));
            Assert.Throws<FormatException>(() => StoryScript.Parse(Presentation.Replace("KIND", "")));
        }

        /// <summary>A list of stories reads only each script's title.</summary>
        [Test]
        public void AScriptsTitleIsReadWithoutTheRest()
        {
            Assert.That(StoryScript.TitleOf(@"{ ""id"": ""s"", ""scene"": { ""title"": { ""en"": ""No"" } }, ""title"": { ""en"": ""T"", ""ja"": ""て"" }, ""pages"": [ ] }"),
                Is.EqualTo(new Dictionary<string, string> { ["en"] = "T", ["ja"] = "て" }));
            Assert.That(StoryScript.TitleOf(@"{ ""id"": ""s"" }"), Is.Empty);
            Assert.Throws<FormatException>(() => StoryScript.TitleOf("not json"));
            Assert.Throws<FormatException>(() => StoryScript.TitleOf("[]"));
        }

        /// <summary>
        /// Every series' stories can be played: each script reads, says its own id, and names only
        /// pictures and sounds the series keeps; and every picture and sound the series keeps for its
        /// stories is one a script names. The 54 are 演奏バトル's.
        /// </summary>
        [Test, RequiresEnsoBattle]
        public void EveryStoryOfEverySeriesNamesOnlyPicturesAndSoundsItsSeriesHas()
        {
            int stories = 0;
            foreach (var series in BattleSeriesCatalog.All)
            {
                var named = new HashSet<string>();
                foreach (var (id, title) in StoryService.Catalog(series))
                {
                    stories++;
                    Assert.That(StoryScript.Pick(title, "en"), Is.Not.Empty, series.Id + "/" + id + " has a title");
                    var pack = StoryPack.Open(series, id);
                    try
                    {
                        foreach (string picture in pack.Script.Pictures())
                        {
                            named.Add("art/" + picture);
                            Assert.That(pack.Picture(picture), Is.Not.Null, series.Id + "/" + id + ": picture " + picture);
                        }
                        foreach (string sound in pack.Script.Presentation?.Sounds ?? Enumerable.Empty<string>())
                        {
                            named.Add("sound/" + sound);
                            Assert.That(pack.Sound(sound), Is.Not.Null, series.Id + "/" + id + ": sound " + sound);
                        }
                    }
                    finally { pack.Unload(); }
                }
                var kept = series.LoadAll<UnityEngine.Texture2D>(StoryPack.Art).Select(picture => "art/" + picture.name)
                    .Concat(series.LoadAll<UnityEngine.TextAsset>(StoryPack.Sounds).Select(sound => "sound/" + sound.name));
                Assert.That(kept, Is.EquivalentTo(named), series.Id + " keeps what its stories show, each once");
            }
            Assert.That(stories, Is.EqualTo(54));
        }
    }
}

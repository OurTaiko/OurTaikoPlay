using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class SongLanguageTests
    {
        [Test]
        public void ChartersAreTheMakerAndEachCoursesDesignerOnce()
        {
            const string courses = "COURSE:Hard\n#START\n1000,\n#END\nCOURSE:Oni\n#START\n1000,\n#END\nCOURSE:Edit\n#START\n1000,\n#END";
            Assert.That(SongInfo.Read("TITLE:Base\nMAKER:Someone\n" + courses).Charters(), Is.EqualTo("Someone"));
            Assert.That(SongInfo.Read("TITLE:Base\nMAKER:Someone\nNOTESDESIGNER3: Other \nNOTESDESIGNER4:Someone\n" + courses).Charters(),
                Is.EqualTo("Someone / Other"), "MAKER first, then the courses' own credits in file order, each name once.");
            Assert.That(SongInfo.Read("TITLE:Base\nNOTESDESIGNER2:Third\nNOTESDESIGNER3:Other\n" + courses).Charters(), Is.EqualTo("Third / Other"));
            Assert.That(SongInfo.Read("TITLE:Base\n" + courses).Charters(), Is.Empty);
            var online = new Online.OnlineChart { Title = "T", Maker = "Author" };
            online.Difficulties[3] = new Online.OnlineDifficulty { Course = "Oni", Maker = "Author" };
            online.Difficulties[4] = new Online.OnlineDifficulty { Course = "Edit", Maker = "Guest" };
            Assert.That(online.ToSongInfo("en").Charters(), Is.EqualTo("Author / Guest"), "A server chart's blocks carry their credits.");
        }

        const string Chart = "TITLE:Base title\nSUBTITLE:--Base subtitle\nTITLEJA:日本語の曲名\nSUBTITLEJA:--日本語の副題\nTITLEZH:中文歌名\nTITLEZH_TW:繁體歌名\nSUBTITLEKO:--한국어\nBPM:120\nCOURSE:Oni\nLEVEL:3\n#START\n1000,\n#END";

        [TestCase("zh", "中文歌名", "Base subtitle")]
        [TestCase("ko", "Base title", "한국어")]
        public void SelectedLanguageFallsBackToTheOriginalPerField(string language, string title, string subtitle)
        {
            var info = SongInfo.Read(Chart, language);
            Assert.That(info.Title, Is.EqualTo(title));
            Assert.That(info.Subtitle, Is.EqualTo(subtitle));
            Assert.That(TjaParser.Parse(Chart).Title, Is.EqualTo("Base title"), "Display language must not rewrite the playable chart.");
        }

        [Test]
        public void AnEmptyTranslationUsesTheOriginalTitleAndTheOldHeaderNamesAreRead()
        {
            Assert.That(SongInfo.Read(Chart + "\nTITLEZH:  ", "zh").Title, Is.EqualTo("Base title"), "No Japanese fallback.");
            Assert.That(SongInfo.Read(Chart, GeneralSettings.OriginalTitles).Title, Is.EqualTo("Base title"), "The original can be asked for by itself.");
            Assert.That(SongInfo.Read("TITLE:Base\nTITLEJP:日本語", "ja").Title, Is.EqualTo("日本語"));
            Assert.That(SongInfo.Read("TITLECN:简体\nTITLETW:繁體", "zh_tw").Title, Is.EqualTo("繁體"));
        }

        [TestCase("zh", "origin", "Base title")]
        [TestCase("en", "origin", "")]
        [TestCase("zh", "ja", "日本語の曲名")]
        [TestCase("zh", "zh", "")]
        [TestCase("zh", "en", "Base title")]
        [TestCase("origin", "en", "")]
        [TestCase("origin", "zh", "中文歌名")]
        [TestCase("zh", "off", "")]
        public void TheSecondTitleIsInItsLanguageElseTheOriginalAndNeverRepeatsTheTitle(string language, string second, string expected)
        {
            Assert.That(SongInfo.Read(Chart, language).SecondTitle(second), Is.EqualTo(expected));
            Assert.That(SongInfo.Read("TITLEZH:中文", "zh").SecondTitle("origin"), Is.Empty, "Without TITLE there is no original.");
            Assert.That(SongInfo.Read("TITLE:Same\nTITLEZH:Same", "zh").SecondTitle("origin"), Is.Empty);
        }

        [TestCase("zh", TextScript.SimplifiedChinese)]
        [TestCase("en", TextScript.Japanese)]
        [TestCase("origin", TextScript.Japanese)]
        public void ATranslationsScriptIsItsLanguagesAndTheOriginalsItsOwn(string second, TextScript expected)
            => Assert.That(SongInfo.Read("TITLE:六兆年\nTITLEZH:千年", "ja").SecondScript(second), Is.EqualTo(expected));

        [TestCase("TITLE:六兆年", TextScript.Japanese)]
        [TestCase("TITLE:千年\nSUBTITLE:--我们", TextScript.SimplifiedChinese)]
        public void TheOriginalTitlesScriptIsItsOwn(string chart, TextScript expected)
        {
            foreach (string language in new[] { "en", "ja", "zh" })
                Assert.That(SongInfo.Read(chart, language).OriginScript(), Is.EqualTo(expected), language);
        }

        [Test]
        public void OnlineMetadataUsesTheChosenTranslationThenTheOriginal()
        {
            var chart = new Online.OnlineChart { Title = "原題", Subtitle = "原副題" };
            chart.Titles["en"] = "Base";
            chart.Titles["ja"] = "日本語";
            chart.Titles["zh"] = "中文";
            chart.Subtitles["ja"] = "日本語副題";
            var selected = chart.ToSongInfo("zh");
            Assert.That(selected.Title, Is.EqualTo("中文"));
            Assert.That(selected.Subtitle, Is.EqualTo("原副題"), "No Japanese fallback for online songs.");
            Assert.That(chart.ToSongInfo("zh_tw").Title, Is.EqualTo("原題"));
            Assert.That(chart.ToSongInfo("ja").Subtitle, Is.EqualTo("日本語副題"));
            Assert.That(SongInfo.Read(chart.TitleHeaders(), "zh_tw").Title, Is.EqualTo("原題"), "The playable copy keeps the original as TITLE.");
            Assert.That(SongInfo.Read(chart.TitleHeaders(), "en").Title, Is.EqualTo("Base"));
        }

        [Test]
        public void GeneralLanguageIsSavedAndOldSettingsKeepTheirDefaults()
        {
            var settings = GameSettings.FromJson("{\"general\":null,\"audio\":{\"deviceBufferMs\":73}}");
            Assert.That(settings.general.Language, Is.EqualTo(GeneralSettings.SystemLanguage()), "No choice yet: the system's language.");
            settings.general.language = "zh";
            var saved = GameSettings.FromJson(settings.ToJson());
            Assert.That(saved.general.language, Is.EqualTo("zh"));
            Assert.That(saved.audio.deviceBufferMs, Is.EqualTo(73));
            saved.general.language = "unknown";
            Assert.That(saved.general.Language, Is.EqualTo(GeneralSettings.SystemLanguage()));
            saved.general.language = "zh_tw";
            Assert.That(saved.general.Language, Is.EqualTo("zh"), "Saves from before interface localization.");
        }

        [Test]
        public void SongLanguagesAreSavedAndOldSettingsShowTitlesAsBefore()
        {
            var general = GameSettings.FromJson("{\"general\":{\"language\":\"zh\"}}").general;
            Assert.That((general.SongLanguage, general.SongSecondLanguage), Is.EqualTo((GeneralSettings.InterfaceLanguage, GeneralSettings.OriginalTitles)));
            var settings = new GameSettings();
            settings.general.songLanguage = "ja"; settings.general.songSecondLanguage = "off";
            var saved = GameSettings.FromJson(settings.ToJson()).general;
            Assert.That((saved.SongLanguage, saved.SongSecondLanguage), Is.EqualTo(("ja", "off")));
            saved.songLanguage = "off"; saved.songSecondLanguage = "interface";
            Assert.That((saved.SongLanguage, saved.SongSecondLanguage), Is.EqualTo((GeneralSettings.InterfaceLanguage, GeneralSettings.OriginalTitles)), "Not choices of these.");
        }
    }
}

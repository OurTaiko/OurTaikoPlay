using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class SongLanguageTests
    {
        [Test]
        public void MakerHeaderIsReadForDisplay()
        {
            Assert.That(SongInfo.Read("TITLE:Base\nMAKER: Someone \nCOURSE:Oni\n#START\n1000,\n#END").Maker, Is.EqualTo("Someone"));
            Assert.That(SongInfo.Read("TITLE:Base\nCOURSE:Oni\n#START\n1000,\n#END").Maker, Is.Empty, "Without MAKER there is nothing to rotate in.");
            Assert.That(new Online.OnlineChart { Title = "T", Maker = "Author" }.ToSongInfo("en").Maker, Is.EqualTo("Author"));
        }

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
        [TestCase("zh_tw", "繁體歌名", "Base subtitle")]
        [TestCase("ko", "Base title", "한국어")]
        [TestCase("ja", "日本語の曲名", "日本語の副題")]
        [TestCase("en", "Base title", "Base subtitle")]
        public void SelectedLanguageFallsBackToTheOriginalPerField(string language, string title, string subtitle)
        {
            var info = SongInfo.Read(Chart, language);
            Assert.That(info.Title, Is.EqualTo(title));
            Assert.That(info.Subtitle, Is.EqualTo(subtitle));
            Assert.That(info.Courses()[0].Level, Is.EqualTo(3));
            Assert.That(TjaParser.Parse(Chart).Title, Is.EqualTo("Base title"), "Display language must not rewrite the playable chart.");
        }

        [Test]
        public void MissingAndEmptyTranslationsUseTheOriginalTitle()
        {
            Assert.That(SongInfo.Read(Chart + "\nTITLEZH:  ", "zh").Title, Is.EqualTo("Base title"), "No Japanese fallback.");
            Assert.That(SongInfo.Read("TITLE:Base\nTITLEJP:日本語", "ko").Title, Is.EqualTo("Base"));
            Assert.That(SongInfo.Read("TITLE:Base\nTITLEJP:日本語", "ja").Title, Is.EqualTo("日本語"));
            Assert.That(SongInfo.Read("TITLE:Base", "ko").Title, Is.EqualTo("Base"));
            Assert.That(SongInfo.Read("TITLEJA:日本語", "en").Title, Is.EqualTo("Untitled"), "Without TITLE there is no original to show.");
            Assert.That(SongInfo.Read("TITLECN:简体\nTITLETW:繁體", "zh_tw").Title, Is.EqualTo("繁體"));
        }

        [TestCase("zh", "Base title")]
        [TestCase("ja", "Base title")]
        [TestCase("en", "")]
        [TestCase("ko", "")]
        public void TheOriginalTitleIsShownOnlyBesideATranslation(string language, string expected)
        {
            Assert.That(SongInfo.Read(Chart, language).OriginTitle(), Is.EqualTo(expected));
            Assert.That(SongInfo.Read("TITLEZH:中文", "zh").OriginTitle(), Is.Empty, "Without TITLE there is no original.");
            Assert.That(SongInfo.Read("TITLE:Same\nTITLEZH:Same", "zh").OriginTitle(), Is.Empty);
        }

        [TestCase("TITLE:さくら", TextScript.Japanese)]
        [TestCase("TITLE:我们的歌", TextScript.SimplifiedChinese)]
        [TestCase("TITLE:我們的歌", TextScript.TraditionalChinese)]
        [TestCase("TITLE:Hello 123!", TextScript.Latin)]
        [TestCase("TITLE:六兆年", TextScript.Japanese)]
        [TestCase("TITLE:六兆年\nTITLEJA:六兆年\nTITLEZH:六兆年", TextScript.Japanese)]
        [TestCase("TITLE:千年\nTITLEJA:せんねん", TextScript.SimplifiedChinese)]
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
            var nav = new SettingsNavigator(SettingsCatalog.Pages(SoundPlatform.Desktop), settings);
            Assert.That(nav.Page.Title, Is.EqualTo(L10n.Get("Settings", "general.title")));
            nav.Confirm(); nav.Confirm();
            Assert.That(nav.SheetOptions, Is.EqualTo(new[] { "English", "日本語", "简体中文" }), "Each language in its own name.");
            nav.TapSheet(2);
            var saved = GameSettings.FromJson(nav.Settings.ToJson());
            Assert.That(saved.general.language, Is.EqualTo("zh"));
            Assert.That(saved.audio.deviceBufferMs, Is.EqualTo(73));
            Assert.That(saved.play.singlePlayerDrumPad, Is.EqualTo(new PlaySettings().singlePlayerDrumPad));
            Assert.That(GameSettings.FromJson("{}").general.Language, Is.EqualTo(GeneralSettings.SystemLanguage()));
            saved.general.language = "unknown";
            Assert.That(saved.general.Language, Is.EqualTo(GeneralSettings.SystemLanguage()));
            saved.general.language = "zh_tw";
            Assert.That(saved.general.Language, Is.EqualTo("zh"), "Saves from before interface localization.");
            saved.general.language = "ko";
            Assert.That(saved.general.Language, Is.EqualTo("en"));
        }
    }
}

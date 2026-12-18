using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class SettingsCatalogTests
    {
        static SettingsNavigator OnPage(string id, GameSettings settings = null)
        {
            var nav = new SettingsNavigator(SettingsCatalog.Pages(SoundPlatform.Desktop), settings ?? new GameSettings());
            nav.Move(nav.Pages.ToList().FindIndex(p => p.Id == id));
            nav.Confirm();
            return nav;
        }

        [Test]
        public void SettingsJsonKeepsDefaultsForMissingFields()
        {
            bool drumPad = new PlaySettings().singlePlayerDrumPad;
            Assert.That(new GameSettings().play.singlePlayerDrumPad, Is.EqualTo(drumPad));
            Assert.That(GameSettings.FromJson("{}").play.singlePlayerDrumPad, Is.EqualTo(drumPad));
            Assert.That(GameSettings.FromJson("").play.singlePlayerDrumPad, Is.EqualTo(drumPad));
            Assert.That(GameSettings.FromJson("{\"play\":{\"audioOffsetMs\":3}}").play.singlePlayerDrumPad, Is.EqualTo(drumPad));
            Assert.That(GameSettings.FromJson("{\"play\":null}").play.singlePlayerDrumPad, Is.EqualTo(drumPad));
            Assert.That(GameSettings.FromJson("{\"play\":{}}").display.targetFrameRate, Is.EqualTo(120));
            Assert.That(GameSettings.FromJson("{\"display\":{\"targetFrameRate\":60}}").display.vSync, Is.False);
            Assert.That(GameSettings.FromJson("{\"display\":{\"targetFrameRate\":60}}").display.fpsCounter, Is.True);
        }

        [TestCase(SoundPlatform.Android)]
        [TestCase(SoundPlatform.Desktop)]
        public void SidebarCanHideAndRestoreEveryCategoryAcrossSaves(SoundPlatform platform)
        {
            var catalog = SettingsCatalog.Pages(platform);
            var settings = GameSettings.FromJson("{\"general\":{\"language\":\"en\"},\"play\":{\"audioOffsetMs\":17}}");
            var nav = new SettingsNavigator(catalog, settings);
            var categories = new[] { "general", "controls", "play", "display", "sound", "accounts", "personal" };
            Assert.That(nav.Pages.Select(p => p.Id), Is.EqualTo(categories.Append("sidebar")));
            nav.Move(categories.Length);
            nav.Confirm();
            Assert.That(nav.Page.Rows.Select(r => r.Id), Is.EqualTo(categories.Select(id => "show-" + id)));

            for (int i = 0; i < categories.Length; i++)
            {
                Assert.That(nav.SetRow(i, 0), Is.EqualTo(SettingsNavigator.Result.Changed));
                Assert.That(nav.Page.Id, Is.EqualTo("sidebar"));
                Assert.That(nav.Row.Id, Is.EqualTo("show-" + categories[i]));
                Assert.That(nav.Pages.Select(p => p.Id), Is.EqualTo(categories.Skip(i + 1).Append("sidebar")));
            }

            nav = new SettingsNavigator(SettingsCatalog.Pages(platform), GameSettings.FromJson(nav.Settings.ToJson()));
            Assert.That(nav.Pages.Select(p => p.Id), Is.EqualTo(new[] { "sidebar" }));
            nav.Move(1);
            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Close));
            nav.Move(-1);
            nav.Confirm();
            for (int i = categories.Length - 1; i >= 0; i--)
            {
                Assert.That(nav.SetRow(i, 1), Is.EqualTo(SettingsNavigator.Result.Changed));
                Assert.That(nav.Page.Id, Is.EqualTo("sidebar"));
            }
            Assert.That(nav.Pages.Select(p => p.Id), Is.EqualTo(categories.Append("sidebar")));
            Assert.That(nav.Settings.play.audioOffsetMs, Is.EqualTo(17));
        }

        [Test]
        public void DrumPadStartsOffInTheEditorWhateverTheBuildTarget()
        {
            // Only Android and iOS players default to on; the Editor compiles with the active build
            // target's defines, so a Mac switched to iOS must not flip the default.
            Assert.That(new PlaySettings().singlePlayerDrumPad, Is.False);
        }

        [TestCase(true), TestCase(false)]
        public void ExplicitDrumPadChoiceSurvivesLoadingAndSaving(bool enabled)
        {
            var settings = GameSettings.FromJson("{\"play\":{\"singlePlayerDrumPad\":"
                + (enabled ? "true" : "false") + "}}");
            Assert.That(settings.play.singlePlayerDrumPad, Is.EqualTo(enabled));
            Assert.That(GameSettings.FromJson(settings.ToJson()).play.singlePlayerDrumPad, Is.EqualTo(enabled));
        }

        [Test]
        public void FrameRateOffers120By60AndUnlimited()
        {
            var nav = OnPage("display");
            Assert.That(nav.Row.Label, Is.EqualTo(L10n.Get("Settings", "display.frameRate")));
            Assert.That(nav.Row.Options, Is.EqualTo(new[] { "120", "60", L10n.Get("Settings", "display.unlimited") }));
            Assert.That(nav.Row.Get(nav.Settings), Is.Zero, "120 is the default.");
            nav.Confirm(); nav.Move(1); nav.Confirm();
            Assert.That(nav.Settings.display.targetFrameRate, Is.EqualTo(60));
            nav.Confirm(); nav.Move(1); nav.Confirm();
            Assert.That(nav.Settings.display.targetFrameRate, Is.EqualTo(DisplaySettings.Unlimited));
            Assert.That(nav.Settings.display.TargetFrameRate, Is.EqualTo(-1));
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).display.targetFrameRate, Is.EqualTo(-1));

            // An unknown value shows and applies as the default.
            var odd = new GameSettings { display = new DisplaySettings { targetFrameRate = 75 } };
            Assert.That(odd.display.TargetFrameRate, Is.EqualTo(120));
            nav = OnPage("display", odd);
            Assert.That(nav.Row.Get(nav.Settings), Is.Zero);
        }

        [TestCase(SoundPlatform.Android)]
        [TestCase(SoundPlatform.IOS)]
        public void PhonesKeepKeyboardMappingsAndFrameRateButNotVSync(SoundPlatform platform)
        {
            var pages = SettingsCatalog.Pages(platform);
            Assert.That(pages.Select(page => page.Id), Does.Contain("controls"));

            var display = pages.Single(page => page.Id == "display");
            display.Refresh(new GameSettings());
            Assert.That(display.Rows.Select(row => row.Id), Is.EqualTo(new[] { "frame-rate", "fps-counter", "chara-3d", "movie", "lane-opacity", "picture", "lyrics" }));
        }

        [Test]
        public void FpsCounterIsShownByDefaultAndCanBeHidden()
        {
            var nav = OnPage("display");
            Assert.That(nav.Page.Rows.Select(row => row.Id).Take(4), Is.EqualTo(new[] { "frame-rate", "vsync", "fps-counter", "chara-3d" }));
            nav.Move(2);
            Assert.That(nav.Row.Label, Is.EqualTo(L10n.Get("Settings", "display.fpsCounter")));
            Assert.That(nav.Settings.display.fpsCounter, Is.True);
            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Changed));
            Assert.That(nav.Settings.display.fpsCounter, Is.False);
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).display.fpsCounter, Is.False);
        }

        [Test]
        public void DesktopWindowIsA1080pWindowByDefaultAndCanGoFullscreen()
        {
            var nav = OnPage("display");
            nav.Move(4);
            Assert.That(nav.Row.Id, Is.EqualTo("window-mode"));
            Assert.That(nav.Row.Options, Is.EqualTo(new[] { "windowed", "fullscreen" }.Select(key => L10n.Get("Settings", "display." + key))),
                "Exclusive fullscreen is Windows only.");
            Assert.That(nav.Row.Get(nav.Settings), Is.Zero, "A window by default.");
            Assert.That(nav.Settings.display.WindowSize, Is.EqualTo(new Vector2Int(1920, 1080)));

            nav.Move(1);
            Assert.That(nav.Row.Id, Is.EqualTo("window-size"));
            Assert.That(nav.Row.Kind, Is.EqualTo(SettingKind.List));
            var sizes = DisplayWindow.Available;
            Assert.That(nav.Row.Options, Is.EqualTo(sizes.Select(size => size.x + " × " + size.y)));
            nav.Row.Set(nav.Settings, 0);
            Assert.That(nav.Settings.display.WindowSize, Is.EqualTo(sizes[0]));
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).display.WindowSize, Is.EqualTo(sizes[0]));

            // Fullscreen has no window size.
            nav.Move(-1);
            nav.Side(1);
            Assert.That(nav.Settings.display.windowMode, Is.EqualTo(WindowMode.Fullscreen));
            Assert.That(nav.Page.Rows.Select(row => row.Id), Does.Not.Contain("window-size"));
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).display.WindowMode, Is.EqualTo(WindowMode.Fullscreen));

            // An unknown mode is a window.
            Assert.That(GameSettings.FromJson("{\"display\":{\"windowMode\":9}}").display.WindowMode, Is.EqualTo(WindowMode.Windowed));
        }

        [Test]
        public void WindowsAlsoOffersExclusiveFullscreen()
        {
            var display = SettingsCatalog.Pages(SoundPlatform.Windows).Single(page => page.Id == "display");
            display.Refresh(new GameSettings());
            var mode = display.Rows.Single(row => row.Id == "window-mode");
            Assert.That(mode.Options.Last(), Is.EqualTo(L10n.Get("Settings", "display.exclusiveFullscreen")));

            // A Windows player's exclusive fullscreen is the borderless one elsewhere.
            var exclusive = new GameSettings { display = new DisplaySettings { windowMode = WindowMode.ExclusiveFullscreen } };
            Assert.That(mode.Get(exclusive), Is.EqualTo(2));
            var mac = SettingsCatalog.Pages(SoundPlatform.Desktop).Single(page => page.Id == "display");
            mac.Refresh(exclusive);
            Assert.That(mac.Rows.Single(row => row.Id == "window-mode").Get(exclusive), Is.EqualTo(1));
            Assert.That(DisplayWindow.Supported(WindowMode.ExclusiveFullscreen, false), Is.EqualTo(WindowMode.Fullscreen));
        }

        [Test]
        public void WindowSizesAreTheOnesThatFitTheDisplay()
        {
            Vector2Int[] Fitting(int w, int h) => DisplayWindow.SizesFitting(new Vector2Int(w, h)).ToArray();
            Assert.That(Fitting(1920, 1040), Is.EqualTo(new[] { new Vector2Int(1280, 720), new Vector2Int(1600, 900) }), "1080p less a taskbar.");
            Assert.That(Fitting(1440, 875), Is.EqualTo(new[] { new Vector2Int(1280, 720) }), "A 1440 × 900 Mac less its menu bar.");
            Assert.That(Fitting(1024, 600), Is.EqualTo(new[] { new Vector2Int(1280, 720) }), "The smallest when none fits.");
            Assert.That(Fitting(0, 0), Is.EqualTo(DisplayWindow.Sizes), "Every size when the display is unknown.");

            // A saved size the display cannot hold shrinks to the largest that fits.
            var small = Fitting(1920, 1040);
            Assert.That(DisplayWindow.Fit(new Vector2Int(3840, 2160), small), Is.EqualTo(new Vector2Int(1600, 900)));
            Assert.That(DisplayWindow.Fit(new Vector2Int(1600, 900), small), Is.EqualTo(new Vector2Int(1600, 900)));
            Assert.That(DisplayWindow.Fit(new Vector2Int(800, 600), small), Is.EqualTo(new Vector2Int(1280, 720)));
        }

        [Test]
        public void EntryModeListClampsAtBothEnds()
        {
            var flow = new EntryFlow(0, 2);
            Assert.That(flow.MoveMode(1, 10), Is.False, "No moves before the list is up.");
            flow.Join(EntryFlow.SideInputLockMs);
            double ready = EntryFlow.SideInputLockMs + EntryFlow.CloudGateMs + 1;
            Assert.That(flow.MoveMode(-1, ready), Is.False);
            Assert.That(flow.MoveMode(1, ready), Is.True);
            Assert.That(flow.SelectedMode, Is.EqualTo(1));
            Assert.That(flow.MoveMode(1, ready), Is.False);
            flow.Select(ready);
            Assert.That(flow.MoveMode(-1, ready), Is.False, "No moves after the decide.");
        }

        /// <summary>The device's default 演奏オプション are a setting: kept in settings.json, never with オート.</summary>
        [Test]
        public void DefaultSongOptionsAreASetting()
        {
            Assert.That(GameSettings.FromJson("{}").play.DefaultOptions.SameDefaults(new PlayOptions()), Is.True);
            Assert.That(GameSettings.FromJson("{\"play\":{\"defaultOptions\":null}}").play.defaultOptions, Is.Not.Null);
            Assert.That(GameSettings.HasDefaultOptions("{\"play\":{\"audioOffsetMs\":3}}"), Is.False);
            Assert.That(GameSettings.HasDefaultOptions(""), Is.False);
            var read = GameSettings.FromJson("{\"play\":{\"defaultOptions\":{\"auto\":true,\"speed\":99,\"inverse\":true,\"random\":1,\"neiro\":-1}}}");
            Assert.That((read.play.defaultOptions.speed, read.play.defaultOptions.inverse, read.play.defaultOptions.random, read.play.defaultOptions.neiro, read.play.defaultOptions.auto),
                Is.EqualTo((PlayOptions.MaxSpeed, true, RandomMode.Kimagure, PlayOptions.Mute, false)), "Out-of-range values are put right; オート is never read.");
            string json = read.ToJson();
            Assert.That(GameSettings.HasDefaultOptions(json), Is.True);
            Assert.That(json, Does.Not.Contain("auto\""));
            var copy = read.Clone();
            copy.play.defaultOptions.speed = 12;
            Assert.That(read.play.defaultOptions.speed, Is.EqualTo(PlayOptions.MaxSpeed), "A copy has its own.");
        }

        [Test]
        public void PersonalPageSetsTheDefaultSongOptions()
        {
            Assert.That(OnPage("play").Page.Rows.Select(row => row.Id), Has.None.StartsWith("default-"), "They are no longer on the Play page.");
            var nav = OnPage(SettingsCatalog.Personal);
            var rows = nav.Page.Rows.ToList();
            int first = rows.FindIndex(row => row.Id == "default-speed");
            Assert.That(rows.Skip(first).Take(5).Select(row => row.Id),
                Is.EqualTo(new[] { "default-speed", "default-vanish", "default-inverse", "default-random", "default-drum-sound" }));
            Assert.That(nav.Page.Groups[nav.Page.GroupOf(first)].Title, Is.EqualTo(L10n.Get("Settings", "personal.group.defaultOptions")));
            Assert.That(rows.Select(row => row.Label), Has.None.EqualTo(L10n.Get("Menu", "options.auto")), "オート is never a default.");
            var settings = nav.Settings;
            var speed = rows[first];
            Assert.That(speed.Options.Count, Is.EqualTo(22), "0.1 to 2.0, then 3.0 and 4.0, as on the option panel.");
            Assert.That(speed.Display(settings), Is.EqualTo("1.0"));
            speed.Set(settings, speed.Options.Count - 1);
            Assert.That(settings.play.defaultOptions.speed, Is.EqualTo(40));
            Assert.That(speed.Display(settings), Is.EqualTo("4.0"));
            rows[first + 1].Set(settings, 1); rows[first + 2].Set(settings, 1);
            Assert.That((settings.play.defaultOptions.display, settings.play.defaultOptions.inverse), Is.EqualTo((true, true)));
            rows[first + 3].Set(settings, 2);
            Assert.That(settings.play.defaultOptions.random, Is.EqualTo(RandomMode.Detarame));
            var sound = rows[first + 4];
            Assert.That(sound.Options[0], Is.EqualTo(L10n.Get("Menu", "options.neiro.0")));
            Assert.That(sound.Options[sound.Options.Count - 1], Is.EqualTo(L10n.Get("Menu", "options.mute")));
            sound.Set(settings, sound.Options.Count - 1);
            Assert.That(settings.play.defaultOptions.neiro, Is.EqualTo(PlayOptions.Mute));
            Assert.That(sound.Get(settings), Is.EqualTo(sound.Options.Count - 1));
            sound.Set(settings, 3);
            Assert.That(settings.play.defaultOptions.neiro, Is.EqualTo(3));
        }

        /// <summary>
        /// The Personal page has every setting an account carries (Online.PlayerGameSettings) and no
        /// other, and it alone tells signed-in players where their account's are changed.
        /// </summary>
        [Test]
        public void PersonalPageHasTheSettingsAnAccountCarriesAndSaysWhereTheyAreChanged()
        {
            var pages = SettingsCatalog.Pages(SoundPlatform.Desktop);
            var personal = pages.Single(page => page.Banner == SettingBanner.Accounts);
            Assert.That(personal.Id, Is.EqualTo(SettingsCatalog.Personal));
            Assert.That(personal.Rows.Select(row => row.Id), Is.EqualTo(new[]
                { "default-speed", "default-vanish", "default-inverse", "default-random", "default-drum-sound", "score-table-courses",
                  "score-table-scope", "timing-display", "judge-counter", "practice-timing-review" }));

            Assert.That(SettingsCatalog.AccountNotice(null, ""), Is.Null, "Guests play with the page's settings: nothing to say.");
            Assert.That(SettingsCatalog.AccountNotice("Don", null), Is.EqualTo(L10n.Format("Settings", "personal.account", "1P Don", "net.ourtaiko.org")));
            Assert.That(SettingsCatalog.AccountNotice(null, "Katsu"), Does.Contain("2P Katsu").And.Not.Contain("1P"));
            Assert.That(SettingsCatalog.AccountNotice("Don", "Katsu"), Does.Contain("1P Don · 2P Katsu").And.Contain("net.ourtaiko.org"));
        }

        /// <summary>The Personal page was "statistics": hidden under that id, it is still hidden.</summary>
        [Test]
        public void APersonalPageHiddenUnderItsFormerIdStaysHidden()
        {
            var settings = GameSettings.FromJson("{\"general\":{\"hiddenSettingsPages\":[\"sound\",\"statistics\"]}}");
            Assert.That(settings.general.hiddenSettingsPages, Is.EqualTo(new[] { "sound", SettingsCatalog.Personal }));
            var nav = new SettingsNavigator(SettingsCatalog.Pages(SoundPlatform.Desktop), settings);
            Assert.That(nav.Pages.Select(page => page.Id), Has.None.EqualTo(SettingsCatalog.Personal));
        }
    }
}

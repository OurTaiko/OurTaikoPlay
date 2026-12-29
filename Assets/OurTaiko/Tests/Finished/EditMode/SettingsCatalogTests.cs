using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class SettingsCatalogTests
    {
        [Test]
        public void SettingsJsonKeepsDefaultsForMissingFields()
        {
            bool drumPad = new PlaySettings().singlePlayerDrumPad;
            Assert.That(GameSettings.FromJson("{\"play\":{\"audioOffsetMs\":3}}").play.singlePlayerDrumPad, Is.EqualTo(drumPad));
            Assert.That(GameSettings.FromJson("{\"display\":{\"targetFrameRate\":60}}").display.vSync, Is.False);
            Assert.That(GameSettings.FromJson("{\"display\":{\"targetFrameRate\":60}}").display.fpsCounter, Is.True);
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

        /// <summary>The device's default 演奏オプション are a setting: kept in settings.json, never with オート.</summary>
        [Test]
        public void DefaultSongOptionsAreASetting()
        {
            Assert.That(GameSettings.FromJson("{}").play.DefaultOptions.SameDefaults(new PlayOptions()), Is.True);
            Assert.That(GameSettings.HasDefaultOptions("{\"play\":{\"audioOffsetMs\":3}}"), Is.False);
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

        /// <summary>
        /// The rows marked personal are the settings an account can carry (Online.PlayerGameSettings), and
        /// each says after its own description that the account's comes first.
        /// </summary>
        [Test]
        public void TheSettingsAnAccountCanCarryAreMarkedPersonal()
        {
            var rows = SettingsCatalog.Pages(SoundPlatform.Desktop).SelectMany(page => page.Rows).ToArray();
            Assert.That(rows.Where(row => row.IsPersonal).Select(row => row.Id), Is.EquivalentTo(new[]
            {
                "language", "song-language", "song-second-language", "timing-display", "judge-counter",
                "default-speed", "default-vanish", "default-inverse", "default-random", "default-drum-sound",
                "practice-timing-review", "score-table-courses", "score-table-scope",
            }));
            foreach (var row in rows)
                Assert.That(row.Description.EndsWith("\n" + SettingsCatalog.PersonalNote()), Is.EqualTo(row.IsPersonal), row.Id);
        }
    }
}

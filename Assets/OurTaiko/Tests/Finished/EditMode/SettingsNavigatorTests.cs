using System.Linq;
using NUnit.Framework;
using UnityEngine.InputSystem;

namespace OurTaiko.Tests
{
    public sealed class SettingsNavigatorTests
    {
        static SettingsNavigator Navigator(GameSettings settings = null)
            => new SettingsNavigator(SettingsCatalog.Pages(SoundPlatform.Desktop), settings ?? new GameSettings());

        static SettingsNavigator OnPage(string id, GameSettings settings = null)
        {
            var nav = Navigator(settings);
            nav.Move(nav.Pages.ToList().FindIndex(p => p.Id == id));
            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Entered));
            return nav;
        }

        [Test]
        public void AdjustingANumberAppliesOnDonAndBackRestoresIt()
        {
            var nav = OnPage("play");
            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Entered));
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Adjust));
            nav.Move(-12);
            Assert.That(nav.AdjustValue, Is.EqualTo(-12));
            Assert.That(nav.Settings.play.audioOffsetMs, Is.Zero, "Moving does not apply.");
            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Changed));
            Assert.That(nav.Settings.play.audioOffsetMs, Is.EqualTo(-12));

            nav.Confirm();
            nav.Move(5);
            Assert.That(nav.Back(), Is.EqualTo(SettingsNavigator.Result.Returned));
            Assert.That(nav.Settings.play.audioOffsetMs, Is.EqualTo(-12));
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Rows));
        }

        [Test]
        public void AListOpensTheSheetOnItsValue()
        {
            var nav = OnPage("general", new GameSettings { general = new GeneralSettings { language = "en" } });
            Assert.That(nav.Row.Kind, Is.EqualTo(SettingKind.List));
            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Entered));
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Sheet));
            Assert.That(nav.SheetIndex, Is.Zero);
            Assert.That(nav.SheetOptions, Is.EqualTo(GeneralSettings.LanguageNames));
            nav.Move(2);
            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Changed));
            Assert.That(nav.Settings.general.language, Is.EqualTo("zh"));
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Rows));

            nav.Confirm();
            Assert.That(nav.SheetIndex, Is.EqualTo(2), "The sheet opens on the current language.");
            Assert.That(nav.Back(), Is.EqualTo(SettingsNavigator.Result.Returned));
            Assert.That(nav.Settings.general.language, Is.EqualTo("zh"));
        }

        [Test]
        public void KeyRowsAddRemoveResetAndClear()
        {
            var nav = OnPage("controls");
            Assert.That(nav.Row.Key, Is.EqualTo(InputKey.LeftDon));
            Assert.That(nav.Row.Display(nav.Settings), Is.EqualTo("F"));
            nav.Confirm();
            Assert.That(nav.SheetOptions, Is.EqualTo(new[] { L10n.Get("Settings", "keys.add"), L10n.Format("Settings", "keys.remove", "F"),
                L10n.Get("Settings", "keys.reset"), L10n.Get("Settings", "keys.clear") }));

            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Entered));
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Capture));
            Assert.That(nav.CaptureKey(Key.G), Is.EqualTo(SettingsNavigator.Result.Changed));
            Assert.That(nav.Settings.general.keyboard.Get(InputKey.LeftDon), Is.EqualTo(new[] { Key.F, Key.G }));

            nav.Confirm();
            nav.Move(1);
            Assert.That(nav.Confirm(), Is.EqualTo(SettingsNavigator.Result.Changed), "Remove F.");
            Assert.That(nav.Settings.general.keyboard.Get(InputKey.LeftDon), Is.EqualTo(new[] { Key.G }));

            nav.Confirm();
            nav.Move(3);
            nav.Confirm();
            Assert.That(nav.Settings.general.keyboard.Get(InputKey.LeftDon), Is.Empty, "Clear All.");
            Assert.That(nav.Row.Display(nav.Settings), Is.EqualTo(L10n.Get("Settings", "value.unbound")));

            nav.Confirm();
            nav.Move(1);
            nav.Confirm();
            Assert.That(nav.Settings.general.keyboard.Get(InputKey.LeftDon), Is.EqualTo(new[] { Key.F }), "Reset to Default.");

            nav.Confirm(); nav.Confirm();
            Assert.That(nav.Back(), Is.EqualTo(SettingsNavigator.Result.Returned));
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Sheet), "Back from capturing returns to the sheet.");
        }

        [Test]
        public void TapsSelectThenConfirm()
        {
            var nav = Navigator();
            Assert.That(nav.TapPage(2), Is.EqualTo(SettingsNavigator.Result.Moved));
            Assert.That(nav.Zone, Is.EqualTo(SettingsZone.Rail));
            Assert.That(nav.TapPage(2), Is.EqualTo(SettingsNavigator.Result.Entered), "Tapping the selected category opens it.");
            Assert.That(nav.TapRow(5), Is.EqualTo(SettingsNavigator.Result.Moved));
            Assert.That(nav.Row.Id, Is.EqualTo("drum-pad"));
            Assert.That(nav.TapRow(5), Is.EqualTo(SettingsNavigator.Result.Changed));
            Assert.That(nav.SetRow(0, 7), Is.EqualTo(SettingsNavigator.Result.Changed));
            Assert.That(nav.Settings.play.audioOffsetMs, Is.EqualTo(7));
            Assert.That(nav.TapPage(nav.Pages.Count), Is.EqualTo(SettingsNavigator.Result.Moved));
            Assert.That(nav.TapPage(nav.Pages.Count), Is.EqualTo(SettingsNavigator.Result.Close));
        }
    }
}

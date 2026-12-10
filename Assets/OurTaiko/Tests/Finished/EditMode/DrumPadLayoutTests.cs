using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>Issue #173: the touch drum's layouts. Points are in design widths from the bottom-left corner.</summary>
    public sealed class DrumPadLayoutTests
    {
        static InputKey Centre(float x, float y, int size = 100) => DrumPad.Zone(DrumPadLayout.Centre, size, x, y);
        static InputKey Sides(float x, float y, int size = 100) => DrumPad.Zone(DrumPadLayout.Sides, size, x, y);

        [Test]
        public void CentreKeepsTheOriginalHalfDrum()
        {
            Assert.That(Centre(0.45f, 0.03f), Is.EqualTo(InputKey.LeftDon));
            Assert.That(Centre(0.55f, 0.2f), Is.EqualTo(InputKey.RightDon));
            Assert.That(Centre(0.5f - 0.27f, 0.01f), Is.EqualTo(InputKey.LeftKa), "Just outside the rim.");
            Assert.That(Centre(0.02f, 0.02f), Is.EqualTo(InputKey.LeftKa), "The corners are ka.");
            Assert.That(Centre(0.98f, 0.02f), Is.EqualTo(InputKey.RightKa));
            Assert.That(Centre(0.25f, 0.4f), Is.EqualTo(InputKey.LeftKa));
        }

        [Test]
        public void SidesPutsAQuarterDrumInEachBottomCorner()
        {
            Assert.That(Sides(0.02f, 0.02f), Is.EqualTo(InputKey.LeftDon));
            Assert.That(Sides(0.98f, 0.02f), Is.EqualTo(InputKey.RightDon));
            Assert.That(Sides(0.2f, 0.1f), Is.EqualTo(InputKey.LeftDon));
            Assert.That(Sides(0.8f, 0.1f), Is.EqualTo(InputKey.RightDon));
            // The same ellipse as the centre drum (radii 0.262 and 0.242 of the width), about each corner.
            Assert.That(Sides(0.255f, 0.01f), Is.EqualTo(InputKey.LeftDon));
            Assert.That(Sides(0.27f, 0.01f), Is.EqualTo(InputKey.LeftKa));
            Assert.That(Sides(0.73f, 0.01f), Is.EqualTo(InputKey.RightKa));
            Assert.That(Sides(0.01f, 0.235f), Is.EqualTo(InputKey.LeftDon));
            Assert.That(Sides(0.01f, 0.25f), Is.EqualTo(InputKey.LeftKa));
            Assert.That(Sides(0.45f, 0.03f), Is.EqualTo(InputKey.LeftKa), "The middle, where the centre drum was, is ka.");
            Assert.That(Sides(0.55f, 0.03f), Is.EqualTo(InputKey.RightKa));
            Assert.That(Sides(0.25f, 0.4f), Is.EqualTo(InputKey.LeftKa));
        }

        [Test]
        public void PointsBesideTheDesignAreaCountOnAWiderScreen()
        {
            // A 19.5:9 phone shows a black bar a tenth of a design width wide on each side.
            Assert.That(Sides(-0.1f, 0.05f), Is.EqualTo(InputKey.LeftDon));
            Assert.That(Sides(1.1f, 0.05f), Is.EqualTo(InputKey.RightDon));
            Assert.That(Sides(-0.1f, 0.3f), Is.EqualTo(InputKey.LeftKa));
            Assert.That(Centre(-0.1f, 0.05f), Is.EqualTo(InputKey.LeftKa));
        }

        [Test]
        public void TheSizeScalesTheDrumAboutItsCentre()
        {
            Assert.That(Centre(0.5f - 0.27f, 0.01f, 110), Is.EqualTo(InputKey.LeftDon));
            Assert.That(Centre(0.5f - 0.20f, 0.01f, 50), Is.EqualTo(InputKey.LeftKa));
            Assert.That(Centre(0.5f - 0.12f, 0.01f, 50), Is.EqualTo(InputKey.LeftDon));
            Assert.That(Centre(0.51f, 0.35f, 150), Is.EqualTo(InputKey.RightDon), "A large drum reaches into the top half.");
            Assert.That(Centre(0.51f, 0.37f, 150), Is.EqualTo(InputKey.RightKa));
            Assert.That(Sides(0.38f, 0.01f, 150), Is.EqualTo(InputKey.LeftDon));
            Assert.That(Sides(0.45f, 0.01f, 150), Is.EqualTo(InputKey.LeftKa), "The two drums never meet.");
            Assert.That(Sides(0.86f, 0.01f, 50), Is.EqualTo(InputKey.RightKa));
            Assert.That(Sides(0.88f, 0.01f, 50), Is.EqualTo(InputKey.RightDon));
        }

        [Test]
        public void TheSizeSettingIsASliderFromHalfToOneAndAHalf()
        {
            Assert.That(new GameSettings().play.DrumPadSizePercent, Is.EqualTo(100));
            Assert.That(GameSettings.FromJson("{\"play\":{\"audioOffsetMs\":3}}").play.DrumPadSizePercent, Is.EqualTo(100));
            Assert.That(GameSettings.FromJson("{\"play\":{\"drumPadSizePercent\":900}}").play.drumPadSizePercent, Is.EqualTo(150));
            Assert.That(GameSettings.FromJson("{\"play\":{\"drumPadSizePercent\":0}}").play.drumPadSizePercent, Is.EqualTo(50));
            var nav = OnPlay();
            Focus(nav, "drum-pad-size");
            Assert.That(nav.Row.Kind, Is.EqualTo(SettingKind.Slider));
            Assert.That(nav.Row.Display(nav.Settings), Is.EqualTo("100%"));
            nav.Confirm();
            nav.Side(1); nav.Side(1);
            Assert.That(DrumPadPreview.Previewed(nav).SizePercent, Is.EqualTo(110), "The picture follows the value before it is kept.");
            Assert.That(nav.Settings.play.DrumPadSizePercent, Is.EqualTo(100));
            nav.Confirm();
            Assert.That(nav.Settings.play.DrumPadSizePercent, Is.EqualTo(110));
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).play.DrumPadSizePercent, Is.EqualTo(110));
        }

        [Test]
        public void ThePreviewShowsOnlyOnTheRowsThatShapeTheDrum()
        {
            var nav = OnPlay();
            var shown = new System.Collections.Generic.List<string>();
            for (int i = 0; i < nav.Page.Rows.Count; i++)
            {
                if (i > 0) nav.Move(1);
                if (DrumPadPreview.Shows(nav)) shown.Add(nav.Row.Id);
            }
            Assert.That(shown, Is.EqualTo(new[] { "drum-pad-layout", "drum-pad-size" }));
            Focus(nav, "drum-pad-layout");
            Assert.That(DrumPadPreview.Previewed(nav).Layout, Is.EqualTo(DrumPadLayout.Centre));
            nav.Confirm();
            Assert.That(DrumPadPreview.Shows(nav), Is.True, "Still there while the row is being adjusted.");
        }

        static void Focus(SettingsNavigator nav, string rowId)
            => nav.Move(nav.Page.Rows.ToList().FindIndex(r => r.Id == rowId) - nav.RowIndex);

        static SettingsNavigator OnPlay()
        {
            var nav = new SettingsNavigator(SettingsCatalog.Pages(SoundPlatform.Desktop), new GameSettings());
            nav.Move(nav.Pages.ToList().FindIndex(p => p.Id == "play"));
            nav.Confirm();
            return nav;
        }

        [Test]
        public void TheLayoutSettingDefaultsToCentreAndSitsUnderTheDrumpadSwitch()
        {
            Assert.That(new GameSettings().play.DrumPadLayout, Is.EqualTo(DrumPadLayout.Centre));
            Assert.That(GameSettings.FromJson("{\"play\":{\"audioOffsetMs\":3}}").play.DrumPadLayout, Is.EqualTo(DrumPadLayout.Centre),
                "Settings files without this field keep the drum where it was.");
            Assert.That(GameSettings.FromJson("{\"play\":{\"drumPadLayout\":9}}").play.drumPadLayout, Is.EqualTo(DrumPadLayout.Centre),
                "An unknown value falls back to the default.");
            var nav = OnPlay();
            var group = nav.Page.Groups.Single(g => g.Title == L10n.Get("Settings", "play.group.touch"));
            Assert.That(group.Rows.Select(r => r.Id), Is.EqualTo(new[] { "drum-pad", "drum-pad-layout", "drum-pad-size" }));
            Focus(nav, "drum-pad-layout");
            Assert.That(nav.Row.Kind, Is.EqualTo(SettingKind.Choice));
            var names = new[] { L10n.Get("Settings", "play.drumPadLayout.centre"), L10n.Get("Settings", "play.drumPadLayout.sides") };
            Assert.That(nav.Row.Options, Is.EqualTo(names));
            Assert.That(nav.Row.Display(nav.Settings), Is.EqualTo(names[0]));
            nav.Side(1);
            Assert.That(nav.Settings.play.DrumPadLayout, Is.EqualTo(DrumPadLayout.Sides));
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).play.DrumPadLayout, Is.EqualTo(DrumPadLayout.Sides));
        }
    }
}

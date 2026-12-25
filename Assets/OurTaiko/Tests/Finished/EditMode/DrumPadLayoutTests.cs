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
    }
}

using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    public sealed class DanSelectLogicTests
    {
        /// <summary>
        /// The ribbon shows RibbonChips courses of a longer page and scrolls only as far as brings the
        /// selected one into view; a page that fits never scrolls.
        /// </summary>
        [Test]
        public void TheRibbonScrollsOnlyToKeepTheSelectedCourseInView()
        {
            int shown = DanSelectScene.RibbonChips;
            Assert.That(DanSelectScene.FirstShown(5, 0, shown, shown), Is.Zero);
            Assert.That(DanSelectScene.FirstShown(shown - 1, 0, 30, shown), Is.Zero, "the last place of the row");
            Assert.That(DanSelectScene.FirstShown(shown, 0, 30, shown), Is.EqualTo(1), "one past it scrolls one");
            Assert.That(DanSelectScene.FirstShown(12, 5, 30, shown), Is.EqualTo(5), "in view: no scroll");
            Assert.That(DanSelectScene.FirstShown(3, 5, 30, shown), Is.EqualTo(3));
            Assert.That(DanSelectScene.FirstShown(29, 0, 30, shown), Is.EqualTo(30 - shown), "a wrap to the end");
            Assert.That(DanSelectScene.FirstShown(0, 30 - shown, 30, shown), Is.Zero, "and back to the start");
            Assert.That(DanSelectScene.ChipX(3, 1), Is.EqualTo(DanSelectScene.RibbonLeft + 2 * DanSelectScene.RibbonPitch));
        }

        [Test]
        public void KaWrapsTheRibbonAndDonOpensOnlyPlayableCourses()
        {
            var flow = new DanSelectFlow(3, i => i != 1);
            Assert.That(flow.Move(-1, 0), Is.True);
            Assert.That(flow.Selected, Is.EqualTo(2), "Left of the first is the last.");
            Assert.That(flow.Move(1, 10), Is.True);
            Assert.That(flow.Move(1, 20), Is.True);
            Assert.That(flow.Selected, Is.EqualTo(1));
            Assert.That(flow.Open(30), Is.False, "A greyed course does not open.");
            Assert.That(flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));
            flow.Move(1, 40);
            Assert.That(flow.Open(50), Is.True);
            Assert.That(flow.Cursor, Is.EqualTo(DanSelectFlow.Choice.No), "いいえ is selected first.");
            Assert.That(flow.Move(1, 60), Is.False, "The ribbon is still while the confirmation is up.");
        }

        [Test]
        public void TheConfirmationWaitsHalfASecondThenKaClampsAndDonDecides()
        {
            var flow = new DanSelectFlow(2, null);
            flow.Open(1000);
            Assert.That(flow.MoveChoice(-1, 1400), Is.False, "Input lock.");
            Assert.That(flow.Decide(1400), Is.Null);
            Assert.That(flow.MoveChoice(-1, 1500), Is.True);
            Assert.That(flow.Cursor, Is.EqualTo(DanSelectFlow.Choice.Yes));
            flow.MoveChoice(-1, 1510);
            Assert.That(flow.MoveChoice(-1, 1520), Is.False, "Clamped at オプション.");
            Assert.That(flow.Decide(1530), Is.EqualTo(DanSelectFlow.Choice.Option));
            Assert.That(flow.State, Is.EqualTo(DanSelectFlow.Phase.Options));
            Assert.That(flow.Back(), Is.False, "The option panel closes itself.");
            flow.OptionsClosed();
            Assert.That(flow.State, Is.EqualTo(DanSelectFlow.Phase.Confirm));
            flow.MoveChoice(1, 1600);
            Assert.That(flow.Decide(1610), Is.EqualTo(DanSelectFlow.Choice.Yes));
            Assert.That(flow.State, Is.EqualTo(DanSelectFlow.Phase.Started));
        }

        [Test]
        public void LevelPicturesRunFromOneStarToTenPlus()
        {
            Assert.That(DanSelectScene.LevelPicture(1, 11), Is.Zero);
            Assert.That(DanSelectScene.LevelPicture(7, 11), Is.EqualTo(6));
            Assert.That(DanSelectScene.LevelPicture(10, 11), Is.EqualTo(9));
            Assert.That(DanSelectScene.LevelPicture(11, 11), Is.EqualTo(10), "★10+");
            Assert.That(DanSelectScene.LevelPicture(13, 11), Is.EqualTo(10), "anything higher is ★10+ too");
            Assert.That(DanSelectScene.LevelPicture(0, 11), Is.Zero);
        }

        [Test]
        public void NoAndBackCloseTheConfirmationAndBackLeavesTheRibbon()
        {
            var flow = new DanSelectFlow(1, null);
            flow.Open(0);
            Assert.That(flow.Decide(600), Is.EqualTo(DanSelectFlow.Choice.No));
            Assert.That(flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));
            flow.Open(700);
            Assert.That(flow.Point(DanSelectFlow.Choice.Yes, 800), Is.False, "Taps wait for the lock too.");
            Assert.That(flow.Back(), Is.True);
            Assert.That(flow.State, Is.EqualTo(DanSelectFlow.Phase.Browsing));
            Assert.That(flow.Back(), Is.True);
            Assert.That(flow.State, Is.EqualTo(DanSelectFlow.Phase.Left));
            Assert.That(new DanSelectFlow(0, null).Open(0), Is.False, "Nothing to open without courses.");
            Assert.That(new DanSelectFlow(3, null, 7).Selected, Is.EqualTo(1));
        }

        /// <summary>
        /// Issue #240: a touch screen has no back key (and iOS no back gesture), so the screen has a
        /// back button. It hands its tap on, is a round icon button with the back arrow (no text),
        /// and stands in the corner left of the ribbon, clear of a chip (88 px wide at ChipScale)
        /// scrolling out of the row.
        /// </summary>
        [Test]
        public void TheBackButtonHandsItsTapOnAndStandsClearOfTheRibbon()
        {
            var canvas = new GameObject("Canvas", typeof(Canvas));
            try
            {
                int taps = 0;
                var button = new DanBackButton((RectTransform)canvas.transform, () => taps++);
                Assert.That(button.root.parent, Is.EqualTo(canvas.transform));
                button.hit.Clicked();
                Assert.That(taps, Is.EqualTo(1));
                Assert.That(button.root.Find("Face/ArrowShaft"), Is.Not.Null, "The back arrow is drawn on the face.");
                Assert.That(button.root.GetComponentInChildren<TMPro.TMP_Text>(), Is.Null, "An icon, not a text button.");
                Assert.That(button.root.GetComponent<PressedFace>(), Is.Not.Null);
                Assert.That(button.root.sizeDelta, Is.EqualTo(new Vector2(DanBackButton.Size, DanBackButton.Size)));
                // The root's pivot is its middle: its left edge is at Left.
                Assert.That(button.root.anchoredPosition.x - DanBackButton.Size / 2, Is.EqualTo(DanBackButton.Left).Within(0.001f));
                Assert.That(-button.root.anchoredPosition.y - DanBackButton.Size / 2, Is.EqualTo(DanBackButton.Top).Within(0.001f));
                float leavingChipLeft = DanSelectScene.RibbonLeft - DanSelectScene.RibbonPitch - 44 * DanSelectScene.ChipScale;
                Assert.That(DanBackButton.Left, Is.GreaterThanOrEqualTo(0));
                Assert.That(DanBackButton.Left + DanBackButton.Size, Is.LessThanOrEqualTo(leavingChipLeft));
            }
            finally { Object.DestroyImmediate(canvas); }
        }
    }
}

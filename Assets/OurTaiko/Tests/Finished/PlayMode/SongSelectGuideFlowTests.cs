using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Song select's top-left control guide: a stick on each rim in turn, for one player, two players
    /// and practice, while the wheel is browsed; it goes when the courses come up and is back after them.
    /// The course panel has its own at its foot: ka selects, don decides.
    /// </summary>
    public sealed class SongSelectGuideFlowTests
    {
        PlayOptions originalFirst, originalSecond;

        [SetUp]
        public void SetUp()
        {
            originalFirst = PlayOptions.Shared; originalSecond = PlayOptions.Second;
            PlayOptions.Shared = new PlayOptions(); PlayOptions.Second = new PlayOptions();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            PlayOptions.Shared = originalFirst; PlayOptions.Second = originalSecond;
            var switcher = SceneSwitcher.Instance;
            if (switcher != null)
            {
                switcher.PracticeMode = false;
                switcher.SetSeats(Side.P1);
                Object.Destroy(switcher.gameObject);
            }
            yield return TestScenes.Alone("SongSelectGuideTearDown");
        }

        [UnityTest]
        public IEnumerator TheGuideLoopsWhileBrowsingAndGoesWithTheCourses()
        {
            yield return Open(practice: false);
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            var manager = select.Manager;
            Assert.That(select.Guide, Is.Not.Null, "The scene's overlay art names the select loop.");
            Assert.That(select.Guide.Image.sprite, Is.Not.Null);
            Assert.That(select.Guide.Image.raycastTarget, Is.False, "The guide takes no taps from the wheel.");
            yield return IsPlaying(select);
            Assert.That(select.CourseGuide.Alpha, Is.Zero, "The course panel's guide waits for the courses.");
            Assert.That(select.CourseGuide.Root.gameObject.activeSelf, Is.False);

            manager.OpenFolderAt(0); manager.Navigate(3);
            yield return Waits.Until(() => select.IsSettled, "The wheel did not come to rest.");
            // The picture is of the loop's first ka.
            yield return Waits.Until(() => select.Guide.Frame >= 30 && select.Guide.Frame < 80, "The guide did not reach its first ka.");
            TestCapture.Capture("SongSelectGuide.png");

            manager.Confirm();
            Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.CourseSelect));
            yield return Waits.Until(() => select.CourseFade >= 1, "The courses did not come up.");
            Assert.That(select.Guide.Image.color.a, Is.Zero, "The guide goes with the header as the courses come up.");
            yield return CourseGuideIsPlaying(select);
            TestCapture.Capture("SongSelectGuideCourses.png");
            Assert.That(manager.Cursor.Selected, Is.EqualTo(Difficulty.Back), "last_difficulty -1 starts on もどる.");
            manager.Confirm();
            Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.Browsing));
            yield return null;
            Assert.That(select.CourseGuide.Alpha, Is.Zero, "The course panel's guide goes with the panel.");
            yield return IsPlaying(select);

            manager.JoinSecond();
            yield return Waits.Until(() => select.view.nameplateGroup2P.alpha >= 1, "2P's plate did not fade in.");
            yield return IsPlaying(select);
            TestCapture.Capture("SongSelectGuideTwoPlayers.png");
        }

        [UnityTest]
        public IEnumerator TheCoursePanelsGuideIsClearOfWhatIsAroundIt()
        {
            yield return Open(practice: false);
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            var manager = select.Manager;
            var view = select.view;
            manager.OpenFolderAt(0); manager.Navigate(3);
            Assert.That(manager.FocusedSong.name, Is.EqualTo(TestSongs.TestPulse), "A song with both Oni and Ura: the Ura switch shows.");
            yield return Waits.Until(() => select.IsSettled, "The wheel did not come to rest.");
            manager.Confirm();
            yield return Waits.Until(() => select.CourseFade >= 1 && manager.AcceptsInput(), "The courses did not come up.");
            yield return null;
            Assert.That(select.CourseGuide.SelectLabel.text, Is.EqualTo(L10n.Get("Menu", "select.guideSelect")));
            Assert.That(select.CourseGuide.DecideLabel.text, Is.EqualTo(L10n.Get("Menu", "select.guideDecide")));
            Assert.That(select.UraButton.Visible, Is.True);
            IsClearOf(select, select.UraButton.Root);
            IsClearOf(select, view.overlays.inviteBubble.rectTransform);
            foreach (var card in view.cards) IsClearOf(select, card.board.rectTransform);
            foreach (var button in new[] { view.back, view.option }) IsClearOf(select, button.rectTransform);
            IsClearOf(select, view.nameplate.RectTransform);

            // The option boards stand beside it, 1P's on the left and 2P's on the right.
            manager.SelectCourse(Difficulty.Modifier);
            Assert.That(manager.IsOptionPanelOpen, Is.True);
            yield return new WaitForSecondsRealtime(0.5f);
            IsClearOf(select, view.options.board);
            yield return CourseGuideIsPlaying(select);
            TestCapture.Capture("CourseGuideOptions.png");
            manager.CloseOptions();
            yield return Waits.Until(() => !manager.IsOptionPanelOpen, "The option board did not close.");

            manager.JoinSecond();
            yield return Waits.Until(() => view.nameplateGroup2P.alpha >= 1, "2P's plate did not fade in.");
            IsClearOf(select, view.nameplate2P.RectTransform);
            IsClearOf(select, view.options2P.board);
            Assert.That(Object.FindObjectsByType<RectTransform>().Count(rect => rect.name == select.CourseGuide.Root.name), Is.EqualTo(1), "Two players share one guide.");
            // The picture is of the right drum's tap and the left drum's raised stick.
            yield return Waits.Until(() => select.CourseGuide.Frame >= 100 && select.CourseGuide.Frame < 130, "The guide did not reach its tap.", 10);
            TestCapture.Capture("CourseGuide2P.png");
        }

        [UnityTest]
        public IEnumerator PracticeShowsTheGuideToo()
        {
            yield return Open(practice: true);
            var select = Object.FindAnyObjectByType<SongSelectScene>();
            Assert.That(SceneSwitcher.Instance.PracticeMode, Is.True);
            yield return IsPlaying(select);
            yield return Waits.Until(() => select.IsSettled, "The wheel did not come to rest.");
            TestCapture.Capture("SongSelectGuidePractice.png");
        }

        /// <summary>The course panel's guide is fully shown, takes no taps, and its sticks move.</summary>
        static IEnumerator CourseGuideIsPlaying(SongSelectScene select)
        {
            var guide = select.CourseGuide;
            Assert.That(guide.Alpha, Is.EqualTo(1));
            Assert.That(guide.Root.gameObject.activeInHierarchy, Is.True);
            Assert.That(guide.Root.GetComponentsInChildren<Graphic>(true).Any(graphic => graphic.raycastTarget), Is.False);
            string before = Pose(guide);
            yield return Waits.Until(() => Pose(guide) != before, "The course panel's guide does not move.", 5);
        }

        static string Pose(CourseGuideView guide) => string.Join(" ", guide.Root.GetComponentsInChildren<Image>(true)
            .Select(image => image.enabled ? image.sprite.name + image.rectTransform.anchoredPosition + image.rectTransform.localScale + image.color.a : "-"));

        /// <summary>The guide's plate and the other object do not overlap on the stage.</summary>
        static void IsClearOf(SongSelectScene select, RectTransform other)
        {
            Rect guide = OnStage(select, select.CourseGuide.Root), rect = OnStage(select, other);
            Assert.That(guide.Overlaps(rect), Is.False, $"The guide {guide} covers {other.name} {rect}.");
        }

        static Rect OnStage(SongSelectScene select, RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 low = select.coursePanel.InverseTransformPoint(corners[0]), high = select.coursePanel.InverseTransformPoint(corners[2]);
            return Rect.MinMaxRect(low.x, low.y, high.x, high.y);
        }

        static IEnumerator Open(bool practice)
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            var switcher = SceneSwitcher.EnsureInstance();
            switcher.PracticeMode = practice;
            switcher.LastDifficulty[0] = switcher.LastDifficulty[1] = -1;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.SongSelectScene);
            yield return null;
        }

        /// <summary>The guide is fully shown and its frame moves on.</summary>
        static IEnumerator IsPlaying(SongSelectScene select)
        {
            Assert.That(select.Guide.Image.isActiveAndEnabled, Is.True);
            Assert.That(select.Guide.Image.color.a, Is.EqualTo(1));
            int frame = select.Guide.Frame;
            var sprite = select.Guide.Image.sprite;
            yield return Waits.Until(() => select.Guide.Frame != frame && select.Guide.Image.sprite != sprite, "The guide does not move.", 5);
        }
    }
}

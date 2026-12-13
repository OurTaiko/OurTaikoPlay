using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Song select's top-left control guide: a stick on each rim in turn, for one player, two players
    /// and practice, while the wheel is browsed; it goes when the courses come up and is back after them.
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

            manager.OpenFolderAt(0); manager.Navigate(3);
            yield return Waits.Until(() => select.IsSettled, "The wheel did not come to rest.");
            // The picture is of the loop's first ka.
            yield return Waits.Until(() => select.Guide.Frame >= 30 && select.Guide.Frame < 80, "The guide did not reach its first ka.");
            TestCapture.Capture("SongSelectGuide.png");

            manager.Confirm();
            Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.CourseSelect));
            yield return Waits.Until(() => select.CourseFade >= 1, "The courses did not come up.");
            Assert.That(select.Guide.Image.color.a, Is.Zero, "The guide goes with the header as the courses come up.");
            TestCapture.Capture("SongSelectGuideCourses.png");
            Assert.That(manager.Cursor.Selected, Is.EqualTo(Difficulty.Back), "last_difficulty -1 starts on もどる.");
            manager.Confirm();
            Assert.That(manager.Phase, Is.EqualTo(SongSelectManager.State.Browsing));
            yield return null;
            yield return IsPlaying(select);

            manager.JoinSecond();
            yield return Waits.Until(() => select.view.nameplateGroup2P.alpha >= 1, "2P's plate did not fade in.");
            yield return IsPlaying(select);
            TestCapture.Capture("SongSelectGuideTwoPlayers.png");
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

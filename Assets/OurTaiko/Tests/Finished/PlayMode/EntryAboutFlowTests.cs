using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Entry's about pieces (EntryAbout): the version at the top left, the feedback and GitHub
    /// buttons at the top right and the star pill below them, a click on which also shows the modes
    /// that are not announced.
    /// </summary>
    public sealed class EntryAboutFlowTests
    {
        System.Func<Task<string>> ask;
        string directory;

        [SetUp]
        public void SetUp()
        {
            ask = GitHubProject.Ask;
            GitHubProject.Forget();
            // The pill writes the settings.
            directory = Path.Combine(Application.temporaryCachePath, "about-" + System.Guid.NewGuid());
            SettingManager.EnsureInstance().Load(Path.Combine(directory, "settings.json"));
        }

        [TearDown]
        public void TearDown()
        {
            GitHubProject.Ask = ask;
            GitHubProject.Forget();
            SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        [UnityTest]
        public IEnumerator ShowsTheVersionOpensTheProjectPagesAndThePillShowsWhatIsNotAnnounced()
        {
            var answer = new TaskCompletionSource<string>();
            GitHubProject.Ask = () => answer.Task;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            try
            {
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.EntryScene);
                yield return null;
                var entry = Object.FindAnyObjectByType<EntryScene>();
                var about = entry.About;
                yield return new WaitForSecondsRealtime(0.2f);

                Assert.That(about.Version.text, Is.EqualTo("v" + GameVersion.Full));
                // The arcade's status chips are gone from the corner the buttons sit in.
                Assert.That(GameObject.Find("StatusChips"), Is.Null);
                Assert.That(GameObject.Find("QrChip"), Is.Null);
                Assert.That(Corners(about.Version.rectTransform, entry).yMax, Is.LessThan(38), "Above the control guide's panel.");

                // Before GitHub answers the pill asks for a star without a count.
                Assert.That(about.StarCount, Is.Empty);
                float bare = Corners((RectTransform)about.Stars.transform, entry).width;
                TestCapture.Capture("EntryAboutNoCount.png");
                answer.SetResult("{\"stargazers_count\":1234}");
                yield return Waits.Until(() => about.StarCount.Length > 0, "The pill never showed GitHub's count.", 5);
                Assert.That(about.StarCount, Is.EqualTo("1.2k"));
                var pill = Corners((RectTransform)about.Stars.transform, entry);
                Assert.That(pill.width, Is.GreaterThan(bare));
                Assert.That(pill.xMax, Is.EqualTo(1884).Within(0.5f), "Its right edge stays under the GitHub button's.");
                yield return null;
                TestCapture.Capture("EntryAbout.png");

                // The buttons take their own taps (they do not join), and open the project's pages.
                var opened = new List<string>();
                about.Open = opened.Add;
                Assert.That(TopHit(entry, 1844, 80), Is.SameAs(about.GitHub.gameObject));
                Assert.That(TopHit(entry, 1750, 80), Is.SameAs(about.Feedback.gameObject));
                Assert.That(TopHit(entry, pill.center.x, pill.center.y), Is.SameAs(about.Stars.gameObject));
                Assert.That(TopHit(entry, 1797, 80), Is.SameAs(entry.TouchArea.gameObject), "Between the buttons.");
                about.GitHub.Clicked();
                about.Feedback.Clicked();
                Assert.That(opened, Is.EqualTo(new[] { GitHubProject.Url, GitHubProject.IssuesUrl }));
                Assert.That(entry.Flow.State, Is.EqualTo(EntryFlow.Phase.SelectSide));

                // They stay on the mode list.
                entry.TouchArea.GetComponent<PointerRelay>().Clicked();
                float deadline = Time.realtimeSinceStartup + 5;
                while (!entry.Flow.IsModeReady(entry.Now))
                {
                    yield return null;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                }
                yield return new WaitForSecondsRealtime(1f);
                Assert.That(TopHit(entry, 1844, 80), Is.SameAs(about.GitHub.gameObject));
                TestCapture.Capture("EntryAboutModes.png");

                // A click on the pill opens the project's page and, the touch screen's way to what the settings' secret codes
                // do, puts remote two-player play and world mode on Entry for good: it comes anew with their boards.
                (bool, bool) Offered()
                {
                    var modes = Object.FindAnyObjectByType<EntryScene>().Modes;
                    return (modes.Any(mode => mode.Scene == SceneSwitcher.RemoteRoomScene), modes.Any(mode => mode.Scene == SceneSwitcher.WorldScene));
                }
                Assert.That(Offered(), Is.EqualTo((false, false)));
                about.Stars.Clicked();
                Assert.That(opened, Is.EqualTo(new[] { GitHubProject.Url, GitHubProject.IssuesUrl, GitHubProject.Url }));
                var written = GameSettings.FromJson(File.ReadAllText(Path.Combine(directory, "settings.json"))).general;
                Assert.That((written.remoteTwoPlayer, written.worldMode), Is.EqualTo((true, true)));
                yield return Waits.Until(() => entry == null && Object.FindAnyObjectByType<EntryScene>()?.Modes != null && !SceneSwitcher.Instance.IsInputBlocked, "Entry did not reload.", 20);
                Assert.That(Offered(), Is.EqualTo((true, true)));
                TestCapture.Capture("EntryAboutUnannounced.png");

                // Again it only opens the page: they are not hidden by it, and Entry stays.
                var again = Object.FindAnyObjectByType<EntryScene>();
                again.About.Open = opened.Add;
                again.About.Stars.Clicked();
                Assert.That(opened, Has.Count.EqualTo(4));
                Assert.That(SceneSwitcher.Instance.IsSwitching, Is.False);
                Assert.That(Offered(), Is.EqualTo((true, true)));
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

        /// <summary>A rect's box in stage pixels (1920x1080, y down).</summary>
        static Rect Corners(RectTransform rect, EntryScene entry)
        {
            var world = new Vector3[4];
            rect.GetWorldCorners(world);
            Vector2 topLeft = new Vector2(entry.stage.rect.xMin, entry.stage.rect.yMax);
            Vector2 a = (Vector2)entry.stage.InverseTransformPoint(world[1]) - topLeft, b = (Vector2)entry.stage.InverseTransformPoint(world[3]) - topLeft;
            return Rect.MinMaxRect(a.x, -a.y, b.x, -b.y);
        }

        /// <summary>The top UI object under a stage point, as the event system sees it.</summary>
        static GameObject TopHit(EntryScene entry, float x, float y)
        {
            var world = entry.stage.TransformPoint(new Vector3(x, -y, 0) + new Vector3(entry.stage.rect.xMin, entry.stage.rect.yMax, 0));
            var screen = RectTransformUtility.WorldToScreenPoint(null, world);
            var results = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = screen }, results);
            return results.Count > 0 ? results[0].gameObject : null;
        }
    }
}

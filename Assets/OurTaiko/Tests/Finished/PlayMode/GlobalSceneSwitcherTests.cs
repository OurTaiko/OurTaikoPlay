using System.Collections;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class GlobalSceneSwitcherTests
    {
        [UnityTest]
        public IEnumerator TheCountdownWaitsForTheCoverToOpen()
        {
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            var switcher = SceneSwitcher.EnsureInstance();
            // The cover is held closed here: a failure must not leave it over the tests that follow.
            try
            {
                TestSongs.Select();
                var operation = switcher.SwitchSceneAsync(SceneSwitcher.GameScene, false);
                yield return WaitFor(operation);
                Assert.That(SceneSwitcher.CurrentScene, Is.EqualTo(SceneSwitcher.GameScene));
                Assert.That(switcher.IsSwitching, Is.False);
                Assert.That(switcher.IsCovered, Is.True);
                Assert.That(switcher.IsInputBlocked, Is.True);
                var play = Object.FindAnyObjectByType<PlayScene>();
                Assert.That(play.Session, Is.Not.Null, "Target initialization runs while covered.");
                Assert.That(play.SongTime, Is.EqualTo(-2));
                // The countdown stands still for as long as the cover takes to open, and runs once it has.
                var reveal = switcher.FadeOutAsync();
                yield return Waits.Until(() =>
                {
                    if (reveal.IsCompleted) return true;
                    Assert.That(play.SongTime, Is.EqualTo(-2), "The countdown waits for the reveal.");
                    return false;
                }, "The cover did not open.", 15);
                yield return null;
                Assert.That(switcher.IsInputBlocked, Is.False);
                yield return Waits.Until(() => play.SongTime > -2, "The countdown did not start once the scene was revealed.");
                yield return WaitFor(switcher.SwitchSceneAsync(SceneSwitcher.MenuScene));
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            }
        }

        static IEnumerator WaitFor(Task operation) =>
            Waits.Until(() => operation.IsCompleted, "The scene switcher's switch or fade did not finish.", 15);
    }
}

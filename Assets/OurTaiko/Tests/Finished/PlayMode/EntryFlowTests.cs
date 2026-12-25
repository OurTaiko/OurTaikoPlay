using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class EntryFlowTests
    {
        [UnityTest]
        public IEnumerator CreditJoinModeSelectAndSongSelect()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            var entry = Object.FindAnyObjectByType<EntryScene>();
            Assert.That(entry, Is.Not.Null);
            Assert.That(entry.bgm.IsAudioPlaying(), Is.True);

            // Credit screen.
            yield return WaitUntil(() => entry.Flow.CanJoin(entry.Now) && !SceneSwitcher.Instance.IsInputBlocked, 5, "Entry never took the join.");
            Assert.That(entry.Flow.State, Is.EqualTo(EntryFlow.Phase.SelectSide));

            // 1P joins.
            entry.Don();
            Assert.That(entry.Flow.State, Is.EqualTo(EntryFlow.Phase.SelectMode));
            entry.Don();
            Assert.That(entry.Flow.IsSelected, Is.False, "The board takes no decide before it is up.");

            yield return WaitUntil(() => entry.Flow.IsModeReady(entry.Now), 5, "Entry's mode list never came up.");
            entry.Don();
            Assert.That(entry.Flow.IsSelected, Is.True);
            float deadline = Time.realtimeSinceStartup + 20;
            do
            {
                yield return null;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
            }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.SongSelectScene);
            // Song select follows Entry directly.
            Assert.That(SceneSwitcher.LastScene, Is.EqualTo(SceneSwitcher.EntryScene));
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, float seconds, string message) =>
            Waits.Until(condition, message, seconds);
    }
}

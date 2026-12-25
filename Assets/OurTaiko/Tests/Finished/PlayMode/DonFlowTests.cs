using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Chara;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The 3D Don ported from YataiDON on the lane: it stands above the lane, cheers every tenth
    /// combo, dances through GOGO TIME, and holds a balloon while it is hit.
    /// </summary>
    public sealed class DonFlowTests
    {
        const string Chart = "TITLE:Don Test\nBPM:240\nBALLOON:12\nCOURSE:Oni\nLEVEL:5\n#START\n" +
            "1111,\n1111,\n1111,\n#GOGOSTART\n1111,\n1111,\n#GOGOEND\n0,\n7000,\n0800,\n1000,\n0,\n0,\n#END";

        /// <summary>Opens the play of a chart on オート.</summary>
        static IEnumerator OpenPlay(SongDefinition song, GameSettings settings)
        {
            SettingManager.EnsureInstance().UseUnsaved(settings);
            // A switcher an earlier test left may be in practice or seated for two.
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
            yield return null;
            yield return TestPlay.Open(song, "Oni", true);
            float deadline = Time.realtimeSinceStartup + 20;
            do { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
            while (SceneSwitcher.Instance.IsSwitching || SceneManager.GetActiveScene().name != SceneSwitcher.GameScene);
        }

        /// <summary>
        /// A lone 2P plays in the one lane there is, but as 2P: their Don and settings, there and on the result.
        /// </summary>
        [UnityTest]
        public IEnumerator ALone2PsDonIsTheirOwn()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Chart);
            try
            {
                SettingManager.EnsureInstance().UseUnsaved(new GameSettings());
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                yield return null;
                yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
                yield return null;
                SceneSwitcher.EnsureInstance().SetSeats(Side.P2);
                yield return TestPlay.Open(song, "Oni", true);
                yield return Waits.Until(() => !SceneSwitcher.Instance.IsSwitching && SceneManager.GetActiveScene().name == SceneSwitcher.GameScene
                    && Object.FindAnyObjectByType<PlayScene>()?.Session != null, seconds: 20);
                var play = Object.FindAnyObjectByType<PlayScene>();
                var lane = play.Lane1;
                Assert.That((lane.Account, lane.DrumSeat, lane.Place), Is.EqualTo((1, 1, 0)));
                Assert.That((lane.DonChara.View.Seat, lane.DonChara.View.Side), Is.EqualTo((1, 1)));

                SceneSwitcher.Instance.ShowResult(song, new SeatResult(new PlayResult { Good = 1 }, null));
                yield return Waits.Until(() => SceneManager.GetActiveScene().name == SceneSwitcher.ResultScene, seconds: 20);
                yield return null;
                var don = Object.FindObjectsByType<DonView>(FindObjectsInactive.Include).Single(view => view.gameObject.scene.name == SceneSwitcher.ResultScene);
                Assert.That(don.Seat, Is.EqualTo(1));
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
        }

        [UnityTest]
        public IEnumerator TheDonFollowsThePlay()
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset(Chart);
            try
            {
                yield return OpenPlay(song, new GameSettings());
                var play = Object.FindAnyObjectByType<PlayScene>();
                float deadline = Time.realtimeSinceStartup + 20;
                while (play.Session == null) { yield return null; Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline)); }
                var lane = play.Lanes[0];
                Assert.That(lane.DonChara, Is.Not.Null, "The lane has a Don.");
                var view = lane.DonChara.View;
                Assert.That(view.Chara, Is.Not.Null);
                var seen = new HashSet<DonAnim>();
                while (!play.IsFinished && Time.realtimeSinceStartup < deadline + 15)
                {
                    yield return null;
                    seen.Add(Chara3D.BaseOf(view.Chara.Anim));
                }
                Assert.That(play.IsFinished, Is.True, "The play did not finish in time.");
                Assert.That(seen, Does.Contain(DonAnim.Combo), "Every tenth combo cheers.");
                Assert.That(seen.Contains(DonAnim.SabiStart) || seen.Contains(DonAnim.Sabi), "GOGO TIME dances.");
                Assert.That(seen, Does.Contain(DonAnim.BalloonLoop), "A balloon being hit is held.");
                Assert.That(seen, Does.Contain(DonAnim.BalloonSuccess), "A popped balloon cheers.");
            }
            finally
            {
                if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
                Object.Destroy(song.chart); Object.Destroy(song);
            }
            yield return SceneManager.LoadSceneAsync(SceneSwitcher.MenuScene);
        }
    }
}

using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    // The battle's result board shows what the song earned: levels, a new special move, a beaten boss.
    [RequiresEnsoBattle]
    public sealed class EnsoBattleResultFlowTests
    {
        // The guest P1's progress in the series being played.
        static string Key => OurTaiko.Battle.BattleProgress.Prefix(OurTaiko.Battle.BattleSeriesCatalog.Current, "P1");
        static readonly string[] Saved = { "stage", "bond", "exp", "hp", "beaten", "orbs", "orbRewards", "power", "stones", "moves", "skill.0", "skill.1", "skill.2" };
        readonly int?[] before = new int?[Saved.Length];

        [SetUp]
        public void KeepProgress()
        {
            for (int i = 0; i < Saved.Length; i++)
                before[i] = PlayerPrefs.HasKey(Key + Saved[i]) ? PlayerPrefs.GetInt(Key + Saved[i]) : (int?)null;
        }

        [TearDown]
        public void RestoreProgress()
        {
            for (int i = 0; i < Saved.Length; i++)
                if (before[i].HasValue) PlayerPrefs.SetInt(Key + Saved[i], before[i].Value); else PlayerPrefs.DeleteKey(Key + Saved[i]);
            PlayerPrefs.Save();
        }

        static void Capture(string name)
        {
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null) TestCapture.Capture(name);
        }

        // strike: the player lands one hit on the stage's boss, which a boss with 1 life falls to.
        IEnumerator PlayToResult(bool autoPlay, bool strike = false)
        {
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Enso Battle Result\nBPM:240\nCOURSE:Easy\nLEVEL:1\n#START\n1000,\n#END");
            song.music = null;
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            var switcher = SceneSwitcher.EnsureInstance();
            yield return null;
            switcher.Play(PlayRequest.EnsoBattle(song, "Easy", autoPlay, 0));
            yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgPlayScene && !switcher.IsInputBlocked, seconds: 15);
            var battle = Object.FindAnyObjectByType<PlayScene>();
            if (strike)
            {
                yield return Waits.Until(() => battle.Battle != null && battle.Battle.Round != null);
                battle.Battle.Round.Hit(Judgment.Good, 0);
            }
            yield return Waits.Until(() => { if (battle != null && battle.IsPaused) battle.TogglePause(); return SceneSwitcher.CurrentScene == SceneSwitcher.RpgResultScene
                && !switcher.IsInputBlocked; }, seconds: 30);
        }

        [UnityTest]
        public IEnumerator APlayedSongLevelsUpAndItsStonesUnlockAMove()
        {
            // Enough experience and stones saved that the song, though nothing is hit, tips both over.
            PlayerPrefs.SetInt(Key + "stage", 1);
            PlayerPrefs.SetInt(Key + "bond", 1);
            PlayerPrefs.SetInt(Key + "exp", 40);
            PlayerPrefs.SetInt(Key + "beaten", 0);
            PlayerPrefs.SetInt(Key + "orbs", 0);
            PlayerPrefs.SetInt(Key + "orbRewards", 0);
            PlayerPrefs.SetInt(Key + "power", 0);
            PlayerPrefs.SetInt(Key + "stones", 70);
            PlayerPrefs.SetInt(Key + "moves", 1);
            yield return PlayToResult(false);
            var result = Object.FindAnyObjectByType<RpgResultScene>();
            Assert.That(result.UnlockedMove, Is.EqualTo(1), "The second move in the unlock order");
            Assert.That(PlayerPrefs.GetInt(Key + "moves"), Is.EqualTo(2));
            Assert.That(PlayerPrefs.GetInt(Key + "bond"), Is.EqualTo(2));
            Assert.That(result.Ready, Is.False);
            Assert.That(result.Plate, Is.Not.Null, "The player's nameplate is on the board");
            // 30 frames in the gauge starts; it fills in 30 and the level-up plays.
            yield return new WaitForSecondsRealtime(1.5f);
            Capture("RpgResultLevelUp.png");
            // The window for the new move opens once the counts are done.
            yield return new WaitForSecondsRealtime(3.2f);
            Assert.That(result.Ready, Is.False);
            Capture("RpgResultMoveWindow.png");
            yield return Waits.Until(() => result.Ready, seconds: 6);
            Capture("RpgResultEnd.png");
        }

        [UnityTest]
        public IEnumerator TheEventsOrbsGiveItsMoveAndThenOpenTheExStage()
        {
            // The goal is already met, so the song gives the reward though it drops no chest. The
            // event has begun: the player is past stage 1.
            PlayerPrefs.SetInt(Key + "stage", 3);
            PlayerPrefs.SetInt(Key + "bond", 14);
            PlayerPrefs.SetInt(Key + "exp", 0);
            PlayerPrefs.SetInt(Key + "beaten", 0);
            PlayerPrefs.SetInt(Key + "stones", 0);
            PlayerPrefs.SetInt(Key + "moves", 1);
            PlayerPrefs.SetInt(Key + "orbs", BattleProgressGoal + 15);
            PlayerPrefs.SetInt(Key + "orbRewards", 0);
            yield return PlayToResult(false);
            var result = Object.FindAnyObjectByType<RpgResultScene>();
            Assert.That(result.OrbReward, Is.EqualTo(1));
            Assert.That(PlayerPrefs.GetInt(Key + "orbRewards"), Is.EqualTo(1));
            Assert.That(PlayerPrefs.GetInt(Key + "orbs"), Is.EqualTo(15));
            // The stones' panel gives way to the orbs' after the counts, then the window opens.
            yield return new WaitForSecondsRealtime(3.75f);
            Capture("RpgResultOrbs.png");
            yield return Waits.Until(() => result.Ready, seconds: 8);
            Capture("RpgResultOrbMove.png");

            // The second reward: the last stage's beaten boss is left for the EX stage.
            PlayerPrefs.SetInt(Key + "stage", 10);
            PlayerPrefs.SetInt(Key + "bond", 64);
            PlayerPrefs.SetInt(Key + "beaten", 1 << 10);
            PlayerPrefs.SetInt(Key + "orbs", BattleProgressGoal);
            yield return PlayToResult(false);
            result = Object.FindAnyObjectByType<RpgResultScene>();
            Assert.That(result.OrbReward, Is.EqualTo(2));
            Assert.That(PlayerPrefs.GetInt(Key + "stage"), Is.EqualTo(11));
            yield return Waits.Until(() => result.Ready, seconds: 12);
            Capture("RpgResultOrbEx.png");
        }

        static int BattleProgressGoal => OurTaiko.Battle.BattleSeriesCatalog.Get("enso_battle").Event.Goal;

        void FaceBoss()
        {
            PlayerPrefs.SetInt(Key + "stage", 2);
            PlayerPrefs.SetInt(Key + "bond", 14);
            PlayerPrefs.SetInt(Key + "exp", 0);
            PlayerPrefs.SetInt(Key + "beaten", 0);
            PlayerPrefs.SetInt(Key + "orbs", 0);
            PlayerPrefs.SetInt(Key + "orbRewards", 0);
            PlayerPrefs.SetInt(Key + "hp", 1);
        }

        // What a boss gives on its first defeat is the site's to say, some time after the song: the
        // board's last window opens for it only if it has come by then.
        [UnityTest]
        public IEnumerator ABosssPrizeHasItsWindowWhenItHasComeInTime()
        {
            int asked = 0, shown = 0, closed = 0;
            try
            {
                // A guest: nothing can give a prize, and the board has no window for one.
                FaceBoss();
                yield return PlayToResult(false, strike: true);
                var result = Object.FindAnyObjectByType<RpgResultScene>();
                Assert.That(PlayerPrefs.GetInt(Key + "beaten") & 1 << 2, Is.Not.Zero, "The boss fell");
                yield return Waits.Until(() => result.Ready, seconds: 12);
                Assert.That(result.HasPrize, Is.False);

                // The prize is there when the board comes to its window.
                OurTaiko.Online.BossPrizes.Ask = (_, series, stage) =>
                {
                    asked++;
                    Assert.That((series.Id, stage), Is.EqualTo(("enso_battle", 2)));
                    var claim = new OurTaiko.Battle.BattlePrizeClaim(() => shown++, () => closed++);
                    claim.Give(new OurTaiko.Battle.BattlePrize(OurTaiko.Battle.BattlePrize.Costume, "Ghost Wood Hat"));
                    return claim;
                };
                FaceBoss();
                yield return PlayToResult(false, strike: true);
                result = Object.FindAnyObjectByType<RpgResultScene>();
                Assert.That(asked, Is.EqualTo(1));
                Assert.That(result.HasPrize, Is.False, "Decided only where the window would open");
                yield return Waits.Until(() => result.HasPrize, seconds: 12);
                Assert.That(result.Ready, Is.False, "The window is the board's last part");
                Assert.That((shown, closed), Is.EqualTo((1, 0)));
                yield return Waits.Until(() => result.Ready, seconds: 6);
                Capture("RpgResultPrize.png");

                // Beaten before: nothing is asked for a second defeat.
                PlayerPrefs.SetInt(Key + "hp", 1);
                yield return PlayToResult(false, strike: true);
                Assert.That(asked, Is.EqualTo(1));

                // No word by the window's time: the board ends without one and lets the prize go.
                OurTaiko.Online.BossPrizes.Ask = (_, _, _) => new OurTaiko.Battle.BattlePrizeClaim(() => shown++, () => closed++);
                FaceBoss();
                yield return PlayToResult(false, strike: true);
                result = Object.FindAnyObjectByType<RpgResultScene>();
                yield return Waits.Until(() => result.Ready, seconds: 12);
                Assert.That(result.HasPrize, Is.False);
                Assert.That((shown, closed), Is.EqualTo((1, 1)));
            }
            finally { OurTaiko.Online.BossPrizes.Reset(); }
        }

        [UnityTest]
        public IEnumerator ASkipShowsTheBeatenBossAtOnce()
        {
            PlayerPrefs.SetInt(Key + "stage", 2);
            PlayerPrefs.SetInt(Key + "bond", 14);
            PlayerPrefs.SetInt(Key + "exp", 0);
            PlayerPrefs.SetInt(Key + "beaten", 0);
            PlayerPrefs.SetInt(Key + "orbs", 0);
            PlayerPrefs.SetInt(Key + "orbRewards", 0);
            PlayerPrefs.SetInt(Key + "hp", 1);
            yield return PlayToResult(true);
            var result = Object.FindAnyObjectByType<RpgResultScene>();
            Assert.That(result.Damage, Is.GreaterThan(0));
            Assert.That(result.UnlockedMove, Is.EqualTo(-1));
            yield return null;
            result.Confirm();
            Assert.That(result.Ready, Is.True);
            yield return new WaitForSecondsRealtime(.4f);
            Capture("RpgResultBoss.png");
            // The damage box's window shows the stage's boss.
            Assert.That(Object.FindObjectsByType<UnityEngine.UI.RawImage>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Any(image => image.enabled && image.texture != null && image.texture.name == "boss_portrait_2"), Is.True);
            // オート does not count: the boss still has its point of life.
            Assert.That(PlayerPrefs.GetInt(Key + "hp"), Is.EqualTo(1));
        }
    }
}

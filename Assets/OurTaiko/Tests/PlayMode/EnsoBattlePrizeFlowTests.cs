using System.Collections;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Battle;
using OurTaiko.Online;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    /// <summary>
    /// What a boss gives a signed-in player who beats it for the first time comes from the site: the
    /// save goes there when the song ends, the site's rule gives the prize, and the result board
    /// shows it in its own window; one that comes too late is shown as any other reward.
    /// </summary>
    [RequiresEnsoBattle]
    public sealed class EnsoBattlePrizeFlowTests
    {
        static readonly string[] Saved =
            { "stage", "bond", "exp", "power", "hp", "stones", "moves", "beaten", "orbs", "orbRewards", "skill.0", "skill.1", "skill.2", "seen" };
        const int Stage = 2;
        static BattleSeries Series => BattleSeriesCatalog.Current;
        OnlineFixture fixture;
        string key;

        [SetUp]
        public void SetUp() => fixture = new OnlineFixture { BattleSavesOn = true, RewardsOn = true };

        void Forget()
        {
            if (key == null) return;
            foreach (string name in Saved) PlayerPrefs.DeleteKey(key + name);
            PlayerPrefs.Save();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Forget();
            RewardOverlay.Instance?.Reset();
            RewardInbox.Shared.Clear();
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            fixture.Dispose();
            TestData.UseServers();
        }

        /// <summary>The title the site's rule gives for the stage's boss, as its reward describes it.</summary>
        static JObject Prize(string name) => new JObject
        {
            ["title"] = new JObject { ["id"] = "boss", ["name"] = name, ["style"] = "gold" },
            ["service"] = "rule", ["courseTitle"] = "",
            ["earned"] = new JObject { ["rule"] = 7, ["kind"] = "battle_boss", ["series"] = Series.Id, ["stage"] = Stage },
        };

        /// <summary>Signed in, the player plays the stage's boss, which has 1 life left, and lands one hit.</summary>
        IEnumerator BeatTheBoss()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect("don");
            key = BattleProgress.Prefix(Series, BattleProgress.KeyFor(Side.P1));
            Forget();
            PlayerPrefs.SetInt(key + "stage", Stage);
            PlayerPrefs.SetInt(key + "bond", 14);
            PlayerPrefs.SetInt(key + "hp", 1);
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.chart = new TextAsset("TITLE:Enso Battle Prize\nBPM:240\nCOURSE:Easy\nLEVEL:1\n#START\n1000,\n#END");
            song.music = null;
            var switcher = SceneSwitcher.EnsureInstance();
            yield return null;
            switcher.Play(PlayRequest.EnsoBattle(song, "Easy", false, 0));
            yield return Waits.Until(() => SceneSwitcher.CurrentScene == SceneSwitcher.RpgPlayScene && !switcher.IsInputBlocked, seconds: 15);
            var battle = Object.FindAnyObjectByType<PlayScene>();
            yield return Waits.Until(() => battle.Battle != null && battle.Battle.Round != null);
            battle.Battle.Round.Hit(Judgment.Good, 0);
            yield return Waits.Until(() => { if (battle != null && battle.IsPaused) battle.TogglePause(); return SceneSwitcher.CurrentScene == SceneSwitcher.RpgResultScene
                && !switcher.IsInputBlocked; }, seconds: 30);
        }

        [UnityTest]
        public IEnumerator ABeatenBosssPrizeComesFromTheSiteIntoTheBoardsWindow()
        {
            // The site's rule: the save that says the boss is beaten gives the title.
            // The fixture answers on its own thread, where the game's series cannot be asked.
            long given = 0;
            var prize = Prize("オバケの森の証");
            fixture.BeforeBattleWrite = _ => { if (Interlocked.Read(ref given) == 0) Interlocked.Exchange(ref given, fixture.GiveReward("don", Reward.TitleKind, prize)); };
            yield return BeatTheBoss();
            var result = Object.FindAnyObjectByType<RpgResultScene>();
            Assert.That((int)fixture.BattleSaves[OnlineFixture.BattleSave("don", Series.Id)]["state"]["beaten"] & 1 << Stage, Is.Not.Zero,
                "The save went to the site when the song ended");
            yield return Waits.Until(() => result.HasPrize, "The board opened no window for the prize", seconds: 12);
            Assert.That(Object.FindObjectsByType<TextMeshProUGUI>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Any(text => text.name == "Reward Name" && text.text == "オバケの森の証"), Is.True);
            yield return Waits.Until(() => fixture.SeenRewards.Contains(Interlocked.Read(ref given)), "The prize the board showed was not marked seen");
            yield return Waits.Until(() => result.Ready, seconds: 6);
            Assert.That(RewardInbox.Shared.Queue, Is.Empty, "It is not shown a second time");
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null) TestCapture.Capture("RpgResultSitePrize.png");
        }

        [UnityTest]
        public IEnumerator APrizeThatComesAfterTheBoardIsShownAsAnyOtherReward()
        {
            yield return BeatTheBoss();
            var result = Object.FindAnyObjectByType<RpgResultScene>();
            yield return Waits.Until(() => result.Ready, seconds: 12);
            Assert.That(result.HasPrize, Is.False);
            // The site gives it only now; the next answer says so.
            long given = fixture.GiveReward("don", Reward.TitleKind, Prize("オバケの森の証"));
            var sync = BattleSaves.Sync(Side.P1, Series, CancellationToken.None);
            yield return Waits.Until(() => sync.IsCompleted);
            yield return Waits.Until(() => RewardInbox.Shared.Queue.Any(reward => reward.Id == given), "The late prize was not queued for the overlay");
            Assert.That(fixture.SeenRewards, Has.No.Member(given));
        }
    }
}

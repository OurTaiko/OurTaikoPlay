using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OurTaiko.Battle;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    // A signed-in player's 演奏バトル progress is kept by the site as well: the two are brought
    // together when the mode opens, whichever device was played on last. Each series' is its own.
    public sealed class EnsoBattleSaveFlowTests
    {
        static readonly string[] Saved =
            { "stage", "bond", "exp", "power", "hp", "stones", "moves", "beaten", "orbs", "orbRewards", "skill.0", "skill.1", "skill.2", "seen" };
        static BattleSeries Series => BattleSeriesCatalog.Current;
        static readonly BattleSeries Pocket = new PocketSeries();
        static string Save(BattleSeries series) => OnlineFixture.BattleSave("don", series.Id);
        OnlineFixture fixture;
        // The signed-in player's prefixes, in the series being played and in Pocket.
        string key, pocketKey;

        [SetUp]
        public void SetUp() => fixture = new OnlineFixture { BattleSavesOn = true };

        void Forget()
        {
            if (key == null) return;
            foreach (string name in Saved)
            {
                PlayerPrefs.DeleteKey(key + name);
                PlayerPrefs.DeleteKey(pocketKey + name);
            }
            PlayerPrefs.Save();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Forget();
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            fixture.Dispose();
            TestData.UseServers();
            BattleSaves.Reset();
        }

        IEnumerator SignIn()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect("don");
            Assert.That(BattleProgress.KeyFor(Side.P1), Does.StartWith("account."), "A signed-in player's progress is their account's");
            Assert.That(BattleProgress.KeyFor(Side.P2), Is.EqualTo("P2"), "A guest's is the side's");
            key = BattleProgress.Prefix(Series, BattleProgress.KeyFor(Side.P1));
            pocketKey = BattleProgress.Prefix(Pocket, BattleProgress.KeyFor(Side.P1));
            Forget();
        }

        IEnumerator Sync(bool expected, BattleSeries series = null)
        {
            var sync = BattleSaves.Sync(Side.P1, series ?? Series, CancellationToken.None);
            yield return Waits.Until(() => sync.IsCompleted);
            Assert.That(sync.Result, Is.EqualTo(expected));
        }

        static JObject State(int stage, int bond, int exp, int power = 0, int moves = 1, params string[] seen) => new JObject
        {
            ["stage"] = stage, ["bond"] = bond, ["exp"] = exp, ["bestPower"] = power, ["bossHp"] = 0, ["stones"] = 2, ["moves"] = moves,
            ["orbs"] = 30, ["orbRewards"] = 0, ["beaten"] = stage > 2 ? 4 : 0, ["skills"] = new JArray(0, 11, 11), ["seenStories"] = new JArray(seen),
        };

        [UnityTest]
        public IEnumerator AnotherDevicesProgressIsTakenAndThisDevicesIsSent()
        {
            yield return SignIn();
            // Nothing on either side: the fresh progress is what the site gets.
            yield return Sync(true);
            Assert.That(fixture.BattleWrites, Is.EqualTo(1));
            Assert.That((int)fixture.BattleSaves[Save(Series)]["state"]["stage"], Is.EqualTo(1));

            // Played further on another device: this one goes on from there and has nothing to send.
            fixture.BattleSaves[Save(Series)] = new JObject { ["revision"] = 5, ["state"] = State(3, 20, 7, power: 400, moves: 3, "prologue", "stones") };
            yield return Sync(true);
            var progress = BattleProgress.For(Side.P1);
            Assert.That((progress.Stage, progress.Bond, progress.Experience, progress.Stones, progress.Orbs, progress.Moves, progress.BestPower),
                Is.EqualTo((3, 20, 7, 2, 30, 3, 400)));
            Assert.That(progress.Beaten(2), Is.True);
            Assert.That(progress.HasSeen("stones"), Is.True);
            Assert.That(fixture.BattleWrites, Is.EqualTo(1), "The same on both sides: nothing is written");

            // Played here: the next sync sends it, from the revision it was read at.
            progress.MarkSeen("chat_3_1");
            PlayerPrefs.SetInt(key + "bond", 22);
            yield return Sync(true);
            Assert.That((long)fixture.BattleSaves[Save(Series)]["revision"], Is.EqualTo(6));
            Assert.That((int)fixture.BattleSaves[Save(Series)]["state"]["bond"], Is.EqualTo(22));
            Assert.That(fixture.BattleSaves[Save(Series)]["state"]["seenStories"].Select(id => (string)id), Is.EquivalentTo(new[] { "chat_3_1", "prologue", "stones" }));
        }

        [UnityTest]
        public IEnumerator AWriteAnotherDeviceBeatIsMergedAndSentAgain()
        {
            yield return SignIn();
            PlayerPrefs.SetInt(key + "stage", 3);
            PlayerPrefs.SetInt(key + "bond", 21);
            fixture.BattleSaves[Save(Series)] = new JObject { ["revision"] = 2, ["state"] = State(3, 20, 0) };
            // While this device sends, another has saved a better battle power and one more move.
            bool raced = false;
            fixture.BeforeBattleWrite = save =>
            {
                if (raced) return;
                raced = true;
                fixture.BattleSaves[save] = new JObject { ["revision"] = 3, ["state"] = State(3, 20, 5, power: 900, moves: 4, "event") };
            };
            yield return Sync(true);
            var kept = fixture.BattleSaves[Save(Series)];
            Assert.That((long)kept["revision"], Is.EqualTo(4));
            Assert.That(((int)kept["state"]["bond"], (int)kept["state"]["bestPower"], (int)kept["state"]["moves"]), Is.EqualTo((21, 900, 4)),
                "Further along here, and what the other device gained");
            Assert.That(BattleProgress.For(Side.P1).HasSeen("event"), Is.True);
        }

        [UnityTest]
        public IEnumerator AGuestAndAnUnreachableSiteLeaveTheProgressAlone()
        {
            if (SceneSwitcher.Instance != null) Object.Destroy(SceneSwitcher.Instance.gameObject);
            yield return null;
            TestData.UseServers(fixture);
            yield return TestData.Connect();
            yield return Sync(false);
            Assert.That(fixture.Requests.Where(r => r.Contains("battle")), Is.Empty, "A guest has nothing on the site");

            yield return SignIn();
            fixture.BattleSavesOn = false;
            PlayerPrefs.SetInt(key + "bond", 9);
            yield return Sync(false);
            Assert.That(BattleProgress.For(Side.P1).Bond, Is.EqualTo(9), "A site without the save changes nothing here");
        }

        [UnityTest]
        public IEnumerator EachSeriesKeepsItsOwnProgressHereAndOnTheSite()
        {
            yield return SignIn();
            Assert.That(pocketKey, Is.Not.EqualTo(key));
            yield return Sync(true);
            fixture.BattleSaves[Save(Pocket)] = new JObject { ["revision"] = 5, ["state"] = State(2, 3, 0, power: 70, moves: 1, "dawn") };

            // Pocket's progress from another device comes into Pocket's alone.
            yield return Sync(true, Pocket);
            var pocket = new BattleProgress(BattleProgress.KeyFor(Side.P1), Pocket);
            Assert.That((pocket.Stage, pocket.Bond, pocket.BestPower), Is.EqualTo((2, 3, 70)));
            Assert.That(pocket.HasSeen("dawn"), Is.True);
            var played = BattleProgress.For(Side.P1, Series);
            Assert.That((played.Stage, played.Bond, played.BestPower), Is.EqualTo((1, 1, 0)), "The other series' is untouched");
            Assert.That(played.HasSeen("dawn"), Is.False);
            Assert.That((long)fixture.BattleSaves[Save(Series)]["revision"], Is.EqualTo(1), "Nor is its copy on the site");

            // Played on in the series being played: only its copy is written.
            long pocketRevision = (long)fixture.BattleSaves[Save(Pocket)]["revision"];
            PlayerPrefs.SetInt(key + "bond", 4);
            yield return Sync(true);
            Assert.That((long)fixture.BattleSaves[Save(Series)]["revision"], Is.EqualTo(2));
            Assert.That((int)fixture.BattleSaves[Save(Series)]["state"]["bond"], Is.EqualTo(4));
            Assert.That((long)fixture.BattleSaves[Save(Pocket)]["revision"], Is.EqualTo(pocketRevision));
            Assert.That((int)fixture.BattleSaves[Save(Pocket)]["state"]["bond"], Is.EqualTo(3));
            Assert.That(new BattleProgress(BattleProgress.KeyFor(Side.P1), Pocket).Bond, Is.EqualTo(3));
            Assert.That(fixture.Requests, Does.Contain("PUT /api/v2/game/battle/" + Series.Id).And.Contain("GET /api/v2/game/battle/pocket"));
        }

        // A series of three stages and one move, with nothing to draw: only its progress is used.
        sealed class PocketSeries : BattleSeries
        {
            public override string Id => "pocket";
            public override string ResourceRoot => "";
            public override int LastStage => 3;
            public override bool IsBoss(int stage) => stage == 2;
            public override int StageBond(int stage) => stage;
            public override int MostBond => 5;
            public override int NextExperience(int bond) => 1;
            public override int BossLife(int stage) => 10;
            protected override IReadOnlyList<(int Bond, int Attack)> AttackCurve => new[] { (1, 1), (5, 5) };
            protected override IReadOnlyList<IReadOnlyList<int>> SkillThresholds => new[] { new[] { 2, 4 } };
            public override int EnemyKinds(int stage) => 1;
            public override int BigEnemyKinds(int stage) => 0;
            public override int EnemyBond(int stage) => 1;
            public override int MoveCount => 1;
            public override IReadOnlyList<int> UnlockOrder => new[] { 0 };
            public override int MoveStones => 1;
            public override string Backdrop(int stage) => "";
            public override IReadOnlyList<string> Enemies(int stage) => new string[0];
            public override IBattleBoss CreateBoss(BattlePainter field, int stage) => null;
            public override IBattleCutin CreateCutin(BattlePainter field) => null;
            public override IBattlePartner Partner => null;
            public override bool StoryUnlocked(string id, BattleProgress progress) => false;
            public override int StoryOrder(string id) => 0;
            public override int ResultBackdrop(int stage) => 0;
            public override BattleFanfare Fanfare(BattleOutcome outcome) => default;
        }
    }
}

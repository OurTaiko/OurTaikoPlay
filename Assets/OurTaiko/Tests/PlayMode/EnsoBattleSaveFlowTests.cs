using System.Collections;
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
    // together when the mode opens, whichever device was played on last.
    public sealed class EnsoBattleSaveFlowTests
    {
        static readonly string[] Saved =
            { "stage", "bond", "exp", "power", "hp", "stones", "moves", "beaten", "orbs", "orbRewards", "skill.0", "skill.1", "skill.2", "seen" };
        OnlineFixture fixture;
        string key;

        [SetUp]
        public void SetUp() => fixture = new OnlineFixture { BattleSavesOn = true };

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
            key = "EnsoBattle.v1." + BattleProgress.KeyFor(Side.P1) + ".";
            Forget();
        }

        IEnumerator Sync(bool expected)
        {
            var sync = BattleSaves.Sync(Side.P1, CancellationToken.None);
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
            Assert.That((int)fixture.BattleSaves["don"]["state"]["stage"], Is.EqualTo(1));

            // Played further on another device: this one goes on from there and has nothing to send.
            fixture.BattleSaves["don"] = new JObject { ["revision"] = 5, ["state"] = State(3, 20, 7, power: 400, moves: 3, "prologue", "stones") };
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
            Assert.That((long)fixture.BattleSaves["don"]["revision"], Is.EqualTo(6));
            Assert.That((int)fixture.BattleSaves["don"]["state"]["bond"], Is.EqualTo(22));
            Assert.That(fixture.BattleSaves["don"]["state"]["seenStories"].Select(id => (string)id), Is.EquivalentTo(new[] { "chat_3_1", "prologue", "stones" }));
        }

        [UnityTest]
        public IEnumerator AWriteAnotherDeviceBeatIsMergedAndSentAgain()
        {
            yield return SignIn();
            PlayerPrefs.SetInt(key + "stage", 3);
            PlayerPrefs.SetInt(key + "bond", 21);
            fixture.BattleSaves["don"] = new JObject { ["revision"] = 2, ["state"] = State(3, 20, 0) };
            // While this device sends, another has saved a better battle power and one more move.
            bool raced = false;
            fixture.BeforeBattleWrite = user =>
            {
                if (raced) return;
                raced = true;
                fixture.BattleSaves[user] = new JObject { ["revision"] = 3, ["state"] = State(3, 20, 5, power: 900, moves: 4, "event") };
            };
            yield return Sync(true);
            var kept = fixture.BattleSaves["don"];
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
    }
}

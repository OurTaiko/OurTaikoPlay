using System.IO;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Battle;
using OurTaiko.Editor;
using OurTaiko.Story;

namespace OurTaiko.Tests
{
    public sealed class EnsoBattleTests
    {
        [Test]
        public void SkillChargesOnNotesAndLandsOnTheSongClock()
        {
            var round = new BattleRound(1, 1, 0, 0, 0, new System.Random(42));
            Assert.That(round.Hit(Judgment.Bad, 0).Damage, Is.Zero);
            Assert.That(round.Hit(Judgment.Roll, 0).Damage, Is.InRange(4, 5));
            Assert.That(round.SkillFill, Is.Zero);
            for (int i = 0; i < 30; i++) Assert.That(round.Hit(Judgment.Ok, 5).Damage, Is.InRange(30, 35));
            int damage = round.Damage;
            int kills = round.Kills;
            Assert.That(round.SkillFill, Is.EqualTo(1));
            round.Advance(5.5);
            Assert.That(round.Damage, Is.EqualTo(damage));
            round.Advance(7);
            Assert.That(round.Damage, Is.EqualTo(damage + 600));
            Assert.That(round.Kills, Is.GreaterThan(kills));
            Assert.That(round.Field.Count(), Is.EqualTo(BattleRound.FieldSize));
            Assert.That(round.SkillFill, Is.Zero);
        }

        [Test]
        public void SetSlotsTakeTurnsAndARandomSlotDrawsFromWhatIsUnlocked()
        {
            Assert.That(BattleMoves.SlotItems(1, false), Is.EqualTo(new[] { 0, 10, 11 }));
            Assert.That(BattleMoves.SlotItems(5, false), Is.EqualTo(new[] { 0, 1, 2, 3, 5, 10, 11 }));
            // The event's move stands in its own place, wherever the unlocks have got to.
            Assert.That(BattleMoves.SlotItems(3, true), Is.EqualTo(new[] { 0, 1, 2, 4, 10, 11 }));
            Assert.That(BattleMoves.SlotItems(99, true), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }));
            var random = new System.Random(7);
            var slots = new[] { 3, BattleMoves.None, 6 };
            Assert.That(Enumerable.Range(0, 5).Select(fired => BattleMoves.SlotMove(slots, 9, false, fired, random)),
                Is.EqualTo(new[] { 3, 6, 3, 6, 3 }));
            Assert.That(BattleMoves.SlotMove(new[] { BattleMoves.None, BattleMoves.None, BattleMoves.None }, 9, true, 0, random), Is.EqualTo(-1));
            var drawn = Enumerable.Range(0, 200).Select(_ => BattleMoves.SlotMove(new[] { BattleMoves.Random }, 4, false, 0, random)).Distinct();
            Assert.That(drawn, Is.EquivalentTo(new[] { 0, 1, 2, 3 }));
        }

        [Test]
        public void ARoundFiresTheSlotsInTurnAndNoneWithoutASetSlot()
        {
            var round = new BattleRound(1, 1, 0, 0, 0, new System.Random(1), new[] { 2, 8, BattleMoves.None }, 9);
            Assert.That(round.LastMove, Is.EqualTo(-1));
            for (int i = 0; i < 30; i++) round.Hit(Judgment.Ok, 1);
            Assert.That(round.LastMove, Is.EqualTo(2));
            round.Advance(5);
            for (int i = 0; i < 50; i++) round.Hit(Judgment.Ok, 6);
            Assert.That(round.SkillsFired, Is.EqualTo(2));
            Assert.That(round.LastMove, Is.EqualTo(8));

            var unarmed = new BattleRound(1, 1, 0, 0, 0, new System.Random(1), new[] { BattleMoves.None, BattleMoves.None, BattleMoves.None });
            for (int i = 0; i < 40; i++) unarmed.Hit(Judgment.Ok, 1);
            Assert.That(unarmed.SkillsFired, Is.Zero);
            Assert.That(unarmed.SkillFill, Is.Zero);
        }

        static readonly string[] ProgressKeys =
            { "stage", "bond", "exp", "power", "hp", "stones", "moves", "beaten", "orbs", "orbRewards", "skill.0", "skill.1", "skill.2" };

        static void Forget(string player)
        {
            foreach (string key in ProgressKeys) UnityEngine.PlayerPrefs.DeleteKey("EnsoBattle.v1." + player + "." + key);
            UnityEngine.PlayerPrefs.Save();
        }

        static void Save(string player, string key, int value) => UnityEngine.PlayerPrefs.SetInt("EnsoBattle.v1." + player + "." + key, value);

        [Test]
        public void WhiteChestsDropOnlyDuringTheEventAndTheirOrbsPayForItsRewards()
        {
            const string player = "EnsoBattleTests.Orbs";
            Forget(player);
            try
            {
                var progress = new BattleProgress(player);
                Assert.That(progress.OrbCost, Is.EqualTo(BattleProgress.OrbGoal), "The event runs until both rewards are given");
                Assert.That(progress.Hacchake, Is.False);
                int found = 0, songs = 0;
                for (; songs < 400 && progress.OrbRewards == 0; songs++)
                {
                    var round = new BattleRound(progress.Stage, progress.Bond, 0, progress.BossHp, progress.BossMax,
                        new System.Random(songs), orbs: progress.OrbCost > 0);
                    for (int i = 0; i < 600; i++) { round.Hit(Judgment.Ok, i); round.Advance(i + 2); }
                    Assert.That(round.OrbChests, Is.LessThanOrEqualTo(BattleRound.MostChests));
                    Assert.That(round.Chests, Is.LessThanOrEqualTo(BattleRound.MostChests));
                    found += round.OrbChests * BattleProgress.ChestOrbs;
                    progress.Complete(round);
                    Assert.That(progress.OrbsFound.Count, Is.EqualTo(round.OrbChests));
                }
                Assert.That(progress.OrbRewards, Is.EqualTo(1));
                Assert.That(progress.OrbRewardGiven, Is.EqualTo(1), "The song that reached the goal gave the reward");
                Assert.That(progress.Orbs, Is.EqualTo(found - BattleProgress.OrbGoal), "What is left over counts towards the next");
                Assert.That(progress.Hacchake, Is.True, "The first reward is ハッチャケファイヤー");
                Assert.That(BattleMoves.SlotItems(progress.Moves, progress.Hacchake), Does.Contain(BattleMoves.Hacchake));
                Assert.That(new BattleProgress(player).OrbRewards, Is.EqualTo(1), "Kept");

                var without = new BattleRound(1, 1, 0, 0, 0, new System.Random(3));
                for (int i = 0; i < 3000; i++) { without.Hit(Judgment.Ok, i); without.Advance(i + 2); }
                Assert.That(without.OrbChests, Is.Zero, "No white chests outside the event");

                Save(player, "orbRewards", 2);
                var done = new BattleProgress(player);
                Assert.That(done.OrbCost, Is.EqualTo(-1));
                Assert.That(done.OrbsDone, Is.True);
            }
            finally { Forget(player); }
        }

        [Test]
        public void TheExStageOpensOnlyWithTheEventsSecondReward()
        {
            const string player = "EnsoBattleTests.Ex";
            Forget(player);
            try
            {
                Save(player, "stage", 10);
                Save(player, "bond", 64);
                Save(player, "hp", 1);
                var progress = new BattleProgress(player);
                Assert.That(progress.Beaten(8), Is.True, "The bosses behind the player were beaten");
                Assert.That(progress.Beaten(10), Is.False);
                var round = new BattleRound(10, progress.Bond, 0, progress.BossHp, progress.BossMax, new System.Random(1));
                round.Hit(Judgment.Ok, 1);
                progress.Complete(round);
                Assert.That(progress.Beaten(10), Is.True);
                Assert.That(progress.Stage, Is.EqualTo(10), "The EX stage is still shut");
                Assert.That(progress.Replays, Is.True, "Its boss is fought again at full life");
                Assert.That(progress.Cleared, Is.False);

                // The second reward comes during a replay: the next stage opens with it.
                Save(player, "orbRewards", 1);
                Save(player, "orbs", BattleProgress.OrbGoal);
                progress = new BattleProgress(player);
                Assert.That(progress.Beaten(10), Is.True, "Kept");
                round = new BattleRound(10, progress.Bond, 0, progress.BossMax, progress.BossMax, new System.Random(1));
                round.Hit(Judgment.Ok, 1);
                progress.Complete(round);
                Assert.That(progress.OrbRewardGiven, Is.EqualTo(2));
                Assert.That(progress.Stage, Is.EqualTo(BattleProgress.ExStage));
                Assert.That(progress.BossHp, Is.EqualTo(progress.BossMax));
                Assert.That(progress.Replays, Is.False);

                round = new BattleRound(11, progress.Bond, 0, 1, progress.BossMax, new System.Random(1));
                round.Hit(Judgment.Ok, 1);
                progress.Complete(round);
                Assert.That(progress.Cleared, Is.True);
                Assert.That(progress.Stage, Is.EqualTo(BattleProgress.ExStage), "There is no stage after it");
            }
            finally { Forget(player); }
        }

        [Test]
        public void StonesFromChestsUnlockTheNextMoves()
        {
            const string player = "EnsoBattleTests.Unlock";
            void Forget() => EnsoBattleTests.Forget(player);
            // A run that was cut short leaves its progress behind.
            Forget();
            try
            {
                var progress = new BattleProgress(player);
                Assert.That(progress.Moves, Is.EqualTo(1));
                Assert.That(progress.Slots(), Is.EqualTo(new[] { 0, BattleMoves.None, BattleMoves.None }));
                int cost = progress.MoveCost;
                Assert.That(cost, Is.GreaterThan(0));
                // A move that is not unlocked cannot be kept in a slot.
                progress.SetSkill(1, 1);
                Assert.That(progress.SkillAt(1), Is.EqualTo(BattleMoves.None));
                int stones = 0;
                for (int guard = 0; guard < 200 && progress.Moves == 1; guard++)
                {
                    var round = new BattleRound(progress.Stage, progress.Bond, 0, 0, 0, new System.Random(guard));
                    for (int i = 0; i < 600; i++) { round.Hit(Judgment.Ok, i); round.Advance(i + 2); }
                    stones += round.Chests;
                    progress.Complete(round);
                }
                Assert.That(progress.Moves, Is.EqualTo(2));
                Assert.That(progress.Stones, Is.EqualTo(stones - cost));
                Assert.That(progress.SkillAt(1), Is.EqualTo(1), "The new move can now be set");
                Assert.That(new BattleProgress(player).Moves, Is.EqualTo(2), "Kept");
            }
            finally { Forget(); }
        }

        [Test]
        public void BossTakesDamageWithoutSpawningAnEnemy()
        {
            var round = new BattleRound(2, 13, 3, 10, 100, new System.Random(0));
            Assert.That(round.Field, Is.Empty);
            Assert.That(round.BossHp, Is.EqualTo(10));
            round.Hit(Judgment.Good, 0);
            Assert.That(round.BossHp, Is.Zero);
            Assert.That(round.Kills, Is.Zero);
            Assert.That(BattleRound.BaseAttack(29), Is.EqualTo(572));
            Assert.That(BattleRound.BaseAttack(65), Is.EqualTo(1700));
        }

        [Test]
        public void EveryImportedStoryHasItsOwnPicturesAndAudio()
        {
            var packs = StoryBundles.StoryIds().ToArray();
            Assert.That(packs.Length, Is.EqualTo(54));
            foreach (string id in packs)
            {
                Assert.That(StoryBundles.Problems(id), Is.Empty, id);
                var script = StoryScript.Parse(File.ReadAllText(Path.Combine(StoryBundles.Root, id, "story.json")));
                Assert.That(script.Presentation?.Pages, Is.Not.Empty, id);
                Assert.That(script.Pictures(), Is.Not.Empty, id);
                Assert.That(script.Presentation.Sounds, Is.Not.Empty, id);
            }
        }
    }
}

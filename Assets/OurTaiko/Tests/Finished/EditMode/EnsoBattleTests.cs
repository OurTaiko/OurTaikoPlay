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

        [Test]
        public void StonesFromChestsUnlockTheNextMoves()
        {
            const string player = "EnsoBattleTests.Unlock";
            string[] keys = { "stage", "bond", "exp", "power", "hp", "stones", "moves", "cleared", "hacchake", "skill.0", "skill.1", "skill.2" };
            void Forget()
            {
                foreach (string key in keys) UnityEngine.PlayerPrefs.DeleteKey("EnsoBattle.v1." + player + "." + key);
                UnityEngine.PlayerPrefs.Save();
            }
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

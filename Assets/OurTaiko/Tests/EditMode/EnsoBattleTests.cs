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

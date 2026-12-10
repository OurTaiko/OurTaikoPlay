using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Battle;
using OurTaiko.Story;

namespace OurTaiko.Tests
{
    public sealed class EnsoBattleTests
    {
        static BattleSeries Enso => BattleSeriesCatalog.Get("enso_battle");
        /// <summary>The ids of the series' own stories.</summary>
        static string[] Stories => StoryService.Catalog(Enso).Select(story => story.Id).ToArray();

        [Test, RequiresEnsoBattle]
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

        [Test, RequiresEnsoBattle]
        public void SetSlotsTakeTurnsAndARandomSlotDrawsFromWhatIsUnlocked()
        {
            Assert.That(BattleMoves.SlotItems(Enso, 1, false), Is.EqualTo(new[] { 0, 10, 11 }));
            Assert.That(BattleMoves.SlotItems(Enso, 5, false), Is.EqualTo(new[] { 0, 1, 2, 3, 5, 10, 11 }));
            // The event's move stands in its own place, wherever the unlocks have got to.
            Assert.That(BattleMoves.SlotItems(Enso, 3, true), Is.EqualTo(new[] { 0, 1, 2, 4, 10, 11 }));
            Assert.That(BattleMoves.SlotItems(Enso, 99, true), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }));
            var random = new System.Random(7);
            var slots = new[] { 3, BattleMoves.None, 6 };
            Assert.That(Enumerable.Range(0, 5).Select(fired => BattleMoves.SlotMove(Enso, slots, 9, false, fired, random)),
                Is.EqualTo(new[] { 3, 6, 3, 6, 3 }));
            Assert.That(BattleMoves.SlotMove(Enso, new[] { BattleMoves.None, BattleMoves.None, BattleMoves.None }, 9, true, 0, random), Is.EqualTo(-1));
            var drawn = Enumerable.Range(0, 200).Select(_ => BattleMoves.SlotMove(Enso, new[] { BattleMoves.Random }, 4, false, 0, random)).Distinct();
            Assert.That(drawn, Is.EquivalentTo(new[] { 0, 1, 2, 3 }));
        }

        [Test, RequiresEnsoBattle]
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

        /// <summary>Deletes a player's saved progress in a series.</summary>
        /// <param name="series">The first series when null.</param>
        static void Forget(string player, BattleSeries series = null)
        {
            foreach (string key in ProgressKeys) UnityEngine.PlayerPrefs.DeleteKey(BattleProgress.Prefix(series ?? Enso, player) + key);
            UnityEngine.PlayerPrefs.Save();
        }

        static void Save(string player, string key, int value, BattleSeries series = null) =>
            UnityEngine.PlayerPrefs.SetInt(BattleProgress.Prefix(series ?? Enso, player) + key, value);

        [Test, RequiresEnsoBattle]
        public void WhiteChestsDropOnlyDuringTheEventAndTheirOrbsPayForItsRewards()
        {
            const string player = "EnsoBattleTests.Orbs";
            Forget(player);
            try
            {
                Assert.That(new BattleProgress(player).OrbCost, Is.EqualTo(-1), "No white chest before stage 2");
                Save(player, "stage", 2);
                Save(player, "bond", 14);
                var progress = new BattleProgress(player);
                Assert.That(progress.OrbCost, Is.EqualTo(Enso.Event.Goal), "The event runs until both rewards are given");
                Assert.That(progress.EventMoveGiven, Is.False);
                int found = 0, songs = 0;
                for (; songs < 400 && progress.OrbRewards == 0; songs++)
                {
                    var round = new BattleRound(progress.Stage, progress.Bond, 0, progress.BossHp, progress.BossMax,
                        new System.Random(songs), orbs: progress.OrbCost > 0);
                    for (int i = 0; i < 600; i++) { round.Hit(Judgment.Ok, i); round.Advance(i + 2); }
                    Assert.That(round.OrbChests, Is.LessThanOrEqualTo(BattleRound.MostChests));
                    Assert.That(round.Chests, Is.LessThanOrEqualTo(BattleRound.MostChests));
                    found += round.OrbChests * Enso.Event.ChestOrbs;
                    progress.Complete(round);
                    Assert.That(progress.OrbsFound.Count, Is.EqualTo(round.OrbChests));
                }
                Assert.That(progress.OrbRewards, Is.EqualTo(1));
                Assert.That(progress.OrbRewardGiven, Is.EqualTo(1), "The song that reached the goal gave the reward");
                Assert.That(progress.Orbs, Is.EqualTo(found - Enso.Event.Goal), "What is left over counts towards the next");
                Assert.That(progress.EventMoveGiven, Is.True, "The first reward is ハッチャケファイヤー");
                Assert.That(BattleMoves.SlotItems(Enso, progress.Moves, progress.EventMoveGiven), Does.Contain(Enso.EventMove));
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

        [Test, RequiresEnsoBattle]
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
                Save(player, "orbs", Enso.Event.Goal);
                progress = new BattleProgress(player);
                Assert.That(progress.Beaten(10), Is.True, "Kept");
                round = new BattleRound(10, progress.Bond, 0, progress.BossMax, progress.BossMax, new System.Random(1));
                round.Hit(Judgment.Ok, 1);
                progress.Complete(round);
                Assert.That(progress.OrbRewardGiven, Is.EqualTo(2));
                Assert.That(progress.Stage, Is.EqualTo(Enso.ExStage));
                Assert.That(progress.BossHp, Is.EqualTo(progress.BossMax));
                Assert.That(progress.Replays, Is.False);

                round = new BattleRound(11, progress.Bond, 0, 1, progress.BossMax, new System.Random(1));
                round.Hit(Judgment.Ok, 1);
                progress.Complete(round);
                Assert.That(progress.Cleared, Is.True);
                Assert.That(progress.Stage, Is.EqualTo(Enso.ExStage), "There is no stage after it");
            }
            finally { Forget(player); }
        }

        [Test, RequiresEnsoBattle]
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
                // The arcade game's costs, in the order the moves unlock.
                Assert.That(Enumerable.Range(1, 8).Select(Enso.MoveStones), Is.EqualTo(new[] { 70, 100, 140, 140, 140, 140, 140, 140 }));
                int cost = progress.MoveCost;
                Assert.That(cost, Is.EqualTo(70));
                // A move that is not unlocked cannot be kept in a slot.
                progress.SetSkill(1, 1);
                Assert.That(progress.SkillAt(1), Is.EqualTo(BattleMoves.None));
                int stones = 0;
                for (int guard = 0; guard < 200 && progress.Moves == 1; guard++)
                {
                    var round = new BattleRound(progress.Stage, progress.Bond, 0, 0, 0, new System.Random(guard));
                    for (int i = 0; i < 600; i++) { round.Hit(Judgment.Ok, i); round.Advance(i + 2); }
                    stones += round.Chests * Enso.ChestStones;
                    progress.Complete(round);
                    if (progress.Moves == 1) Assert.That(progress.Stones, Is.EqualTo(stones), "A chest holds the series' stones");
                }
                Assert.That(stones, Is.GreaterThanOrEqualTo(cost));
                Assert.That(progress.Moves, Is.EqualTo(2));
                Assert.That(progress.Stones, Is.Zero, "The stones all go for the move");
                Assert.That(progress.MoveCost, Is.EqualTo(100));
                Assert.That(progress.SkillAt(1), Is.EqualTo(1), "The new move can now be set");
                Assert.That(new BattleProgress(player).Moves, Is.EqualTo(2), "Kept");
            }
            finally { Forget(); }
        }

        [Test, RequiresEnsoBattle]
        public void BossTakesDamageWithoutSpawningAnEnemy()
        {
            var round = new BattleRound(2, 13, 3, 10, 100, new System.Random(0));
            Assert.That(round.Field, Is.Empty);
            Assert.That(round.BossHp, Is.EqualTo(10));
            round.Hit(Judgment.Good, 0);
            Assert.That(round.BossHp, Is.Zero);
            Assert.That(round.Kills, Is.Zero);
            Assert.That(Enso.Attack(29), Is.EqualTo(572));
            Assert.That(Enso.Attack(65), Is.EqualTo(1700));
        }

        /// <summary>
        /// Which series a player plays is theirs to choose, kept on this device; while they have
        /// chosen none, or theirs is gone, they play the first.
        /// </summary>
        [Test, RequiresEnsoBattle]
        public void EachPlayerPlaysTheSeriesTheyChose()
        {
            var series = new LittleSeries();
            const string player = "EnsoBattleTests.Choice", other = "EnsoBattleTests.OtherChoice";
            string key = BattleSeriesCatalog.ChoiceKey(player);
            Assert.That(BattleSeriesCatalog.All.Any(s => key.StartsWith(BattleProgress.Prefix(s, player))), Is.False,
                "The choice is no series' field");
            void Clear() { UnityEngine.PlayerPrefs.DeleteKey(key); UnityEngine.PlayerPrefs.DeleteKey(BattleSeriesCatalog.ChoiceKey(other)); }
            Clear();
            try
            {
                Assert.That(BattleSeriesCatalog.CurrentFor(player), Is.SameAs(Enso), "With one series, that one");
                Assert.Throws<System.ArgumentException>(() => BattleSeriesCatalog.Choose(player, series), "Only a series the game has");
                BattleSeriesCatalog.Register(series);
                Assert.That(BattleSeriesCatalog.All.Select(s => s.Id), Is.Ordered.Using((IComparer<string>)System.StringComparer.Ordinal));
                Assert.That(BattleSeriesCatalog.All, Is.SupersetOf(new[] { series, Enso }));
                var first = BattleSeriesCatalog.All[0];
                Assert.That(BattleSeriesCatalog.CurrentFor(player), Is.SameAs(first), "None chosen: the first");

                BattleSeriesCatalog.Choose(player, series);
                Assert.That(BattleSeriesCatalog.CurrentFor(player), Is.SameAs(series));
                Assert.That(new BattleProgress(player).Series, Is.SameAs(series), "A player's progress is in the series they play");
                Assert.That(BattleSeriesCatalog.CurrentFor(other), Is.SameAs(first), "Another player's choice is their own");

                BattleSeriesCatalog.Unregister(series);
                Assert.That(BattleSeriesCatalog.CurrentFor(player), Is.SameAs(Enso), "The chosen series is gone: the first");
                BattleSeriesCatalog.Register(series);
                Assert.That(BattleSeriesCatalog.CurrentFor(player), Is.SameAs(series), "And back once it is there again");
            }
            finally
            {
                BattleSeriesCatalog.Unregister(series);
                Clear();
            }
            Assert.That(BattleSeriesCatalog.All, Is.EqualTo(new[] { Enso }));
        }

        [Test, RequiresEnsoBattle]
        public void ASeriesIsShownByItsNameInTheInterfaceLanguage()
        {
            Assert.That((Enso.Name("ja"), Enso.Name("en"), Enso.Name("zh")), Is.EqualTo(("演奏バトル", "Enso Battle", "演奏对战")));
            Assert.That(Enso.Name("fr"), Is.EqualTo("Enso Battle"), "A language it has no name in: English");
            Assert.That(Enso.Card, Is.Not.Null);
        }

        [Test]
        public void ASeriesWithoutNamesOrPictureIsShownByItsId()
        {
            var nameless = new LittleSeries();
            Assert.That(nameless.Name("ja"), Is.EqualTo("little"), "Without names: its id");
            Assert.That(nameless.Card, Is.Null, "Without a picture: none");
        }

        /// <summary>
        /// With no series in the game (its content not installed) there is no current series and no
        /// battle mode: its scenes are not offered and cannot be switched to; the other scenes are as
        /// always. Progress and rounds exist only within a series and refuse to be made without one.
        /// </summary>
        [Test]
        public void WithNoSeriesThereIsNoneCurrentAndNoBattleMode()
        {
            var before = BattleSeriesCatalog.All.ToList();
            foreach (var series in before) BattleSeriesCatalog.Unregister(series);
            try
            {
                Assert.That(BattleSeriesCatalog.Any, Is.False);
                Assert.That(BattleSeriesCatalog.All, Is.Empty);
                Assert.That(BattleSeriesCatalog.Current, Is.Null);
                Assert.That(BattleSeriesCatalog.CurrentFor("EnsoBattleTests.None"), Is.Null);
                foreach (string scene in new[] { SceneSwitcher.StoryRoomScene, SceneSwitcher.RpgSelectScene, SceneSwitcher.RpgPlayScene, SceneSwitcher.RpgResultScene })
                    Assert.That(SceneSwitcher.Offers(scene), Is.False, scene);
                foreach (string scene in new[] { SceneSwitcher.EntryScene, SceneSwitcher.SongSelectScene, SceneSwitcher.DanSelectScene, SceneSwitcher.MultiRoomScene })
                    Assert.That(SceneSwitcher.Offers(scene), Is.True, scene);
                Assert.Throws<System.InvalidOperationException>(() => new BattleProgress("EnsoBattleTests.None"));
                Assert.Throws<System.InvalidOperationException>(() => new BattleRound(1, 1, 0, 0, 0));

                var little = new LittleSeries();
                BattleSeriesCatalog.Register(little);
                Assert.That(BattleSeriesCatalog.Any, Is.True);
                Assert.That(BattleSeriesCatalog.CurrentFor("EnsoBattleTests.None"), Is.SameAs(little), "Any series brings the mode back");
                Assert.That(SceneSwitcher.Offers(SceneSwitcher.StoryRoomScene), Is.True);
                BattleSeriesCatalog.Unregister(little);
            }
            finally
            {
                foreach (var series in before) BattleSeriesCatalog.Register(series);
            }
        }

        /// <summary>
        /// A series whose content is kept apart registers only with that content installed, of the
        /// version its code names (the manifest content.json: the tests' own is ContentBattle's, at
        /// version 2). Missing content is normal and no error; another version is, and keeps it out.
        /// </summary>
        [Test]
        public void ASeriesIsInTheGameOnlyWithItsContentOfTheVersionItsCodeNames()
        {
            var missing = new LittleSeries("content_battle", "Nowhere/");
            var series = new LittleSeries("content_battle", "ContentBattle/");
            var stranger = new LittleSeries("stranger", "ContentBattle/");
            try
            {
                Assert.That(BattleSeriesContent.Check(missing, 2, out _), Is.EqualTo(BattleSeriesContent.State.Missing));
                Assert.That(BattleSeriesCatalog.RegisterWithContent(missing, 2), Is.False);
                Assert.That(BattleSeriesCatalog.Get("content_battle"), Is.Null, "Not installed: not in the game, and no error");

                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                    new System.Text.RegularExpressions.Regex("content_battle is left out: its code was written for content version 1, but ContentBattle/content.json says series \"content_battle\" version 2"));
                Assert.That(BattleSeriesCatalog.RegisterWithContent(series, 1), Is.False);
                Assert.That(BattleSeriesCatalog.Get("content_battle"), Is.Null, "Another version: not in the game");

                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, new System.Text.RegularExpressions.Regex("stranger is left out"));
                Assert.That(BattleSeriesCatalog.RegisterWithContent(stranger, 2), Is.False, "Content of another series");
                Assert.That(BattleSeriesCatalog.Get("stranger"), Is.Null);

                Assert.That(BattleSeriesCatalog.RegisterWithContent(series, 2), Is.True);
                Assert.That(BattleSeriesCatalog.Get("content_battle"), Is.SameAs(series), "Its version: in the game");
            }
            finally
            {
                BattleSeriesCatalog.Unregister(series);
                BattleSeriesCatalog.Unregister(stranger);
            }
        }

        /// <summary>
        /// A series of three stages, the second a boss's, with two moves and no event. Its boss (in the
        /// fight and in its reveal), cut-in, partner and story player are its own and draw nothing:
        /// they note what the engine asks of them. It has no pictures of its own: it keeps Pocket's
        /// resources (the tests' Tests/Fixtures/Editor/Resources/PocketBattle), three stories and the
        /// pictures they show, so it needs no series' content to be installed.
        /// </summary>
        sealed class LittleSeries : BattleSeries
        {
            readonly string id, root;
            public LittleSeries(string id = "little", string root = "PocketBattle/")
            {
                this.id = id;
                this.root = root;
                Players["lantern"] = Lantern;
            }
            public override string Id => id;
            public override string ResourceRoot => root;
            public override int LastStage => 3;
            public override bool IsBoss(int stage) => stage == 2;
            public override int StageBond(int stage) => new[] { 1, 3, 5 }[stage - 1];
            public override int MostBond => 6;
            public override int NextExperience(int bond) => 1;
            public override int BossLife(int stage) => 50;
            protected override IReadOnlyList<(int Bond, int Attack)> AttackCurve => new[] { (1, 10), (6, 60) };
            protected override IReadOnlyList<IReadOnlyList<int>> SkillThresholds => new[] { new[] { 2, 4 } };
            public override int EnemyKinds(int stage) => 2;
            public override int BigEnemyKinds(int stage) => 1;
            public override int EnemyBond(int stage) => 1;
            public override int MoveCount => 2;
            public override IReadOnlyList<int> UnlockOrder => new[] { 1, 0 };
            public override int MoveStones(int moves) => 1;
            public override string Backdrop(int stage) => "little";
            public override IReadOnlyList<string> Enemies(int stage) => new[] { "a", "b" };

            public readonly List<string> Asked = new();
            public override IBattleBoss CreateBoss(BattlePainter field, int stage)
            {
                Asked.Add("boss " + stage);
                return new LittleBoss(Asked);
            }
            public override IBattleCutin CreateCutin(BattlePainter field)
            {
                Asked.Add("cutin");
                return new LittleCutin(Asked);
            }
            public override IBattlePartner Partner => new LittlePartner(Asked);
            public override IBattleBossEntrance CreateBossEntrance(BattlePainter painter, int stage)
            {
                Asked.Add("entrance " + stage);
                return new LittleEntrance(Asked);
            }

            /// <summary>Two stories of its own: dusk opens once the boss is beaten, and comes first.</summary>
            public override bool StoryUnlocked(string id, BattleProgress progress) => id switch
            {
                "dawn" => true,
                "dusk" => progress.Beaten(2),
                _ => false,
            };
            public override int StoryOrder(string id) => id == "dusk" ? 0 : 1;

            /// <summary>
            /// Its stories of the kind "lantern" play by its own player; a test may take it away, or
            /// give it the kind of another.
            /// </summary>
            public readonly Dictionary<string, StoryRevealFactory> Players = new();
            public override IReadOnlyDictionary<string, StoryRevealFactory> StoryPlayers => Players;
            public StoryReveal Lantern(UnityEngine.RectTransform parent, StoryPack pack, string language, BattleSeries series)
            {
                Asked.Add("lantern " + pack.Script.Id + " " + (series == this));
                return new LanternReveal(parent, pack, language, series);
            }

            public override int ResultBackdrop(int stage) => 0;
            public override BattleFanfare Fanfare(BattleOutcome outcome) => default;
        }

        /// <summary>LittleSeries' own player for stories of the kind "lantern": it draws nothing and says one line.</summary>
        sealed class LanternReveal : StoryReveal
        {
            public LanternReveal(UnityEngine.RectTransform parent, StoryPack pack, string language, BattleSeries series)
                : base(parent, pack, language, series) => Text = "By lantern light";
            protected override void Draw(float f) { }
        }

        sealed class LittleBoss : IBattleBoss
        {
            readonly List<string> asked;
            public LittleBoss(List<string> asked) => this.asked = asked;
            public bool Sparks { get { asked.Add("sparks"); return false; } }
            public string Laugh { get { asked.Add("laugh"); return null; } }
            public bool Knocked { get { asked.Add("knocked"); return false; } }
            public void Hit(double ms) => asked.Add("hit");
            public void Special(double ms) => asked.Add("special " + ms);
            public void Die(double ms) => asked.Add("die " + ms);
            public void Draw(double ms) => asked.Add("boss drawn");
        }

        sealed class LittleEntrance : IBattleBossEntrance
        {
            readonly List<string> asked;
            public LittleEntrance(List<string> asked) => this.asked = asked;
            public void Draw(float frame) { if (!asked.Contains("entrance drawn")) asked.Add("entrance drawn"); }
        }

        sealed class LittleCutin : IBattleCutin
        {
            readonly List<string> asked;
            public LittleCutin(List<string> asked) => this.asked = asked;
            public float LandsAt { get { asked.Add("lands"); return 1167; } }
            public void Start(int move) => asked.Add("move " + move);
            public void Draw(float t) => asked.Add("cutin drawn");
        }

        sealed class LittlePartner : IBattlePartner
        {
            readonly List<string> asked;
            public LittlePartner(List<string> asked) => this.asked = asked;
            public string NameLabel => "little";
            public float DonGap => 0;
            public void DrawInBattle(BattlePainter field, float time, float skillAge) => asked.Add("partner drawn");
            public void DrawOnSelect(BattlePainter select, float x, float y, float? time, bool mirror) => asked.Add("partner on select");
        }

        /// <summary>BattleView's own members are the engine's (internal): they are reached by name, as the game's battle makes it.</summary>
        [Test]
        public void TheEngineFightsWithTheBossCutinAndPartnerItsSeriesMakes()
        {
            var series = new LittleSeries();
            // Attack 10 against 50: the special fires on the second note and beats the boss. A seed
            // whose special leaves a chest, so that the chest asks where the cut-in lands.
            BattleRound Round(int seed) => new BattleRound(2, 1, 0, 50, 50, new System.Random(seed), series: series);
            int seed = Enumerable.Range(0, 100).First(s =>
            {
                var trial = Round(s);
                trial.Hit(Judgment.Ok, .1f);
                trial.Hit(Judgment.Ok, .2f);
                return trial.Chests > 0;
            });
            var round = Round(seed);
            var root = new UnityEngine.GameObject("Little Battle", typeof(UnityEngine.RectTransform));
            System.IDisposable view = null;
            try
            {
                UnityEngine.RectTransform Part(string name)
                {
                    var part = new UnityEngine.GameObject(name, typeof(UnityEngine.RectTransform)).GetComponent<UnityEngine.RectTransform>();
                    part.SetParent(root.transform, false);
                    return part;
                }
                var type = typeof(BattleView);
                const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                view = (System.IDisposable)System.Activator.CreateInstance(type, Own, null,
                    new object[] { Part("Viewport"), Part("Foreground"), Part("Judge"), null, round, -1 }, null);
                Assert.That(series.Asked.Take(2), Is.EqualTo(new[] { "cutin", "boss 2" }), "Both are the series' own");
                // Only within the song's first second: from then on the stage's interceptions would play sounds.
                void Hit(float now)
                {
                    var (damage, critical) = round.Hit(Judgment.Ok, now);
                    type.GetMethod("Hit", Own).Invoke(view, new object[] { now, damage, Judgment.Ok, critical, false, false });
                }
                void Draw(float time) => type.GetMethod("Draw", Own).Invoke(view, new object[] { time, UnityEngine.Vector2.zero });
                Hit(.1f);
                Draw(.1f);
                Hit(.2f);
                Assert.That(round.SkillsFired, Is.EqualTo(1));
                Assert.That(series.Asked.Count(asked => asked == "hit"), Is.EqualTo(2), "Each note strikes the boss");
                series.Asked.Clear();
                Draw(.25f);
                Assert.That(series.Asked, Is.EqualTo(new[]
                {
                    "lands", "move " + round.LastMove, "special " + round.LastSkillStarted.Value * 1000,
                    "partner drawn", "boss drawn", "knocked", "sparks", "cutin drawn",
                }));
                round.Advance(1.4);
                Assert.That(round.BossHp, Is.Zero);
                series.Asked.Clear();
                type.GetMethod("EndRound", Own).Invoke(view, new object[] { 1.4f, false });
                Assert.That(series.Asked, Is.EqualTo(new[] { "laugh", "die " + (1.4f * 1000.0 + 1000) }), "Beaten at the song's end");
            }
            finally
            {
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheEngineFollowsTheCampaignAndFiguresItsSeriesGives()
        {
            var series = new LittleSeries();
            var clamped = new BattleRound(11, 99, 4, 0, 0, new System.Random(5), series: series);
            Assert.That(clamped.Stage, Is.EqualTo(3), "No stage past the series' last");
            Assert.That(clamped.Bond, Is.EqualTo(6));
            Assert.That(clamped.Field.All(kind => kind < 2), Is.True, "The stage's enemy kinds");
            Assert.That(clamped.Hit(Judgment.Ok, 0).Damage, Is.InRange(60, 72), "The series' attack");
            clamped.Hit(Judgment.Ok, 0);
            Assert.That(clamped.SkillsFired, Is.EqualTo(1), "The series' threshold, its last row for the hardest");
            Assert.That(clamped.LastMove, Is.EqualTo(1), "The first slot holds the series' first move");
            Assert.That(clamped.OrbChests, Is.Zero);

            const string player = "EnsoBattleTests.Series";
            var other = new LittleSeries("other");
            Forget(player, series);
            Forget(player, other);
            try
            {
                var progress = new BattleProgress(player, series);
                Assert.That(progress.Series, Is.SameAs(series));
                Assert.That(progress.Slots(), Is.EqualTo(new[] { 1, BattleMoves.None, BattleMoves.None }));
                Assert.That(progress.OrbCost, Is.EqualTo(-1), "No event");
                Assert.That(progress.OrbsDone, Is.False, "Nor anything to show done");
                Assert.That(progress.BossMax, Is.Zero);
                BattleRound Play(int seed)
                {
                    var round = new BattleRound(progress.Stage, progress.Bond, 0, progress.BossHp, progress.BossMax,
                        new System.Random(seed), progress.Slots(), progress.Moves, progress.EventMoveGiven, progress.OrbCost > 0, series);
                    for (int i = 0; i < 40; i++) { round.Hit(Judgment.Ok, i); round.Advance(i + 2); }
                    progress.Complete(round);
                    return round;
                }

                Play(1);
                Assert.That(progress.Bond, Is.EqualTo(6), "Levelled to the series' most");
                Assert.That(progress.NextExperience, Is.Zero);
                Assert.That(progress.Stage, Is.EqualTo(2), "On once the next stage's bond is reached");
                Assert.That(progress.BossMax, Is.EqualTo(50));
                Assert.That(progress.BossHp, Is.EqualTo(50));
                Play(2);
                Assert.That(progress.Beaten(2), Is.True);
                Assert.That(progress.Stage, Is.EqualTo(3));
                for (int seed = 3; seed < 200 && progress.Moves < 2; seed++)
                {
                    Assert.That(Play(seed).OrbChests, Is.Zero, "No white chests without an event");
                    Assert.That(progress.Stage, Is.EqualTo(3), "The last stage has none after it");
                }
                Assert.That(progress.Moves, Is.EqualTo(2));
                Assert.That(progress.MoveCost, Is.EqualTo(-1), "Both moves are unlocked");
                Assert.That(BattleMoves.SlotItems(series, progress.Moves, false), Is.EqualTo(new[] { 1, 0, BattleMoves.Random, BattleMoves.None }));
                Assert.That(new BattleProgress(player, series).Stage, Is.EqualTo(3), "Kept");
                Assert.That(new BattleProgress(player, other).Stage, Is.EqualTo(1), "Another series' progress is its own");
            }
            finally { Forget(player, series); Forget(player, other); }
        }

        /// <summary>
        /// Every imported story has its pages, pictures and sounds, from the series' own (which
        /// StoryScriptTests checks are there).
        /// </summary>
        [Test, RequiresEnsoBattle]
        public void EveryImportedStoryHasPagesPicturesAndAudio()
        {
            var ids = Stories;
            Assert.That(ids.Length, Is.EqualTo(54));
            foreach (string id in ids)
            {
                var pack = StoryPack.Open(Enso, id);
                try
                {
                    var script = pack.Script;
                    Assert.That(script.Presentation?.Pages, Is.Not.Empty, id);
                    Assert.That(script.Pictures(), Is.Not.Empty, id);
                    Assert.That(script.Presentation.Sounds, Is.Not.Empty, id);
                    Assert.That(script.Pictures().Select(pack.Picture), Is.All.Not.Null, id);
                }
                finally { pack.Unload(); }
            }
        }

        /// <summary>The stories this series opens at points along its campaign, and their order.</summary>
        [Test, RequiresEnsoBattle]
        public void TheSeriesOpensItsStoriesAlongTheCampaignInItsOrder()
        {
            var ids = Stories;
            Assert.That(ids.Length, Is.EqualTo(54));
            var order = new Dictionary<string, int>
            {
                ["battle_power"] = 114, ["bond_max"] = 1199, ["boss_10"] = 1001, ["boss_11"] = 1101, ["boss_2"] = 201, ["boss_4"] = 401,
                ["boss_6"] = 601, ["boss_8"] = 801, ["boss_rules"] = 200, ["chat_1_1"] = 110, ["chat_1_2"] = 120, ["chat_1_3"] = 130,
                ["chat_1_4"] = 140, ["chat_1_5"] = 150, ["chat_3_1"] = 310, ["chat_3_2"] = 320, ["chat_3_3"] = 330, ["chat_3_4"] = 340,
                ["chat_3_5"] = 350, ["chat_5_1a"] = 510, ["chat_5_1b"] = 511, ["chat_5_2a"] = 520, ["chat_5_2b"] = 521, ["chat_5_3a"] = 530,
                ["chat_5_3b"] = 531, ["chat_5_4a"] = 540, ["chat_5_4b"] = 541, ["chat_5_5"] = 550, ["chat_7_1a"] = 710, ["chat_7_1b"] = 711,
                ["chat_7_2a"] = 720, ["chat_7_2b"] = 721, ["chat_7_3a"] = 730, ["chat_7_3b"] = 731, ["chat_7_4a"] = 740, ["chat_7_4b"] = 741,
                ["chat_7_5"] = 750, ["chat_9_1"] = 910, ["chat_9_2"] = 920, ["chat_9_3"] = 930, ["chat_9_4"] = 940, ["chat_9_5"] = 950,
                ["epilogue"] = 1099, ["event"] = 116, ["prologue"] = 0, ["reward_10"] = 1099, ["reward_11"] = 1199, ["reward_6"] = 699,
                ["reward_8"] = 899, ["stage_3"] = 301, ["stage_5"] = 501, ["stage_7"] = 701, ["stage_9"] = 901, ["stones"] = 115,
            };
            Assert.That(ids.ToDictionary(id => id, Enso.StoryOrder), Is.EqualTo(order));
            var points = new (string Name, int Stage, int Bond, int Beaten, int OrbRewards, string Opened)[]
            {
                ("Just begun", 1, 1, 0, 0,
                    "prologue"),
                ("Bond 3", 1, 3, 0, 0,
                    "battle_power chat_1_1 prologue stones"),
                ("On stage 2", 2, 14, 0, 0,
                    "battle_power boss_2 boss_rules chat_1_1 chat_1_2 chat_1_3 chat_1_4 chat_1_5 event prologue stones"),
                ("Stage 5 at bond 30", 5, 30, 0, 0,
                    "battle_power boss_2 boss_4 boss_rules chat_1_1 chat_1_2 chat_1_3 chat_1_4 chat_1_5 chat_3_1 chat_3_2 chat_3_3 chat_3_4 chat_3_5 chat_5_1a chat_5_1b chat_5_2a event prologue stage_3 stage_5 stones"),
                ("Stage 5 at bond 30, the event's rewards all given", 5, 30, 0, 2,
                    "battle_power boss_2 boss_4 boss_rules chat_1_1 chat_1_2 chat_1_3 chat_1_4 chat_1_5 chat_3_1 chat_3_2 chat_3_3 chat_3_4 chat_3_5 chat_5_1a chat_5_1b chat_5_2a event prologue stage_3 stage_5 stones"),
                ("Stage 7 at bond 44", 7, 44, 0, 1,
                    "battle_power boss_2 boss_4 boss_6 boss_rules chat_1_1 chat_1_2 chat_1_3 chat_1_4 chat_1_5 chat_3_1 chat_3_2 chat_3_3 chat_3_4 chat_3_5 chat_5_1a chat_5_1b chat_5_2a chat_5_2b chat_5_3a chat_5_3b chat_5_4a chat_5_4b chat_5_5 chat_7_1a chat_7_1b chat_7_2a chat_7_2b event prologue reward_6 stage_3 stage_5 stage_7 stones"),
                ("Stage 10's boss beaten", 10, 64, 1 << 10, 1,
                    "battle_power boss_10 boss_2 boss_4 boss_6 boss_8 boss_rules chat_1_1 chat_1_2 chat_1_3 chat_1_4 chat_1_5 chat_3_1 chat_3_2 chat_3_3 chat_3_4 chat_3_5 chat_5_1a chat_5_1b chat_5_2a chat_5_2b chat_5_3a chat_5_3b chat_5_4a chat_5_4b chat_5_5 chat_7_1a chat_7_1b chat_7_2a chat_7_2b chat_7_3a chat_7_3b chat_7_4a chat_7_4b chat_7_5 chat_9_1 chat_9_2 chat_9_3 chat_9_4 chat_9_5 epilogue event prologue reward_10 reward_6 reward_8 stage_3 stage_5 stage_7 stage_9 stones"),
                ("The EX stage cleared at bond 65", 11, 65, 1 << 11, 2,
                    "battle_power bond_max boss_10 boss_11 boss_2 boss_4 boss_6 boss_8 boss_rules chat_1_1 chat_1_2 chat_1_3 chat_1_4 chat_1_5 chat_3_1 chat_3_2 chat_3_3 chat_3_4 chat_3_5 chat_5_1a chat_5_1b chat_5_2a chat_5_2b chat_5_3a chat_5_3b chat_5_4a chat_5_4b chat_5_5 chat_7_1a chat_7_1b chat_7_2a chat_7_2b chat_7_3a chat_7_3b chat_7_4a chat_7_4b chat_7_5 chat_9_1 chat_9_2 chat_9_3 chat_9_4 chat_9_5 epilogue event prologue reward_10 reward_11 reward_6 reward_8 stage_3 stage_5 stage_7 stage_9 stones"),
            };
            const string player = "EnsoBattleTests.Stories";
            try
            {
                foreach (var point in points)
                {
                    Forget(player);
                    Save(player, "stage", point.Stage); Save(player, "bond", point.Bond);
                    Save(player, "beaten", point.Beaten); Save(player, "orbRewards", point.OrbRewards);
                    var progress = new BattleProgress(player, Enso);
                    Assert.That(string.Join(" ", ids.Where(id => Enso.StoryUnlocked(id, progress))), Is.EqualTo(point.Opened), point.Name);
                }
            }
            finally { Forget(player); }
        }

        /// <summary>
        /// The arcade game's figures: a boss's stage opens at bond 14, 26, 38, 50 and 62, the first
        /// two fields' talks at the bonds players recorded, and every later talk at the bond the talk
        /// before it says the next one comes at.
        /// </summary>
        [Test, RequiresEnsoBattle]
        public void StagesAndTalksOpenAtTheArcadeGamesBonds()
        {
            Assert.That(Enumerable.Range(1, Enso.StageCount).Where(Enso.IsBoss).Select(Enso.StageBond), Is.EqualTo(new[] { 14, 26, 38, 50, 62, 65 }));
            Assert.That(new[] { 1, 3, 5, 7, 9 }.Select(Enso.StageBond), Is.EqualTo(new[] { 1, 14, 29, 41, 53 }));
            const string player = "EnsoBattleTests.Talks";
            try
            {
                // The lowest bond a talk is open at, on its own stage.
                int OpensAt(string id, int stage)
                {
                    for (int bond = 1; bond <= Enso.MostBond; bond++)
                    {
                        Forget(player);
                        Save(player, "stage", stage); Save(player, "bond", bond);
                        if (Enso.StoryUnlocked(id, new BattleProgress(player, Enso))) return bond;
                    }
                    return -1;
                }
                Assert.That(Enumerable.Range(1, 5).Select(node => OpensAt("chat_1_" + node, 1)), Is.EqualTo(new[] { 3, 7, 9, 11, 13 }));
                Assert.That(Enumerable.Range(1, 5).Select(node => OpensAt("chat_3_" + node, 3)), Is.EqualTo(new[] { 16, 18, 20, 22, 24 }));
                foreach (int stage in new[] { 1, 3, 5, 7, 9 })
                {
                    var talks = Stories.Where(id => id.StartsWith("chat_" + stage + "_", System.StringComparison.Ordinal)).OrderBy(Enso.StoryOrder).ToArray();
                    Assert.That(talks, Is.Not.Empty);
                    for (int i = 0; i < talks.Length; i++)
                    {
                        int opens = OpensAt(talks[i], stage);
                        Assert.That(opens, Is.InRange(Enso.StageBond(stage), Enso.StageBond(stage + 1) - 1), talks[i] + " opens on its own stage");
                        if (i == 0) continue;
                        Assert.That(opens, Is.GreaterThanOrEqualTo(OpensAt(talks[i - 1], stage)), talks[i] + " comes after the talk before it");
                        var pack = StoryPack.Open(Enso, talks[i - 1]);
                        try
                        {
                            if ((int?)pack.Script.Scene?["next_bond"] is int said) Assert.That(opens, Is.EqualTo(said), talks[i] + " comes when " + talks[i - 1] + " says");
                        }
                        finally { pack.Unload(); }
                    }
                }
            }
            finally { Forget(player); }
        }

        /// <summary>The engine lists a series' stories by that series' rules, whatever its stories are called.</summary>
        [Test]
        public void TheEngineAsksTheSeriesWhichStoriesAreOpenAndInWhatOrder()
        {
            var series = new LittleSeries();
            var arrange = typeof(StoryService)
                .GetMethod("Arrange", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            StoryListing Listed(BattleProgress progress)
            {
                var listing = new StoryListing();
                foreach (string id in new[] { "dawn", "dusk", "stage_2" })
                    listing.Stories.Add(new StoryEntry { Id = id, Seen = id == "dusk" });
                arrange.Invoke(null, new object[] { listing, progress });
                return listing;
            }
            const string player = "EnsoBattleTests.LittleStories";
            Forget(player, series);
            try
            {
                var first = Listed(new BattleProgress(player, series));
                Assert.That(first.Stories.Select(story => story.Id), Is.EqualTo(new[] { "dawn" }), "Another series' ids mean nothing here");
                Save(player, "stage", 3, series);
                var last = Listed(new BattleProgress(player, series));
                Assert.That(last.Stories.Select(story => story.Id), Is.EqualTo(new[] { "dusk", "dawn" }));
                Assert.That(last.Due, Is.EqualTo(new[] { "dawn" }), "What was seen is not due");
                // It keeps Pocket's resources, stories and all, and opens none of them.
                Assert.That(StoryService.Catalog(series), Is.Not.Empty);
                Assert.That(StoryService.List(new BattleProgress(player, series)).Stories, Is.Empty, "Another series' stories mean nothing here");
            }
            finally { Forget(player, series); }
        }

        /// <summary>
        /// A story of a kind the series plays itself goes to the series' player; one of a kind neither
        /// it nor the game plays goes to its pages.
        /// </summary>
        [Test]
        public void TheEngineGivesAStoryOfTheSeriesOwnKindToItsPlayer()
        {
            var series = new LittleSeries();
            StoryPack Pack(string kind) => new StoryPack(StoryScript.Parse(
                "{\"id\":\"dawn\",\"kind\":\"" + kind + "\",\"visual\":\"pytaiko-green\",\"scene\":{},\"pages\":[{}]}"),
                System.Array.Empty<UnityEngine.Sprite>());
            var root = new UnityEngine.GameObject("Little Stories", typeof(UnityEngine.RectTransform));
            try
            {
                var parent = (UnityEngine.RectTransform)root.transform;
                var own = new ChatPlayer(parent, Pack("lantern"), "en", null, series);
                Assert.That(series.Asked, Is.EqualTo(new[] { "lantern dawn True" }), "Made by the series, for the series");
                Assert.That(own.LineText, Is.EqualTo("By lantern light"), "The series' player is the one playing");
                series.Asked.Clear();
                var other = new ChatPlayer(parent, Pack("candle"), "en", null, series);
                Assert.That(series.Asked, Is.Empty);
                Assert.That(other.LineText, Is.Not.EqualTo("By lantern light"), "Another kind plays as its pages");
            }
            // Neither player holds anything but the objects under root.
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        /// <summary>
        /// Stories of the kinds the game plays, for a series that has no players of its own: each is
        /// played by the game's player of its kind, a boss's reveal showing the series' own boss come
        /// in. What a series' scripts do not have (a route, a cast, pictures) is simply not drawn.
        /// </summary>
        static readonly (string Kind, string Scene, string Says)[] GameKinds =
        {
            ("chat", "{\"stage\":1,\"node\":2,\"lines\":[{\"right\":\"glad\",\"left\":\"up\",\"bubble\":\"round\",\"text\":{\"en\":\"Hello\"}}]}", "Hello"),
            ("intro", "{\"pages\":[{\"panel\":\"card\",\"title\":{\"en\":\"The rules\"},\"items\":[{\"pop\":{\"chest\":\"box\"},\"at\":0}]}]}", "The rules"),
            ("stage", "{\"stage\":3,\"key\":\"field\",\"from\":\"stage_plains\",\"to\":\"stage_forest\",\"title_y\":296,\"shadow\":0.3,"
                + "\"fill\":[255,215,40,255],\"line\":[200,70,0,255],\"accent\":[248,252,35,255]}", "On to a new stage!\n"),
            ("boss", "{\"stage\":2,\"from\":\"stage_plains\",\"to\":\"stage_plains\",\"rest\":[0,0],\"name\":{\"en\":\"Old Oak\"},"
                + "\"fill\":[205,245,30,255],\"glow\":[100,180,0,255],\"sub_fill\":[215,245,90,255]}", "A boss appears!\nOld Oak"),
            ("reward", "{\"backdrop\":\"stage_plains\",\"reward\":\"song\",\"name\":{\"en\":\"A Song\"}}", "Song\nA Song"),
        };

        static StoryPack ScenePack(string kind, string scene) => new StoryPack(StoryScript.Parse(
            "{\"id\":\"dawn\",\"kind\":\"" + kind + "\",\"visual\":\"pytaiko-green\",\"scene\":" + scene + ",\"pages\":[{}],"
            + "\"cues\":[[1,\"chime\"]]}"), System.Array.Empty<UnityEngine.Sprite>());

        [Test]
        public void TheGamePlaysItsKindsOfStoryForASeriesWithoutPlayersOfItsOwn([ValueSource(nameof(GameKinds))] (string Kind, string Scene, string Says) story)
        {
            var series = new LittleSeries();
            series.Players.Clear();
            var root = new UnityEngine.GameObject("Little Stories", typeof(UnityEngine.RectTransform));
            try
            {
                var player = new ChatPlayer((UnityEngine.RectTransform)root.transform, ScenePack(story.Kind, story.Scene), "en", null, series);
                Assert.That(player.Root.Find("Reveal"), Is.Not.Null, "A player of its own kind, not pages of layers");
                for (int second = 0; second < 6; second++) player.Tick(1);
                Assert.That(player.LineText, Does.StartWith(story.Says), "The game's " + story.Kind + " is the one playing");
                Assert.That(player.IsDone, Is.False);
                if (story.Kind == "boss")
                    Assert.That(series.Asked, Is.EqualTo(new[] { "entrance 2", "entrance drawn" }), "Its own boss comes in");
                else Assert.That(series.Asked, Is.Empty);
            }
            // The player holds nothing but the objects under root.
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        /// <summary>A series' own player for a kind the game plays is the one that plays it.</summary>
        [Test]
        public void ASeriesOwnPlayerOfAKindReplacesTheGames()
        {
            var series = new LittleSeries();
            series.Players["stage"] = series.Lantern;
            var root = new UnityEngine.GameObject("Little Stories", typeof(UnityEngine.RectTransform));
            try
            {
                var stage = GameKinds.Single(kind => kind.Kind == "stage");
                var player = new ChatPlayer((UnityEngine.RectTransform)root.transform, ScenePack("stage", stage.Scene), "en", null, series);
                Assert.That(series.Asked, Is.EqualTo(new[] { "lantern dawn True" }));
                Assert.That(player.LineText, Is.EqualTo("By lantern light"));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void SupportLevelThinsDenseRunsAndKeepsOriginalLevel()
        {
            const string source = "TITLE:Support\nBPM:120\nCOURSE:Oni\nLEVEL:10\n#START\n1212121212121212,\n#END";
            var original = TjaParser.Parse(source);
            var supported = TjaParser.Parse(source);
            OurTaiko.Battle.RpgSupportChart.Apply(original, 0);
            OurTaiko.Battle.RpgSupportChart.Apply(supported, 10);
            Assert.That(original.Notes.Count, Is.EqualTo(16));
            Assert.That(supported.Notes.Count, Is.LessThan(original.Notes.Count));
            Assert.That(supported.Notes.Take(4).All(note => note.Kind == NoteKind.Don), Is.True);
            Assert.That(supported.Duration, Is.EqualTo(original.Duration));
            Assert.That(supported.NoteLists.SelectMany(list => list).Count(entry => !entry.IsBar && !entry.IsTail),
                Is.EqualTo(supported.Notes.Count));
        }
    }
}

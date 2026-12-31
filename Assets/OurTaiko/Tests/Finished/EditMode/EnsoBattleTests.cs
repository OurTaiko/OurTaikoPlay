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
        public void ARoundFiresTheSlotsInTurn()
        {
            var round = new BattleRound(1, 1, 0, 0, 0, new System.Random(1), new[] { 2, 8, BattleMoves.None }, 9);
            Assert.That(round.LastMove, Is.EqualTo(-1));
            for (int i = 0; i < 30; i++) round.Hit(Judgment.Ok, 1);
            Assert.That(round.LastMove, Is.EqualTo(2));
            round.Advance(5);
            for (int i = 0; i < 50; i++) round.Hit(Judgment.Ok, 6);
            Assert.That(round.SkillsFired, Is.EqualTo(2));
            Assert.That(round.LastMove, Is.EqualTo(8));
        }

        static readonly string[] ProgressKeys =
            { "stage", "bond", "exp", "power", "hp", "stones", "moves", "beaten", "orbs", "orbRewards", "skill.0", "skill.1", "skill.2" };

        /// <summary>Deletes a player's saved progress.</summary>
        static void Forget(string player)
        {
            foreach (string key in ProgressKeys) UnityEngine.PlayerPrefs.DeleteKey(BattleProgress.Prefix(Enso, player) + key);
            UnityEngine.PlayerPrefs.Save();
        }

        static void Save(string player, string key, int value) =>
            UnityEngine.PlayerPrefs.SetInt(BattleProgress.Prefix(Enso, player) + key, value);

        [Test, RequiresEnsoBattle]
        public void OrbsFromWhiteChestsPayForTheEventsReward()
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
                    found += round.OrbChests * Enso.Event.ChestOrbs;
                    progress.Complete(round);
                }
                Assert.That(progress.OrbRewards, Is.EqualTo(1));
                Assert.That(progress.OrbRewardGiven, Is.EqualTo(1), "The song that reached the goal gave the reward");
                Assert.That(progress.Orbs, Is.EqualTo(found - Enso.Event.Goal), "What is left over counts towards the next");
                Assert.That(progress.EventMoveGiven, Is.True, "The first reward is ハッチャケファイヤー");
                Assert.That(BattleMoves.SlotItems(Enso, progress.Moves, progress.EventMoveGiven), Does.Contain(Enso.EventMove));
                Assert.That(new BattleProgress(player).OrbRewards, Is.EqualTo(1), "Kept");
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
            Forget(player);
            try
            {
                var progress = new BattleProgress(player);
                Assert.That(progress.Moves, Is.EqualTo(1));
                int cost = progress.MoveCost;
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
                Assert.That(new BattleProgress(player).Moves, Is.EqualTo(2), "Kept");
            }
            finally { Forget(player); }
        }

        /// <summary>
        /// With no series in the game (its content not installed) there is no battle mode: its scenes are not
        /// offered; the other scenes are as always.
        /// </summary>
        [Test]
        public void WithNoSeriesThereIsNoBattleMode()
        {
            var before = BattleSeriesCatalog.All.ToList();
            foreach (var series in before) BattleSeriesCatalog.Unregister(series);
            try
            {
                foreach (string scene in new[] { SceneSwitcher.StoryRoomScene, SceneSwitcher.RpgSelectScene, SceneSwitcher.RpgPlayScene, SceneSwitcher.RpgResultScene })
                    Assert.That(SceneSwitcher.Offers(scene), Is.False, scene);
                foreach (string scene in new[] { SceneSwitcher.EntryScene, SceneSwitcher.SongSelectScene, SceneSwitcher.DanSelectScene, SceneSwitcher.MultiRoomScene, SceneSwitcher.RemoteRoomScene, SceneSwitcher.WorldScene })
                    Assert.That(SceneSwitcher.Offers(scene), Is.True, scene);
            }
            finally
            {
                foreach (var series in before) BattleSeriesCatalog.Register(series);
            }
        }

        /// <summary>
        /// A series without a content of its own, so that what plays it needs none installed. It has no story players;
        /// the entrance of its boss draws nothing and notes that it was asked to.
        /// </summary>
        sealed class LittleSeries : BattleSeries
        {
            public override string Id => "little";
            public override string ResourceRoot => "PocketBattle/";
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
            public override IBattleBoss CreateBoss(BattlePainter field, int stage) => null;
            public override IBattleCutin CreateCutin(BattlePainter field) => null;
            public override IBattlePartner Partner => null;
            public override bool StoryUnlocked(string id, BattleProgress progress) => true;
            public override int StoryOrder(string id) => 0;
            public override int ResultBackdrop(int stage) => 0;
            public override BattleFanfare Fanfare(BattleOutcome outcome) => default;

            public readonly List<string> Asked = new();
            public override IBattleBossEntrance CreateBossEntrance(BattlePainter painter, int stage)
            {
                Asked.Add("entrance " + stage);
                return new LittleEntrance(Asked);
            }
        }

        sealed class LittleEntrance : IBattleBossEntrance
        {
            readonly List<string> asked;
            public LittleEntrance(List<string> asked) => this.asked = asked;
            public void Draw(float frame) { if (!asked.Contains("entrance drawn")) asked.Add("entrance drawn"); }
        }

        /// <summary>
        /// Every talk opens on its own stage, and at the bond the talk before it says the next one comes at.
        /// </summary>
        [Test, RequiresEnsoBattle]
        public void TalksOpenAtTheBondTheTalkBeforeSays()
        {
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

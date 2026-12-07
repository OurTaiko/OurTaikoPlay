using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting;

namespace OurTaiko.Battle
{
    // 演奏バトル as YataiDON has it: ten stages and マオウ's EX stage. Adapted from YataiDON's
    // battle_match.h, BattleGameScreen and battle_progress, GPL-3.0.
    // Nothing names this class or calls Register: the player's code stripping would take both away,
    // and with them the series (see also AssemblyInfo.cs).
    [Preserve]
    internal sealed class EnsoBattleSeries : BattleSeries
    {
        // The version of the content (Resources/EnsoBattle, a repository of its own: see the
        // package's README) this code is written for; content.json there must say the same. Raise
        // both together when a change needs code and content to move as one.
        public const int ContentVersion = 1;

        // In the game only while its content is installed (BattleSeriesContent).
        [Preserve]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        static void Register() => BattleSeriesCatalog.RegisterWithContent(new EnsoBattleSeries(), ContentVersion);

        public override string Id => "enso_battle";
        public override string ResourceRoot => "EnsoBattle/";

        static readonly Dictionary<string, string> Titles = new() { ["ja"] = "演奏バトル", ["en"] = "Enso Battle", ["zh"] = "演奏对战" };
        public override IReadOnlyDictionary<string, string> Names => Titles;
        // The first field, where every player's campaign begins.
        public override string CardPicture => "stage/stage_plains";

        // The bond each stage is reached at, as the arcade game had them (YataiDON keeps them on its
        // server): a boss's stage opens at 14, 26, 38, 50 and 62, the field after it starts at
        // least at the bond its enemies are set for.
        static readonly int[] StageBonds = { 1, 14, 14, 26, 29, 38, 41, 50, 53, 62, 65 };
        public override int LastStage => 10;
        public override bool HasExStage => true;
        // Every second stage is a boss's, and マオウ waits on the EX stage.
        public override bool IsBoss(int stage) => stage % 2 == 0 || stage == ExStage;
        public override int StageBond(int stage) => StageBonds[stage - 1];
        public override int MostBond => 65;
        public override int NextExperience(int bond) => 35 + bond * 5;
        public override int BossLife(int stage) => Attack(StageBond(stage)) * 240;

        static readonly (int, int)[] Attacks =
        {
            (1, 30), (2, 45), (3, 60), (4, 69), (5, 81), (6, 90), (7, 99), (12, 138), (13, 144), (14, 150),
            (15, 200), (16, 223), (17, 254), (18, 270), (19, 292), (20, 316), (21, 338), (22, 361), (23, 384), (29, 572),
        };
        protected override IReadOnlyList<(int Bond, int Attack)> AttackCurve => Attacks;

        static readonly int[][] Thresholds =
        {
            new[] { 30, 80, 160, 240, 320, 400, 480, 560 },
            new[] { 50, 125, 235, 345, 455, 565, 675, 785 },
            new[] { 75, 180, 330, 480, 630, 780, 930, 1080 },
            new[] { 100, 250, 450, 650, 850, 1050, 1250, 1450 },
        };
        protected override IReadOnlyList<IReadOnlyList<int>> SkillThresholds => Thresholds;

        // A pair of stages shares its field: its enemies, and the bond their life follows.
        static int Zone(int stage) => Math.Min((stage - 1) / 2, 4);
        static readonly int[] Kinds = { 5, 5, 8, 7, 6 }, BigKinds = { 1, 1, 2, 2, 2 }, EnemyBonds = { 1, 14, 29, 41, 53 };
        public override int EnemyKinds(int stage) => Kinds[Zone(stage)];
        public override int BigEnemyKinds(int stage) => BigKinds[Zone(stage)];
        public override int EnemyBond(int stage) => EnemyBonds[Zone(stage)];

        public override int MoveCount => 10;
        static readonly int[] Unlocks = { 0, 1, 2, 3, 5, 6, 7, 8, 9 };
        public override IReadOnlyList<int> UnlockOrder => Unlocks;
        // ハッチャケファイヤー is not in the unlock order: the event's first reward gives it.
        public override int EventMove => 4;
        // The arcade game's costs (YataiDON's server sets its own and does not publish them): 70 for
        // the second move, 100 for the third, 140 for each after.
        static readonly int[] MoveCosts = { 70, 100, 140, 140, 140, 140, 140, 140 };
        public override int MoveStones(int moves) => MoveCosts[Math.Clamp(moves, 1, MoveCosts.Length) - 1];
        // What a chest held there is not recorded; this figure is ours.
        public override int ChestStones => 20;

        // マオウ's event: its first reward is ハッチャケファイヤー, its second opens the EX stage.
        // YataiDON's event asks for 100 ふしぎ玉 a reward (its event story says so). What a white
        // chest holds is its server's and not published; this figure is ours. In the arcade game no
        // white chest dropped before stage 2.
        static readonly BattleEvent Maou = new BattleEvent(goal: 100, chestOrbs: 10, rewards: 2, moveReward: 1, exReward: 2,
            exTip: "battle_tip_maou", fromStage: 2);
        public override BattleEvent Event => Maou;

        static readonly string[] Backdrops = { "plains", "forest", "rocky", "rocky_night", "seaside", "undersea", "volcano", "lava", "lands_end", "final", "maou" };
        public override string Backdrop(int stage) => Backdrops[stage - 1];
        static readonly BackdropPart[] Spires = { new BackdropPart("rocky_spires", 463, -159) };
        public override IReadOnlyList<BackdropPart> BackdropParts(int stage) => stage == 4 ? Spires : base.BackdropParts(stage);

        static readonly string[][] Fields =
        {
            new[] { "sprout", "moth", "turtle", "chameleon", "wolf" },
            new[] { "pebble", "cactus", "bandit", "fang_bird", "golem" },
            new[] { "jellyfish", "starfish", "shell_turtle", "crab", "spout_fish", "robo_fish", "seaweed_eye", "wave_croc" },
            new[] { "magma_slime", "hermit", "fire_bird", "fire_bee", "miner_snake", "volcano_bull", "fire_bear" },
            new[] { "poison_slime", "crystal_drop", "shadow_bird", "dark_robo_fish", "dark_beast", "red_golem" },
        };
        public override IReadOnlyList<string> Enemies(int stage) => Fields[Zone(stage)];

        public override IBattleBoss CreateBoss(BattlePainter field, int stage) => new BattleBoss(field, stage);
        public override IBattleBossEntrance CreateBossEntrance(BattlePainter painter, int stage) => new BattleBossEntrance(painter, stage);
        public override IBattleCutin CreateCutin(BattlePainter field) => new BattleCutin(field);
        static readonly Amitie Amitie = new();
        public override IBattlePartner Partner => Amitie;

        // The stories go by YataiDON's scene names: a stage's are stage_S, boss_S and reward_S, and
        // a field stage's talks chat_S_N, of which some come in two halves (chat_S_Na, chat_S_Nb).
        public override bool StoryUnlocked(string id, BattleProgress progress)
        {
            if (id == "epilogue") return progress.Beaten(LastStage);
            if (id == "bond_max") return progress.Bond >= MostBond && progress.Cleared;
            if (id == "boss_rules") return progress.Stage >= 2;
            if (id is "battle_power" or "stones") return progress.Bond >= 3;
            // マオウ's event is explained once chests and their stones have been, when it has begun.
            if (id == "event") return progress.Bond >= 3 && (progress.OrbCost > 0 || progress.OrbsDone);
            string[] parts = id.Split('_');
            if (parts.Length < 2 || !int.TryParse(parts[1], out int stage)) return true;
            if (parts[0] == "reward") return progress.Beaten(stage);
            if (parts[0] is "stage" or "boss") return progress.Stage >= stage;
            if (parts[0] != "chat") return true;
            if (progress.Stage > stage) return true;
            return progress.Stage == stage && ChatBonds.TryGetValue(id, out int bond) && progress.Bond >= bond;
        }

        // The bond each talk of a field stage opens at. The arcade game's: the first two stages' as
        // players recorded them, the others' as YataiDON's talks say when the next one comes
        // (nextBond); a stage's first talk, which nothing dates, opens with the stage.
        static readonly Dictionary<string, int> ChatBonds = new()
        {
            ["chat_1_1"] = 3, ["chat_1_2"] = 7, ["chat_1_3"] = 9, ["chat_1_4"] = 11, ["chat_1_5"] = 13,
            ["chat_3_1"] = 16, ["chat_3_2"] = 18, ["chat_3_3"] = 20, ["chat_3_4"] = 22, ["chat_3_5"] = 24,
            ["chat_5_1a"] = 29, ["chat_5_1b"] = 29, ["chat_5_2a"] = 30, ["chat_5_2b"] = 31, ["chat_5_3a"] = 33,
            ["chat_5_3b"] = 34, ["chat_5_4a"] = 35, ["chat_5_4b"] = 36, ["chat_5_5"] = 37,
            ["chat_7_1a"] = 41, ["chat_7_1b"] = 41, ["chat_7_2a"] = 42, ["chat_7_2b"] = 43, ["chat_7_3a"] = 45,
            ["chat_7_3b"] = 46, ["chat_7_4a"] = 47, ["chat_7_4b"] = 48, ["chat_7_5"] = 49,
            ["chat_9_1"] = 53, ["chat_9_2"] = 54, ["chat_9_3"] = 57, ["chat_9_4"] = 60, ["chat_9_5"] = 61,
        };

        public override int StoryOrder(string id)
        {
            string[] parts = id.Split('_');
            if (id == "prologue") return 0;
            if (id == "boss_rules") return 200;
            if (id == "battle_power") return 114;
            if (id == "stones") return 115;
            if (id == "event") return 116;
            if (id == "epilogue") return 1099;
            if (id == "bond_max") return 1199;
            if (parts.Length < 2 || !int.TryParse(parts[1], out int stage)) return 2000;
            if (parts[0] == "reward") return stage * 100 + 99;
            if (parts[0] != "chat" || parts.Length < 3 || !int.TryParse(parts[2].TrimEnd('a', 'b'), out int node)) return stage * 100 + 1;
            return stage * 100 + node * 10 + (parts[2].EndsWith("b", StringComparison.Ordinal) ? 1 : 0);
        }

        // A frame a stage, as battle_result.lua picks it: a field stage on an even number (this
        // series has none) would show the frame of the stage before it.
        public override int ResultBackdrop(int stage) => IsBoss(stage) || stage % 2 == 1 ? stage - 1 : stage - 2;

        // As battle_result.lua's outcome_of names them: マオウ's fall has a jingle of its own and
        // Don's line for the last boss.
        public override BattleFanfare Fanfare(BattleOutcome outcome) => outcome switch
        {
            BattleOutcome.ExBoss => new BattleFanfare("jingle_win_maou", "jingle_boss_maou", "vo_lastboss_don"),
            BattleOutcome.LastBoss => new BattleFanfare("jingle_win", "jingle_lastboss", "vo_lastboss_don"),
            BattleOutcome.Boss => new BattleFanfare("jingle_win", "jingle_boss", "vo_boss_don"),
            BattleOutcome.NewStage => new BattleFanfare(null, "jingle_stage", "vo_stage_don"),
            BattleOutcome.BestPower => new BattleFanfare(null, "jingle_update", "vo_update_don"),
            _ => default,
        };
    }
}

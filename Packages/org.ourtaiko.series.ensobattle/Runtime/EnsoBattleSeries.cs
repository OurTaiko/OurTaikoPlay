using System;
using System.Collections.Generic;
using OurTaiko.Story;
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
        [Preserve]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        static void Register() => BattleSeriesCatalog.Register(new EnsoBattleSeries());

        public override string Id => "enso_battle";
        public override string ResourceRoot => "EnsoBattle/";

        static readonly Dictionary<string, string> Titles = new() { ["ja"] = "演奏バトル", ["en"] = "Enso Battle", ["zh"] = "演奏对战" };
        public override IReadOnlyDictionary<string, string> Names => Titles;
        // The first field, where every player's campaign begins.
        public override string CardPicture => "stage/stage_plains";

        static readonly int[] StageBonds = { 1, 13, 14, 28, 29, 40, 41, 52, 53, 64, 65 };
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
        // YataiDON's server sets this figure and does not publish it; this one is ours.
        public override int MoveStones => 5;

        // マオウ's event: its first reward is ハッチャケファイヤー, its second opens the EX stage.
        // YataiDON's event asks for 100 ふしぎ玉 a reward (its event story says so). What a white
        // chest holds is its server's and not published; this figure is ours.
        static readonly BattleEvent Maou = new BattleEvent(goal: 100, chestOrbs: 10, rewards: 2, moveReward: 1, exReward: 2,
            exTip: "battle_tip_maou");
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
            // マオウ's event is explained once chests and their stones have been, while it runs.
            if (id == "event") return progress.Bond >= 3 && (progress.OrbCost > 0 || progress.OrbsDone);
            string[] parts = id.Split('_');
            if (parts.Length < 2 || !int.TryParse(parts[1], out int stage)) return true;
            if (parts[0] == "reward") return progress.Beaten(stage);
            if (parts[0] is "stage" or "boss") return progress.Stage >= stage;
            if (parts[0] != "chat") return true;
            if (progress.Stage > stage) return true;
            if (progress.Stage < stage || parts.Length < 3 || !int.TryParse(parts[2].TrimEnd('a', 'b'), out int node)) return false;
            // A field stage's talks open one every two bonds from the stage's own, a second half one after the first.
            return progress.Bond >= StageBond(stage) + (node - 1) * 2 + (parts[2].EndsWith("b", StringComparison.Ordinal) ? 1 : 0);
        }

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

        // Each as PyTaikoGreen's skin plays its scenes of that kind.
        static readonly Dictionary<string, StoryRevealFactory> StoryScenes = new()
        {
            ["stage"] = (parent, pack, language, series) => new StoryStageReveal(parent, pack, language, series),
            ["boss"] = (parent, pack, language, series) => new StoryBossReveal(parent, pack, language, series),
            ["intro"] = (parent, pack, language, series) => new StoryIntro(parent, pack, language, series),
            ["reward"] = (parent, pack, language, series) => new StoryReward(parent, pack, language, series),
            ["chat"] = (parent, pack, language, series) => new StoryChat(parent, pack, language, series),
        };
        public override IReadOnlyDictionary<string, StoryRevealFactory> StoryPlayers => StoryScenes;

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

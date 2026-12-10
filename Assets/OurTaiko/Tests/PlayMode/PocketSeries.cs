using System.Collections.Generic;
using OurTaiko.Battle;

namespace OurTaiko.Tests
{
    /// <summary>
    /// A series of three stages and one move, with nothing to draw: only its name, its progress and
    /// its stories are used. Its stories are its own, kept as any series keeps them (StoryPack):
    /// three talks, all open from the start, that share their pictures. Its resources are the
    /// tests' (Tests/Fixtures/Editor/Resources/PocketBattle), which the Editor finds and no player
    /// carries. A test that registers it takes it out again (BattleSeriesCatalog.Unregister).
    /// </summary>
    sealed class PocketSeries : BattleSeries
    {
        public override string Id => "pocket";
        public override string ResourceRoot => "PocketBattle/";
        public static readonly string[] Stories = { "seen_before", "first", "second" };
        static readonly Dictionary<string, string> Titles = new() { ["en"] = "Pocket Battle", ["ja"] = "ポケットバトル", ["zh"] = "口袋对战" };
        public override IReadOnlyDictionary<string, string> Names => Titles;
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
        public override int MoveStones(int moves) => 1;
        public override string Backdrop(int stage) => "";
        public override IReadOnlyList<string> Enemies(int stage) => new string[0];
        public override IBattleBoss CreateBoss(BattlePainter field, int stage) => null;
        public override IBattleCutin CreateCutin(BattlePainter field) => null;
        public override IBattlePartner Partner => null;
        public override bool StoryUnlocked(string id, BattleProgress progress) => true;
        public override int StoryOrder(string id) => System.Array.IndexOf(Stories, id);
        public override int ResultBackdrop(int stage) => 0;
        public override BattleFanfare Fanfare(BattleOutcome outcome) => default;
    }
}

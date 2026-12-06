using System.Collections.Generic;
using OurTaiko.Battle;

namespace OurTaiko.Tests
{
    // A series of three stages and one move, with nothing to draw: only its name and progress are
    // used. A test that registers it takes it out again (BattleSeriesCatalog.Unregister).
    sealed class PocketSeries : BattleSeries
    {
        public override string Id => "pocket";
        public override string ResourceRoot => "";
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

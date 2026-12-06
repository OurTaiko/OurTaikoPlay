using System;
using System.Collections.Generic;

namespace OurTaiko.Battle
{
    // Adapted from YataiDON's battle_match.h and BattleGameScreen, GPL-3.0.
    public sealed class BattleRound
    {
        public const int FieldSize = 10;
        public const double SkillImpact = 1.167;

        readonly System.Random random;
        readonly int attack, enemyKinds, bigKinds, enemyLife;
        readonly IReadOnlyList<int> slots;
        readonly int moves;
        readonly bool eventMove, skillsEnabled, orbs;
        readonly Queue<int> field = new Queue<int>();
        double? skillAt;
        int enemyHp, skillNotes, fired;

        public BattleSeries Series { get; }
        public int Difficulty { get; }
        public int Stage { get; }
        public int Bond { get; }
        public int BossMax { get; }
        public int InitialBossHp { get; }
        public int BossHp { get; private set; }
        public bool IsBoss => BossMax > 0;
        public int Kills { get; private set; }
        public int Damage { get; private set; }
        public int Power => Damage / 500;
        public int Chests { get; private set; }
        // The white chests of マオウ's event, which hold ふしぎ玉.
        public int OrbChests { get; private set; }
        // Whether the special fired last left a white chest rather than none or a stone chest.
        public bool LastChestOrbs { get; private set; }
        public const int MostChests = 3;
        public const double ChestChance = 0.25, OrbChestChance = 0.1;
        public int SkillsFired => fired;
        public double? LastSkillStarted { get; private set; }
        // The move of the special fired last (BattleMoves), -1 before the first.
        public int LastMove { get; private set; } = -1;
        public IEnumerable<int> Field => field;
        public float SkillFill
        {
            get
            {
                if (!skillsEnabled) return 0;
                if (skillAt.HasValue) return 1;
                int from = fired == 0 ? 0 : Series.SkillThreshold(Difficulty, fired - 1);
                return Math.Clamp((skillNotes - from) / (float)(Series.SkillThreshold(Difficulty, fired) - from), 0, 1);
            }
        }

        // slots: the player's three move slots (null: the series' first move alone); moves and
        // eventMove: what is unlocked, for a Random slot to draw from; orbs: white chests can drop;
        // series: BattleSeriesCatalog.Current when null; without a series in the game this throws.
        public BattleRound(int stage, int bond, int difficulty, int bossHp, int bossMax, System.Random random = null,
            IReadOnlyList<int> slots = null, int moves = 1, bool eventMove = false, bool orbs = false, BattleSeries series = null)
        {
            Series = series ?? BattleSeriesCatalog.Current
                ?? throw new InvalidOperationException("No battle series is installed: there is no battle to fight");
            this.orbs = orbs;
            Stage = Math.Clamp(stage, 1, Series.StageCount); Bond = Math.Clamp(bond, 1, Series.MostBond);
            this.slots = slots ?? new[] { Series.StartMove, BattleMoves.None, BattleMoves.None };
            this.moves = moves; this.eventMove = eventMove;
            skillsEnabled = BattleMoves.SlotMove(Series, this.slots, moves, eventMove, 0, new System.Random(0)) >= 0;
            Difficulty = Math.Clamp(difficulty, 0, 4);
            this.random = random ?? new System.Random();
            attack = Series.Attack(Bond);
            BossMax = Math.Max(0, bossMax);
            BossHp = InitialBossHp = Math.Clamp(bossHp, 0, BossMax);
            if (IsBoss) return;
            enemyKinds = Series.EnemyKinds(Stage);
            bigKinds = Series.BigEnemyKinds(Stage);
            enemyLife = Series.Attack(Series.EnemyBond(Stage));
            for (int i = 0; i < FieldSize; i++) AddEnemy();
            enemyHp = EnemyHp(field.Peek());
        }

        int EnemyHp(int kind) => enemyLife * (kind >= enemyKinds - bigKinds ? 2 : 1);
        void AddEnemy() => field.Enqueue(random.Next(enemyKinds));
        int Spread() => (int)(attack * (1 + 0.2 * random.NextDouble()));

        public (int Damage, bool Critical) Hit(Judgment judgment, double time)
        {
            if (judgment == Judgment.Roll)
            {
                int roll = (Spread() + 7) / 8;
                Deal(roll, false);
                return (roll, false);
            }
            if (judgment != Judgment.Good && judgment != Judgment.Ok) return default;
            int damage = Spread();
            bool critical = judgment == Judgment.Good && random.NextDouble() < 0.1;
            if (critical) damage *= 2;
            Deal(damage, false);
            skillNotes++;
            if (skillsEnabled && !skillAt.HasValue && skillNotes >= Series.SkillThreshold(Difficulty, fired))
            {
                LastMove = BattleMoves.SlotMove(Series, slots, moves, eventMove, fired, random);
                skillAt = LastSkillStarted = time;
                fired++;
                // A white chest first, then a stone chest, each on its own draw (BattleGameScreen).
                LastChestOrbs = orbs && OrbChests < MostChests && random.NextDouble() < OrbChestChance;
                if (LastChestOrbs) OrbChests++;
                else if (Chests < MostChests && random.NextDouble() < ChestChance) Chests++;
            }
            return (damage, critical);
        }

        public void Advance(double time)
        {
            if (!skillAt.HasValue || time < skillAt.Value + SkillImpact) return;
            skillAt = null;
            Deal(attack * 20, true);
        }

        void Deal(int damage, bool skill)
        {
            Damage += damage;
            if (IsBoss) { BossHp = Math.Max(0, BossHp - damage); return; }
            while (damage >= enemyHp)
            {
                damage -= enemyHp;
                Kills++;
                field.Dequeue();
                AddEnemy();
                enemyHp = EnemyHp(field.Peek());
                if (!skill) return;
            }
            enemyHp -= damage;
        }
    }
}

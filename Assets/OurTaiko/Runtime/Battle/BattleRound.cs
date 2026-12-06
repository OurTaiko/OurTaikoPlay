using System;
using System.Collections.Generic;

namespace OurTaiko.Battle
{
    // Adapted from YataiDON's battle_match.h and BattleGameScreen, GPL-3.0.
    public sealed class BattleRound
    {
        static readonly int[] BondLevels = { 1, 2, 3, 4, 5, 6, 7, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 29 };
        static readonly int[] Attacks = { 30, 45, 60, 69, 81, 90, 99, 138, 144, 150, 200, 223, 254, 270, 292, 316, 338, 361, 384, 572 };
        static readonly int[,] Thresholds =
        {
            { 30, 80, 160, 240, 320, 400, 480, 560 },
            { 50, 125, 235, 345, 455, 565, 675, 785 },
            { 75, 180, 330, 480, 630, 780, 930, 1080 },
            { 100, 250, 450, 650, 850, 1050, 1250, 1450 },
        };
        static readonly int[] EnemyKinds = { 5, 5, 8, 7, 6 }, BigKinds = { 1, 1, 2, 2, 2 }, EnemyBonds = { 1, 14, 29, 41, 53 };
        public const int FieldSize = 10;
        public const double SkillImpact = 1.167;

        readonly System.Random random;
        readonly int difficulty, zone, attack;
        readonly IReadOnlyList<int> slots;
        readonly int moves;
        readonly bool hacchake, skillsEnabled, orbs;
        readonly Queue<int> field = new Queue<int>();
        double? skillAt;
        int enemyHp, skillNotes, fired;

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
                int from = fired == 0 ? 0 : Threshold(fired - 1);
                return Math.Clamp((skillNotes - from) / (float)(Threshold(fired) - from), 0, 1);
            }
        }

        // slots: the player's three move slots (null: 剣のひっさつ alone); moves and hacchake: what is
        // unlocked, for a Random slot to draw from; orbs: white chests can drop.
        public BattleRound(int stage, int bond, int difficulty, int bossHp, int bossMax, System.Random random = null,
            IReadOnlyList<int> slots = null, int moves = 1, bool hacchake = false, bool orbs = false)
        {
            this.orbs = orbs;
            Stage = Math.Clamp(stage, 1, 11); Bond = Math.Clamp(bond, 1, 65);
            this.slots = slots ?? new[] { BattleMoves.SpiritSaber, BattleMoves.None, BattleMoves.None };
            this.moves = moves; this.hacchake = hacchake;
            skillsEnabled = BattleMoves.SlotMove(this.slots, moves, hacchake, 0, new System.Random(0)) >= 0;
            Difficulty = Math.Clamp(difficulty, 0, 4);
            this.difficulty = Math.Min(Difficulty, 3);
            this.random = random ?? new System.Random();
            attack = BaseAttack(Bond); zone = Math.Min((Stage - 1) / 2, 4);
            BossMax = Math.Max(0, bossMax);
            BossHp = InitialBossHp = Math.Clamp(bossHp, 0, BossMax);
            if (IsBoss) return;
            for (int i = 0; i < FieldSize; i++) AddEnemy();
            enemyHp = EnemyHp(field.Peek());
        }

        public static int BaseAttack(int bond)
        {
            bond = Math.Clamp(bond, 1, 65);
            int upper = 1;
            while (upper < BondLevels.Length - 1 && bond > BondLevels[upper]) upper++;
            int lower = upper - 1;
            return Attacks[lower] + (Attacks[upper] - Attacks[lower]) * (bond - BondLevels[lower]) / (BondLevels[upper] - BondLevels[lower]);
        }

        int Threshold(int count) => count < 8 ? Thresholds[difficulty, count]
            : Thresholds[difficulty, 7] + (Thresholds[difficulty, 7] - Thresholds[difficulty, 6]) * (count - 7);

        int EnemyHp(int kind) => BaseAttack(EnemyBonds[zone]) * (kind >= EnemyKinds[zone] - BigKinds[zone] ? 2 : 1);
        void AddEnemy() => field.Enqueue(random.Next(EnemyKinds[zone]));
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
            if (skillsEnabled && !skillAt.HasValue && skillNotes >= Threshold(fired))
            {
                LastMove = BattleMoves.SlotMove(slots, moves, hacchake, fired, random);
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

using System;
using System.Collections.Generic;

namespace OurTaiko.Battle
{
    /// <summary>
    /// One song's fight: what each hit deals, the enemies or the boss it falls on, the specials the
    /// hits charge and the chests those leave. Adapted from YataiDON's battle_match.h and
    /// BattleGameScreen, GPL-3.0.
    /// </summary>
    public sealed class BattleRound
    {
        public const int FieldSize = 10;
        /// <summary>Seconds from a special firing to its damage landing.</summary>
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
        /// <summary>The white chests of the series' event, which hold ふしぎ玉.</summary>
        public int OrbChests { get; private set; }
        /// <summary>Whether the special fired last left a white chest rather than none or a stone chest.</summary>
        public bool LastChestOrbs { get; private set; }
        public const int MostChests = 3;
        public const double ChestChance = 0.25, OrbChestChance = 0.1;
        public int SkillsFired => fired;
        public double? LastSkillStarted { get; private set; }
        /// <summary>The move of the special fired last (BattleMoves), -1 before the first.</summary>
        public int LastMove { get; private set; } = -1;
        public IEnumerable<int> Field => field;
        /// <summary>How far the special gauge is charged, 0 to 1; full while a fired special has yet to land.</summary>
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

        /// <summary>
        /// The fight of a song on `stage` at `bond`: a boss stage's against the boss with `bossHp` of
        /// `bossMax` left (bossMax 0: a field stage, whose first enemies are drawn here).
        /// </summary>
        /// <param name="slots">The player's three move slots (null: the series' first move alone).</param>
        /// <param name="moves">With eventMove, what is unlocked, for a Random slot to draw from.</param>
        /// <param name="orbs">White chests can drop.</param>
        /// <param name="series">
        /// BattleSeriesCatalog.Current when null; without a series in the game this throws.
        /// </param>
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

        /// <summary>
        /// A judged note deals its damage: a roll's tick an eighth of a hit's, a 良 at times a critical
        /// of double. A 良 or 可 also charges the special, which fires here once enough are hit and may
        /// leave a chest.
        /// </summary>
        /// <returns>What it dealt; nothing for any other judgment.</returns>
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

        /// <summary>Lands the fired special's blow, 20 attacks, once SkillImpact has passed since it fired.</summary>
        public void Advance(double time)
        {
            if (!skillAt.HasValue || time < skillAt.Value + SkillImpact) return;
            skillAt = null;
            Deal(attack * 20, true);
        }

        /// <summary>
        /// Takes `damage` off the boss, or off the enemy in front: a special's goes on through those
        /// behind, a note's stops with the one it beat.
        /// </summary>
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

using System;
using System.Collections.Generic;
using OurTaiko.Story;
using UnityEngine;

namespace OurTaiko.Battle
{
    /// <summary>
    /// What a series of 演奏バトル is to the engine: its campaign, its figures, its moves, its
    /// stories and the names its pictures go by. The rules that use them (damage, chests,
    /// levelling, what a win opens, the save) are the engine's; a series only says what it has, so
    /// that the engine never names a series' stage, move, boss or story.
    /// </summary>
    public abstract class BattleSeries
    {
        /// <summary>
        /// Stable: it names the series in saves (on the device and on the site) and packages. 1 to 32
        /// of a-z, 0-9 and _, as the site takes it in its path.
        /// </summary>
        public abstract string Id { get; }

        /// <summary>
        /// The folder under Resources that holds the series' pictures, sounds and words, ending in
        /// '/'. Each series brings the whole set the screens read, in folders of the names they read
        /// (hud, stage, arc, lane, sound, intercept, select, wheel, guide, support, result,
        /// result_sound, and its stories in story: StoryPack) and the Additive material, so the
        /// engine never names a series' files.
        /// </summary>
        public abstract string ResourceRoot { get; }
        /// <summary>What the series keeps at `path` under its ResourceRoot; null when it has none.</summary>
        public T Load<T>(string path) where T : UnityEngine.Object => Resources.Load<T>(ResourceRoot + path);
        /// <summary>Everything of the type the series keeps in the folder `path` under its ResourceRoot.</summary>
        public T[] LoadAll<T>(string path) where T : UnityEngine.Object => Resources.LoadAll<T>(ResourceRoot + path);

        /// <summary>
        /// How the series is shown where the player picks one (Story.Room) and on the button that
        /// goes to its battles: its name by interface language (en, ja, zh).
        /// </summary>
        public virtual IReadOnlyDictionary<string, string> Names => NoNames;
        static readonly Dictionary<string, string> NoNames = new();
        /// <summary>The name in `language`, else in English or Japanese, else the id.</summary>
        public string Name(string language)
        {
            string name = StoryScript.Pick(Names, language);
            return name.Length > 0 ? name : Id;
        }
        /// <summary>A picture for its plate, under ResourceRoot; null: the plate has its name alone.</summary>
        public virtual string CardPicture => null;
        public Texture2D Card => CardPicture != null ? Load<Texture2D>(CardPicture) : null;

        /// <summary>
        /// The campaign runs from stage 1 to LastStage; an EX stage, if the series has one, comes
        /// after it and opens only as its event says (BattleEvent.ExReward).
        /// </summary>
        public abstract int LastStage { get; }
        public virtual bool HasExStage => false;
        /// <summary>The EX stage's number; 0: none.</summary>
        public int ExStage => HasExStage ? LastStage + 1 : 0;
        public int StageCount => HasExStage ? LastStage + 1 : LastStage;
        public abstract bool IsBoss(int stage);
        /// <summary>
        /// The bond a player has at least on reaching the stage; a field stage is passed once the
        /// bond reaches the next stage's.
        /// </summary>
        public abstract int StageBond(int stage);
        public abstract int MostBond { get; }
        /// <summary>The experience from `bond` to the next, below MostBond.</summary>
        public abstract int NextExperience(int bond);
        /// <summary>A boss stage's boss at full life.</summary>
        public abstract int BossLife(int stage);

        /// <summary>
        /// Attack against bond, as (bond, attack) points in rising order, at least two: a straight
        /// line between two points, and past the last the line of the last two.
        /// </summary>
        protected abstract IReadOnlyList<(int Bond, int Attack)> AttackCurve { get; }

        /// <summary>What a hit deals at `bond`, read off AttackCurve.</summary>
        public int Attack(int bond)
        {
            var curve = AttackCurve;
            bond = Math.Clamp(bond, 1, MostBond);
            int upper = 1;
            while (upper < curve.Count - 1 && bond > curve[upper].Bond) upper++;
            var (fromBond, from) = curve[upper - 1];
            var (toBond, to) = curve[upper];
            return from + (to - from) * (bond - fromBond) / (toBond - fromBond);
        }

        /// <summary>
        /// Per difficulty (Easy first; the harder ones take the last row), the notes the 1st, 2nd…
        /// special asks for, at least two; past the last each asks for the last step again.
        /// </summary>
        protected abstract IReadOnlyList<IReadOnlyList<int>> SkillThresholds { get; }

        /// <summary>The notes the special after `fired` of them asks for in all, read off SkillThresholds.</summary>
        public int SkillThreshold(int difficulty, int fired)
        {
            var row = SkillThresholds[Math.Clamp(difficulty, 0, SkillThresholds.Count - 1)];
            int last = row.Count - 1;
            return fired <= last ? row[fired] : row[last] + (row[last] - row[last - 1]) * (fired - last);
        }

        /// <summary>
        /// A field stage's enemies: how many kinds, of which the last BigEnemyKinds take double
        /// life, and the bond whose attack is the life of one.
        /// </summary>
        public abstract int EnemyKinds(int stage);
        public abstract int BigEnemyKinds(int stage);
        public abstract int EnemyBond(int stage);

        /// <summary>
        /// The special moves, 0..MoveCount-1. Slots also hold BattleMoves.Random and None, whose
        /// values follow the moves in saves and on the site, so a series has no more than that.
        /// </summary>
        public abstract int MoveCount { get; }
        /// <summary>The moves in the order stones unlock them; the first is every player's from the start.</summary>
        public abstract IReadOnlyList<int> UnlockOrder { get; }
        public int StartMove => UnlockOrder[0];
        /// <summary>A move outside the unlock order that the event gives (BattleEvent.MoveReward); -1: none.</summary>
        public virtual int EventMove => -1;
        /// <summary>
        /// The まほう石 the next move asks for of a player with `moves` unlocked (1 to one less than
        /// UnlockOrder's count), and the まほう石 one chest holds.
        /// </summary>
        public abstract int MoveStones(int moves);
        public virtual int ChestStones => 1;

        /// <summary>The series' event, or null without one.</summary>
        public virtual BattleEvent Event => null;

        /// <summary>
        /// The names of the stage's pictures (BattleView): its backdrop, what is laid over that,
        /// and its enemies by kind.
        /// </summary>
        public abstract string Backdrop(int stage);
        public virtual IReadOnlyList<BackdropPart> BackdropParts(int stage) => Array.Empty<BackdropPart>();
        public abstract IReadOnlyList<string> Enemies(int stage);

        /// <summary>
        /// The figures the series draws itself, each on the painter it is given (BattleView's field).
        /// A boss stage's boss, made as its fight opens: it may speak its opening line then.
        /// </summary>
        public abstract IBattleBoss CreateBoss(BattlePainter field, int stage);
        /// <summary>What its specials play.</summary>
        public abstract IBattleCutin CreateCutin(BattlePainter field);
        public abstract IBattlePartner Partner { get; }
        /// <summary>
        /// A boss stage's boss as a boss's reveal (a story of the kind "boss") shows it coming in, on a
        /// silent painter of its own pictures; null, as without boss reveals: the reveal shows no boss.
        /// </summary>
        public virtual IBattleBossEntrance CreateBossEntrance(BattlePainter painter, int stage) => null;

        /// <summary>
        /// The series' stories (Runtime/Story), which it keeps under ResourceRoot (StoryPack), by
        /// their ids: whether one has been reached at `progress`, and where it comes among the rest,
        /// lowest first (ties go by id). The engine lists and plays them in that order; it knows
        /// none of their ids.
        /// </summary>
        public abstract bool StoryUnlocked(string id, BattleProgress progress);
        public abstract int StoryOrder(string id);
        /// <summary>
        /// The game plays the kinds of story chat, intro, stage, boss and reward for every series
        /// (StoryReveal). Here a series gives players of its own, by the kind a script names: one for a
        /// kind the game plays replaces the game's, another adds a kind. A story of a kind neither
        /// plays (or without a scene) plays as its pages (StoryPresentationPlayer).
        /// </summary>
        public virtual IReadOnlyDictionary<string, StoryRevealFactory> StoryPlayers => NoStoryPlayers;
        static readonly Dictionary<string, StoryRevealFactory> NoStoryPlayers = new();

        /// <summary>
        /// The result board (RpgResultScene). Its backdrop is a picture of frames, one per stage or
        /// shared by several: the frame of `stage`'s.
        /// </summary>
        public abstract int ResultBackdrop(int stage);
        /// <summary>What the board plays for what the song achieved: the sounds are the series' own.</summary>
        public abstract BattleFanfare Fanfare(BattleOutcome outcome);

        /// <summary>A picture laid over a backdrop, its top-left at (X, Y).</summary>
        public readonly struct BackdropPart
        {
            public readonly string Name;
            public readonly float X, Y;
            public BackdropPart(string name, float x, float y) { Name = name; X = x; Y = y; }
        }
    }

    /// <summary>
    /// What a song achieved, as the result board tells it: the best of these that holds. A boss
    /// counts as beaten only if it stood when the song began.
    /// </summary>
    public enum BattleOutcome
    {
        /// <summary>Nothing to tell.</summary>
        None,
        /// <summary>The player's best battle power rose.</summary>
        BestPower,
        /// <summary>A field stage was passed: the player is on the next.</summary>
        NewStage,
        /// <summary>A boss was beaten: this for a stage's boss, LastBoss for the last stage's, ExBoss for the EX stage's.</summary>
        Boss,
        LastBoss,
        ExBoss,
    }

    /// <summary>
    /// The sounds (keys of the series' result_sound) the result board plays for an outcome: Win as the
    /// fight's count shows a boss beaten (boss outcomes only), then Jingle and Don's Line once the
    /// board has counted up. Null: none.
    /// </summary>
    public readonly struct BattleFanfare
    {
        public readonly string Win, Jingle, Line;
        public BattleFanfare(string win, string jingle, string line) { Win = win; Jingle = jingle; Line = line; }
    }

    /// <summary>
    /// An event of white chests: their ふしぎ玉 pay for a run of rewards, each costing Goal. It
    /// begins once the player is on FromStage: before that no white chest drops. One
    /// reward gives the series' event move, one opens its EX stage (0: no reward does); the result
    /// board explains the latter with ExTip, a key of the series' result labels.
    /// </summary>
    public sealed class BattleEvent
    {
        public int Goal { get; }
        public int ChestOrbs { get; }
        public int Rewards { get; }
        public int MoveReward { get; }
        public int ExReward { get; }
        public string ExTip { get; }
        public int FromStage { get; }

        public BattleEvent(int goal, int chestOrbs, int rewards, int moveReward, int exReward, string exTip = null, int fromStage = 1)
        {
            FromStage = fromStage;
            Goal = goal; ChestOrbs = chestOrbs; Rewards = rewards; MoveReward = moveReward; ExReward = exReward; ExTip = exTip;
        }
    }
}

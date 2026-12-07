using System;
using System.Collections.Generic;
using OurTaiko.Story;
using UnityEngine;

namespace OurTaiko.Battle
{
    // What a series of 演奏バトル is to the engine: its campaign, its figures, its moves, its
    // stories and the names its pictures go by. The rules that use them (damage, chests,
    // levelling, what a win opens, the save) are the engine's; a series only says what it has, so
    // that the engine never names a series' stage, move, boss or story.
    public abstract class BattleSeries
    {
        // Stable: it names the series in saves (on the device and on the site) and packages. 1 to 32
        // of a-z, 0-9 and _, as the site takes it in its path.
        public abstract string Id { get; }

        // The folder under Resources that holds the series' pictures, sounds and words, ending in
        // '/'. Each series brings the whole set the screens read, in folders of the names they read
        // (hud, stage, arc, lane, sound, intercept, select, wheel, guide, support, result,
        // result_sound, and its stories in story: StoryPack) and the Additive material, so the
        // engine never names a series' files.
        public abstract string ResourceRoot { get; }
        // What the series keeps at `path` under its ResourceRoot; null when it has none.
        public T Load<T>(string path) where T : UnityEngine.Object => Resources.Load<T>(ResourceRoot + path);
        // Everything of the type the series keeps in the folder `path` under its ResourceRoot.
        public T[] LoadAll<T>(string path) where T : UnityEngine.Object => Resources.LoadAll<T>(ResourceRoot + path);

        // How the series is shown where the player picks one (Story.Room) and on the button that
        // goes to its battles: its name by interface language (en, ja, zh).
        public virtual IReadOnlyDictionary<string, string> Names => NoNames;
        static readonly Dictionary<string, string> NoNames = new();
        // The name in `language`, else in English or Japanese, else the id.
        public string Name(string language)
        {
            string name = StoryScript.Pick(Names, language);
            return name.Length > 0 ? name : Id;
        }
        // A picture for its plate, under ResourceRoot; null: the plate has its name alone.
        public virtual string CardPicture => null;
        public Texture2D Card => CardPicture != null ? Load<Texture2D>(CardPicture) : null;

        // The campaign runs from stage 1 to LastStage; an EX stage, if the series has one, comes
        // after it and opens only as its event says (BattleEvent.ExReward).
        public abstract int LastStage { get; }
        public virtual bool HasExStage => false;
        // 0: none.
        public int ExStage => HasExStage ? LastStage + 1 : 0;
        public int StageCount => HasExStage ? LastStage + 1 : LastStage;
        public abstract bool IsBoss(int stage);
        // The bond a player has at least on reaching the stage; a field stage is passed once the
        // bond reaches the next stage's.
        public abstract int StageBond(int stage);
        public abstract int MostBond { get; }
        // The experience from `bond` to the next, below MostBond.
        public abstract int NextExperience(int bond);
        // A boss stage's boss at full life.
        public abstract int BossLife(int stage);

        // Attack against bond, as (bond, attack) points in rising order, at least two: a straight
        // line between two points, and past the last the line of the last two.
        protected abstract IReadOnlyList<(int Bond, int Attack)> AttackCurve { get; }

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

        // Per difficulty (Easy first; the harder ones take the last row), the notes the 1st, 2nd…
        // special asks for, at least two; past the last each asks for the last step again.
        protected abstract IReadOnlyList<IReadOnlyList<int>> SkillThresholds { get; }

        public int SkillThreshold(int difficulty, int fired)
        {
            var row = SkillThresholds[Math.Clamp(difficulty, 0, SkillThresholds.Count - 1)];
            int last = row.Count - 1;
            return fired <= last ? row[fired] : row[last] + (row[last] - row[last - 1]) * (fired - last);
        }

        // A field stage's enemies: how many kinds, of which the last BigEnemyKinds take double
        // life, and the bond whose attack is the life of one.
        public abstract int EnemyKinds(int stage);
        public abstract int BigEnemyKinds(int stage);
        public abstract int EnemyBond(int stage);

        // The special moves, 0..MoveCount-1. Slots also hold BattleMoves.Random and None, whose
        // values follow the moves in saves and on the site, so a series has no more than that.
        public abstract int MoveCount { get; }
        // The moves in the order stones unlock them; the first is every player's from the start.
        public abstract IReadOnlyList<int> UnlockOrder { get; }
        public int StartMove => UnlockOrder[0];
        // A move outside the unlock order that the event gives (BattleEvent.MoveReward); -1: none.
        public virtual int EventMove => -1;
        // The まほう石 the next move asks for of a player with `moves` unlocked (1 to one less than
        // UnlockOrder's count), and the まほう石 one chest holds.
        public abstract int MoveStones(int moves);
        public virtual int ChestStones => 1;

        // The series' event, or null without one.
        public virtual BattleEvent Event => null;

        // The names of the stage's pictures (BattleView): its backdrop, what is laid over that,
        // and its enemies by kind.
        public abstract string Backdrop(int stage);
        public virtual IReadOnlyList<BackdropPart> BackdropParts(int stage) => Array.Empty<BackdropPart>();
        public abstract IReadOnlyList<string> Enemies(int stage);

        // The figures the series draws itself, each on the painter it is given (BattleView's field).
        // A boss stage's boss, made as its fight opens: it may speak its opening line then.
        public abstract IBattleBoss CreateBoss(BattlePainter field, int stage);
        // What its specials play.
        public abstract IBattleCutin CreateCutin(BattlePainter field);
        public abstract IBattlePartner Partner { get; }
        // A boss stage's boss as a boss's reveal (a story of the kind "boss") shows it coming in, on a
        // silent painter of its own pictures; null, as without boss reveals: the reveal shows no boss.
        public virtual IBattleBossEntrance CreateBossEntrance(BattlePainter painter, int stage) => null;

        // The series' stories (Runtime/Story), which it keeps under ResourceRoot (StoryPack), by
        // their ids: whether one has been reached at `progress`, and where it comes among the rest,
        // lowest first (ties go by id). The engine lists and plays them in that order; it knows
        // none of their ids.
        public abstract bool StoryUnlocked(string id, BattleProgress progress);
        public abstract int StoryOrder(string id);
        // The game plays the kinds of story chat, intro, stage, boss and reward for every series
        // (StoryReveal). Here a series gives players of its own, by the kind a script names: one for a
        // kind the game plays replaces the game's, another adds a kind. A story of a kind neither
        // plays (or without a scene) plays as its pages (StoryPresentationPlayer).
        public virtual IReadOnlyDictionary<string, StoryRevealFactory> StoryPlayers => NoStoryPlayers;
        static readonly Dictionary<string, StoryRevealFactory> NoStoryPlayers = new();

        // The result board (RpgResultScene). Its backdrop is a picture of frames, one per stage or
        // shared by several: the frame of `stage`'s.
        public abstract int ResultBackdrop(int stage);
        // What the board plays for what the song achieved: the sounds are the series' own.
        public abstract BattleFanfare Fanfare(BattleOutcome outcome);

        // A picture laid over a backdrop, its top-left at (X, Y).
        public readonly struct BackdropPart
        {
            public readonly string Name;
            public readonly float X, Y;
            public BackdropPart(string name, float x, float y) { Name = name; X = x; Y = y; }
        }
    }

    // What a song achieved, as the result board tells it: the best of these that holds. A boss
    // counts as beaten only if it stood when the song began.
    public enum BattleOutcome
    {
        // Nothing to tell.
        None,
        // The player's best battle power rose.
        BestPower,
        // A field stage was passed: the player is on the next.
        NewStage,
        // A boss was beaten: the EX stage's, the last stage's, or another's.
        Boss,
        LastBoss,
        ExBoss,
    }

    // The sounds (keys of the series' result_sound) the result board plays for an outcome: Win as the
    // fight's count shows a boss beaten (boss outcomes only), then Jingle and Don's Line once the
    // board has counted up. Null: none.
    public readonly struct BattleFanfare
    {
        public readonly string Win, Jingle, Line;
        public BattleFanfare(string win, string jingle, string line) { Win = win; Jingle = jingle; Line = line; }
    }

    // An event of white chests: their ふしぎ玉 pay for a run of rewards, each costing Goal. It
    // begins once the player is on FromStage: before that no white chest drops. One
    // reward gives the series' event move, one opens its EX stage (0: no reward does); the result
    // board explains the latter with ExTip, a key of the series' result labels.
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

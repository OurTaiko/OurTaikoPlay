using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OurTaiko.Battle
{
    /// <summary>
    /// The campaign's state, kept on this device: a signed-in player's under their account, a
    /// guest's under their side of the drum. A round mutates it only at song end. A signed-in
    /// player's is also kept by the site, so that another device goes on from it (BattleSaves);
    /// the game still works everything out itself.
    /// </summary>
    public sealed class BattleProgress
    {
        /// <summary>The slot of whoever plays on `side`.</summary>
        public static string KeyFor(Side side)
        {
            var online = Online.OnlineManager.Instance;
            var account = online != null && online.Accounts != null ? online.Accounts.Seats[side.Index()] : null;
            return account != null && account.IsSignedIn && account.UserId.Length > 0 ? "account." + account.UserId : side.ToString();
        }

        public static BattleProgress For(Side side, BattleSeries series = null) => new BattleProgress(KeyFor(side), series);

        /// <summary>
        /// Where `player`'s progress in `series` is kept on this device: each series has its own,
        /// so one player's campaigns never share a field.
        /// </summary>
        public static string Prefix(BattleSeries series, string player) => "Battle.v1." + series.Id + "." + player + ".";

        readonly string prefix;
        public BattleSeries Series { get; }
        public int Stage { get; private set; }
        public int Bond { get; private set; }
        public int Experience { get; private set; }
        public int BestPower { get; private set; }
        public int BossHp { get; private set; }
        public int Stones { get; private set; }
        /// <summary>How many of the special moves are unlocked, in the series' order (the first always is).</summary>
        public int Moves { get; private set; }
        /// <summary>
        /// The series' event (BattleEvent): the ふしぎ玉 held towards its next reward, and how many
        /// of its rewards were given.
        /// </summary>
        public int Orbs { get; private set; }
        public int OrbRewards { get; private set; }
        public bool EventMoveGiven => Series.Event is { MoveReward: > 0 } run && OrbRewards >= run.MoveReward;
        /// <summary>
        /// Whether all the event's rewards were given. Without an event there is nothing to be done,
        /// nor anything to show done.
        /// </summary>
        public bool OrbsDone => Series.Event != null && OrbRewards >= Series.Event.Rewards;
        /// <summary>
        /// ふしぎ玉 the next reward asks for; -1 while no white chest drops: without an event, before
        /// the stage it begins on, and once all its rewards are given.
        /// </summary>
        public int OrbCost => Series.Event == null || Stage < Series.Event.FromStage || OrbsDone ? -1 : Series.Event.Goal;
        int OrbRewardCount => Series.Event?.Rewards ?? 0;
        /// <summary>The EX stage opens past the last stage once the event's reward for it was given.</summary>
        bool ExOpen => Series.HasExStage && (Series.Event is not { ExReward: > 0 } run || OrbRewards >= run.ExReward);
        /// <summary>The ふしぎ玉 each white chest of the last completed song held (not saved).</summary>
        public IReadOnlyList<int> OrbsFound { get; private set; } = Array.Empty<int>();
        /// <summary>The reward the last completed song's ふしぎ玉 paid for: 1 or 2, 0 when none (not saved).</summary>
        public int OrbRewardGiven { get; private set; }
        /// <summary>まほう石 the next move asks for; -1 once all are unlocked.</summary>
        public int MoveCost => Moves >= Series.UnlockOrder.Count ? -1 : Series.MoveStones(Moves);
        /// <summary>
        /// Bit n: stage n's boss was beaten. A beaten boss of the stage the player is on (the last
        /// stage's while the EX stage is shut, the EX stage's) is fought again at full life.
        /// </summary>
        int beaten;
        public bool Beaten(int stage) => (beaten >> stage & 1) != 0;
        public bool Replays => Beaten(Stage);
        public bool Cleared => Beaten(Series.StageCount);
        public int NextExperience => Bond >= Series.MostBond ? 0 : Series.NextExperience(Bond);
        public int BossMax => Series.IsBoss(Stage) ? Series.BossLife(Stage) : 0;

        /// <summary>
        /// What this device keeps for `player`, clamped to what the series has. There is no
        /// progress outside a series: without one in the game this throws.
        /// </summary>
        /// <param name="series">The one `player` plays (BattleSeriesCatalog.CurrentFor) when null.</param>
        public BattleProgress(string player, BattleSeries series = null)
        {
            Series = series ?? BattleSeriesCatalog.CurrentFor(player)
                ?? throw new InvalidOperationException("No battle series is installed: there is no progress to keep");
            prefix = Prefix(Series, player);
            Stage = Mathf.Clamp(PlayerPrefs.GetInt(prefix + "stage", 1), 1, Series.StageCount);
            Bond = Mathf.Clamp(PlayerPrefs.GetInt(prefix + "bond", 1), 1, Series.MostBond);
            Experience = Mathf.Max(0, PlayerPrefs.GetInt(prefix + "exp"));
            BestPower = Mathf.Max(0, PlayerPrefs.GetInt(prefix + "power"));
            BossHp = Mathf.Clamp(PlayerPrefs.GetInt(prefix + "hp", BossMax), 0, BossMax);
            Stones = Mathf.Max(0, PlayerPrefs.GetInt(prefix + "stones"));
            Moves = Mathf.Clamp(PlayerPrefs.GetInt(prefix + "moves", 1), 1, Series.UnlockOrder.Count);
            Orbs = Mathf.Max(0, PlayerPrefs.GetInt(prefix + "orbs"));
            OrbRewards = Mathf.Clamp(PlayerPrefs.GetInt(prefix + "orbRewards"), 0, OrbRewardCount);
            beaten = PlayerPrefs.GetInt(prefix + "beaten");
            // The bosses behind the player were beaten, whatever was saved.
            for (int stage = 1; stage < Stage; stage++)
                if (Series.IsBoss(stage)) beaten |= 1 << stage;
            foreach (string id in PlayerPrefs.GetString(prefix + "seen").Split(',', StringSplitOptions.RemoveEmptyEntries)) seen.Add(id);
        }

        /// <summary>The stories watched from the game's own files.</summary>
        readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        public bool HasSeen(string story) => seen.Contains(story);

        public void MarkSeen(string story)
        {
            if (!seen.Add(story)) return;
            PlayerPrefs.SetString(prefix + "seen", string.Join(",", seen.OrderBy(id => id, StringComparer.Ordinal)));
            PlayerPrefs.Save();
        }

        /// <summary>
        /// The save as the site keeps it (OurTaikoNet internal/battle: every field but seenStories is
        /// required, and no other is taken).
        /// </summary>
        public JObject Export() => new JObject
        {
            ["stage"] = Stage, ["bond"] = Bond, ["exp"] = Experience, ["bestPower"] = BestPower, ["bossHp"] = BossHp,
            ["stones"] = Stones, ["moves"] = Moves, ["orbs"] = Orbs, ["orbRewards"] = OrbRewards, ["beaten"] = beaten,
            ["skills"] = new JArray(Slots()),
            ["seenStories"] = new JArray(seen.Where(Sendable).OrderBy(id => id, StringComparer.Ordinal).Take(MostSeenSent)),
        };
        /// <summary>What the site takes: at most 128 ids of a-z, 0-9 and _, 64 characters at most.</summary>
        const int MostSeenSent = 128;
        static bool Sendable(string id) => id.Length <= 64 && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

        /// <summary>
        /// Takes in what the site keeps, from another device or an earlier day: whichever of the two
        /// is further along (stage, then bond, then experience) gives the place in the campaign and
        /// what is held there; what is only ever gained is the most of both. Nothing a player earned
        /// on either device is lost.
        /// </summary>
        /// <returns>Whether this now differs from what the site keeps.</returns>
        public bool Merge(JObject kept)
        {
            if (kept == null) return true;
            int Read(string name, int least, int most) => Mathf.Clamp((int?)kept[name] ?? least, least, most);
            int stage = Read("stage", 1, Series.StageCount), bond = Read("bond", 1, Series.MostBond), exp = Read("exp", 0, int.MaxValue);
            bool theirs = stage != Stage ? stage > Stage : bond != Bond ? bond > Bond : exp > Experience;
            if (theirs)
            {
                Stage = stage; Bond = bond; Experience = exp;
                Stones = Read("stones", 0, int.MaxValue);
                Orbs = Read("orbs", 0, int.MaxValue);
                BossHp = Mathf.Min(Read("bossHp", 0, int.MaxValue), BossMax);
                if (kept["skills"] is JArray skills)
                    for (int slot = 0; slot < BattleMoves.SlotCount && slot < skills.Count; slot++)
                        PlayerPrefs.SetInt(prefix + "skill." + slot, (int?)skills[slot] ?? BattleMoves.None);
            }
            BestPower = Math.Max(BestPower, Read("bestPower", 0, int.MaxValue));
            Moves = Math.Max(Moves, Read("moves", 1, Series.UnlockOrder.Count));
            OrbRewards = Math.Max(OrbRewards, Read("orbRewards", 0, OrbRewardCount));
            beaten |= Read("beaten", 0, (1 << (Series.StageCount + 1)) - 1);
            int known = seen.Count;
            foreach (var id in kept["seenStories"] as JArray ?? new JArray())
                if ((string)id is { Length: > 0 } story) seen.Add(story);
            if (seen.Count != known) PlayerPrefs.SetString(prefix + "seen", string.Join(",", seen.OrderBy(id => id, StringComparer.Ordinal)));
            Save();
            return !JToken.DeepEquals(Export(), Normal(kept));
        }

        /// <summary>The site's copy with its story ids in this game's order, to compare the two.</summary>
        static JObject Normal(JObject kept)
        {
            var copy = (JObject)kept.DeepClone();
            copy["seenStories"] = new JArray((copy["seenStories"] as JArray ?? new JArray()).Select(id => (string)id).OrderBy(id => id, StringComparer.Ordinal));
            return copy;
        }

        /// <summary>
        /// A slot's move; one that is not unlocked reads as the slot's default (the first slot holds
        /// the series' first move, the others nothing).
        /// </summary>
        public int SkillAt(int slot)
        {
            int unset = slot == 0 ? Series.StartMove : BattleMoves.None;
            int stored = PlayerPrefs.GetInt(prefix + "skill." + slot, unset);
            return BattleMoves.SlotItems(Series, Moves, EventMoveGiven).Contains(stored) ? stored : unset;
        }

        public int[] Slots()
        {
            var slots = new int[BattleMoves.SlotCount];
            for (int i = 0; i < slots.Length; i++) slots[i] = SkillAt(i);
            return slots;
        }

        public void SetSkill(int slot, int skill)
        {
            PlayerPrefs.SetInt(prefix + "skill." + slot, skill);
            PlayerPrefs.Save();
        }

        internal BattleProgress Snapshot() => (BattleProgress)MemberwiseClone();

        /// <summary>
        /// Takes in a finished round and saves: the best power, the stones and the move they pay for,
        /// the ふしぎ玉 and their reward, experience and bond, the boss's life, and the step to the next
        /// stage. A round of another stage than the player's changes nothing.
        /// </summary>
        public void Complete(BattleRound round)
        {
            if (round.Stage != Stage) return;
            BestPower = Math.Max(BestPower, round.Power);
            Stones += round.Chests * Series.ChestStones;
            var found = new int[round.OrbChests];
            int chestOrbs = Series.Event?.ChestOrbs ?? 0;
            for (int i = 0; i < found.Length; i++) { found[i] = chestOrbs; Orbs += chestOrbs; }
            OrbsFound = found;
            OrbRewardGiven = 0;
            // One reward a song, as the board shows one: what is left over stays for the next.
            if (OrbCost > 0 && Orbs >= OrbCost) { Orbs -= OrbCost; OrbRewardGiven = ++OrbRewards; }
            // The stones pay for the next move as soon as there are enough, and all go for it: one
            // move a song, as the board shows one.
            if (MoveCost > 0 && Stones >= MoveCost) { Stones = 0; Moves++; }
            Experience += round.IsBoss ? (round.InitialBossHp - round.BossHp) / Math.Max(1, Series.Attack(Bond)) : round.Kills;
            while (NextExperience > 0 && Experience >= NextExperience)
            {
                Experience -= NextExperience;
                Bond++;
            }
            if (round.IsBoss)
            {
                BossHp = round.BossHp;
                if (BossHp == 0) beaten |= 1 << Stage;
            }
            // On from a beaten boss or a field whose bond is reached; past the last stage only
            // into an EX stage that is open.
            bool open = Stage < Series.LastStage || (Stage == Series.LastStage && ExOpen);
            if (open && (Series.IsBoss(Stage) ? Beaten(Stage) : Bond >= Series.StageBond(Stage + 1))) NextStage();
            Save();
        }

        void Save()
        {
            PlayerPrefs.SetInt(prefix + "stage", Stage);
            PlayerPrefs.SetInt(prefix + "bond", Bond);
            PlayerPrefs.SetInt(prefix + "exp", Experience);
            PlayerPrefs.SetInt(prefix + "power", BestPower);
            PlayerPrefs.SetInt(prefix + "hp", BossHp);
            PlayerPrefs.SetInt(prefix + "stones", Stones);
            PlayerPrefs.SetInt(prefix + "moves", Moves);
            PlayerPrefs.SetInt(prefix + "beaten", beaten);
            PlayerPrefs.SetInt(prefix + "orbs", Orbs);
            PlayerPrefs.SetInt(prefix + "orbRewards", OrbRewards);
            PlayerPrefs.Save();
        }

        void NextStage()
        {
            Stage++;
            Bond = Math.Max(Bond, Series.StageBond(Stage));
            BossHp = BossMax;
        }
    }
}

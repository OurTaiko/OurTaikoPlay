using System;
using UnityEngine;

namespace OurTaiko.Battle
{
    // Campaign state belongs to the local player slot. A round mutates it only at song end.
    public sealed class BattleProgress
    {
        static readonly int[] StageBonds = { 1, 13, 14, 28, 29, 40, 41, 52, 53, 64, 65 };
        readonly string key;
        public int Stage { get; private set; }
        public int Bond { get; private set; }
        public int Experience { get; private set; }
        public int BestPower { get; private set; }
        public int BossHp { get; private set; }
        public int Stones { get; private set; }
        public bool Cleared { get; private set; }
        public int NextExperience => Bond >= 65 ? 0 : 35 + Bond * 5;
        public int BossMax => BossLife(Stage);
        public static bool IsBoss(int stage) => stage % 2 == 0 || stage == 11;

        public BattleProgress(string player)
        {
            key = "EnsoBattle.v1." + player;
            Stage = Mathf.Clamp(PlayerPrefs.GetInt(key + ".stage", 1), 1, 11);
            Bond = Mathf.Clamp(PlayerPrefs.GetInt(key + ".bond", 1), 1, 65);
            Experience = Mathf.Max(0, PlayerPrefs.GetInt(key + ".exp"));
            BestPower = Mathf.Max(0, PlayerPrefs.GetInt(key + ".power"));
            BossHp = Mathf.Clamp(PlayerPrefs.GetInt(key + ".hp", BossMax), 0, BossMax);
            Stones = Mathf.Max(0, PlayerPrefs.GetInt(key + ".stones"));
            Cleared = PlayerPrefs.GetInt(key + ".cleared") != 0;
        }

        internal const int SpiritSaber = 0, RandomSkill = 10, EmptySkill = 11;
        internal int SkillAt(int slot)
        {
            int stored = PlayerPrefs.GetInt(key + ".skill." + slot, slot == 0 ? SpiritSaber : EmptySkill);
            return stored is SpiritSaber or RandomSkill or EmptySkill ? stored : SpiritSaber;
        }

        internal void SetSkill(int slot, int skill)
        {
            PlayerPrefs.SetInt(key + ".skill." + slot, skill);
            PlayerPrefs.Save();
        }

        internal BattleProgress Snapshot() => (BattleProgress)MemberwiseClone();

        static int BossLife(int stage) => IsBoss(stage) ? BattleRound.BaseAttack(StageBonds[stage - 1]) * 240 : 0;

        public void Complete(BattleRound round)
        {
            if (round.Stage != Stage) return;
            BestPower = Math.Max(BestPower, round.Power);
            Stones += round.Chests;
            Experience += round.IsBoss ? (round.InitialBossHp - round.BossHp) / Math.Max(1, BattleRound.BaseAttack(Bond)) : round.Kills;
            while (NextExperience > 0 && Experience >= NextExperience)
            {
                Experience -= NextExperience;
                Bond++;
            }
            if (round.IsBoss)
            {
                BossHp = round.BossHp;
                if (BossHp == 0 && Stage == 11) Cleared = true;
                else if (BossHp == 0) NextStage();
            }
            else if (Stage < 11 && Bond >= StageBonds[Stage]) NextStage();
            PlayerPrefs.SetInt(key + ".stage", Stage);
            PlayerPrefs.SetInt(key + ".bond", Bond);
            PlayerPrefs.SetInt(key + ".exp", Experience);
            PlayerPrefs.SetInt(key + ".power", BestPower);
            PlayerPrefs.SetInt(key + ".hp", BossHp);
            PlayerPrefs.SetInt(key + ".stones", Stones);
            PlayerPrefs.SetInt(key + ".cleared", Cleared ? 1 : 0);
            PlayerPrefs.Save();
        }

        void NextStage()
        {
            Stage++;
            Bond = Math.Max(Bond, StageBonds[Stage - 1]);
            BossHp = BossMax;
        }
    }
}

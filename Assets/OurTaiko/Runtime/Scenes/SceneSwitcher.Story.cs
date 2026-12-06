using UnityEngine;
using OurTaiko.Battle;

namespace OurTaiko
{
    public sealed partial class SceneSwitcher
    {
        public const string StoryRoomScene = "Story.Room";
        public const string RpgSelectScene = "CourseSelect.RPG", RpgPlayScene = "Play.RPG", RpgResultScene = "Result.RPG";

        public bool BattlePick => CurrentScene == RpgSelectScene;
        public bool PlaysBattle => Request?.Battle != null && !PracticeMode;
        internal BattleResultSummary PendingBattleResult { get; private set; }
        int battleSongs;
        // The support level the picker left for the song about to be played (PlayRequest.EnsoBattle).
        internal int BattleSupportLevel { get; set; }

        public void PickBattleSong()
        {
            if (IsInputBlocked || !Application.CanStreamedLevelBeLoaded(RpgSelectScene)) return;
            SeatLeadAlone();
            PracticeMode = false;
            MultiPick = false;
            battleSongs = 0;
            SwitchScene(RpgSelectScene);
        }

        internal void ShowBattleResult(BattleRound round, BattleProgress before, BattleProgress after, bool tracked, BattlePrizeClaim prize = null)
        {
            if (IsSwitching || round == null) return;
            PendingBattleResult = new BattleResultSummary(round, before, after, Lead.Index(), ++battleSongs, tracked, prize);
            SwitchScene(RpgResultScene);
        }

        internal void ClearBattleResult() => PendingBattleResult = null;
    }
}

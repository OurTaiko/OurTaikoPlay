using UnityEngine;
using OurTaiko.Battle;

namespace OurTaiko
{
    public sealed partial class SceneSwitcher
    {
        public const string StoryRoomScene = "Story.Room";
        public const string RpgSelectScene = "CourseSelect.RPG", RpgPlayScene = "Play.RPG", RpgResultScene = "Result.RPG";

        // The battle mode's scenes are there only while the game has a battle series: its content
        // may not be installed (BattleSeriesCatalog). Entry has no board for a scene not offered, and
        // no switch goes to one.
        public static bool Offers(string scene) => BattleSeriesCatalog.Any
            || scene is not (StoryRoomScene or RpgSelectScene or RpgPlayScene or RpgResultScene);

        public bool BattlePick => CurrentScene == RpgSelectScene;
        public bool PlaysBattle => Request?.Battle != null && !PracticeMode;
        internal BattleResultSummary PendingBattleResult { get; private set; }
        int battleSongs;
        // The support level the picker left for the song about to be played (PlayRequest.EnsoBattle).
        internal int BattleSupportLevel { get; set; }

        public void PickBattleSong()
        {
            if (IsInputBlocked || !Offers(RpgSelectScene) || !Application.CanStreamedLevelBeLoaded(RpgSelectScene)) return;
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

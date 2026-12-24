using UnityEngine;
using OurTaiko.Battle;

namespace OurTaiko
{
    public sealed partial class SceneSwitcher
    {
        public const string StoryRoomScene = "Story.Room";
        public const string RpgSelectScene = "CourseSelect.RPG", RpgPlayScene = "Play.RPG", RpgResultScene = "Result.RPG";

        /// <summary>
        /// Whether the game has this scene to go to.
        /// The battle mode's scenes are there only while the game has a battle series: its content
        /// may not be installed (BattleSeriesCatalog). Remote two-player play's room is there once the
        /// player has turned it on (GeneralSettings.remoteTwoPlayer), the hall of world mode likewise (worldMode), and both
        /// for a turn at a cabinet of the hall. Entry has no board for a scene not offered, and
        /// no switch goes to one.
        /// </summary>
        public static bool Offers(string scene) => scene switch
        {
            StoryRoomScene or RpgSelectScene or RpgPlayScene or RpgResultScene => BattleSeriesCatalog.Any,
            RemoteRoomScene => Instance != null && Instance.CabinetTurn != null || SettingManager.EnsureInstance().Settings.general.remoteTwoPlayer,
            WorldScene => Instance != null && Instance.CabinetTurn != null || SettingManager.EnsureInstance().Settings.general.worldMode,
            _ => true,
        };

        public bool BattlePick => CurrentScene == RpgSelectScene;
        public bool PlaysBattle => Request?.Battle != null && !PracticeMode;
        /// <summary>The battle song just played, for Result.RPG; cleared once any other scene comes.</summary>
        internal BattleResultSummary PendingBattleResult { get; private set; }
        /// <summary>How many battle songs have ended since the picker was opened (the result's song number).</summary>
        int battleSongs;
        /// <summary>The support level the picker left for the song about to be played (PlayRequest.EnsoBattle).</summary>
        internal int BattleSupportLevel { get; set; }

        /// <summary>Opens the battle mode's song picker for the leading player alone, its song count starting over.</summary>
        public void PickBattleSong()
        {
            if (IsInputBlocked || !Offers(RpgSelectScene) || !Application.CanStreamedLevelBeLoaded(RpgSelectScene)) return;
            SeatLeadAlone();
            PracticeMode = false;
            MultiPick = RemotePick = false;
            battleSongs = 0;
            SwitchScene(RpgSelectScene);
        }

        /// <summary>A battle song has ended: its summary is left for Result.RPG, which opens.</summary>
        internal void ShowBattleResult(BattleRound round, BattleProgress before, BattleProgress after, bool tracked, BattlePrizeClaim prize = null)
        {
            if (IsSwitching || round == null) return;
            PendingBattleResult = new BattleResultSummary(round, before, after, Lead.Index(), ++battleSongs, tracked, prize);
            SwitchScene(RpgResultScene);
        }

        internal void ClearBattleResult() => PendingBattleResult = null;
    }
}

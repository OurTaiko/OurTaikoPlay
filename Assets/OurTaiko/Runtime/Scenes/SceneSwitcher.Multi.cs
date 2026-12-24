namespace OurTaiko
{
    public sealed partial class SceneSwitcher
    {
        public const string MultiRoomScene = "Multi.Room";

        /// <summary>
        /// Song select is open for a room's round: the player picks a song for the room and then a
        /// course of the song the room drew (SongSelectManager.Multi); nothing is played from it,
        /// and its ways out ask to leave the room.
        /// </summary>
        public bool MultiPick { get; set; }
        /// <summary>Where song select's own exits lead.</summary>
        public string SongSelectExit => MultiPick ? MultiRoomScene : RemotePick ? RemoteRoomScene : BattlePick ? StoryRoomScene : EntryScene;
    }
}

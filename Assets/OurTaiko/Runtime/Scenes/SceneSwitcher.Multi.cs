namespace OurTaiko
{
    public sealed partial class SceneSwitcher
    {
        public const string MultiRoomScene = "Multi.Room";

        // Song select is open for a room's round: the player picks a song for the room and then a
        // course of the song the room drew (SongSelectManager.Multi); nothing is played from it,
        // and its ways out ask to leave the room.
        public bool MultiPick { get; set; }
        // Where song select's own exits lead.
        public string SongSelectExit => MultiPick ? MultiRoomScene : BattlePick ? StoryRoomScene : EntryScene;
    }
}

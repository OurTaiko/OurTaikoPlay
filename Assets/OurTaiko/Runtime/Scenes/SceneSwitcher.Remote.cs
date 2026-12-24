namespace OurTaiko
{
    public sealed partial class SceneSwitcher
    {
        public const string RemoteRoomScene = "Remote.Room";

        /// <summary>
        /// Song select is open for a remote two-player room: the song decided on goes to the room
        /// (SongSelectManager.Remote); nothing is played from it, and its ways out ask to leave the room.
        /// </summary>
        public bool RemotePick { get; set; }
        /// <summary>The side the remote room gave this machine's player, whichever drum they play here.</summary>
        public Side RemoteSide { get; set; }
        /// <summary>
        /// The side a lone player stands at on the screens, their number, colours and place: their drum's (Lead),
        /// but in a remote room, where both may well be 1P at home, the one the room gave them.
        /// </summary>
        public Side LeadPlace => RemotePick ? RemoteSide : Lead;
        /// <summary>Song select is open for a room of either kind: it offers what both can download, to one player.</summary>
        public bool RoomPick => MultiPick || RemotePick;
    }
}

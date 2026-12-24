using OurTaiko.Online;
using OurTaiko.Remote;

namespace OurTaiko
{
    /// <remarks>
    /// Song select for a remote two-player room (SceneSwitcher.RemotePick). Deciding a song sends it to the room and
    /// waits for the answer (RoomWaiting, which RemoteDirector keeps as the room has it): the room then goes on to
    /// its setup, where each player takes a course, or turns the song down and the wheel is the player's again.
    /// </remarks>
    public sealed partial class SongSelectManager
    {
        /// <summary>The song last sent to the room: put back there, or once it is played, the wheel stands on it again.</summary>
        SongDefinition remotePicked;

        void PickForRemote()
        {
            var chart = OnlineManager.Instance != null ? OnlineManager.Instance.ChartOf(FocusedSong) : null;
            if (!RemoteSession.Takes(chart)) { RemoteDirector.Ensure().Toast(RemoteText.Get("pick.notShareable")); return; }
            remotePicked = FocusedSong;
            RemoteSession.Current?.PickSong(chart);
            FollowRemote();
        }

        /// <summary>Waits while, and only while, a pick is on its way to the room.</summary>
        public void FollowRemote() => RoomWaiting = RemoteSession.Current?.IsPicking ?? false;

        /// <summary>Every way out of song select in a room is the way out of the room, asked twice.</summary>
        void AskLeaveRoom()
        {
            if (Switcher.RemotePick) RemoteDirector.Ensure().AskLeave();
            else Multi.MultiDirector.Ensure().AskLeave();
        }
    }
}

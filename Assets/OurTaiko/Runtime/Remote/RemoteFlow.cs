using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Online;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Remote
{
    /// <summary>What the room screen shows (RemoteFlow.ViewOf).</summary>
    public enum RemoteView
    {
        /// <summary>No room: the three boards.</summary>
        Menu,
        /// <summary>The entry of a room's number.</summary>
        Code,
        Connecting,
        /// <summary>In a room alone.</summary>
        Waiting,
        /// <summary>The two are there and one of them picks the song.</summary>
        Choosing,
        Setup,
        /// <summary>A round is on its way to being played, by both.</summary>
        Starting,
        /// <summary>The partner plays on and this player does not: they left the play, or came back into the room without it.</summary>
        PartnerPlaying,
        /// <summary>The song is over and this player is not on its result.</summary>
        Over,
        Leaving,
        /// <summary>The room ended after the two had met.</summary>
        Ended,
    }

    /// <summary>How far a seat is with loading the round (RemoteFlow.LoadOf).</summary>
    public enum RemoteLoad { Downloading, Ready, WaitingForPartner, Reconnecting }

    /// <summary>What a seat's row on the result can say (RemoteFlow.RowOf).</summary>
    public enum RemoteRow { Confirmed, Waiting, Reconnecting, Left, Lost }

    /// <summary>
    /// The rules of remote two-player play's screens: which screen a state of the room asks for and what it says,
    /// from the state alone. RemoteDirector, RemoteRoomScene, RemoteLoadView and the result do what is said here.
    /// </summary>
    public static class RemoteFlow
    {
        /// <summary>
        /// The scene the room's state asks for from `scene`; null to stay. Playing and loading end by themselves, and
        /// a closed or closing room moves nobody but song select, whose pick is no longer wanted.
        /// </summary>
        /// <param name="picking">Song select is open for the room's song (SceneSwitcher.RemotePick).</param>
        /// <param name="met">The two players' first meeting has been shown to its end.</param>
        public static string SceneFor(string scene, bool open, Phase phase, bool isChooser, bool picking, bool met)
        {
            bool choosing = open && phase == Phase.Select && isChooser;
            switch (scene)
            {
                case SceneSwitcher.RemoteRoomScene: return choosing && met ? SceneSwitcher.SongSelectScene : null;
                case SceneSwitcher.SongSelectScene: return picking && !choosing ? SceneSwitcher.RemoteRoomScene : null;
                // Both have asked for another song: the round is no longer the one whose result this is.
                case SceneSwitcher.ResultScene:
                    return !open || phase != Phase.Select && phase != Phase.Setup ? null
                        : choosing ? SceneSwitcher.SongSelectScene : SceneSwitcher.RemoteRoomScene;
                default: return null;
            }
        }

        /// <summary>What the room screen shows; without a session (null) the menu or the number entry.</summary>
        public static RemoteView ViewOf(RemoteSession session, bool enteringCode)
            => session == null ? enteringCode ? RemoteView.Code : RemoteView.Menu
                : ViewOf(session.Status, session.Phase, session.HasMet, session.IsLeaving,
                    session.Link != null && !(session.Me?.LeftPlay ?? false), enteringCode);

        /// <param name="plays">
        /// The round now played is this player's too: they have not left it, nor come back into the room without it
        /// (the game was closed and opened again).
        /// </param>
        public static RemoteView ViewOf(RemoteStatus status, Phase phase, bool hasMet, bool isLeaving, bool plays, bool enteringCode)
        {
            if (status == RemoteStatus.Closed) return hasMet ? RemoteView.Ended : enteringCode ? RemoteView.Code : RemoteView.Menu;
            if (isLeaving) return RemoteView.Leaving;
            switch (phase)
            {
                // Joining by a number stays on its entry until the room has answered: a wrong one is corrected there.
                case Phase.Unspecified: return enteringCode ? RemoteView.Code : RemoteView.Connecting;
                case Phase.Waiting: return RemoteView.Waiting;
                case Phase.Select: return RemoteView.Choosing;
                case Phase.Setup: return RemoteView.Setup;
                case Phase.Result: return RemoteView.Over;
                case Phase.Playing: return plays ? RemoteView.Starting : RemoteView.PartnerPlaying;
                default: return RemoteView.Starting;
            }
        }

        /// <summary>A seat's progress with the round's song, as both machines are told it.</summary>
        /// <param name="own">The seat is this machine's: once it is done it waits for the other.</param>
        public static RemoteLoad LoadOf(Member member, Member other, bool own)
            => member == null || !member.Connected ? RemoteLoad.Reconnecting
                : !member.Prepared ? RemoteLoad.Downloading
                : own && other != null && !other.Prepared ? RemoteLoad.WaitingForPartner : RemoteLoad.Ready;

        /// <summary>
        /// The partner's row: their numbers only once their own game has reported them, never this machine's
        /// running count and never zeros.
        /// </summary>
        /// <param name="closedCode">Why the room is gone; null while it is not.</param>
        public static RemoteRow RowOf(RemotePartnerState state, bool confirmed, string closedCode)
            => confirmed ? RemoteRow.Confirmed
                : state == RemotePartnerState.Left || closedCode == "PARTNER_LEFT" ? RemoteRow.Left
                : closedCode != null ? RemoteRow.Lost
                : state == RemotePartnerState.Reconnecting ? RemoteRow.Reconnecting : RemoteRow.Waiting;

        /// <summary>The courses of a song a seat can play when two do, Easy to Ura.</summary>
        public static IReadOnlyList<int> CoursesFor(OnlineChart chart, int seat)
            => Enumerable.Range(0, chart.Difficulties.Length).Where(course => chart.Block(course, SeatBlocks.Seats[seat], together: true) != null).ToArray();

        /// <summary>The course a seat starts on: the one last played (Oni before any), else the nearest there is, the harder of two; -1 without any.</summary>
        public static int StartCourse(IReadOnlyList<int> courses, int last)
        {
            int wanted = last < 0 ? (int)Difficulty.Oni : last;
            return courses.Count == 0 ? -1 : courses.OrderBy(course => Math.Abs(course - wanted)).ThenByDescending(course => course).First();
        }

        /// <summary>The course a setup is for, when it is one of this song's; -1 for a setup of another song, or none.</summary>
        public static int CourseOf(OnlineChart chart, int seat, Setup setup)
        {
            if (setup == null || setup.DifficultyId == 0) return -1;
            foreach (int course in CoursesFor(chart, seat))
                if (chart.Block(course, SeatBlocks.Seats[seat], together: true).Id == setup.DifficultyId) return course;
            return -1;
        }
    }
}

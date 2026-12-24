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
        /// <summary>Everybody is there and one of them picks the song.</summary>
        Choosing,
        Setup,
        /// <summary>A round is on its way to being played.</summary>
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
    /// The rules of a remote room's screens: which screen a state of the room asks for and what it says,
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

        /// <summary>
        /// The same for a seat at a cabinet of the hall: from the hall into the room as soon as the seat is taken, and
        /// back there once the session has closed. A play, its loading and its result end by themselves.
        /// </summary>
        public static string CabinetSceneFor(string scene, RemoteStatus status, bool isLeaving, Phase phase, bool isChooser, bool met)
        {
            if (status == RemoteStatus.Closed) return scene == SceneSwitcher.RemoteRoomScene || scene == SceneSwitcher.SongSelectScene ? SceneSwitcher.WorldScene : null;
            if (isLeaving) return null;
            if (scene != SceneSwitcher.WorldScene) return SceneFor(scene, true, phase, isChooser, picking: true, met);
            return phase == Phase.Unspecified ? null : phase == Phase.Select && isChooser && met ? SceneSwitcher.SongSelectScene : SceneSwitcher.RemoteRoomScene;
        }

        /// <summary>Whether a scene is one of those a room's songs are played through.</summary>
        public static bool IsOfARoom(string scene) => SceneSwitcher.IsPlayScene(scene) || scene == SceneSwitcher.RemoteRoomScene || scene == SceneSwitcher.SongSelectScene
            || scene == SceneSwitcher.SongLoadingScene || scene == SceneSwitcher.ResultScene;

        /// <summary>What the room screen shows; without a session (null) the menu or the number entry.</summary>
        /// <param name="atCabinet">The room is a cabinet's: once it has closed the player is on their way to the hall.</param>
        public static RemoteView ViewOf(RemoteSession session, bool enteringCode, bool atCabinet = false)
            => session == null ? enteringCode ? RemoteView.Code : RemoteView.Menu
                : atCabinet && session.Status == RemoteStatus.Closed ? RemoteView.Leaving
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

        /// <summary>The courses of a song a seat can play, Easy to Ura; together is whether two play.</summary>
        public static IReadOnlyList<int> CoursesFor(OnlineChart chart, int seat, bool together)
            => Enumerable.Range(0, chart.Difficulties.Length).Where(course => chart.Block(course, SeatBlocks.Seats[seat], together) != null).ToArray();

        /// <summary>The course a seat starts on: the one last played (Oni before any), else the nearest there is, the harder of two; -1 without any.</summary>
        public static int StartCourse(IReadOnlyList<int> courses, int last)
        {
            int wanted = last < 0 ? (int)Difficulty.Oni : last;
            return courses.Count == 0 ? -1 : courses.OrderBy(course => Math.Abs(course - wanted)).ThenByDescending(course => course).First();
        }

        /// <summary>The course a setup is for, when it is one of this song's; -1 for a setup of another song, or none.</summary>
        public static int CourseOf(OnlineChart chart, int seat, bool together, Setup setup)
        {
            if (setup == null || setup.DifficultyId == 0) return -1;
            foreach (int course in CoursesFor(chart, seat, together))
                if (chart.Block(course, SeatBlocks.Seats[seat], together).Id == setup.DifficultyId) return course;
            return -1;
        }
    }
}

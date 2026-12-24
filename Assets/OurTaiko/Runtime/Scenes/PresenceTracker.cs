using System;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// What a play is to the site's presence, read off the switcher once a scene (PresenceTracker)
    /// and turned into an activity by PresenceScenes.Of. Everything is empty or zero for what the
    /// play does not have.
    /// </summary>
    public struct PresencePlay
    {
        /// <summary>Song select is open for an online room, or for remote two-player play: the player is still in that room.</summary>
        public bool MultiPick, RemotePick;
        /// <summary>The player is in a hall of world mode: song select is open for the song at a cabinet of it.</summary>
        public bool InHall;
        /// <summary>The song is one of a 演奏バトル.</summary>
        public bool Battle;
        /// <summary>The song's source at its site and its id there; empty for a song of the player's own folders.</summary>
        public string Source, ChartId;
        /// <summary>The same for the 段位 course last chosen.</summary>
        public string DanSource, DanId;
        /// <summary>The seat's course (SongInfo.CourseNames) and how the song is played (PresenceActivity's modes).</summary>
        public string Course, Mode;
        /// <summary>The song's length in seconds; 0 when it is not known before it plays.</summary>
        public int SongSeconds;
    }

    /// <summary>Which of the site's activities each scene is.</summary>
    public static class PresenceScenes
    {
        /// <summary>
        /// How long a play's report holds beyond the song's length (its opening, its ending, a
        /// pause), and how long when the length is not known or the play is a 段位 course of several
        /// songs. A play that outlasts it is reported once more (Presence.HoldMarginSeconds).
        /// </summary>
        public const int HoldSlackSeconds = 60, UnknownHoldSeconds = 600, DanHoldSeconds = 900;

        /// <summary>
        /// The activity of a seat on a scene; null for a scene that is only the way into another
        /// (the song loading): the player is still doing what they did, and the play says the rest.
        /// A scene this does not know is the menu.
        /// </summary>
        public static PresenceActivity Of(string scene, in PresencePlay play)
        {
            switch (scene)
            {
                case SceneSwitcher.SongLoadingScene:
                    return null;
                case SceneSwitcher.SongSelectScene:
                case SceneSwitcher.GhostSelectScene:
                    return new PresenceActivity(play.InHall ? PresenceActivity.WorldLobby : play.MultiPick ? PresenceActivity.MultiRoom : play.RemotePick ? PresenceActivity.RemoteRoom
                        : PresenceActivity.SongSelect);
                case SceneSwitcher.GameScene:
                case SceneSwitcher.DoublePlayScene:
                case SceneSwitcher.PracticeScene:
                    return new PresenceActivity(PresenceActivity.Playing, play.Source, play.ChartId, "", play.Course, play.Mode, SongHold(play));
                case SceneSwitcher.ResultScene:
                    return new PresenceActivity(PresenceActivity.Result, play.Source, play.ChartId, "", play.Course, play.Mode);
                case SceneSwitcher.DanSelectScene:
                    return new PresenceActivity(PresenceActivity.Dan);
                case SceneSwitcher.DanPlayScene:
                    return new PresenceActivity(PresenceActivity.Dan, play.DanSource, "", play.DanId, holdSeconds: DanHoldSeconds);
                case SceneSwitcher.DanResultScene:
                    return new PresenceActivity(PresenceActivity.Dan, play.DanSource, "", play.DanId);
                case SceneSwitcher.RpgPlayScene:
                    return new PresenceActivity(PresenceActivity.Battle, holdSeconds: SongHold(play));
                case SceneSwitcher.RpgSelectScene:
                case SceneSwitcher.RpgResultScene:
                    return new PresenceActivity(PresenceActivity.Battle);
                case SceneSwitcher.StoryRoomScene:
                    return new PresenceActivity(PresenceActivity.Story);
                case SceneSwitcher.MultiRoomScene:
                    return new PresenceActivity(PresenceActivity.MultiRoom);
                case SceneSwitcher.RemoteRoomScene:
                    return new PresenceActivity(PresenceActivity.RemoteRoom);
                case SceneSwitcher.WorldScene:
                    return new PresenceActivity(PresenceActivity.WorldLobby);
                default:
                    return new PresenceActivity(PresenceActivity.Menu);
            }
        }

        static int SongHold(in PresencePlay play) => play.SongSeconds > 0 ? play.SongSeconds + HoldSlackSeconds : UnknownHoldSeconds;

        /// <summary>
        /// The screens where nothing may come over the picture: a play in any mode, the loading
        /// before it and the result after it.
        /// </summary>
        public static bool IsBusy(string scene) => SceneSwitcher.IsPlayScene(scene) || scene == SceneSwitcher.DanPlayScene
            || scene == SceneSwitcher.SongLoadingScene || scene == SceneSwitcher.ResultScene || scene == SceneSwitcher.DanResultScene
            || scene == SceneSwitcher.RpgResultScene;
    }

    /// <summary>
    /// Keeps the site's presence (Online.Presence) told of the players at this game: who sits at
    /// each seat (a seat that plays this credit, with its account signed in), and what the screen
    /// they are on is to the site (PresenceScenes), read when the scene changes. It pumps the
    /// reports every frame; on a phone the players are gone while the game is put away, and
    /// everywhere when it is closed.
    /// </summary>
    public sealed class PresenceTracker : MonoBehaviour
    {
        public static PresenceTracker Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Instance != null) return;
            var root = new GameObject(nameof(PresenceTracker));
            DontDestroyOnLoad(root);
            root.AddComponent<PresenceTracker>();
        }

        Presence presence;

        void Awake()
        {
            Instance = this;
            presence = Presence.Shared;
            SceneSwitcher.OnSceneChanged += SceneChanged;
            Describe(SceneSwitcher.CurrentScene);
        }

        void OnDestroy()
        {
            SceneSwitcher.OnSceneChanged -= SceneChanged;
            if (Instance == this) Instance = null;
        }

        void SceneChanged(object sender, (string NewScene, string OldScene) scenes) => Describe(scenes.NewScene);

        void Update()
        {
            var switcher = SceneSwitcher.Instance;
            var online = OnlineManager.Instance;
            for (int seat = 0; seat < OnlineEndpoint.SeatCount; seat++)
            {
                bool plays = switcher != null && switcher.IsSeated(seat == 0 ? Side.P1 : Side.P2);
                presence.Follow(seat, plays && online != null ? online.SignedInEndpoint(seat) : null);
            }
            presence.Pump();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) presence.Suspend();
            else presence.Resume();
        }

        void OnApplicationQuit() => presence.Suspend();

        /// <summary>Sets each seat's activity for the scene that has come.</summary>
        void Describe(string scene)
        {
            var switcher = SceneSwitcher.Instance;
            for (int seat = 0; seat < OnlineEndpoint.SeatCount; seat++)
            {
                var activity = PresenceScenes.Of(scene, switcher != null ? PlayOf(switcher, seat) : default);
                if (activity != null) presence.Set(seat, activity);
            }
        }

        /// <summary>What the switcher's request, and the course last chosen, are to a seat's presence.</summary>
        static PresencePlay PlayOf(SceneSwitcher switcher, int seat)
        {
            var play = new PresencePlay { MultiPick = switcher.MultiPick, RemotePick = switcher.RemotePick, InHall = switcher.CabinetTurn != null };
            var online = OnlineManager.Instance;
            var dan = switcher.SelectedDan?.Course;
            if (dan != null && !dan.IsLocal && online != null) { play.DanSource = online.SourceOf(dan.Server); play.DanId = dan.Id; }
            var request = switcher.Request;
            if (request?.Song == null) return play;
            play.Battle = request.Battle != null;
            var chart = online != null ? online.ChartOf(request.Song) : null;
            if (chart != null) { play.Source = online.SourceOf(chart.Server); play.ChartId = chart.Id; }
            // Two seated: each seat has its own lane. One: the first lane is theirs, whichever side they sit on.
            int lane = switcher.Seated.Count == 2 ? seat : 0;
            var difficulty = SongInfo.DifficultyOf(request.Seats[lane].Course ?? "");
            // The five courses of a song; the site knows no other (a tower, a 段位 chart).
            if (difficulty.HasValue && difficulty.Value >= Difficulty.Easy && difficulty.Value <= Difficulty.Ura)
                play.Course = SongInfo.CourseName(difficulty.Value);
            play.Mode = switcher.PracticeMode ? PresenceActivity.Practice : switcher.PlaysGhost ? PresenceActivity.Ghost
                : switcher.PlaysMulti ? PresenceActivity.Multi : switcher.PlaysRemotePair ? PresenceActivity.Remote
                : switcher.Seated.Count == 2 ? PresenceActivity.Double : PresenceActivity.Single;
            if (request.Song.music != null) play.SongSeconds = Mathf.CeilToInt(request.Song.music.length);
            return play;
        }
    }
}

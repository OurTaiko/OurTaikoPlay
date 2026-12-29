using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// What each seat's player starts from: their account's own setting where they have set one on
    /// the website (OnlineSettings), else this device's default (settings.json). A guest has the
    /// device's defaults. The play screen's own settings (the timing display, the judgment counter,
    /// practice's timing review) are read the same way, each for the lane of its seat.
    ///
    /// The 演奏オプション are put back to these defaults for every song: when a song or a 段位 course
    /// is picked (SongSelectManager, DanSelectScene), when the game is back at a menu after a play,
    /// and when the defaults themselves change (another player sits down, the site answers, the
    /// setting is changed). What the option panel changes in between lasts
    /// for the song it is changed for, a retry of it included, and オート starts off every time.
    /// </summary>
    public static class PlayerDefaults
    {
        // After SubsystemRegistration, where SceneSwitcher clears its event.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void Listen()
        {
            OnlineSettings.Changed -= SeatChanged;
            OnlineSettings.Changed += SeatChanged;
            SceneSwitcher.OnSceneChanged -= SceneChanged;
            SceneSwitcher.OnSceneChanged += SceneChanged;
            played = false;
        }

        static PlayerGameSettings Own(int seat)
        {
            var client = OnlineManager.Instance != null ? OnlineManager.Instance.Client : null;
            return client?.Settings.Of(seat);
        }

        static GameSettings Device => SettingManager.Instance != null ? SettingManager.Instance.Settings : new GameSettings();

        /// <summary>The courses song select's score table counts on for a seat's player.</summary>
        public static ScoreTallyCourses ScoreTableCourses(int seat) => Own(seat)?.ScoreTableCourses ?? Device.statistics.ScoreTableCourses;

        /// <summary>What song select's score table counts for a seat's player: the folder they are in, or every song.</summary>
        public static ScoreTallyScope ScoreTableScope(int seat) => Own(seat)?.ScoreTableScope ?? Device.statistics.ScoreTableScope;

        /// <summary>Which pressed judgments show their offset beside a seat's lane.</summary>
        public static TimingDisplay TimingDisplayOf(int seat) => Own(seat)?.TimingDisplay ?? Device.play.TimingDisplay;

        /// <summary>Whether the judgment counter shows beside a seat's lane.</summary>
        public static bool JudgeCounterOf(int seat) => Own(seat)?.JudgeCounter ?? Device.play.judgeCounter;

        /// <summary>Whether a seat's paused or finished practice attempt shows its timing.</summary>
        public static bool PracticeTimingReviewOf(int seat) => Own(seat)?.PracticeTimingReview ?? Device.play.practiceTimingReview;

        /// <summary>The interface language a seat's player wants. GameLanguages says whose the screen is in.</summary>
        public static string InterfaceLanguageOf(int seat) => Own(seat)?.InterfaceLanguage ?? Device.general.Language;

        /// <summary>What a seat's player wants song titles in: one of GeneralSettings.SongLanguages.</summary>
        public static string SongLanguageOf(int seat) => Own(seat)?.SongLanguage ?? Device.general.SongLanguage;

        /// <summary>What a seat's player wants the small second titles in: one of GeneralSettings.SongSecondLanguages.</summary>
        public static string SongSecondLanguageOf(int seat) => Own(seat)?.SongSecondLanguage ?? Device.general.SongSecondLanguage;

        /// <summary>The 演奏オプション a seat's player starts every song with: a copy, オート off.</summary>
        public static PlayOptions PlayOptionsOf(int seat) => (Own(seat)?.PlayOptions ?? Device.play.DefaultOptions).Normalized();

        /// <summary>Puts a seat's options for the song at hand back to its player's defaults.</summary>
        public static void ResetOptions(int seat) => PlayOptions.ForSeat(seat).CopyFrom(PlayOptionsOf(seat));

        /// <summary>The same for both seats.</summary>
        public static void ResetOptions() { ResetOptions(0); ResetOptions(1); }

        /// <summary>Whether a song is being played: its options are its own until it is left.</summary>
        static bool InPlay => IsPlay(SceneSwitcher.CurrentScene);

        static bool IsPlay(string scene) => SceneSwitcher.IsPlayScene(scene) || scene == SceneSwitcher.DanPlayScene;

        /// <summary>A seat's account, or what the site says of it, is another.</summary>
        static void SeatChanged(int seat)
        {
            if (!InPlay) ResetOptions(seat);
        }

        /// <summary>
        /// The device's settings are `settings` instead of `previous`: other default options are every
        /// seat's new start. SettingManager says so.
        /// </summary>
        internal static void DeviceChanged(GameSettings previous, GameSettings settings)
        {
            if (previous != null && previous.play.DefaultOptions.SameDefaults(settings.play.DefaultOptions)) return;
            if (!InPlay) ResetOptions();
        }

        /// <summary>A song was played since the options were last put back.</summary>
        static bool played;

        /// <summary>
        /// A new SceneSwitcher is a new run of the game: no song of it has been played. Without this
        /// a play under a switcher that is gone (one test's, before the next) would put the options
        /// back at the next run's first menu.
        /// </summary>
        internal static void NewRun() => played = false;

        /// <summary>Scenes between a play and the menu it returns to: the song's options still hold there (a result offers another go).</summary>
        static bool IsBetween(string scene) => scene == SceneSwitcher.SongLoadingScene || scene == SceneSwitcher.ResultScene
            || scene == SceneSwitcher.DanResultScene || scene == SceneSwitcher.RpgResultScene;

        /// <summary>
        /// The game is back at a menu after a play: the next song starts afresh. Another go at the
        /// same song, by way of the loading scene too, keeps its options.
        /// </summary>
        static void SceneChanged(object sender, (string NewScene, string OldScene) scenes)
        {
            if (IsPlay(scenes.NewScene)) { played = true; return; }
            if (IsBetween(scenes.NewScene)) return;
            if (!played) return;
            played = false;
            ResetOptions();
        }
    }
}

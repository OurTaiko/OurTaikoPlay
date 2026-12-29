using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The three languages the screen is in now: the interface's (L10n's locale), the song titles'
    /// and the small second titles'. A screen has one of each, so they are the leading player's
    /// (SceneSwitcher.Lead: 1P, or a lone 2P), from their account or else the device
    /// (PlayerDefaults). On Entry nobody has joined yet: there they are the device's.
    ///
    /// Screens read their texts once, so the languages only change where the screen does: under the
    /// closed cover of a scene switch (SceneSwitcher), and when the device's own are changed, after
    /// which the settings overlay reloads the scene. A player who signs in, or whose settings the
    /// site answers late, has theirs from the next scene on.
    /// </summary>
    public static class GameLanguages
    {
        static (string Interface, string Song, string SongSecond)? current;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => current = null;

        /// <summary>All three, to tell whether any of them changed. Before the settings load they are the defaults, and not kept.</summary>
        public static (string Interface, string Song, string SongSecond) Current
        {
            get
            {
                if (current.HasValue) return current.Value;
                var device = Of(-1);
                if (SettingManager.Instance != null) current = device;
                return device;
            }
        }

        /// <summary>The interface's language: en, ja or zh (GeneralSettings.Languages).</summary>
        public static string Interface => Current.Interface;

        /// <summary>What song titles and subtitles are in: a language, or GeneralSettings.OriginalTitles.</summary>
        public static string Song => Current.Song;

        /// <summary>What the small title beside a song's title is in: as Song, or GeneralSettings.NoSecondTitle.</summary>
        public static string SongSecond => Current.SongSecond;

        /// <summary>The languages of a seat's player; -1 is nobody's, the device's.</summary>
        static (string, string, string) Of(int seat)
        {
            string language = PlayerDefaults.InterfaceLanguageOf(seat), song = PlayerDefaults.SongLanguageOf(seat);
            return (language, song == GeneralSettings.InterfaceLanguage ? language : song, PlayerDefaults.SongSecondLanguageOf(seat));
        }

        /// <summary>Takes the languages for `scene`; SceneSwitcher says so while its cover is closed over the switch to it.</summary>
        internal static void EnterScene(string scene)
        {
            var switcher = SceneSwitcher.Instance;
            current = Of(switcher == null || scene == SceneSwitcher.EntryScene ? -1 : switcher.Lead.Index());
            L10n.SetLanguage(Interface);
        }

        /// <summary>The device's settings are `settings` instead of `previous`. SettingManager says so.</summary>
        internal static void DeviceChanged(GameSettings previous, GameSettings settings)
        {
            if (current.HasValue && previous != null && previous.general.SameLanguages(settings.general)) return;
            EnterScene(SceneSwitcher.CurrentScene);
        }

        /// <summary>A new SceneSwitcher is a new run of the game: nobody has joined it.</summary>
        internal static void NewRun() => EnterScene(SceneSwitcher.EntryScene);
    }
}

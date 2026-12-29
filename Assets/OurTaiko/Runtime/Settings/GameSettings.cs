using System;
using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The global settings saved as settings.json, one section per type of the settings menu.
    /// Missing fields keep their defaults, so older files load after new settings are added.
    /// </summary>
    [Serializable]
    public sealed class GameSettings
    {
        public GeneralSettings general = new GeneralSettings();
        public PlaySettings play = new PlaySettings();
        public DisplaySettings display = new DisplaySettings();
        public AudioOptions audio = new AudioOptions();
        public AccountSettings accounts = new AccountSettings();
        public StatisticsSettings statistics = new StatisticsSettings();

        public GameSettings Clone() => FromJson(ToJson());
        public string ToJson() => JsonUtility.ToJson(this, true);

        /// <summary>
        /// The settings of a settings.json text (empty: the defaults), with every missing section
        /// filled in and the values this game does not know replaced by the ones it uses for them.
        /// </summary>
        public static GameSettings FromJson(string json)
        {
            var settings = new GameSettings();
            if (!string.IsNullOrWhiteSpace(json)) JsonUtility.FromJsonOverwrite(json, settings);
            settings.general ??= new GeneralSettings();
            settings.general.songLibraryPaths ??= Array.Empty<string>();
            settings.general.hiddenSettingsPages ??= new List<string>();
            settings.general.serverLine = settings.general.ServerLine;
            settings.general.keyboard ??= new KeyboardBindings();
            settings.general.keyboard.Normalize();
            settings.play ??= new PlaySettings();
            settings.play.timingDisplay = settings.play.TimingDisplay;
            settings.play.drumPadLayout = settings.play.DrumPadLayout;
            settings.play.drumPadSizePercent = settings.play.DrumPadSizePercent;
            settings.play.defaultOptions = settings.play.DefaultOptions;
            settings.display ??= new DisplaySettings();
            settings.audio ??= new AudioOptions();
            settings.audio.volume ??= new SoundVolumes();
            settings.audio.backend = settings.audio.Backend;
            settings.audio.clock = settings.audio.Clock;
            settings.accounts ??= new AccountSettings();
            settings.statistics ??= new StatisticsSettings();
            settings.statistics.scoreTableCourses = settings.statistics.ScoreTableCourses;
            settings.statistics.scoreTableScope = settings.statistics.ScoreTableScope;
            return settings;
        }

        /// <summary>
        /// Whether a settings.json text has the play section's default options: a file written
        /// before they were a setting does not (SettingManager takes them from options.json then).
        /// </summary>
        public static bool HasDefaultOptions(string json)
        {
            try { return Newtonsoft.Json.Linq.JObject.Parse(json)["play"]?["defaultOptions"] is Newtonsoft.Json.Linq.JObject; }
            catch (Newtonsoft.Json.JsonException) { return false; }
        }
    }

    public static class GameSettingsCalibration
    {
        /// <summary>
        /// A result's offset recommendation applied to the whole settings file: save gets a copy of
        /// current with only the play section changed (TimingCalibration.TryApply).
        /// </summary>
        public static bool TryApply(this TimingCalibration calibration, GameSettings current, bool audio, Action<GameSettings> save)
            => calibration.TryApply(current.play, audio, play =>
            {
                var updated = current.Clone();
                updated.play = play;
                save(updated);
            });
    }

    /// <summary>
    /// Which of the site's addresses the game asks (Online.SiteLines). Saved by number: new ones go
    /// at the end.
    /// </summary>
    public enum ServerLine { Automatic, Origin, MainlandChina }

    [Serializable]
    public sealed class GeneralSettings
    {
        public static readonly string[] Languages = { "en", "ja", "zh" };
        /// <summary>Each language's own name, the same in every language.</summary>
        public static readonly string[] LanguageNames = { "English", "日本語", "简体中文" };
        /// <summary>
        /// The interface's language on this device. Empty follows the system (SystemLanguage). Saves
        /// from before interface localization may hold zh_tw or ko. What the screen is in now, which a
        /// player's account may decide, is GameLanguages; the same for the two below.
        /// </summary>
        public string language = "";
        /// <summary>songLanguage: the interface's language, whichever that is.</summary>
        public const string InterfaceLanguage = "interface";
        /// <summary>songLanguage and songSecondLanguage: the original title (TITLE). The key SongInfo.Titles has it under.</summary>
        public const string OriginalTitles = "origin";
        /// <summary>songSecondLanguage: no small title.</summary>
        public const string NoSecondTitle = "off";
        /// <summary>The choices of songLanguage and songSecondLanguage, by the names the site has for them too.</summary>
        public static readonly string[] SongLanguages = { InterfaceLanguage, OriginalTitles, "en", "ja", "zh" },
            SongSecondLanguages = { OriginalTitles, "en", "ja", "zh", NoSecondTitle };
        /// <summary>What song titles and subtitles are in on this device: one of SongLanguages.</summary>
        public string songLanguage = InterfaceLanguage;
        /// <summary>What the small title beside a song's title is in on this device: one of SongSecondLanguages.</summary>
        public string songSecondLanguage = OriginalTitles;
        /// <summary>The choices in use: an unknown value in settings.json is the default.</summary>
        public string SongLanguage => Array.IndexOf(SongLanguages, songLanguage) >= 0 ? songLanguage : InterfaceLanguage;
        public string SongSecondLanguage => Array.IndexOf(SongSecondLanguages, songSecondLanguage) >= 0 ? songSecondLanguage : OriginalTitles;
        /// <summary>Whether the three languages in use are the same as other's.</summary>
        public bool SameLanguages(GeneralSettings other)
            => Language == other.Language && SongLanguage == other.SongLanguage && SongSecondLanguage == other.SongSecondLanguage;
        /// <summary>
        /// The skin pack in use: the name of its folder in the Skins folder (SkinLibrary). Empty is
        /// the game's own art. Read when the game starts.
        /// </summary>
        public string skin = "";
        /// <summary>
        /// File-only option. Additional folders alongside the always-included default Songs
        /// folder. Each custom folder must be an absolute path on the current platform.
        /// </summary>
        public string[] songLibraryPaths = Array.Empty<string>();
        /// <summary>The server line the player wants; Automatic goes by where the site says they are.</summary>
        public ServerLine serverLine = ServerLine.Automatic;
        /// <summary>The choice in use: an unknown value in settings.json is Automatic.</summary>
        public ServerLine ServerLine => Enum.IsDefined(typeof(ServerLine), serverLine) ? serverLine : ServerLine.Automatic;
        /// <summary>Stable page IDs. An empty list (including older saves) shows every category.</summary>
        public List<string> hiddenSettingsPages = new List<string>();
        public KeyboardBindings keyboard = new KeyboardBindings();
        /// <summary>
        /// Entry has the board of remote two-player play, which is not announced yet. No row shows it: the
        /// settings overlay's SecretCode turns it on and off, and a click on Entry's stars pill turns it on
        /// (EntryScene.ShowUnannounced).
        /// </summary>
        public bool remoteTwoPlayer;
        /// <summary>The same of world mode, by another SecretCode and the same click.</summary>
        public bool worldMode;
        /// <summary>The player has read what the others in world mode see of them.</summary>
        public bool worldTold;
        /// <summary>
        /// The language in use: the saved one, zh for an older save's zh_tw and en for its ko, else
        /// the system's.
        /// </summary>
        public string Language => Array.IndexOf(Languages, language) >= 0 ? language
            : language == "zh_tw" ? "zh"
            : language == "ko" ? "en"
            : SystemLanguage();

        /// <summary>
        /// The language of a player who has not picked one: the system's (Chinese of either script is
        /// 简体中文), or English.
        /// </summary>
        public static string SystemLanguage()
        {
            switch (UnityEngine.Application.systemLanguage)
            {
                case UnityEngine.SystemLanguage.Chinese:
                case UnityEngine.SystemLanguage.ChineseSimplified:
                case UnityEngine.SystemLanguage.ChineseTraditional:
                    return "zh";
                case UnityEngine.SystemLanguage.Japanese:
                    return "ja";
                default:
                    return "en";
            }
        }
        public static readonly LogLevel[] LogLevels = { OurTaiko.LogLevel.Debug, OurTaiko.LogLevel.Info, OurTaiko.LogLevel.Warning, OurTaiko.LogLevel.Error };
        /// <summary>The least severe messages the log keeps; empty (or unknown) is Log.DefaultLevel.</summary>
        public string logLevel = "";
        /// <summary>Logs every key event, drum press and judgment (InputLog), to find lost hits. Off by default.</summary>
        public bool inputLog;
        public LogLevel LogLevel
        {
            get
            {
                LogLevel level = Log.Parse(logLevel, Log.DefaultLevel);
                return Array.IndexOf(LogLevels, level) >= 0 ? level : Log.DefaultLevel;
            }
        }
    }

    /// <summary>
    /// What older versions kept of each player's OurTaiko account: the username typed on the
    /// settings page, and before 2026-10-21 the password too. Nothing writes them now (players
    /// sign in on the login panel and the sign-in lives in account.dat, OnlineManager.Accounts);
    /// a password still found here signs in once, its account is saved, and it is erased.
    /// </summary>
    [Serializable]
    public sealed class AccountSettings
    {
        public string p1Username = "", p1Password = "";
        public string p2Username = "", p2Password = "";
    }

    /// <summary>
    /// What this device counts when it shows statistics, for a player whose account does not say
    /// (the Display page's score table group).
    /// </summary>
    [Serializable]
    public sealed class StatisticsSettings
    {
        /// <summary>The courses song select's score table counts a folder's bests on.</summary>
        public ScoreTallyCourses scoreTableCourses = ScoreTallyCourses.OniAndUra;
        /// <summary>The choice in use: an unknown value in settings.json is Oni and Ura together.</summary>
        public ScoreTallyCourses ScoreTableCourses
            => Enum.IsDefined(typeof(ScoreTallyCourses), scoreTableCourses) ? scoreTableCourses : ScoreTallyCourses.OniAndUra;
        /// <summary>What song select's score table counts: the folder the player is in, or every song.</summary>
        public ScoreTallyScope scoreTableScope = ScoreTallyScope.Folder;
        /// <summary>The choice in use: an unknown value in settings.json is the folder the player is in.</summary>
        public ScoreTallyScope ScoreTableScope
            => Enum.IsDefined(typeof(ScoreTallyScope), scoreTableScope) ? scoreTableScope : ScoreTallyScope.Folder;
    }

    [Serializable]
    public sealed class DisplaySettings
    {
        public const int Unlimited = -1;
        public static readonly int[] FrameRates = { 120, 60, Unlimited };
        const int MobileDisplayLimit = 1000;

        /// <summary>Application.targetFrameRate: 120, 60 or Unlimited (-1).</summary>
        public int targetFrameRate = 120;
        /// <summary>
        /// Wait for every display refresh (vSyncCount 1). On desktop the refresh rate then replaces
        /// targetFrameRate; mobile platforms ignore vSyncCount and always use targetFrameRate.
        /// </summary>
        public bool vSync;
        /// <summary>The frame rate counter (FpsCounter) in the corner of Entry, song select, play and the results.</summary>
        public bool fpsCounter = true;
        /// <summary>The 3D Don (YataiDON's Chara3D) above the lane, in song select, Entry and the results.</summary>
        public bool chara3D = true;
        /// <summary>
        /// Play the chart's background movie (BGMOVIE) behind the lanes, and download it for online
        /// charts. While it plays the stage art is hidden and the lanes' backgrounds are drawn at
        /// movieLaneOpacity percent (OpenTaiko's BGAlpha, 100 of 255). 段位道場 shows none.
        /// </summary>
        public bool backgroundMovie = true;
        public const int MovieLaneOpacityDefault = 40, MovieLaneOpacityStep = 5;
        public int movieLaneOpacity = MovieLaneOpacityDefault;
        public float MovieLaneAlpha => Mathf.Clamp(movieLaneOpacity, 0, 100) / 100f;
        /// <summary>
        /// Show the chart's background picture (BGIMAGE) in place of the stage's headers and scene,
        /// and download it for online charts. A background movie that plays covers it; 段位道場 shows
        /// none. The pause menu turns it and backgroundMovie on or off for one song (PlayRequest).
        /// </summary>
        public bool backgroundImage = true;
        /// <summary>Show the lyric files a local chart names (LYRICS) over the play screen.</summary>
        public bool lyrics = true;
        /// <summary>
        /// The desktop window (DisplayWindow): windowed at windowWidth × windowHeight, or fullscreen
        /// at the display's resolution. Phones ignore them.
        /// </summary>
        public WindowMode windowMode = WindowMode.Windowed;
        public int windowWidth = 1920, windowHeight = 1080;
        /// <summary>World mode's hall is drawn at 30 frames a second and a little coarser; its own menu has it.</summary>
        public bool worldSaver;

        /// <summary>The mode in use: an unknown mode in settings.json is a window.</summary>
        public WindowMode WindowMode => Enum.IsDefined(typeof(WindowMode), windowMode) ? windowMode : WindowMode.Windowed;
        public Vector2Int WindowSize => new(windowWidth, windowHeight);

        /// <summary>Applies these settings to the running player; render every frame (no frame skipping).</summary>
        public void Apply()
        {
            DisplayWindow.Apply(WindowMode, WindowSize);
            QualitySettings.vSyncCount = !Application.isMobilePlatform && vSync ? 1 : 0;
            UnityEngine.Rendering.OnDemandRendering.renderFrameInterval = 1;
            // Android gives a game 60 Hz until it asks for more, and the game then draws at the
            // rate of the display mode it asked for; on iOS Unlimited is the screen's fastest rate.
            // See DisplayRefreshRate.
            Application.targetFrameRate = DisplayRefreshRate.Request(targetFrameRate == Unlimited ? 0 : TargetFrameRate, TargetFrameRate);
        }

        /// <summary>
        /// The frame rate in use.
        /// An unknown value in settings.json falls back to the 120 FPS default. On mobile -1 means
        /// the platform default (30 or 60), so when the platform cannot say how fast its display is,
        /// Unlimited asks for more than any display refreshes.
        /// </summary>
        public int TargetFrameRate
        {
            get
            {
                if (Array.IndexOf(FrameRates, targetFrameRate) < 0) return FrameRates[0];
                if (targetFrameRate == Unlimited && Application.isMobilePlatform) return MobileDisplayLimit;
                return targetFrameRate;
            }
        }
    }
}

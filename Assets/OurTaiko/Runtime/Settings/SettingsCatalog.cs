using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// How a settings row shows and edits its value. Toggle flips in place; Choice (a few short
    /// options) and Number/Slider are adjusted in the row; List opens the side sheet; Keys opens a
    /// sheet of binding actions; Action runs.
    /// </summary>
    public enum SettingKind { Toggle, Choice, List, Number, Slider, Keys, Action }

    /// <summary>
    /// One row of the settings overlay. Toggle, Choice, List, Number and Slider rows read and write an
    /// integer (a toggle is 0/1, a choice or list is the option's index).
    /// </summary>
    public sealed class SettingRow
    {
        public string Id { get; }
        public SettingKind Kind { get; }
        public string Label { get; }
        /// <summary>What the row says while it is focused; a personal row ends on a line about the account.</summary>
        public string Description => IsPersonal ? description + "\n" + SettingsCatalog.PersonalNote() : description;
        readonly string description;
        /// <summary>
        /// An account can carry this setting (Online.PlayerGameSettings): the row is this device's
        /// default for it, and a signed-in player's own setting takes its place.
        /// </summary>
        public bool IsPersonal { get; private set; }
        /// <summary>The device settings are applied when the overlay closes.</summary>
        public bool AppliesOnClose { get; private set; }
        public IReadOnlyList<string> Options { get; private set; } = Array.Empty<string>();
        /// <summary>One line under each option in the list sheet; empty when the options explain themselves.</summary>
        public IReadOnlyList<string> OptionNotes { get; private set; } = Array.Empty<string>();
        public int Minimum { get; private set; } = int.MinValue;
        public int Maximum { get; private set; } = int.MaxValue;
        public int Step { get; private set; } = 1;
        public int Default { get; private set; }
        public InputKey Key { get; private set; }
        public string ActionId { get; private set; }
        public string ActionLabel { get; private set; }
        /// <summary>An action row's progress ("Working…", who is signed in); set by the overlay.</summary>
        public string Status { get; set; } = "";
        /// <summary>The sound group a change of this row previews (the drum and voice volumes); null for none.</summary>
        public AudioGroup? Preview { get; private set; }
        Func<GameSettings, int> get;
        Action<GameSettings, int> set;
        Func<int, string> format;

        SettingRow(string id, SettingKind kind, string label, string description)
        {
            Id = id; Kind = kind; Label = label; this.description = description;
        }

        public bool IsAdjustable => Kind == SettingKind.Choice || Kind == SettingKind.Number || Kind == SettingKind.Slider;
        public bool HasValue => Kind <= SettingKind.Slider;

        public int Get(GameSettings settings) => get(settings);
        public void Set(GameSettings settings, int value) => set(settings, Clamp(value));
        public int Clamp(int value) => Math.Max(Minimum, Math.Min(Maximum, value));
        /// <summary>A step of `delta` from value; choices stop at either end like the numbers.</summary>
        public int Move(int value, int delta) => Clamp((int)Math.Max(int.MinValue, Math.Min(int.MaxValue, (long)value + (long)delta * Step)));
        public string Format(int value) => Kind switch
        {
            SettingKind.Toggle => SettingsCatalog.T(value != 0 ? "value.on" : "value.off"),
            SettingKind.Choice or SettingKind.List => value >= 0 && value < Options.Count ? Options[value] : "",
            _ => format != null ? format(value) : value.ToString(),
        };

        /// <summary>The value as the row shows it.</summary>
        public string Display(GameSettings settings) => Kind switch
        {
            SettingKind.Keys => settings.general.keyboard.Get(Key).Count == 0 ? SettingsCatalog.T("value.unbound") : string.Join("  ", settings.general.keyboard.Get(Key)),
            SettingKind.Action => Status,
            _ => Format(Get(settings)),
        };

        /// <summary>The footer line for the focused row.</summary>
        public string Hint => Kind switch
        {
            SettingKind.Number or SettingKind.Slider => SettingsCatalog.T("hint.number", Format(Default), stepText ?? Step.ToString()),
            SettingKind.Keys => SettingsCatalog.T("hint.keys"),
            _ => "",
        };
        string stepText;

        public static SettingRow Toggle(string id, string label, string description, Func<GameSettings, bool> get, Action<GameSettings, bool> set)
            => new SettingRow(id, SettingKind.Toggle, label, description)
                { get = s => get(s) ? 1 : 0, set = (s, v) => set(s, v != 0), Minimum = 0, Maximum = 1 };

        public static SettingRow Choice(string id, string label, string description, IReadOnlyList<string> options,
            Func<GameSettings, int> get, Action<GameSettings, int> set, bool list = false, IReadOnlyList<string> notes = null)
            => new SettingRow(id, list ? SettingKind.List : SettingKind.Choice, label, description)
                { Options = options, OptionNotes = notes ?? Array.Empty<string>(), get = s => Math.Max(0, get(s)), set = set, Minimum = 0, Maximum = options.Count - 1 };

        public static SettingRow Number(string id, string label, string description, int defaultValue, int step,
            Func<GameSettings, int> get, Action<GameSettings, int> set, Func<int, string> format,
            int minimum = int.MinValue, int maximum = int.MaxValue, bool slider = false, string stepText = null)
        {
            if (step <= 0) throw new ArgumentOutOfRangeException(nameof(step));
            return new SettingRow(id, slider ? SettingKind.Slider : SettingKind.Number, label, description)
                { Default = defaultValue, Step = step, get = get, set = set, format = format, Minimum = minimum, Maximum = maximum, stepText = stepText };
        }

        public static SettingRow Keys(InputKey key) => new SettingRow("key-" + key, SettingKind.Keys, KeyboardBindings.Label(key),
            SettingsCatalog.T("keys.desc")) { Key = key };

        public static SettingRow Action(string id, string label, string description, string actionLabel)
            => new SettingRow(id, SettingKind.Action, label, description) { ActionId = id, ActionLabel = actionLabel };

        public SettingRow Personal() { IsPersonal = true; return this; }
        public SettingRow OnClose() { AppliesOnClose = true; return this; }
        public SettingRow Previews(AudioGroup group) { Preview = group; return this; }
    }

    /// <summary>A picture drawn under a group's rows, showing what they set or, for Storage, what the files take.</summary>
    public enum SettingDiagram { None, JudgeWindow, Storage }

    /// <summary>
    /// What a page says in the box over its rows, which the overlay fills in: the audio engine's
    /// output (the current device, pending changes).
    /// </summary>
    public enum SettingBanner { None, AudioOutput }

    public sealed class SettingGroup
    {
        public string Title { get; }
        public IReadOnlyList<SettingRow> Rows { get; }
        public SettingDiagram Diagram { get; set; }
        public SettingGroup(string title, params SettingRow[] rows) { Title = title; Rows = rows; }
    }

    /// <summary>
    /// A category of the rail. Its groups are rebuilt from the settings, since some rows depend on
    /// others (the output backend chooses which device rows exist).
    /// </summary>
    public sealed class SettingPage
    {
        public string Id { get; }
        /// <summary>Read again on every use, so a page follows a change of language.</summary>
        public string Title => title();
        public string Subtitle => subtitle();
        /// <summary>The box over the page's rows; None for a page without one.</summary>
        public SettingBanner Banner { get; }
        public IReadOnlyList<SettingGroup> Groups { get; private set; } = Array.Empty<SettingGroup>();
        public IReadOnlyList<SettingRow> Rows { get; private set; } = Array.Empty<SettingRow>();
        readonly Func<GameSettings, IReadOnlyList<SettingGroup>> build;
        readonly Func<string> title, subtitle;

        public SettingPage(string id, string title, string subtitle, Func<GameSettings, IReadOnlyList<SettingGroup>> build, SettingBanner banner = SettingBanner.None)
            : this(id, () => title, () => subtitle, build, banner) { }

        public SettingPage(string id, Func<string> title, Func<string> subtitle, Func<GameSettings, IReadOnlyList<SettingGroup>> build, SettingBanner banner = SettingBanner.None)
        {
            Id = id; this.title = title; this.subtitle = subtitle; Banner = banner; this.build = build;
            Refresh(new GameSettings());
        }

        /// <summary>
        /// Rebuilds every row from the settings (a description can depend on another row's value);
        /// the status of a row whose id is unchanged survives. Rows are therefore found by Id, never
        /// by reference, across a refresh.
        /// </summary>
        public void Refresh(GameSettings settings)
        {
            var old = Rows.ToDictionary(r => r.Id);
            Groups = build(settings);
            Rows = Groups.SelectMany(g => g.Rows).ToArray();
            foreach (var row in Rows)
                if (old.TryGetValue(row.Id, out var was)) row.Status = was.Status;
        }

        /// <summary>The group a row (its index in Rows) is in; -1 past the last row.</summary>
        public int GroupOf(int row)
        {
            for (int g = 0, first = 0; g < Groups.Count; first += Groups[g].Rows.Count, g++)
                if (row < first + Groups[g].Rows.Count) return g;
            return -1;
        }
    }

    /// <summary>The rows of the settings overlay, page by page.</summary>
    public static class SettingsCatalog
    {
        public const string RefreshSongList = "refresh-song-list", RefreshLogin = "refresh-login", ClearCache = "clear-cache";
        /// <summary>Followed by the seat: sign-out-0 is 1P's.</summary>
        public const string SignOut = "sign-out-";

        /// <summary>The overlay's text: Assets/OurTaiko/Localization/Strings/Settings.csv.</summary>
        public const string Table = "Settings";
        internal static string T(string key) => L10n.Get(Table, key);
        internal static string T(string key, params object[] args) => L10n.Format(Table, key, args);

        static string Signed(int ms) => (ms > 0 ? "+" : "") + ms + " ms";

        /// <summary>The id of the last page, which shows and hides the categories on the rail.</summary>
        internal const string Sidebar = "sidebar";

        /// <summary>The id of the page of what the game's files take (GameStorage), which the overlay measures when it is shown.</summary>
        public const string Storage = "storage";

        /// <summary>Every page for a platform: the categories, then the Sidebar page.</summary>
        public static IReadOnlyList<SettingPage> Pages(SoundPlatform platform)
        {
            var categories = Categories(platform);
            var sidebar = new SettingPage(Sidebar, () => T("sidebar.title"), () => T("sidebar.subtitle"), _ => new[]
            {
                new SettingGroup(T("sidebar.categories"), categories.Select(page =>
                    SettingRow.Toggle("show-" + page.Id, page.Title, page.Subtitle,
                        s => !s.general.hiddenSettingsPages.Contains(page.Id),
                        (s, show) =>
                        {
                            s.general.hiddenSettingsPages.RemoveAll(id => id == page.Id);
                            if (!show) s.general.hiddenSettingsPages.Add(page.Id);
                        })).ToArray()),
            });
            return categories.Append(sidebar).ToArray();
        }

        static SettingPage[] Categories(SoundPlatform platform) => new[]
        {
            new SettingPage("general", () => T("general.title"), () => T("general.subtitle"), _ => new[]
            {
                // Each language is named in itself. The whole screen follows one player (GameLanguages).
                new SettingGroup(T("general.group.language"),
                    SettingRow.Choice("language", T("general.language"), T("general.languageDesc"),
                        GeneralSettings.LanguageNames,
                        s => Array.IndexOf(GeneralSettings.Languages, s.general.Language),
                        (s, i) => s.general.language = GeneralSettings.Languages[i], list: true).Personal(),
                    SettingRow.Choice("song-language", T("general.songLanguage"), T("general.songLanguageDesc"),
                        GeneralSettings.SongLanguages.Select(SongLanguageName).ToArray(),
                        s => Array.IndexOf(GeneralSettings.SongLanguages, s.general.SongLanguage),
                        (s, i) => s.general.songLanguage = GeneralSettings.SongLanguages[i], list: true).Personal(),
                    SettingRow.Choice("song-second-language", T("general.songSecondLanguage"), T("general.songSecondLanguageDesc"),
                        GeneralSettings.SongSecondLanguages.Select(SongLanguageName).ToArray(),
                        s => Array.IndexOf(GeneralSettings.SongSecondLanguages, s.general.SongSecondLanguage),
                        (s, i) => s.general.songSecondLanguage = GeneralSettings.SongSecondLanguages[i], list: true).Personal()),
                new SettingGroup(T("general.group.diagnostics"),
                    SettingRow.Choice("log-level", T("general.logLevel"), T("general.logLevelDesc"),
                        GeneralSettings.LogLevels.Select(l => l.ToString()).ToArray(),
                        s => Array.IndexOf(GeneralSettings.LogLevels, s.general.LogLevel),
                        (s, i) => s.general.logLevel = GeneralSettings.LogLevels[i].ToString(), list: true,
                        notes: new[] { T("general.logLevelNote.debug"), T("general.logLevelNote.info"), T("general.logLevelNote.warning"), T("general.logLevelNote.error") }),
                    SettingRow.Toggle("input-log", T("general.inputLog"), T("general.inputLogDesc"),
                        s => s.general.inputLog, (s, on) => s.general.inputLog = on)),
                new SettingGroup(T("general.group.skin"), SkinRow()),
            }),
            new SettingPage("controls", () => T("controls.title"), () => T("controls.subtitle"), _ => new[]
            {
                new SettingGroup(T("controls.group.p1Drum"), Seat(0)),
                new SettingGroup(T("controls.group.p2Drum"), Seat(1)),
                new SettingGroup(T("controls.group.menus"), KeyboardBindings.SettingsOrder.Where(k => !k.IsDrum()).Select(SettingRow.Keys).ToArray()),
            }),
            new SettingPage("play", () => T("play.title"), () => T("play.subtitle"), settings => new[]
            {
                new SettingGroup(T("play.group.timing"), Timing(settings)) { Diagram = SettingDiagram.JudgeWindow },
                new SettingGroup(T("play.group.input"),
                    SettingRow.Number("input-delay", T("play.inputDelay"), T("play.inputDelayDesc"),
                        PlaySettings.InputDelayDefaultMs, PlaySettings.OffsetStepMs, s => s.play.inputDelayMs, (s, v) => s.play.inputDelayMs = v,
                        v => v == 0 ? T("value.off") : v + " ms", 0, PlaySettings.InputDelayMaxMs, stepText: "1 ms")),
                new SettingGroup(T("play.group.touch"),
                    SettingRow.Toggle("drum-pad", T("play.drumPad"), T("play.drumPadDesc"),
                        s => s.play.singlePlayerDrumPad, (s, on) => s.play.singlePlayerDrumPad = on),
                    SettingRow.Choice("drum-pad-layout", T("play.drumPadLayout"), T("play.drumPadLayoutDesc"),
                        DrumPadLayoutNames(), s => (int)s.play.DrumPadLayout, (s, i) => s.play.drumPadLayout = (DrumPadLayout)i),
                    SettingRow.Number("drum-pad-size", T("play.drumPadSize"), T("play.drumPadSizeDesc"),
                        PlaySettings.DrumPadSizeDefault, PlaySettings.DrumPadSizeStep,
                        s => s.play.DrumPadSizePercent, (s, v) => s.play.drumPadSizePercent = v, v => v + "%",
                        PlaySettings.DrumPadSizeMin, PlaySettings.DrumPadSizeMax, slider: true, stepText: PlaySettings.DrumPadSizeStep + "%")),
                // What shows beside the lane: each lane follows the player at its seat (PlayerDefaults).
                new SettingGroup(T("play.group.hitFeedback"),
                    SettingRow.Choice("timing-display", T("play.timingDisplay"), T("play.timingDisplayDesc"),
                        TimingDisplayNames(), s => (int)s.play.TimingDisplay, (s, i) => s.play.timingDisplay = (TimingDisplay)i).Personal(),
                    SettingRow.Toggle("judge-counter", T("play.judgeCounter"), T("play.judgeCounterDesc"),
                        s => s.play.judgeCounter, (s, on) => s.play.judgeCounter = on).Personal()),
                new SettingGroup(T("play.group.defaultOptions"), DefaultOptions()),
                new SettingGroup(T("play.group.practice"),
                    SettingRow.Toggle("practice-timing-review", T("play.practiceReview"), T("play.practiceReviewDesc"),
                        s => s.play.practiceTimingReview, (s, on) => s.play.practiceTimingReview = on).Personal()),
            }),
            new SettingPage("display", () => T("display.title"), () => T("display.subtitle"), s => Display(platform, s.display)),
            new SettingPage("sound", () => T("sound.title"), () => T("sound.subtitle"), s => Sound(platform, s.audio.Backend, s.audio.linuxAlsaDevice), SettingBanner.AudioOutput),
            new SettingPage("accounts", () => T("accounts.title"), () => T("accounts.subtitle"), _ => new[]
            {
                new SettingGroup("1P", Account(0)),
                new SettingGroup("2P", Account(1)),
                new SettingGroup(T("accounts.group.servers"),
                    SettingRow.Choice("server-line", T("accounts.serverLine"),
                        T("accounts.serverLineDesc", ServerLineNames()[(int)Online.SiteLines.Current]), ServerLineNames(),
                        s => (int)s.general.ServerLine, (s, i) => s.general.serverLine = (ServerLine)i, list: true),
                    SettingRow.Action(RefreshSongList, T("accounts.refreshSongList"), T("accounts.refreshSongListDesc"), T("accounts.refresh")),
                    SettingRow.Action(RefreshLogin, T("accounts.refreshLogin"), T("accounts.refreshLoginDesc"), T("accounts.refresh"))),
            }),
            new SettingPage(Storage, () => T("storage.title"), () => T("storage.subtitle"), _ => new[]
            {
                new SettingGroup(T("storage.group.usage")) { Diagram = SettingDiagram.Storage },
                new SettingGroup(T("storage.group.cache"),
                    SettingRow.Action(ClearCache, T("storage.clear"), T("storage.clearDesc"), T("storage.clearButton"))),
            }),
        };

        /// <summary>
        /// The line under every personal row's description: the account's own setting comes first. It
        /// is changed on the website (the game only reads it).
        /// </summary>
        public static string PersonalNote() => T("row.personalNote");

        /// <summary>The server lines, in ServerLine order.</summary>
        public static string[] ServerLineNames() => new[]
        {
            T("accounts.serverLine.automatic"), T("accounts.serverLine.origin"), T("accounts.serverLine.mainlandChina"),
        };

        /// <summary>One of GeneralSettings.SongLanguages or SongSecondLanguages as its row names it.</summary>
        static string SongLanguageName(string choice) => choice switch
        {
            GeneralSettings.InterfaceLanguage => T("general.songLanguage.interface"),
            GeneralSettings.OriginalTitles => T("general.songLanguage.origin"),
            GeneralSettings.NoSecondTitle => T("general.songSecondLanguage.off"),
            _ => GeneralSettings.LanguageNames[Array.IndexOf(GeneralSettings.Languages, choice)],
        };

        /// <summary>The score table's choices, in ScoreTallyCourses order.</summary>
        public static string[] ScoreTableCourseNames() => new[]
        {
            T("display.scoreTableCourses.oniAndUra"),
            L10n.Get("Common", "difficulty.easy"), L10n.Get("Common", "difficulty.normal"), L10n.Get("Common", "difficulty.hard"),
            L10n.Get("Common", "difficulty.oni"), L10n.Get("Common", "difficulty.ura"),
        };

        /// <summary>What the score table counts, in ScoreTallyScope order.</summary>
        public static string[] ScoreTableScopeNames() => new[] { T("display.scoreTableScope.folder"), T("display.scoreTableScope.all") };

        static IReadOnlyList<SettingGroup> Display(SoundPlatform platform, DisplaySettings display)
        {
            var groups = new List<SettingGroup>();
            groups.Add(new SettingGroup(T("display.group.rendering"), Rendering(platform).ToArray()));
            if (IsDesktop(platform)) groups.Add(new SettingGroup(T("display.group.window"), Window(platform, display).ToArray()));
            groups.Add(new SettingGroup(T("display.group.background"),
                SettingRow.Toggle("movie", T("display.movie"), T("display.movieDesc"),
                    s => s.display.backgroundMovie, (s, on) => s.display.backgroundMovie = on),
                SettingRow.Number("lane-opacity", T("display.laneOpacity"), T("display.laneOpacityDesc"),
                    DisplaySettings.MovieLaneOpacityDefault, DisplaySettings.MovieLaneOpacityStep,
                    s => s.display.movieLaneOpacity, (s, v) => s.display.movieLaneOpacity = v, v => v + "%", 0, 100, slider: true, stepText: DisplaySettings.MovieLaneOpacityStep + "%"),
                SettingRow.Toggle("picture", T("display.picture"), T("display.pictureDesc"),
                    s => s.display.backgroundImage, (s, on) => s.display.backgroundImage = on)));
            groups.Add(new SettingGroup(T("display.group.lyrics"),
                SettingRow.Toggle("lyrics", T("display.lyrics"), T("display.lyricsDesc"),
                    s => s.display.lyrics, (s, on) => s.display.lyrics = on)));
            groups.Add(new SettingGroup(T("display.group.scoreTable"),
                SettingRow.Choice("score-table-courses", T("display.scoreTableCourses"), T("display.scoreTableCoursesDesc"),
                    ScoreTableCourseNames(), s => (int)s.statistics.ScoreTableCourses,
                    (s, i) => s.statistics.scoreTableCourses = (ScoreTallyCourses)i, list: true).Personal(),
                SettingRow.Choice("score-table-scope", T("display.scoreTableScope"), T("display.scoreTableScopeDesc"),
                    ScoreTableScopeNames(), s => (int)s.statistics.ScoreTableScope,
                    (s, i) => s.statistics.scoreTableScope = (ScoreTallyScope)i).Personal()));
            return groups;
        }

        static bool IsDesktop(SoundPlatform platform) => platform != SoundPlatform.Android && platform != SoundPlatform.IOS;

        /// <summary>
        /// The window's mode, and its size while it is a window: the sizes that fit this display.
        /// Exclusive fullscreen is offered on Windows only (DisplayWindow).
        /// </summary>
        static IEnumerable<SettingRow> Window(SoundPlatform platform, DisplaySettings display)
        {
            bool windows = platform == SoundPlatform.Windows;
            var modes = windows
                ? new[] { WindowMode.Windowed, WindowMode.Fullscreen, WindowMode.ExclusiveFullscreen }
                : new[] { WindowMode.Windowed, WindowMode.Fullscreen };
            yield return SettingRow.Choice("window-mode", T("display.windowMode"), T(windows ? "display.windowModeDesc.windows" : "display.windowModeDesc"),
                modes.Select(mode => T(mode switch
                {
                    WindowMode.Fullscreen => "display.fullscreen",
                    WindowMode.ExclusiveFullscreen => "display.exclusiveFullscreen",
                    _ => "display.windowed",
                })).ToArray(),
                s => Array.IndexOf(modes, DisplayWindow.Supported(s.display.WindowMode, windows)),
                (s, i) => s.display.windowMode = modes[i]);
            if (display.WindowMode != WindowMode.Windowed) yield break;
            var sizes = DisplayWindow.Available;
            yield return SettingRow.Choice("window-size", T("display.windowSize"), T("display.windowSizeDesc"),
                sizes.Select(size => size.x + " × " + size.y).ToArray(),
                s => IndexOf(sizes, DisplayWindow.Fit(s.display.WindowSize, sizes)),
                (s, i) => { s.display.windowWidth = sizes[i].x; s.display.windowHeight = sizes[i].y; }, list: true);
        }

        static int IndexOf(IReadOnlyList<Vector2Int> sizes, Vector2Int size)
        {
            for (int i = 0; i < sizes.Count; i++) if (sizes[i] == size) return i;
            return 0;
        }

        static IEnumerable<SettingRow> Rendering(SoundPlatform platform)
        {
            yield return SettingRow.Choice("frame-rate", T("display.frameRate"), T("display.frameRateDesc"),
                new[] { "120", "60", T("display.unlimited") },
                s => Array.IndexOf(DisplaySettings.FrameRates, s.display.targetFrameRate),
                (s, i) => s.display.targetFrameRate = DisplaySettings.FrameRates[i]);
            // Phones ignore vSyncCount; they always wait for the display.
            if (IsDesktop(platform))
                yield return SettingRow.Toggle("vsync", T("display.vsync"), T("display.vsyncDesc"),
                    s => s.display.vSync, (s, on) => s.display.vSync = on);
            yield return SettingRow.Toggle("fps-counter", T("display.fpsCounter"), T("display.fpsCounterDesc"),
                s => s.display.fpsCounter, (s, on) => s.display.fpsCounter = on);
            yield return SettingRow.Toggle("chara-3d", T("display.chara3D"), T("display.chara3DDesc"),
                s => s.display.chara3D, (s, on) => s.display.chara3D = on);
        }

        /// <summary>The speeds the 演奏オプション panel steps through (PlayOptions.StepSpeed), slowest first.</summary>
        public static readonly int[] DefaultSpeeds = Enumerable.Range(PlayOptions.MinSpeed, 20).Append(30).Append(40).ToArray();

        /// <summary>
        /// The 演奏オプション every song starts with on this device (PlaySettings.defaultOptions), named
        /// as on the option panel. オート is not among them: it is never kept.
        /// </summary>
        static SettingRow[] DefaultOptions()
        {
            string speed = Menu("options.speed"), vanish = Menu("options.vanish"), inverse = Menu("options.inverse"),
                random = Menu("options.random"), sound = Menu("options.drumSound");
            var sounds = HitSoundNames();
            return new[]
            {
                SettingRow.Choice("default-speed", speed, T("play.defaultOptionDesc", speed),
                    DefaultSpeeds.Select(v => (v / 10.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).ToArray(),
                    s => Array.FindLastIndex(DefaultSpeeds, v => v <= s.play.DefaultOptions.speed),
                    (s, i) => s.play.defaultOptions.speed = DefaultSpeeds[i], list: true).Personal(),
                SettingRow.Toggle("default-vanish", vanish, T("play.defaultOptionDesc", vanish),
                    s => s.play.DefaultOptions.display, (s, on) => s.play.defaultOptions.display = on).Personal(),
                SettingRow.Toggle("default-inverse", inverse, T("play.defaultOptionDesc", inverse),
                    s => s.play.DefaultOptions.inverse, (s, on) => s.play.defaultOptions.inverse = on).Personal(),
                SettingRow.Choice("default-random", random, T("play.defaultOptionDesc", random),
                    new[] { T("value.off"), Menu("options.random.whimsical"), Menu("options.random.messy") },
                    s => (int)s.play.DefaultOptions.random, (s, i) => s.play.defaultOptions.random = (RandomMode)i).Personal(),
                // The last choice is 無音; a set this game has no name for shows as the first.
                SettingRow.Choice("default-drum-sound", sound, T("play.defaultOptionDesc", sound), sounds,
                    s => s.play.DefaultOptions.neiro == PlayOptions.Mute ? sounds.Length - 1 : Math.Min(s.play.DefaultOptions.neiro, sounds.Length - 2),
                    (s, i) => s.play.defaultOptions.neiro = i == sounds.Length - 1 ? PlayOptions.Mute : i, list: true).Personal(),
            };
        }

        static string Menu(string key) => L10n.Get("Menu", key);

        /// <summary>The 音色 sets the Menu table names (options.neiro.0 onwards), then 無音.</summary>
        static string[] HitSoundNames()
        {
            var names = new List<string>();
            while (L10n.Has("Menu", "options.neiro." + names.Count)) names.Add(Menu("options.neiro." + names.Count));
            names.Add(Menu("options.mute"));
            return names.ToArray();
        }

        /// <summary>The touch drum layouts' names in the selected language, in DrumPadLayout order.</summary>
        public static string[] DrumPadLayoutNames() => new[] { T("play.drumPadLayout.centre"), T("play.drumPadLayout.sides") };
        /// <summary>TimingDisplays.Names in the selected language, in TimingDisplay order.</summary>
        public static string[] TimingDisplayNames() => new[] { T("play.timingDisplay.goodAndOk"), L10n.Get("Common", "judge.ok"), T("value.off") };

        /// <summary>
        /// Offset A, Offset B and the judgment windows, which the diagram under them draws. The three
        /// window rows exist only while the custom windows are on.
        /// </summary>
        static SettingRow[] Timing(GameSettings settings)
        {
            var rows = new List<SettingRow>
            {
                SettingRow.Number("audio-offset", T("play.audioOffset"), T("play.audioOffsetDesc"),
                    PlaySettings.OffsetDefaultMs, PlaySettings.OffsetStepMs, s => s.play.audioOffsetMs, (s, v) => s.play.audioOffsetMs = v, Signed, stepText: "1 ms"),
                SettingRow.Toggle("auto-offset", T("play.autoOffset"), T("play.autoOffsetDesc"),
                    s => s.play.autoOffset, (s, on) => s.play.autoOffset = on),
                SettingRow.Number("judge-offset", T("play.judgeOffset"), T("play.judgeOffsetDesc"),
                    PlaySettings.OffsetDefaultMs, PlaySettings.OffsetStepMs, s => s.play.judgeOffsetMs, (s, v) => s.play.judgeOffsetMs = v, Signed, stepText: "1 ms"),
                SettingRow.Toggle(JudgeCustom, T("play.judgeCustom"), T("play.judgeCustomDesc"),
                    s => s.play.customJudgeWindow, (s, on) => s.play.customJudgeWindow = on),
            };
            if (settings.play.customJudgeWindow)
                for (int window = 0; window < 3; window++)
                {
                    int w = window;
                    string name = L10n.Get("Common", JudgeNames[w]);
                    rows.Add(SettingRow.Number(JudgeRows[w], T("play.judgeWindow", name),
                        T("play.judgeWindowDesc", name, T(JudgeOrder[w])),
                        PlaySettings.StandardJudgeMs[w], 1, s => s.play.JudgeMs(w), (s, v) => s.play.SetJudgeMs(w, v),
                        v => v + " ms", PlaySettings.JudgeWindowMinMs, PlaySettings.JudgeWindowMaxMs, stepText: "1 ms"));
                }
            return rows.ToArray();
        }

        public const string JudgeCustom = "judge-custom";
        public static readonly string[] JudgeRows = { "judge-good", "judge-ok", "judge-bad" };
        /// <summary>
        /// Common's judgment names; JudgeOrder below is this table's line on how each window moves
        /// the others.
        /// </summary>
        static readonly string[] JudgeNames = { "judge.good", "judge.ok", "judge.bad" };
        static readonly string[] JudgeOrder = { "play.judgeOrder.good", "play.judgeOrder.ok", "play.judgeOrder.bad" };

        static SettingRow[] Seat(int seat) => KeyboardBindings.SettingsOrder.Where(k => k.IsDrum() && k.Seat() == seat).Select(SettingRow.Keys).ToArray();

        /// <summary>
        /// A seat's rows on the accounts page: its sign-out.
        /// A player signs in when they join (LoginPanel); here a seat's account is signed out, which
        /// also takes it off this device.
        /// </summary>
        static SettingRow[] Account(int seat)
        {
            string player = (seat + 1) + "P";
            return new[] { SettingRow.Action(SignOut + seat, T("accounts.signOut"), T("accounts.signOutDesc", player), T("accounts.signOut")) };
        }

        /// <summary>A volume slider: 0 to 200% in steps of 5, stored as a factor (1 is 100%).</summary>
        /// <summary>
        /// The skin pack: the game's own art first, then the packs in the player's folder by name.
        /// A saved pack that is no longer there shows as the game's own, which is what is drawn.
        /// </summary>
        static SettingRow SkinRow()
        {
            var packs = SkinLibrary.Packs();
            var names = new[] { T("general.skinBuiltIn") }.Concat(packs.Select(pack => pack.Name)).ToArray();
            return SettingRow.Choice("skin", T("general.skin"), T("general.skinDesc"), names,
                s => 1 + packs.ToList().FindIndex(pack => pack.Id == s.general.skin),
                (s, i) => s.general.skin = i == 0 ? "" : packs[i - 1].Id, list: true);
        }

        static SettingRow Volume(string id, string label, string description, Func<SoundVolumes, float> get, Action<SoundVolumes, float> set)
            => SettingRow.Number(id, label, T("sound.volumeDesc", description), 100, 5,
                s => Mathf.Clamp(Mathf.RoundToInt(get(s.audio.volume) * 100 / 5f) * 5, 0, 200), (s, v) => set(s.audio.volume, v / 100f),
                v => v + "%", 0, 200, slider: true, stepText: "5%");

        /// <summary>
        /// A number row of the audio device settings, kept within min and max and applied when the
        /// overlay closes.
        /// </summary>
        static SettingRow Device(string id, string label, string description, int defaultValue, int min, int max, int step,
            Func<AudioOptions, int> get, Action<AudioOptions, int> set, Func<int, string> format, string unit = "")
            => SettingRow.Number(id, label, description, defaultValue, step,
                s => Math.Clamp(get(s.audio), min, max), (s, v) => set(s.audio, Math.Clamp(v, min, max)), format, min, max,
                stepText: (step + " " + unit).TrimEnd()).OnClose();

        /// <summary>Shows a value with its unit; `zero`, when given, is shown for 0.</summary>
        static Func<int, string> Unit(string unit, string zero = null) => v => v == 0 && zero != null ? zero : (v + " " + unit).TrimEnd();

        /// <summary>
        /// A device row for a length of time. Seconds are stored; they are edited in 0.1 ms steps.
        /// </summary>
        static SettingRow Milliseconds(string id, string label, string description, int defaultValue, int min, int max,
            Func<AudioOptions, float> get, Action<AudioOptions, float> set)
            => SettingRow.Number(id, label, description, defaultValue, 1,
                s => Math.Clamp(Mathf.RoundToInt(get(s.audio) * 10000), min, max), (s, v) => set(s.audio, Math.Clamp(v, min, max) / 10000f),
                v => v == 0 ? T("sound.systemDefault") : (v / 10m).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms", min, max,
                stepText: "0.1 ms").OnClose();

        static SettingRow DeviceToggle(string id, string label, string description, Func<AudioOptions, bool> get, Action<AudioOptions, bool> set)
            => SettingRow.Toggle(id, label, description, s => get(s.audio), (s, v) => set(s.audio, v)).OnClose();

        /// <summary>The banner's text for an output that is playing.</summary>
        public static string OutputStatus(AudioBackend backend, string exclusiveDevice, string exclusiveFailure)
            => exclusiveDevice != null ? T("audio.current", T("audio.alsaExclusive", backend, exclusiveDevice))
                : exclusiveFailure != null ? T("audio.current", T("audio.alsaShared", backend, exclusiveFailure))
                : T("audio.current", backend);

        /// <summary>BassSimple's card on Linux. A saved card that is not connected stays selected, and saved.</summary>
        static SettingRow LinuxAlsaDevice(string saved)
        {
            var devices = LinuxAudioDevices.Cached(out string failure);
            bool missing = !string.IsNullOrEmpty(saved) && LinuxAudioDevices.Resolve(devices, saved) == null;
            int first = missing ? 2 : 1;
            var labels = new List<string> { T("value.off") };
            var notes = new List<string> { failure ?? T("sound.alsa.offNote") };
            if (missing)
            {
                labels.Add(T("sound.alsa.missing"));
                notes.Add(T("sound.alsa.missingNote"));
            }
            foreach (var device in devices)
            {
                labels.Add(device.Name);
                notes.Add(T("sound.alsa.reserved", device.Driver));
            }
            return SettingRow.Choice("linux-alsa-device", T("sound.alsa.device"), T("sound.alsa.deviceDesc"), labels, s =>
            {
                if (string.IsNullOrEmpty(s.audio.linuxAlsaDevice)) return 0;
                var device = LinuxAudioDevices.Resolve(devices, s.audio.linuxAlsaDevice);
                for (int i = 0; i < devices.Count; i++) if (devices[i] == device) return i + first;
                return missing ? 1 : 0;
            }, (s, i) => s.audio.linuxAlsaDevice = i == 0 ? "" : i < first ? saved : devices[i - first].Id, list: true, notes: notes).OnClose();
        }

        /// <summary>
        /// The sound page's groups: the volumes, the output rows of the platform and of the backend
        /// in use (Automatic's are those of the backend it stands for here), and the clock.
        /// </summary>
        public static IReadOnlyList<SettingGroup> Sound(SoundPlatform platform, AudioBackend backend, string linuxAlsaDevice = "")
        {
            var backends = platform == SoundPlatform.Windows
                // The cross-platform BassSimple output comes last.
                ? new[] { AudioBackend.Automatic, AudioBackend.BassWASAPI, AudioBackend.BassASIO, AudioBackend.BassSimple }
                : new[] { AudioBackend.Automatic, AudioBackend.BassSimple };
            string Note(AudioBackend b) => b switch
            {
                AudioBackend.Automatic => T(platform == SoundPlatform.Windows ? "sound.backendNote.autoWindows" : "sound.backendNote.autoOther"),
                AudioBackend.BassWASAPI => T("sound.backendNote.wasapi"),
                AudioBackend.BassASIO => T("sound.backendNote.asio"),
                _ => T("sound.backendNote.simple"),
            };
            var volumes = new SettingGroup(T("sound.group.volume"),
                Volume("master-volume", T("sound.master"), T("sound.masterDesc"), v => v.master, (v, n) => v.master = n),
                Volume("bgm-volume", T("sound.bgm"), T("sound.bgmDesc"), v => v.bgm, (v, n) => v.bgm = n),
                Volume("track-volume", T("sound.track"), T("sound.trackDesc"), v => v.track, (v, n) => v.track = n),
                Volume("drum-volume", T("sound.drum"), T("sound.drumDesc"), v => v.drum, (v, n) => v.drum = n).Previews(AudioGroup.Drum),
                Volume("effects-volume", T("sound.effects"), T("sound.effectsDesc"), v => v.effects, (v, n) => v.effects = n),
                Volume("voice-volume", T("sound.voice"), T("sound.voiceDesc"), v => v.voice, (v, n) => v.voice = n).Previews(AudioGroup.Voice),
                SettingRow.Toggle("balance-loudness", T("sound.balance"), T("sound.balanceDesc"),
                    s => s.audio.balanceLoudness, (s, v) => s.audio.balanceLoudness = v));

            var output = new List<SettingRow>
            {
                // The backends keep their names; only Automatic is a word.
                SettingRow.Choice("backend", T("sound.backend"), T("sound.backendDesc"),
                    Array.ConvertAll(backends, b => b == AudioBackend.Automatic ? T("sound.automatic") : b.ToString()),
                    s => Array.IndexOf(backends, s.audio.backend), (s, i) => s.audio.backend = backends[i],
                    list: true, notes: Array.ConvertAll(backends, Note)).OnClose(),
            };
            // A backend this platform does not offer (a Windows settings file opened on a Mac) is shown
            // as Automatic by the row above, and AudioEngine falls back the same way; show its rows.
            if (Array.IndexOf(backends, backend) < 0) backend = AudioBackend.Automatic;
            var selected = backend == AudioBackend.Automatic
                ? (platform == SoundPlatform.Windows ? AudioBackend.BassWASAPI : AudioBackend.BassSimple) : backend;
            if (platform == SoundPlatform.Linux) output.Add(LinuxAlsaDevice(linuxAlsaDevice));
            if (selected == AudioBackend.BassSimple)
            {
                output.Add(Device("device-period", T("sound.devicePeriod"),
                    T(platform == SoundPlatform.Windows ? "sound.devicePeriodDesc.windows" : "sound.devicePeriodDesc.other"),
                    0, 0, 100, 1, a => a.devicePeriodMs, (a, v) => a.devicePeriodMs = v, Unit("ms", T("sound.defaultMs", new AudioOptions().Period(platform))), "ms"));
                output.Add(Device("device-buffer", T("sound.deviceBuffer"),
                    T(platform == SoundPlatform.IOS || platform == SoundPlatform.Desktop ? "sound.deviceBufferDesc.apple" : "sound.deviceBufferDesc.other"),
                    0, 0, 1000, 1, a => a.deviceBufferMs, (a, v) => a.deviceBufferMs = v, Unit("ms", T("sound.default")), "ms"));
                if (platform == SoundPlatform.Android)
                    output.Add(DeviceToggle("android-aaudio", T("sound.aaudio"), T("sound.aaudioDesc"), a => a.androidAAudio, (a, v) => a.androidAAudio = v));
            }
            else if (selected == AudioBackend.BassWASAPI)
            {
                output.Add(DeviceToggle("wasapi-exclusive", T("sound.wasapiExclusive"), T("sound.wasapiExclusiveDesc"), a => a.wasapiExclusive, (a, v) => a.wasapiExclusive = v));
                output.Add(DeviceToggle("wasapi-raw", T("sound.wasapiRaw"), T("sound.wasapiRawDesc"), a => a.wasapiRaw, (a, v) => a.wasapiRaw = v));
                output.Add(DeviceToggle("wasapi-async", T("sound.wasapiAsync"), T("sound.wasapiAsyncDesc"), a => a.wasapiAsync, (a, v) => a.wasapiAsync = v));
                output.Add(Milliseconds("wasapi-buffer", T("sound.wasapiBuffer"), T("sound.wasapiBufferDesc"),
                    60, 50, 5000, a => a.wasapiBufferSeconds, (a, v) => a.wasapiBufferSeconds = v));
                output.Add(Milliseconds("wasapi-period", T("sound.wasapiPeriod"), T("sound.wasapiPeriodDesc"),
                    0, 0, 1000, a => a.wasapiPeriodSeconds, (a, v) => a.wasapiPeriodSeconds = v));
            }
            else if (selected == AudioBackend.BassASIO)
            {
                output.Add(Device("asio-device", T("sound.asioDevice"), T("sound.asioDeviceDesc"),
                    0, 0, int.MaxValue, 1, a => a.asioDevice, (a, v) => a.asioDevice = v, v => v.ToString()));
                output.Add(Device("asio-buffer", T("sound.asioBuffer"), T("sound.asioBufferDesc"),
                    0, 0, 65536, 1, a => a.asioBufferSamples, (a, v) => a.asioBufferSamples = v, Unit(T("sound.samples"), T("sound.driverDefault")), T("sound.samples")));
            }
            output.Add(Device("sample-rate", T("sound.sampleRate"), T(selected == AudioBackend.BassWASAPI ? "sound.sampleRateDesc.wasapi" : "sound.sampleRateDesc.other"),
                44100, 8000, 192000, 100, a => a.Rate, (a, v) => a.sampleRate = v, Unit("Hz"), "Hz"));
            output.Add(Device("stream-update", T("sound.streamUpdate"), T("sound.streamUpdateDesc"),
                100, 5, 100, 1, a => a.updatePeriodMs, (a, v) => a.updatePeriodMs = v, Unit("ms"), "ms"));
            output.Add(Device("stream-buffer", T("sound.streamBuffer"), T("sound.streamBufferDesc"),
                1000, 6, 5000, 1, a => a.playbackBufferMs, (a, v) => a.playbackBufferMs = v, Unit("ms"), "ms"));
            // Not a device setting: it applies at once.
            var clock = SettingRow.Choice("clock", T("sound.clock"), T("sound.clockDesc"),
                new[] { T("sound.automatic"), T("sound.clock.heard"), T("sound.clock.sent") }, s => (int)s.audio.Clock, (s, i) => s.audio.clock = (AudioClock)i,
                list: true, notes: new[]
                {
                    selected == AudioBackend.BassSimple ? T("sound.clockNote.autoHeard") : T("sound.clockNote.autoSent", selected),
                    T("sound.clockNote.heard"),
                    T("sound.clockNote.sent"),
                });
            return new[] { volumes, new SettingGroup(T("sound.group.output"), output.ToArray()), new SettingGroup(T("sound.group.timing"), clock) };
        }
    }

    /// <summary>
    /// The touch drum preview over the settings overlay: the drum as the next play would show it,
    /// there only while the focus is on one of the rows that shape the drum.
    /// </summary>
    public readonly struct DrumPadPreview
    {
        public static readonly string[] Rows = { "drum-pad-layout", "drum-pad-size" };
        public readonly DrumPadLayout Layout;
        public readonly int SizePercent;

        DrumPadPreview(DrumPadLayout layout, int sizePercent) { Layout = layout; SizePercent = sizePercent; }

        public static bool Shows(SettingsNavigator nav)
            => (nav.Zone == SettingsZone.Rows || nav.Zone == SettingsZone.Adjust) && nav.Row != null && Array.IndexOf(Rows, nav.Row.Id) >= 0;

        /// <summary>
        /// The drum the settings give, with the value being adjusted (not kept yet) already applied,
        /// like JudgeDiagramState.
        /// </summary>
        public static DrumPadPreview Previewed(SettingsNavigator nav)
        {
            var layout = nav.Settings.play.DrumPadLayout;
            int size = nav.Settings.play.DrumPadSizePercent;
            if (nav.Zone == SettingsZone.Adjust && nav.Row != null)
            {
                if (nav.Row.Id == "drum-pad-layout") layout = (DrumPadLayout)nav.AdjustValue;
                else if (nav.Row.Id == "drum-pad-size") size = nav.AdjustValue;
            }
            return new DrumPadPreview(layout, size);
        }
    }

    /// <summary>
    /// What the Timing group's diagram draws: the GOOD/OK/BAD half widths around the note in real
    /// ms, shifted by Offset B, on an axis of ±Range ms. Standard shows 鬼's windows.
    /// </summary>
    public readonly struct JudgeDiagramState
    {
        public const double MinimumRange = 150, MaximumRange = 1000, RangeStep = 50;
        public readonly double Good, Ok, Bad, Offset, Range;
        public readonly bool Custom;

        JudgeDiagramState(JudgeWindows windows, double offset, bool custom)
        {
            Good = windows.Good * 1000; Ok = windows.Ok * 1000; Bad = windows.Bad * 1000; Offset = offset; Custom = custom;
            double reach = Math.Abs(offset) + Bad;
            Range = Math.Min(MaximumRange, Math.Max(MinimumRange, Math.Ceiling(reach * 1.1 / RangeStep) * RangeStep));
        }

        public static JudgeDiagramState Of(PlaySettings play) => new JudgeDiagramState(
            play.CustomJudgeWindows ?? JudgeWindows.Standard("Oni"), play.judgeOffsetMs, play.customJudgeWindow);

        /// <summary>
        /// The settings as the next play would use them, with the value being adjusted (not kept yet)
        /// already applied, so the picture follows the arrows before Don keeps the value.
        /// </summary>
        public static JudgeDiagramState Previewed(SettingsNavigator nav)
        {
            var p = nav.Settings.play;
            var play = new PlaySettings
            {
                customJudgeWindow = p.customJudgeWindow, judgeOffsetMs = p.judgeOffsetMs,
                judgeGoodMs = p.judgeGoodMs, judgeOkMs = p.judgeOkMs, judgeBadMs = p.judgeBadMs,
            };
            if (nav.Zone == SettingsZone.Adjust && nav.Row != null)
            {
                int window = Array.IndexOf(SettingsCatalog.JudgeRows, nav.Row.Id);
                if (window >= 0) play.SetJudgeMs(window, nav.AdjustValue);
                else if (nav.Row.Id == "judge-offset") play.judgeOffsetMs = nav.AdjustValue;
            }
            return Of(play);
        }

        /// <summary>Where a time is along the axis: 0 at the axis's early end, 1 at its late end.</summary>
        public float X(double ms) => (float)Math.Max(0, Math.Min(1, (ms + Range) / (2 * Range)));
    }
}

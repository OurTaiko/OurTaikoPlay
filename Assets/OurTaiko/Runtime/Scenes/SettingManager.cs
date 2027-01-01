using System;
using System.IO;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Global settings holder, created before the first scene and kept across loads like
    /// PlayerInfoController. Reads settings.json (GamePaths.Root) once, writes it on every change
    /// and tells listeners through Changed.
    /// </summary>
    public sealed class SettingManager : MonoBehaviour
    {
        public const string FileName = "settings.json";
        public static SettingManager Instance { get; private set; }

        public GameSettings Settings { get; private set; } = new GameSettings();
        /// <summary>null for unsaved settings (tests); otherwise where Settings is read from and written to.</summary>
        public string FilePath { get; private set; }
        /// <summary>Raised with the settings every time they are loaded, set, staged or replaced.</summary>
        public event Action<GameSettings> Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap() => EnsureInstance();

        public static SettingManager EnsureInstance()
        {
            if (Instance != null) return Instance;
            // Also handles entering Play mode with scene/domain reload disabled.
            var existing = FindAnyObjectByType<SettingManager>();
            if (existing != null) { existing.Initialize(); return Instance; }
            new GameObject(nameof(SettingManager)).AddComponent<SettingManager>();
            return Instance;
        }

        void Awake() => Initialize();

        void Initialize()
        {
            if (Instance == this) return;
            if (Instance != null) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            Load(Path.Combine(GamePaths.Root, FileName));
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Reads the settings from `path` and applies them; an unreadable file leaves the defaults.
        /// A missing file is created with the defaults so it can be found and edited.
        /// </summary>
        public void Load(string path)
        {
            FilePath = path;
            var settings = new GameSettings();
            try
            {
                string json = File.Exists(path) ? File.ReadAllText(path) : null;
                if (json != null) settings = GameSettings.FromJson(json);
                // A file from before the default options were a setting (or none at all): the options the
                // games before kept for 1P become this device's default, once.
                bool adopted = (json == null || !GameSettings.HasDefaultOptions(json)) && AdoptLegacyOptions(settings, path);
                if (json == null || adopted || GameSettings.HasOldAccounts(json)) Write(settings);
            }
            catch (Exception error) { Log.Warn("Settings", "Ignoring unreadable settings: " + error.Message); }
            Apply(settings);
        }

        /// <summary>The file beside settings.json in which the games before kept 1P's last 演奏オプション.</summary>
        public const string LegacyOptionsFileName = "options.json";

        /// <summary>
        /// Takes the options of the options.json beside the settings file as the device's default
        /// options; the file itself stays where it is. 2P's (options_2p.json) are not taken: a device
        /// has one default.
        /// </summary>
        /// <returns>Whether there was such a file to take them from.</returns>
        static bool AdoptLegacyOptions(GameSettings settings, string settingsPath)
        {
            var legacy = PlayOptions.ReadLegacy(Path.Combine(Path.GetDirectoryName(settingsPath) ?? "", LegacyOptionsFileName));
            if (legacy == null) return false;
            settings.play.defaultOptions = legacy;
            Log.Info("Settings", "The options of " + LegacyOptionsFileName + " are now this device's default options");
            return true;
        }

        /// <summary>Makes a copy of `settings` the current ones: written to the file, then applied.</summary>
        public void Set(GameSettings settings)
        {
            settings = settings?.Clone() ?? new GameSettings();
            Write(settings);
            Apply(settings);
        }

        /// <summary>
        /// Applies without writing, for a change that is still going on (a slider being dragged):
        /// the caller calls Set once the gesture ends, so the file is not rewritten every frame.
        /// </summary>
        public void Stage(GameSettings settings) => Apply(settings?.Clone() ?? new GameSettings());

        /// <summary>Tests use settings that are never written to the player's file.</summary>
        public void UseUnsaved(GameSettings settings)
        {
            FilePath = null;
            Apply(settings?.Clone() ?? new GameSettings());
        }

        /// <summary>
        /// Makes the settings current: the log level, input log, keyboard bindings, language and the
        /// seats' default options follow them, then Changed is raised.
        /// </summary>
        void Apply(GameSettings settings)
        {
            var previous = Settings;
            Settings = settings;
            if (Log.MinimumLevel != settings.general.LogLevel)
            {
                Log.MinimumLevel = settings.general.LogLevel;
                Log.Info("Log", "Log level: " + Log.MinimumLevel);
            }
            if (InputLog.Enabled != settings.general.inputLog)
            {
                InputLog.Enabled = settings.general.inputLog;
                Log.Info(InputLog.Tag, "Input log " + (InputLog.Enabled ? "on" : "off"));
            }
            Settings.general.keyboard.Apply();
            GameLanguages.DeviceChanged(previous, settings);
            PlayerDefaults.DeviceChanged(previous, settings);
            Changed?.Invoke(Settings);
        }

        /// <summary>Writes the file through a .tmp beside it; nothing for unsaved settings.</summary>
        void Write(GameSettings settings)
        {
            if (string.IsNullOrEmpty(FilePath)) return;
            string directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, settings.ToJson());
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(temporary, FilePath);
        }
    }
}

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
                if (File.Exists(path)) settings = GameSettings.FromJson(File.ReadAllText(path));
                else Write(settings);
            }
            catch (Exception error) { Log.Warn("Settings", "Ignoring unreadable settings: " + error.Message); }
            Apply(settings);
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
        /// Makes the settings current: the log level, input log, keyboard bindings and language
        /// follow them, then Changed is raised.
        /// </summary>
        void Apply(GameSettings settings)
        {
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
            L10n.SetLanguage(settings.general.Language);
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

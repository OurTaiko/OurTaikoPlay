using System;
using System.IO;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Global player-info holder, created before the first scene and kept across loads. It reads
    /// player.json once when initialized and tells every nameplate when the data changes.
    /// </summary>
    public sealed class PlayerInfoController : MonoBehaviour
    {
        public const string FileName = "player.json";
        public static PlayerInfoController Instance { get; private set; }

        public PlayerInfo Info { get; private set; } = new PlayerInfo();
        /// <summary>
        /// 2P's plate: its OurTaiko account's, or the "2P" guest plate. Not saved: it follows the
        /// account signed in on this device.
        /// </summary>
        public PlayerInfo SecondInfo { get; private set; } = PlayerInfo.SecondPlayer;
        public event Action<PlayerInfo> SecondChanged;
        /// <summary>null for unsaved data (tests); otherwise where Info is read from and written to.</summary>
        public string FilePath { get; private set; }
        public event Action<PlayerInfo> Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap() => EnsureInstance();

        public static PlayerInfoController EnsureInstance()
        {
            if (Instance != null) return Instance;
            // Also handles entering Play mode with scene/domain reload disabled.
            var existing = FindAnyObjectByType<PlayerInfoController>();
            if (existing != null) { existing.Initialize(); return Instance; }
            new GameObject(nameof(PlayerInfoController)).AddComponent<PlayerInfoController>();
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
        /// Reads Info from the file at a path, which it is written to from then on. A missing file is
        /// created with the defaults (scores.cpp's seeded player) so it can be edited.
        /// </summary>
        public void Load(string path)
        {
            FilePath = path;
            var info = new PlayerInfo();
            try
            {
                if (File.Exists(path))
                {
                    info = PlayerInfo.ReadSaved(File.ReadAllText(path), out bool reset);
                    if (reset) Write(info);
                }
                else Write(info);
            }
            catch (Exception error) { Log.Warn("Settings", "Ignoring unreadable player info: " + error.Message); }
            Apply(info);
        }

        /// <summary>Reads the file again, e.g. after it was edited while the game runs.</summary>
        public void Reload()
        {
            if (!string.IsNullOrEmpty(FilePath)) Load(FilePath);
        }

        /// <summary>1P's info from now on (a copy; null: the defaults): written to the file and told to the nameplates.</summary>
        public void Set(PlayerInfo info)
        {
            info = info?.Clone() ?? new PlayerInfo();
            Write(info);
            Apply(info);
        }

        /// <summary>Tests use data that is never written to the player's file.</summary>
        public void UseUnsaved(PlayerInfo info)
        {
            FilePath = null;
            Apply(info?.Clone() ?? new PlayerInfo());
        }

        /// <summary>2P's plate from now on (a copy; null: the "2P" guest plate), told to the nameplates.</summary>
        public void SetSecond(PlayerInfo info)
        {
            SecondInfo = info?.Clone() ?? PlayerInfo.SecondPlayer;
            SecondChanged?.Invoke(SecondInfo);
        }

        void Apply(PlayerInfo info)
        {
            Info = info;
            Changed?.Invoke(Info);
        }

        /// <summary>Writes the file by way of a temporary one beside it; nothing for unsaved data.</summary>
        void Write(PlayerInfo info)
        {
            if (string.IsNullOrEmpty(FilePath)) return;
            string directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, info.ToJson());
            if (File.Exists(FilePath)) File.Replace(temporary, FilePath, null);
            else File.Move(temporary, FilePath);
        }
    }
}

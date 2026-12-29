using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Global holder of the local songs (OurTaikoPlayer's tja_path), created before the first scene
    /// and kept across loads like OnlineManager. LocalSongScanner reads the configured roots on a
    /// worker thread; Entry starts a rescan each time it leaves for song select, and the first read waits for it. Each
    /// chart keeps its SongDefinition across rescans, so the selected song survives a refresh.
    /// </summary>
    public sealed class LocalSongLibrary : MonoBehaviour
    {
        public static LocalSongLibrary Instance { get; private set; }
        public static string DefaultRoot => Path.Combine(GamePaths.Root, "Songs");

        public IReadOnlyList<string> Roots => roots;
        /// <summary>
        /// Charts outside box.def folders, by path; then (Folders) the top-level box.def folders, which
        /// hold their own sub-folders. Both wait for a scan in progress.
        /// </summary>
        public IReadOnlyList<SongDefinition> Songs { get { Complete(); return songs; } }
        public IReadOnlyList<SongFolder> Folders { get { Complete(); return folders; } }

        readonly List<SongDefinition> songs = new List<SongDefinition>();
        readonly List<SongFolder> folders = new List<SongFolder>();
        /// <summary>Every folder at every depth and what it was made from, for its name in the interface's language.</summary>
        readonly List<(SongFolder Folder, LocalFolder From)> named = new List<(SongFolder, LocalFolder)>();
        readonly Dictionary<string, SongDefinition> byKey = new Dictionary<string, SongDefinition>();
        Task<LocalSongCatalog> scan;
        bool scanned;
        SettingManager settings;
        string[] configuredPaths, roots;
        string testRoot;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap() => EnsureInstance();

        public static LocalSongLibrary EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<LocalSongLibrary>();
            if (existing != null) { existing.Initialize(); return Instance; }
            new GameObject(nameof(LocalSongLibrary)).AddComponent<LocalSongLibrary>();
            return Instance;
        }

        void Awake() => Initialize();

        void Initialize()
        {
            if (Instance == this) return;
            if (Instance != null) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            settings = SettingManager.EnsureInstance();
            configuredPaths = (string[])settings.Settings.general.songLibraryPaths.Clone();
            roots = SongLibraryPaths.Resolve(configuredPaths, DefaultRoot);
            settings.Changed += SettingsChanged;
            L10n.LanguageChanged += NameFolders;
            // Created up front so players can find where to put their songs.
            try { Directory.CreateDirectory(DefaultRoot); }
            catch (System.Exception error) { Log.Warn("Songs", "Could not create the songs folder: " + error.Message); }
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            L10n.LanguageChanged -= NameFolders;
            if (settings != null) settings.Changed -= SettingsChanged;
            Clear();
            Instance = null;
        }

        void SettingsChanged(GameSettings value)
        {
            if (configuredPaths.SequenceEqual(value.general.songLibraryPaths)) return;
            configuredPaths = (string[])value.general.songLibraryPaths.Clone();
            roots = SongLibraryPaths.Resolve(configuredPaths, DefaultRoot);
            testRoot = null;
            scan = null; scanned = false;
            Clear();
            Refresh();
        }

        /// <summary>Reads another songs folder from the next access on (tests use a temporary copy).</summary>
        public void UseRoot(string root)
        {
            testRoot = root;
            roots = new[] { root };
            scan = null; scanned = false;
            Clear();
        }

        /// <summary>
        /// Starts a rescan in the background; Songs and Folders wait for it. The offline chart
        /// cache is read again alongside, for the servers song select cannot reach.
        /// </summary>
        public void Refresh()
        {
            Online.OnlineManager.Instance?.RescanCache();
            string root = testRoot;
            string[] snapshot = (string[])roots.Clone();
            string defaultRoot = DefaultRoot;
            scan = Task.Run(() =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var catalog = root != null ? LocalSongScanner.Scan(root)
                    : LocalSongScanner.ScanRoots(snapshot, defaultRoot);
                string from = root ?? string.Join(", ", snapshot);
                Log.Info("Songs", $"Scanned {catalog.ChartCount} songs in {catalog.FolderCount} folders from {from} in {watch.ElapsedMilliseconds} ms");
                return catalog;
            });
        }

        /// <summary>
        /// Takes in the scan that is running, waiting for it to end; starts the first one when none has
        /// run. A scan that failed is logged and leaves the lists as they were.
        /// </summary>
        void Complete()
        {
            if (scan == null && !scanned) Refresh();
            if (scan == null) return;
            var task = scan;
            scan = null;
            scanned = true;
            LocalSongCatalog catalog;
            try { catalog = task.Result; }
            catch (System.AggregateException error)
            {
                Log.Warn("Songs", "Could not read the songs folder: " + error.GetBaseException().Message);
                return;
            }
            Apply(catalog);
        }

        /// <summary>Rebuilds Songs and Folders from a scan and frees the songs whose charts are gone.</summary>
        void Apply(LocalSongCatalog catalog)
        {
            var keep = new HashSet<string>();
            songs.Clear(); folders.Clear(); named.Clear();
            foreach (var chart in catalog.Songs) songs.Add(Song(chart, null, keep));
            // OpenTaiko: a song takes its folder's genre when the box.def names one, else its own GENRE.
            SongFolder Folder(LocalFolder from)
            {
                var folder = Made(from);
                named.Add((folder, from));
                return folder;
            }
            SongFolder Made(LocalFolder folder) => new SongFolder
            {
                Key = folder.Key, Genre = Online.OnlineManager.GenreFrame(folder.Genre), ScenePreset = folder.ScenePreset,
                Folders = folder.Folders.Select(Folder).ToArray(),
                Songs = folder.Charts.Select(chart => Song(chart, folder.Genre, keep)).ToArray(),
            };
            folders.AddRange(catalog.Folders.Select(Folder));
            NameFolders();
            foreach (string key in byKey.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                Release(byKey[key]);
                byKey.Remove(key);
            }
        }

        /// <summary>Names the folders in the interface's language, also when it changes.</summary>
        void NameFolders()
        {
            foreach (var (folder, from) in named) folder.Title = from.TitleIn(GameLanguages.Interface);
        }

        /// <summary>
        /// The chart's SongDefinition, the same object as before the rescan when its key was known,
        /// brought up to date with the chart; its key is added to keep. The course is Oni, else the
        /// chart's last.
        /// </summary>
        SongDefinition Song(LocalChart chart, string folderGenre, HashSet<string> keep)
        {
            if (!byKey.TryGetValue(chart.Key, out var song))
            {
                song = ScriptableObject.CreateInstance<SongDefinition>();
                song.name = chart.Key;
                song.hideFlags = HideFlags.DontSave;
                byKey[chart.Key] = song;
            }
            keep.Add(chart.Key);
            if (song.chart == null || song.chart.text != chart.Text)
            {
                if (song.chart != null) Destroy(song.chart);
                song.chart = new TextAsset(chart.Text) { name = chart.Key, hideFlags = HideFlags.DontSave };
            }
            song.audioPath = chart.AudioPath;
            song.moviePath = chart.MoviePath;
            song.jacketPath = chart.JacketPath;
            song.backgroundImagePath = chart.BackgroundImagePath;
            song.lyrics = chart.LyricPaths.Select(LyricSource.FromFile).ToArray();
            song.localChartSha256 = chart.Sha256;
            song.genre = Online.OnlineManager.GenreFrame(string.IsNullOrEmpty(folderGenre) ? chart.Info.Genre : folderGenre);
            var oni = chart.Info.Course(Difficulty.Oni);
            song.course = (oni ?? chart.Info.Courses().Last()).Course;
            return song;
        }

        static void Release(SongDefinition song)
        {
            if (song.chart != null) Destroy(song.chart);
            Destroy(song);
        }

        void Clear()
        {
            foreach (var song in byKey.Values) Release(song);
            byKey.Clear(); songs.Clear(); folders.Clear(); named.Clear();
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;

namespace OurTaiko
{
    /// <summary>
    /// What the game's files are, as the settings' Storage page counts them: the songs downloaded to be
    /// played, the fetched play backdrops, whatever else was downloaded (covers, costumes, nameplate
    /// pictures, listened-to songs), the player's songs folders, and the rest of what is theirs (skins, scores, logs).
    /// </summary>
    public enum StorageKind { OnlineSongs, Stages, Downloads, LocalSongs, Other }

    /// <summary>How much the game's files take, by kind, and how much of it GameStorage.Clear would free.</summary>
    public sealed class StorageUsage
    {
        readonly long[] bytes = new long[Enum.GetValues(typeof(StorageKind)).Length];
        public long this[StorageKind kind] => bytes[(int)kind];
        public long Total => bytes.Sum();
        public long Clearable { get; private set; }

        internal void Add(StorageKind kind, long size, bool clears)
        {
            bytes[(int)kind] += size;
            if (clears) Clearable += size;
        }
    }

    /// <summary>
    /// The files the game keeps on this device: how much they take, and clearing the downloaded ones,
    /// which are downloaded again when they are next needed. Both go by one list (Files), so what is
    /// shown as clearable is what is cleared. Not cleared: what the accounts signed in here wear (their
    /// Dons' files and the nameplate set, named by hash in the cache's two state files), which the
    /// scenes read at any time and a player offline could not get back; and the backdrops' catalog,
    /// which is read once a launch.
    /// </summary>
    public sealed class GameStorage
    {
        readonly string cacheRoot, stages;
        readonly OfflineChartStore charts;
        readonly IReadOnlyList<string> songs, others;

        /// <param name="cacheRoot">The online files' cache (OnlineClient.CacheRoot).</param>
        /// <param name="charts">Which of its files are a downloaded chart's.</param>
        /// <param name="stages">The fetched backdrops (StageLibrary.Downloads).</param>
        /// <param name="songs">The songs folders.</param>
        /// <param name="others">Files and folders of the player's besides.</param>
        public GameStorage(string cacheRoot, OfflineChartStore charts, string stages, IReadOnlyList<string> songs, IReadOnlyList<string> others)
        {
            this.cacheRoot = cacheRoot; this.charts = charts; this.stages = stages; this.songs = songs; this.others = others;
        }

        /// <summary>The storage of the game that is running. Main thread.</summary>
        public static GameStorage Current()
        {
            var client = OnlineManager.EnsureInstance().Client;
            return new GameStorage(client.CacheRoot, client.Offline, StageLibrary.Downloads, LocalSongLibrary.EnsureInstance().Roots.ToArray(), new[]
            {
                SkinLibrary.Folder, StageLibrary.Folder, NameplateItems.Folder, Path.Combine(GamePaths.Root, LogFile.FolderName), GameDatabase.DefaultPath,
            });
        }

        /// <summary>Adds everything up. Reads every folder: not for the main thread.</summary>
        public StorageUsage Measure(CancellationToken cancel = default)
        {
            var usage = new StorageUsage();
            foreach (var (file, kind, clears) in Files())
            {
                cancel.ThrowIfCancellationRequested();
                usage.Add(kind, file.Length, clears);
            }
            return usage;
        }

        /// <summary>
        /// Clears the downloaded files on a worker thread and has whoever remembers them look again.
        /// Call on the main thread, with no play on the screen.
        /// </summary>
        public async Task<(long Freed, int Left)> ClearAsync(CancellationToken cancel = default)
        {
            // An open bundle's file cannot be deleted on Windows.
            StageLibrary.Keep(Array.Empty<(string, string)>());
            try { return await Task.Run(() => Clear(cancel)); }
            finally
            {
                StageDownloads.ForgetFiles();
                NameplateDownloads.AskAgain();
                OnlineManager.Instance?.RescanCache();
            }
        }

        /// <summary>
        /// Deletes the clearable files, until cancelled.
        /// </summary>
        /// <returns>The bytes freed, and how many files could not be deleted (in use, or not ours to delete).</returns>
        public (long Freed, int Left) Clear(CancellationToken cancel = default)
        {
            long freed = 0;
            int left = 0;
            foreach (var (file, _, clears) in Files().ToList())
            {
                if (!clears) continue;
                if (cancel.IsCancellationRequested) break;
                try
                {
                    long size = file.Length;
                    file.Delete();
                    freed += size;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    left++;
                    Log.Warn("Storage", $"Could not delete {file.FullName}: {error.Message}");
                }
            }
            Log.Info("Storage", $"Cleared {ByteSize.Text(freed)} of downloaded files; {left} could not be deleted.");
            return (freed, left);
        }

        IEnumerable<(FileInfo file, StorageKind kind, bool clears)> Files()
        {
            // The songs folders may be one inside another; nothing is counted twice.
            var seen = new HashSet<string>(SongLibraryPaths.Comparer);
            HashSet<string> played = PlayedHashes(), worn = WornHashes();
            foreach (var file in Under(Path.Combine(cacheRoot, "objects"), seen))
                yield return (file, played.Contains(file.Name) ? StorageKind.OnlineSongs : StorageKind.Downloads, !worn.Contains(file.Name) && !IsBeingWritten(file));
            string catalog = Path.Combine(stages, StageLibrary.CatalogFile);
            foreach (var file in Under(stages, seen))
                yield return (file, StorageKind.Stages, !SongLibraryPaths.Comparer.Equals(file.FullName, Path.GetFullPath(catalog)) && !IsBeingWritten(file));
            foreach (string folder in songs)
                foreach (var file in Under(folder, seen)) yield return (file, StorageKind.LocalSongs, false);
            foreach (string path in others)
                foreach (var file in Under(path, seen)) yield return (file, StorageKind.Other, false);
        }

        /// <summary>A download that is just being put in its place (ObjectCache.Store); one an earlier launch left behind is not.</summary>
        static bool IsBeingWritten(FileInfo file) => file.Extension == ".part" && DateTime.UtcNow - file.LastWriteTimeUtc < TimeSpan.FromHours(1);

        /// <summary>The hashes of the files the charts cached for offline play are made of.</summary>
        HashSet<string> PlayedHashes()
        {
            try { return new HashSet<string>(charts.All().SelectMany(c => new[] { c.TjaHash, c.AudioHash, c.MovieHash, c.LyricsHash, c.BgImageHash }).Where(hash => hash != null)); }
            catch (SQLite.SQLiteException error)
            {
                Log.Warn("Storage", "The cached charts cannot be read, so their files are counted among the other downloads: " + error.Message);
                return new HashSet<string>();
            }
        }

        static readonly Regex hash = new Regex("[0-9a-f]{64}");

        /// <summary>The hashes named by what is remembered of the accounts' Dons and by the nameplate set.</summary>
        HashSet<string> WornHashes()
        {
            var worn = new HashSet<string>();
            foreach (string state in new[] { Chara.DonDownloads.StateFile, NameplateDownloads.StateFile })
            {
                string path = Path.Combine(cacheRoot, state);
                if (File.Exists(path)) worn.UnionWith(hash.Matches(File.ReadAllText(path)).Cast<Match>().Select(match => match.Value));
            }
            return worn;
        }

        /// <summary>
        /// The files under a folder, or the file at the path itself; none when there is nothing there.
        /// Links inside are not followed: their files are elsewhere. A folder that cannot be read is left out.
        /// </summary>
        static IEnumerable<FileInfo> Under(string path, HashSet<string> seen)
        {
            var single = new FileInfo(path);
            if (single.Exists)
            {
                if (seen.Add(single.FullName)) yield return single;
                yield break;
            }
            var folders = new Stack<DirectoryInfo>();
            folders.Push(new DirectoryInfo(path));
            while (folders.Count > 0)
            {
                var folder = folders.Pop();
                if (!seen.Add(folder.FullName)) continue;
                FileSystemInfo[] entries;
                try { entries = folder.Exists ? folder.GetFileSystemInfos() : Array.Empty<FileSystemInfo>(); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { continue; }
                foreach (var entry in entries)
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (entry is DirectoryInfo inner) folders.Push(inner);
                    // Gone since the folder was listed: it has no length any more.
                    else if (entry is FileInfo { Exists: true } file && seen.Add(file.FullName)) yield return file;
                }
            }
        }
    }
}

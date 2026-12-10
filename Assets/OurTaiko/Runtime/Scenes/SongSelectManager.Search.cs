using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Online;

namespace OurTaiko
{
    public sealed partial class SongSelectManager
    {
        public bool SearchDialogOpen { get; set; }
        /// <summary>A sound of the search dialog: played only while it is open and input is not blocked.</summary>
        internal void PlaySearchSound(Sound sound)
        {
            if (SearchDialogOpen && !Switcher.IsInputBlocked) Play(sound);
        }
        public bool SearchActive { get; private set; }
        public SongSearchQuery SearchQuery { get; private set; } = new SongSearchQuery();
        public string SearchStatus { get; private set; } = "";
        public int SearchCount => searchSongs.Count;
        public event Action WheelRebuilt;
        public event Action SearchRequested;
        public string SearchFolderTitle => L10n.Get("Menu", "select.searchTitle");
        public string SearchFolderDescription => L10n.Get("Menu", "select.searchDescription");
        /// <summary>
        /// The source folder (its key) the search covers, null for every source; set by the search
        /// board that opened the dialog and kept while the results show.
        /// </summary>
        public string SearchScope { get; private set; }
        string searchScopeTitle, searchHomeKey;
        static WheelItem NewSearchItem() => new WheelItem { Kind = ItemKind.Search };

        /// <summary>A search board names the source it searches, if it is not every source.</summary>
        public string SearchDescription(WheelItem item)
        {
            string scope = item.Folder >= 0 ? folders[item.Folder].Title : SearchActive ? searchScopeTitle : null;
            return scope == null ? SearchFolderDescription : scope + " · " + SearchFolderDescription;
        }

        /// <summary>
        /// A don on a search board asks the view for the search dialog (SearchRequested).
        /// The root board searches every source, one in a source folder only that source; while results
        /// show, the root board searches the same sources again.
        /// </summary>
        void RequestSearch(WheelItem item)
        {
            if (!SearchActive)
            {
                searchHomeKey = OpenFolderKey;
                SearchScope = item.Folder >= 0 ? folders[item.Folder].Key : null;
                searchScopeTitle = item.Folder >= 0 ? folders[item.Folder].Title : null;
            }
            SearchRequested?.Invoke();
        }
        readonly List<SongDefinition> searchSongs = new List<SongDefinition>();

        /// <summary>
        /// Every source is searched here, from memory and at once: the local library by its TJA headers,
        /// a server's songs by the song list it gave (the songs the site's own search covers), and those
        /// of a server out of reach by the offline cache. No server is asked, so a song put up since the
        /// song list was read is found only after the list is read again.
        /// </summary>
        public void Search(SongSearchQuery query)
        {
            var online = OnlineManager.EnsureInstance();
            var library = LocalSongLibrary.EnsureInstance();
            string scope = SearchScope, server = scope != null && scope != LocalKey ? scope.Substring(ServerKey("").Length) : null;
            // Picking for a room, the local songs are not searched either.
            var found = (scope == null || scope == LocalKey) && !Switcher.MultiPick
                ? library.Songs.Concat(library.Folders.SelectMany(f => f.AllSongs())).Distinct().Where(query.MatchesLocal).ToList()
                : new List<SongDefinition>();
            if (scope != LocalKey)
                found.AddRange(online.Songs.Concat(online.OfflineSongs)
                    .Where(s => (server == null || s.onlineChart?.Server == server) && query.MatchesOnline(s.onlineChart)));
            bool NeedsClear(SongDefinition song) => song.onlineChart != null ? online.Client.SearchNeedsClear(song.onlineChart, query)
                : query.Order != SongSearchOrder.Default && song.ReadDisplayInfo().Courses().Where(query.Matches)
                    .Any(c => (SongScores.Get(song, c.Difficulty, query.Seat)?.crown ?? Crown.None) < query.Wanted);
            searchSongs.Clear();
            searchSongs.AddRange(found.Distinct().OrderByDescending(NeedsClear));
            // A server out of reach is named: what shows of it is only what was kept.
            var errors = new List<string>();
            string scopeUrl = server != null ? online.Client.Endpoint(server)?.Config.baseUrl.TrimEnd('/') : null;
            foreach (var config in online.BuiltInServers)
            {
                string url = (config.baseUrl ?? "").TrimEnd('/');
                if (scope == LocalKey || server != null && url != scopeUrl) continue;
                if (!online.Client.Endpoints.Any(e => e.IsConnected && e.Config.baseUrl.TrimEnd('/') == url))
                    errors.Add(L10n.Format("Menu", "select.serverOffline", config.DisplayName));
            }
            SearchStatus = string.Join(" · ", errors);
            SearchQuery = query; SearchActive = true;
            BuildSearchWheel(null);
            WheelRebuilt?.Invoke();
        }

        /// <summary>
        /// The results sit in one closed folder per source, Local first, then the servers in endpoint
        /// order; a single source opens at once. Coming back from a song reopens its folder on it.
        /// </summary>
        void BuildSearchWheel(SongDefinition selected)
        {
            items.Clear(); open.Clear();
            var endpoints = OnlineManager.Instance.Client.Endpoints.Select(e => e.Id).ToList();
            var sources = searchSongs.Where(s => s != null).GroupBy(s => s.onlineChart?.Server)
                .OrderBy(g => g.Key == null ? -1 : endpoints.IndexOf(g.Key) is int i && i >= 0 ? i : endpoints.Count)
                .Select(g => new SongFolder
                {
                    Key = "search:" + (g.Key ?? "local"), Server = g.Key, Songs = g.ToArray(),
                    Title = (g.Key == null ? LocalTitle : OnlineManager.Instance.ServerDisplayName(g.Key)) + " (" + g.Count() + ")",
                }).ToArray();
            folders = sources;
            parents = sources.Select(_ => -1).ToArray();
            int home = selected != null ? Array.FindIndex(folders, f => f.Songs.Contains(selected)) : -1;
            if (home < 0 && folders.Length == 1) home = 0;
            if (home >= 0) open.Add(home);
            Rebuild();
            Focused = 0;
            if (home < 0) return;
            int anchor = AnchorOf(home), found = items.FindIndex(i => i.Song != null && i.Song == selected);
            Focused = found >= 0 ? found : anchor + 1;
            OpenFolderKey = folders[home].Key;
        }

        void ClearSearchState()
        {
            SearchActive = false; SearchDialogOpen = false;
            SearchQuery = new SongSearchQuery(); SearchStatus = ""; searchSongs.Clear();
            SearchScope = searchScopeTitle = searchHomeKey = null;
        }
        /// <summary>Back to the folders open before the search, on the search board that started it.</summary>
        public void ClearSearch()
        {
            string scope = SearchScope, home = searchHomeKey;
            ClearSearchState();
            OpenFolderKey = home;
            var ready = CourseReady;
            Load(hitSoundCount); CourseReady = ready;
            int board = items.FindIndex(i => i.Kind == ItemKind.Search && (scope == null ? i.Folder < 0 : i.Folder >= 0 && folders[i.Folder].Key == scope));
            Focused = board >= 0 ? board : items.FindIndex(i => i.Kind == ItemKind.Search);
            WheelRebuilt?.Invoke();
        }
    }
}

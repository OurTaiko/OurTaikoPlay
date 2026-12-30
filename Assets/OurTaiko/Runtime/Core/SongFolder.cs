using System;
using System.Collections.Generic;
using System.Linq;

namespace OurTaiko
{
    /// <summary>
    /// A song-select folder: a local box.def folder or a server category. Its sub-folders, then its
    /// songs, open inline under it.
    /// </summary>
    public sealed class SongFolder
    {
        public string Key = "", Title = "", ServerName = "";
        /// <summary>The endpoint id of a server folder; null for local folders.</summary>
        public string Server;
        public int Genre;
        /// <summary>
        /// The play backdrop the folder asks for, for the songs opened from it and from the folders
        /// inside it that ask for none: a box.def's #SCENEPRESET, a server category's or playlist's
        /// scenePreset. "" when it names none.
        /// </summary>
        public string ScenePreset = "";
        /// <summary>The box.def folders inside a local folder (OpenTaiko's nested BOX); server folders have none.</summary>
        public SongFolder[] Folders = Array.Empty<SongFolder>();
        public SongDefinition[] Songs = Array.Empty<SongDefinition>();
        /// <summary>A playlist's own picture for the open folder; null without one or until it has loaded.</summary>
        public UnityEngine.Sprite Cover;

        /// <summary>Every song in this folder and the folders inside it, each once: a server files one chart under several categories and playlists.</summary>
        public IEnumerable<SongDefinition> AllSongs() => Songs.Concat(Folders.SelectMany(f => f.AllSongs())).Distinct();

        int? songCount;
        /// <summary>
        /// How many songs AllSongs has. Counted the first time it is asked for, as boards ask every
        /// frame: Songs and Folders do not change once the folder is made.
        /// </summary>
        public int SongCount => songCount ??= AllSongs().Count();
    }
}

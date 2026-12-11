using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OurTaiko
{
    /// <summary>
    /// One skin pack: a folder of the player's with pictures and sounds that take the place of the
    /// game's own, each found by the game's name for it (its key):
    /// <code>
    ///   skin.json                  optional: { "name": …, "author": …, "version": …,
    ///                                          "pictures": { key: key, … }, "sounds": { key: key, … } }
    ///   Graphics/&lt;key>.png         a picture, e.g. Graphics/game/lane/drum.png
    ///   Sounds/&lt;key>.ogg           a sound (or .wav, .mp3), e.g. Sounds/hit_sounds/0/don.ogg
    ///   Graphics.&lt;platform>.bundle  a packed pack's pictures for one platform (Editor.SkinPackBuild)
    /// </code>
    /// What a pack leaves out is the game's own. A picture is taken from its file when the pack has
    /// one, else from the bundle for the platform the game runs on: a pack's maker works with
    /// files, and a pack packed in Unity carries its pictures compressed as the game's own are.
    ///
    /// "pictures" and "sounds" say which of the pack's files stands for a key, by that file's own
    /// key: { "dan_result/background/genre_banner/1": "dan_result/background/genre_banner/0" } draws
    /// the pack's genre_banner/0 where the game draws genre_banner/1, so a picture the game keeps
    /// in several places is in the pack once. A key they do not name is its own file's, and a key
    /// they name is no longer looked for under its own name.
    /// </summary>
    public sealed class SkinPack
    {
        public const string ManifestFile = "skin.json", GraphicsFolder = "Graphics", SoundsFolder = "Sounds", PictureExtension = ".png";
        /// <summary>The sound files a pack may hold, the first found being the one played.</summary>
        public static readonly string[] SoundExtensions = { ".ogg", ".wav", ".mp3" };

        sealed class Manifest
        {
            public string name = "", author = "", version = "";
            public readonly Dictionary<string, string> pictures = new Dictionary<string, string>(), sounds = new Dictionary<string, string>();
        }

        /// <summary>The folder's name: what the settings remember the pack by.</summary>
        public string Id { get; }
        public string Folder { get; }
        /// <summary>The manifest's name, else the folder's.</summary>
        public string Name { get; }
        public string Author { get; }
        public string Version { get; }
        readonly Dictionary<string, string> pictures, sounds;

        SkinPack(string folder, Manifest manifest)
        {
            Folder = folder;
            pictures = manifest.pictures;
            sounds = manifest.sounds;
            Id = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            Name = string.IsNullOrWhiteSpace(manifest.name) ? Id : manifest.name.Trim();
            Author = manifest.author ?? "";
            Version = manifest.version ?? "";
        }

        /// <summary>The pack in `folder`. A manifest that cannot be read is said in the log and the folder's name is used.</summary>
        public static SkinPack Read(string folder)
        {
            var manifest = new Manifest();
            string file = Path.Combine(folder, ManifestFile);
            try
            {
                if (File.Exists(file)) manifest = Parse(JObject.Parse(File.ReadAllText(file)), file);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is JsonException)
            {
                Log.Warn("Skin", $"{file} is not used: {error.Message}");
            }
            return new SkinPack(folder, manifest);
        }

        static Manifest Parse(JObject json, string file)
        {
            var manifest = new Manifest
            {
                name = Text(json["name"]), author = Text(json["author"]), version = Text(json["version"]),
            };
            Map(json["pictures"], manifest.pictures, file);
            Map(json["sounds"], manifest.sounds, file);
            return manifest;
        }

        static string Text(JToken token) =>
            token == null || token.Type == JTokenType.Null || token is JContainer ? "" : token.ToString();

        /// <summary>Reads one table of keys. An entry that is no key of a file in the pack is said in the log and left out.</summary>
        static void Map(JToken token, Dictionary<string, string> map, string file)
        {
            if (!(token is JObject table)) return;
            foreach (var entry in table)
            {
                string source = entry.Value != null && entry.Value.Type == JTokenType.String ? (string)entry.Value : null;
                if (IsKey(entry.Key) && IsKey(source)) map[entry.Key] = source;
                else Log.Warn("Skin", $"{file}: \"{entry.Key}\" is not used: a key is a file's path below the pack's folder, with / between its parts.");
            }
        }

        /// <summary>Whether the text can be a key: a relative path of plain parts, so no entry reaches outside the pack.</summary>
        static bool IsKey(string key)
        {
            if (string.IsNullOrEmpty(key) || key.IndexOf('\\') >= 0 || key.IndexOf(':') >= 0) return false;
            foreach (string part in key.Split('/'))
                if (part.Length == 0 || part == "." || part == "..") return false;
            return true;
        }

        /// <summary>The key of the pack's file that stands for the picture `key`: the key itself unless the manifest names another.</summary>
        public string PictureSource(string key) => pictures.TryGetValue(key, out string source) ? source : key;

        /// <summary>The key of the pack's file that stands for the sound `key`.</summary>
        public string SoundSource(string key) => sounds.TryGetValue(key, out string source) ? source : key;

        /// <summary>The pack's file for the picture `key`; null when it has none.</summary>
        public string Picture(string key)
        {
            string path = Path.Combine(Folder, GraphicsFolder, PictureSource(key) + PictureExtension);
            return File.Exists(path) ? path : null;
        }

        /// <summary>The name of a packed pack's pictures for a platform (StageLibrary.Platform's names).</summary>
        public static string BundleFile(string platform) => GraphicsFolder + "." + platform + ".bundle";

        /// <summary>The pack's bundle of pictures for the platform the game runs on; null when it has none.</summary>
        public string Bundle()
        {
            string platform = StageLibrary.Platform;
            if (platform == null) return null;
            string path = Path.Combine(Folder, BundleFile(platform));
            return File.Exists(path) ? path : null;
        }

        /// <summary>The pack's file for the sound `key`; null when it has none.</summary>
        public string Sound(string key)
        {
            string stem = Path.Combine(Folder, SoundsFolder, SoundSource(key));
            foreach (string extension in SoundExtensions)
                if (File.Exists(stem + extension)) return stem + extension;
            return null;
        }
    }
}

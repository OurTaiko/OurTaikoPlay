using System;
using System.IO;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// One skin pack: a folder of the player's with pictures and sounds that take the place of the
    /// game's own, each found by the game's name for it (its key):
    /// <code>
    ///   skin.json                  optional: { "name": …, "author": …, "version": … }
    ///   Graphics/&lt;key>.png         a picture, e.g. Graphics/game/lane/drum.png
    ///   Sounds/&lt;key>.ogg           a sound (or .wav, .mp3), e.g. Sounds/hit_sounds/0/don.ogg
    ///   Graphics.&lt;platform>.bundle  a packed pack's pictures for one platform (Editor.SkinPackBuild)
    /// </code>
    /// What a pack leaves out is the game's own. A picture is taken from its file when the pack has
    /// one, else from the bundle for the platform the game runs on: a pack's maker works with
    /// files, and a pack packed in Unity carries its pictures compressed as the game's own are.
    /// </summary>
    public sealed class SkinPack
    {
        public const string ManifestFile = "skin.json", GraphicsFolder = "Graphics", SoundsFolder = "Sounds", PictureExtension = ".png";
        /// <summary>The sound files a pack may hold, the first found being the one played.</summary>
        public static readonly string[] SoundExtensions = { ".ogg", ".wav", ".mp3" };

        [Serializable]
        sealed class Manifest { public string name = "", author = "", version = ""; }

        /// <summary>The folder's name: what the settings remember the pack by.</summary>
        public string Id { get; }
        public string Folder { get; }
        /// <summary>The manifest's name, else the folder's.</summary>
        public string Name { get; }
        public string Author { get; }
        public string Version { get; }

        SkinPack(string folder, Manifest manifest)
        {
            Folder = folder;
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
                if (File.Exists(file)) manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(file)) ?? new Manifest();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                Log.Warn("Skin", $"{file} is not used: {error.Message}");
            }
            return new SkinPack(folder, manifest);
        }

        /// <summary>The pack's file for the picture `key`; null when it has none.</summary>
        public string Picture(string key)
        {
            string path = Path.Combine(Folder, GraphicsFolder, key + PictureExtension);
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
            string stem = Path.Combine(Folder, SoundsFolder, key);
            foreach (string extension in SoundExtensions)
                if (File.Exists(stem + extension)) return stem + extension;
            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The player's skin packs, each a folder of the Skins folder beside their songs (SkinPack), and
    /// the one in use: the pack the settings name (general.skin), read once when the game starts.
    /// Another choice is taken up the next time the game starts, since the screens already made
    /// keep the pictures they were made with.
    /// </summary>
    public static class SkinLibrary
    {
        public const string FolderName = "Skins", ReadMeFile = "README.txt";

        static string folder;
        static SkinPack active;
        static bool resolved, prepared;

        /// <summary>Each Play session starts from nothing, as a player's does (the Editor keeps statics between them).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Forget();

        /// <summary>
        /// Reads the choice on the main thread before the first scene: sounds may ask for the pack
        /// from another thread later, and the settings cannot be read there.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap() => _ = Active;

        /// <summary>The player's folder.</summary>
        public static string Folder => folder ??= Path.Combine(GamePaths.Root, FolderName);

        /// <summary>Uses another folder as the player's (tests).</summary>
        public static void UseFolder(string path)
        {
            Forget();
            folder = path;
        }

        /// <summary>Puts a pack in use, or none, whatever the settings say (tests).</summary>
        public static void Use(SkinPack pack)
        {
            Skin.Forget();
            active = pack;
            resolved = true;
        }

        /// <summary>Drops the folder and the pack in use, and every picture made from it.</summary>
        public static void Forget()
        {
            Skin.Forget();
            folder = null;
            active = null;
            resolved = false;
            prepared = false;
        }

        /// <summary>
        /// The pack in use; null for the game's own art. Outside Play mode there is none unless
        /// Use gave one: the settings belong to a running game.
        /// </summary>
        public static SkinPack Active
        {
            get
            {
                if (resolved) return active;
                if (!Application.isPlaying) return null;
                resolved = true;
                active = Find(SettingManager.EnsureInstance().Settings.general.skin);
                if (active != null) Log.Info("Skin", $"Using the skin pack {active.Name} from {active.Folder}");
                return active;
            }
        }

        /// <summary>The player's packs, by folder name. Read from the folder on every call.</summary>
        public static IReadOnlyList<SkinPack> Packs()
        {
            Prepare();
            var packs = new List<SkinPack>();
            try
            {
                if (Directory.Exists(Folder))
                    foreach (string path in Directory.GetDirectories(Folder))
                        if (!Path.GetFileName(path).StartsWith(".", StringComparison.Ordinal)) packs.Add(SkinPack.Read(path));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Log.Warn("Skin", "Could not list the skin packs: " + error.Message);
            }
            packs.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return packs;
        }

        /// <summary>The pack of that folder name; null, said in the log, when the folder is not there.</summary>
        static SkinPack Find(string id)
        {
            Prepare();
            if (string.IsNullOrEmpty(id)) return null;
            // A name only: the settings file must not lead out of the Skins folder.
            if (id != Path.GetFileName(id) || id == "." || id == "..")
            {
                Log.Warn("Skin", $"The skin pack \"{id}\" is not a folder name; the game's own art is used.");
                return null;
            }
            string path = Path.Combine(Folder, id);
            if (Directory.Exists(path)) return SkinPack.Read(path);
            Log.Warn("Skin", $"The skin pack {id} is not in {Folder}; the game's own art is used.");
            return null;
        }

        /// <summary>Makes the player's folder and its README.txt, once, so players find where packs go.</summary>
        static void Prepare()
        {
            if (prepared) return;
            prepared = true;
            try
            {
                Directory.CreateDirectory(Folder);
                string note = Path.Combine(Folder, ReadMeFile);
                if (!File.Exists(note)) File.WriteAllText(note, ReadMe);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Log.Warn("Skin", "Could not prepare the skin folder: " + error.Message);
            }
        }

        /// <summary>The note Prepare leaves in the player's folder.</summary>
        public const string ReadMe =
            "Skin packs of your own.\n\n" +
            "A pack is a folder here, chosen in Settings > General > Skin (it takes effect the next\n" +
            "time the game starts):\n" +
            "  <pack>/skin.json              optional: { \"name\": \"...\", \"author\": \"...\", \"version\": \"...\" }\n" +
            "  <pack>/Graphics/<key>.png     a picture that takes the place of the game's\n" +
            "  <pack>/Sounds/<key>.ogg       a sound that takes the place of the game's (.wav and .mp3 too)\n\n" +
            "A key is the game's own name for the file, such as game/lane/drum for a picture or\n" +
            "hit_sounds/0/don for a sound. Whatever a pack leaves out stays the game's own.\n\n" +
            "A picture must have the same width and height as the one it replaces: the screens are\n" +
            "laid out for those sizes. One of another size is left out and said in the log.\n";
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.U2D;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Packs a skin (a folder laid out as SkinPack is) into a pack a player installs:
    /// <code>
    ///   &lt;output>/skin.json
    ///   &lt;output>/Graphics.&lt;platform>.bundle    every picture, as imported for the platform
    ///   &lt;output>/Sounds/…                      the sound files as they are
    /// </code>
    /// The bundle holds one SkinPicture per picture, named by its key, so the game loads a picture
    /// at a time; the pictures come compressed as the import settings say and in the project's
    /// sprite atlases. A bundle is for one platform and for games built with this version of Unity:
    /// pack again for another, into the same folder.
    ///
    /// The game's own skin (SkinTable.DefaultSkin) is packed where it lies. A skin outside the
    /// project has no import settings of its own: each of its pictures is imported as the game's
    /// picture of the same key is, cut the same way and packed in a copy of the same atlas. A
    /// picture of another size than the game's cannot be cut so and is left out, with a warning.
    /// </summary>
    public static class SkinPackBuild
    {
        const string Scratch = "Assets/OurTaikoSkinBuild";
        const string Work = Scratch + "/Pack";
        const string Staged = Scratch + "/Skin";
        const string StagedAtlases = Scratch + "/Atlases";
        const string BundleName = "graphics";

        [MenuItem("OurTaiko/Skin/Pack The Game's Skin For This Platform…")]
        static void PackMenu() => PackInto(SkinTable.DefaultSkin.TrimEnd('/'));

        [MenuItem("OurTaiko/Skin/Pack A Skin Folder For This Platform…")]
        static void PackFolderMenu()
        {
            string skin = EditorUtility.OpenFolderPanel("The skin to pack (the folder with Graphics and Sounds)", "Skins", "");
            if (!string.IsNullOrEmpty(skin)) PackInto(skin);
        }

        static void PackInto(string skin)
        {
            string folder = EditorUtility.SaveFolderPanel("Pack the skin for " + EditorUserBuildSettings.activeBuildTarget, "", Path.GetFileName(skin));
            if (string.IsNullOrEmpty(folder)) return;
            Debug.Log($"Packed {Build(skin, folder, EditorUserBuildSettings.activeBuildTarget)} pictures into {folder}");
        }

        /// <summary>
        /// Packs a skin from the command line: -skinOutput &lt;folder>, for the platform the Editor
        /// was started for (-buildTarget); -skinSource &lt;folder> for a skin that is not the game's own.
        /// </summary>
        public static void PackBatch()
        {
            string output = Argument("-skinOutput") ?? throw new ArgumentException("-skinOutput <folder> is missing");
            string skin = Argument("-skinSource") ?? SkinTable.DefaultSkin.TrimEnd('/');
            Debug.Log($"Packed {Build(skin, output, EditorUserBuildSettings.activeBuildTarget)} pictures of {skin} into {output}");
        }

        static string Argument(string name)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(arguments, name);
            return at >= 0 && at + 1 < arguments.Length ? arguments[at + 1] : null;
        }

        /// <summary>Packs the skin in the folder `skin`, in the project or outside it, for `target` into `output`.</summary>
        /// <param name="only">Only the pictures of these keys (tests pack a few); null for all of them.</param>
        /// <returns>The number of pictures packed.</returns>
        public static int Build(string skin, string output, BuildTarget target, ICollection<string> only = null)
        {
            string platform = StageBundles.PlatformName(target) ?? throw new InvalidOperationException("The game is not built for " + target);
            skin = skin.Replace('\\', '/').TrimEnd('/');
            bool own = skin.StartsWith("Assets/", StringComparison.Ordinal);
            string graphics = (own ? skin + "/" + SkinPack.GraphicsFolder : Staged) + "/", sounds = skin + "/" + SkinPack.SoundsFolder;
            var assets = new List<string>();
            var keys = new List<string>();
            AssetDatabase.DeleteAsset(Scratch);
            try
            {
                if (!own) Stage(skin + "/" + SkinPack.GraphicsFolder, only);
                var atlases = AssetDatabase.FindAssets("t:SpriteAtlas", new[] { own ? SkinTableBuild.AtlasFolder : StagedAtlases })
                    .Select(guid => AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AssetDatabase.GUIDToAssetPath(guid)))
                    .Where(atlas => atlas != null).ToArray();
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { graphics.TrimEnd('/') }))
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        if (!path.EndsWith(SkinPack.PictureExtension, StringComparison.OrdinalIgnoreCase)) continue;
                        string key = path.Substring(graphics.Length, path.Length - graphics.Length - SkinPack.PictureExtension.Length);
                        if (only != null && !only.Contains(key)) continue;
                        var sprites = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().OrderBy(sprite => sprite.name, StringComparer.Ordinal).ToArray();
                        var picture = ScriptableObject.CreateInstance<SkinPicture>();
                        picture.sprites = sprites;
                        // A packed picture comes in its atlas: naming the picture too would put it in the bundle twice.
                        picture.texture = sprites.Any(sprite => atlases.Any(atlas => atlas.CanBindTo(sprite))) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                        string file = Work + "/" + key + ".asset";
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        AssetDatabase.CreateAsset(picture, file);
                        assets.Add(file);
                        keys.Add(key);
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }
                if (assets.Count == 0) throw new InvalidOperationException("No pictures under " + graphics);
                AssetDatabase.SaveAssets();

                string built = Path.Combine("Temp", "SkinPack", platform);
                if (Directory.Exists(built)) Directory.Delete(built, true);
                Directory.CreateDirectory(built);
                var builds = new[] { new AssetBundleBuild { assetBundleName = BundleName, assetNames = assets.ToArray(), addressableNames = keys.ToArray() } };
                // LZ4 in chunks: the bundle is read where it lies, a picture at a time.
                var manifest = BuildPipeline.BuildAssetBundles(built, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, target);
                if (manifest == null) throw new InvalidOperationException("Building the skin's bundle for " + target + " failed; see the log.");
                Directory.CreateDirectory(output);
                File.Copy(Path.Combine(built, BundleName), Path.Combine(output, SkinPack.BundleFile(platform)), true);
            }
            finally { AssetDatabase.DeleteAsset(Scratch); }

            if (Directory.Exists(sounds))
                foreach (string file in Directory.GetFiles(sounds, "*", SearchOption.AllDirectories))
                {
                    if (Array.IndexOf(SkinPack.SoundExtensions, Path.GetExtension(file).ToLowerInvariant()) < 0) continue;
                    string destination = Path.Combine(output, SkinPack.SoundsFolder, file.Substring(sounds.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(file, destination, true);
                }
            string manifestFile = skin + "/" + SkinPack.ManifestFile;
            if (File.Exists(manifestFile)) File.Copy(manifestFile, Path.Combine(output, SkinPack.ManifestFile), true);
            return assets.Count;
        }

        /// <summary>
        /// Brings the pictures of a skin outside the project into it for the build: each beside a
        /// copy of the import settings of the game's picture of its key, under a GUID of its own,
        /// and the game's atlases copied to hold these pictures in place of the game's.
        /// </summary>
        static void Stage(string source, ICollection<string> only)
        {
            if (!Directory.Exists(source)) throw new DirectoryNotFoundException("No " + SkinPack.GraphicsFolder + " folder in the skin: " + source);
            var staged = new Dictionary<string, string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { SkinTable.ArtRoot.TrimEnd('/') }))
            {
                string game = AssetDatabase.GUIDToAssetPath(guid);
                if (!game.EndsWith(SkinPack.PictureExtension, StringComparison.OrdinalIgnoreCase)) continue;
                string relative = game.Substring(SkinTable.ArtRoot.Length);
                if (only != null && !only.Contains(relative.Substring(0, relative.Length - SkinPack.PictureExtension.Length))) continue;
                string file = source + "/" + relative;
                if (!File.Exists(file)) continue;
                var size = PngSize(file);
                if (size != PngSize(game))
                {
                    Debug.LogWarning($"{relative} is {size.x}x{size.y} in the skin and {PngSize(game).x}x{PngSize(game).y} in the game: it is left out of the bundle");
                    continue;
                }
                string copy = Staged + "/" + relative;
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.Copy(file, copy, true);
                staged[guid] = WriteMetaCopy(game, copy);
            }
            Directory.CreateDirectory(StagedAtlases);
            foreach (string guid in AssetDatabase.FindAssets("t:SpriteAtlas", new[] { SkinTableBuild.AtlasFolder }))
            {
                string atlas = AssetDatabase.GUIDToAssetPath(guid), copy = StagedAtlases + "/" + Path.GetFileName(atlas);
                // An atlas names its pictures by GUID, a line each: the skin's take the game's places.
                var lines = new List<string>();
                foreach (string line in File.ReadAllLines(atlas))
                {
                    var packable = System.Text.RegularExpressions.Regex.Match(line, @"^\s*- \{fileID: \d+, guid: ([0-9a-f]{32}), type: 3\}\s*$");
                    if (!packable.Success) lines.Add(line);
                    else if (staged.TryGetValue(packable.Groups[1].Value, out string fresh)) lines.Add(line.Replace(packable.Groups[1].Value, fresh));
                }
                File.WriteAllLines(copy, lines);
                WriteMetaCopy(atlas, copy);
            }
            AssetDatabase.Refresh();
        }

        /// <summary>Writes `copy`'s .meta as `original`'s under a new GUID, and returns that GUID.</summary>
        static string WriteMetaCopy(string original, string copy)
        {
            string fresh = GUID.Generate().ToString();
            var guid = new System.Text.RegularExpressions.Regex(@"^guid: [0-9a-f]{32}\s*$", System.Text.RegularExpressions.RegexOptions.Multiline);
            File.WriteAllText(copy + ".meta", guid.Replace(File.ReadAllText(original + ".meta"), "guid: " + fresh, 1));
            return fresh;
        }

        /// <summary>The size a PNG file's header gives.</summary>
        static Vector2Int PngSize(string file)
        {
            var head = new byte[24];
            using (var stream = File.OpenRead(file))
                if (stream.Read(head, 0, head.Length) != head.Length) throw new InvalidDataException(file + " is not a PNG");
            return new Vector2Int(head[16] << 24 | head[17] << 16 | head[18] << 8 | head[19], head[20] << 24 | head[21] << 16 | head[22] << 8 | head[23]);
        }
    }
}

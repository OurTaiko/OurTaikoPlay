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
    /// Packs a skin that is in the project (a folder laid out as SkinPack is, imported by Unity:
    /// the game's own is SkinTable.DefaultSkin) into a pack a player installs:
    /// <code>
    ///   &lt;output>/skin.json
    ///   &lt;output>/Graphics.&lt;platform>.bundle    every picture, as imported for the platform
    ///   &lt;output>/Sounds/…                      the sound files as they are
    /// </code>
    /// The bundle holds one SkinPicture per picture, named by its key, so the game loads a picture
    /// at a time; the pictures come compressed as the import settings say and in the project's
    /// sprite atlases. A bundle is for one platform and for games built with this version of Unity:
    /// pack again for another, into the same folder.
    /// </summary>
    public static class SkinPackBuild
    {
        const string Work = "Assets/OurTaikoSkinBuild/Pack";
        const string BundleName = "graphics";

        [MenuItem("OurTaiko/Skin/Pack The Game's Skin For This Platform…")]
        static void PackMenu()
        {
            string folder = EditorUtility.SaveFolderPanel("Pack the game's skin for " + EditorUserBuildSettings.activeBuildTarget, "", "Nijiiro");
            if (string.IsNullOrEmpty(folder)) return;
            Debug.Log($"Packed {Build(SkinTable.DefaultSkin.TrimEnd('/'), folder, EditorUserBuildSettings.activeBuildTarget)} pictures into {folder}");
        }

        /// <summary>
        /// Packs the game's own skin from the command line: -skinOutput &lt;folder>, for the
        /// platform the Editor was started for (-buildTarget).
        /// </summary>
        public static void PackDefaultBatch()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(arguments, "-skinOutput");
            if (at < 0 || at + 1 >= arguments.Length) throw new ArgumentException("-skinOutput <folder> is missing");
            int pictures = Build(SkinTable.DefaultSkin.TrimEnd('/'), arguments[at + 1], EditorUserBuildSettings.activeBuildTarget);
            Debug.Log($"Packed {pictures} pictures into {arguments[at + 1]}");
        }

        /// <summary>Packs the skin in the project folder `skin` for `target` into `output`.</summary>
        /// <param name="only">Only the pictures of these keys (tests pack a few); null for all of them.</param>
        /// <returns>The number of pictures packed.</returns>
        public static int Build(string skin, string output, BuildTarget target, ICollection<string> only = null)
        {
            string platform = StageBundles.PlatformName(target) ?? throw new InvalidOperationException("The game is not built for " + target);
            string graphics = skin + "/" + SkinPack.GraphicsFolder + "/", sounds = skin + "/" + SkinPack.SoundsFolder;
            var atlases = AssetDatabase.FindAssets("t:SpriteAtlas", new[] { SkinTableBuild.AtlasFolder })
                .Select(guid => AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(atlas => atlas != null).ToArray();
            var assets = new List<string>();
            var keys = new List<string>();
            AssetDatabase.DeleteAsset(Work);
            try
            {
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
            finally { AssetDatabase.DeleteAsset("Assets/OurTaikoSkinBuild"); }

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
    }
}

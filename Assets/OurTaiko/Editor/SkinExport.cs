using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Copies the game's own pictures and sounds out as a skin pack (SkinPack): every file under
    /// the Art and Audio folders that a pack can replace, at the place a pack keeps it. The copy is
    /// a pack as it stands, and shows a pack's author every key and the size of every picture.
    /// </summary>
    public static class SkinExport
    {
        [MenuItem("OurTaiko/Skin/Export The Game's Art As A Pack…")]
        static void ExportMenu()
        {
            string folder = EditorUtility.SaveFolderPanel("Export the game's art as a skin pack", "", "Exported");
            if (string.IsNullOrEmpty(folder)) return;
            Debug.Log($"Copied {Export(folder)} files to {folder}");
        }

        /// <summary>Each file a pack can replace, with its place in a pack ("Graphics/game/lane/drum.png").</summary>
        public static IEnumerable<(string asset, string inPack)> Files()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { SkinTable.ArtRoot.TrimEnd('/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith(SkinPack.PictureExtension, StringComparison.OrdinalIgnoreCase))
                    yield return (path, SkinPack.GraphicsFolder + "/" + SkinTable.PictureKey(path) + SkinPack.PictureExtension);
            }
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { SkinTable.AudioRoot.TrimEnd('/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (Array.IndexOf(SkinPack.SoundExtensions, extension) >= 0)
                    yield return (path, SkinPack.SoundsFolder + "/" + SkinTable.SoundKey(path) + extension);
            }
        }

        /// <summary>Copies the files into `folder`, over what is there, with a skin.json when it has none.</summary>
        /// <returns>The number of files copied.</returns>
        public static int Export(string folder)
        {
            int copied = 0;
            foreach (var (asset, inPack) in Files())
            {
                string target = Path.Combine(folder, inPack);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(asset, target, true);
                copied++;
            }
            string manifest = Path.Combine(folder, SkinPack.ManifestFile);
            if (!File.Exists(manifest))
                File.WriteAllText(manifest, "{\n  \"name\": \"" + Path.GetFileName(folder).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\",\n  \"author\": \"\",\n  \"version\": \"1\"\n}\n");
            return copied;
        }
    }
}

using System;
using System.IO;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Maps scene AudioClips to the Resources that hold their original encoded files.
    /// Build-time mapping preserves scene AudioClip references, but BASS receives the original
    /// encoded bytes. Resources also works inside Android APKs without Unity audio decoding.
    /// A sound under the game's Audio folder also has a key, by which the skin pack in use may
    /// give a file of its own in its place.
    /// </summary>
    public sealed class AudioAssetCatalog : ScriptableObject
    {
        [Serializable] public struct Entry
        {
            public AudioClip clip;
            public string resource;
            /// <summary>SkinTable.SoundKey of the clip's file; empty for a clip a pack cannot replace.</summary>
            public string key;
        }
        public Entry[] entries;
        static AudioAssetCatalog catalog;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCatalog() => catalog = null;
        /// <summary>
        /// The encoded file to play for a clip: the skin pack's when it has one of the clip's key,
        /// else the original (the asset's own file in the Editor, the catalog's Resources entry in
        /// a player). Throws when there is no original.
        /// </summary>
        public static byte[] Read(AudioClip clip)
        {
#if UNITY_EDITOR
            string path = UnityEditor.AssetDatabase.GetAssetPath(clip);
            if (!string.IsNullOrEmpty(path)) return Skinned(SkinTable.SoundKey(path)) ?? File.ReadAllBytes(path);
#endif
            if (catalog == null) catalog = Resources.Load<AudioAssetCatalog>("NativeAudioCatalog");
            if (catalog != null)
                foreach (var entry in catalog.entries)
                    if (entry.clip == clip)
                    {
                        var skinned = Skinned(entry.key);
                        if (skinned != null) return skinned;
                        var asset = Resources.Load<TextAsset>(entry.resource);
                        if (asset == null) throw new FileNotFoundException(entry.resource);
                        var bytes = asset.bytes;
                        Resources.UnloadAsset(asset);
                        return bytes;
                    }
            throw new InvalidOperationException("Original audio file is unavailable: " + clip.name);
        }

        /// <summary>The pack's file for the key; null without one, or, said in the log, when it cannot be read.</summary>
        static byte[] Skinned(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            string path = SkinLibrary.Active?.Sound(key);
            if (path == null) return null;
            try { return File.ReadAllBytes(path); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Log.Warn("Skin", $"{path} is not used: {error.Message}");
                return null;
            }
        }
    }
}

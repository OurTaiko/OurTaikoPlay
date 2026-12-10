using System;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The game's pictures that a scene, or a prefab or art set under Resources, draws, each with
    /// its key and what a pack's picture needs to stand in for it. Written by the Editor
    /// (Editor.SkinTableBuild): a player has no other way to know which file a sprite came from.
    /// It names only what its owner already loads, so keeping it costs no memory.
    /// </summary>
    [Serializable]
    public sealed class SkinTable
    {
        /// <summary>
        /// The game's own skin: a repository of its own, mounted here as a submodule and laid out
        /// as a pack is (SkinPack).
        /// </summary>
        public const string DefaultSkin = "Assets/OurTaiko/DefaultSkin/";
        /// <summary>
        /// The sounds that are the game's own whatever the skin (the voice that calls its name):
        /// no pack replaces them, and they are in no pack.
        /// </summary>
        public const string OwnSounds = "Assets/OurTaiko/Sounds/";
        /// <summary>The pictures and the sounds a pack can replace are the files under these folders, keyed by their path below it without the extension.</summary>
        public const string ArtRoot = DefaultSkin + SkinPack.GraphicsFolder + "/", AudioRoot = DefaultSkin + SkinPack.SoundsFolder + "/";

        [Serializable]
        public struct Picture
        {
            public string key;
            [Tooltip("The picture itself, for what draws it as a texture. Empty for one packed into a sprite atlas: the game holds only the atlas.")]
            public Texture2D texture;
            [Tooltip("The sprites cut from the picture that the owner uses.")]
            public Sprite[] sprites;
            [Tooltip("The size the game draws it at, which the sprites' rectangles are in.")]
            public int width, height;
            [Tooltip("The size of the file, larger than the size drawn when the import scales it down.")]
            public int sourceWidth, sourceHeight;
            public FilterMode filter;
            public TextureWrapMode wrap;
            public bool mipmaps;
        }

        public Picture[] pictures = Array.Empty<Picture>();

        public bool IsEmpty => pictures == null || pictures.Length == 0;

        /// <summary>The key of the picture at an asset path; null for a file that is not the game's art.</summary>
        public static string PictureKey(string assetPath) => Key(assetPath, ArtRoot);
        /// <summary>The key of the sound at an asset path; null for a file that is not the game's sound.</summary>
        public static string SoundKey(string assetPath) => Key(assetPath, AudioRoot);

        static string Key(string assetPath, string root)
        {
            if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith(root, StringComparison.Ordinal)) return null;
            int dot = assetPath.LastIndexOf('.'), slash = assetPath.LastIndexOf('/');
            int end = dot > slash ? dot : assetPath.Length;
            return end > root.Length ? assetPath.Substring(root.Length, end - root.Length) : null;
        }
    }
}

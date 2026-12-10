using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// One picture of a packed skin pack: an asset of the pack's Graphics bundle, found there by the
    /// picture's key, that names the picture's sprites as the pack's maker imported them (compressed
    /// for the platform, and in the sprite atlases the maker's project packs). Loading one loads
    /// that picture alone. Written by Editor.SkinPackBuild.
    /// </summary>
    public sealed class SkinPicture : ScriptableObject
    {
        [Tooltip("The picture itself. Empty for one packed into a sprite atlas, which the bundle holds instead.")]
        public Texture2D texture;
        public Sprite[] sprites = System.Array.Empty<Sprite>();
    }
}

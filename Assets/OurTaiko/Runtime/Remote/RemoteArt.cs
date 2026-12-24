using UnityEngine;

namespace OurTaiko.Remote
{
    /// <summary>
    /// The art only remote two-player play has (Assets/OurTaiko/DefaultSkin/Graphics/remote, drawn for this game by
    /// Documentation/remote-art.swift), in Resources. Its plates, icons and sounds are マルチ演奏's (MultiArt).
    /// </summary>
    public sealed class RemoteArt : ScriptableObject
    {
        public const string ResourceName = "RemoteArt";

        public Sprite background, mark;
        [Tooltip("White, to tint: the seat nobody has taken yet, and the ring that widens round it.")]
        public Sprite seat;
        public Sprite ring;

        static RemoteArt loaded;
        public static RemoteArt Load() => loaded != null ? loaded : loaded = Skin.Bound(Skin.Load<RemoteArt>(ResourceName)
            ?? throw new System.InvalidOperationException("Missing Resources/" + ResourceName + "."));
    }
}

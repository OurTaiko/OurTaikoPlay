using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The faces of the result screen's "how was this chart?" prompt (Assets/OurTaiko/DefaultSkin/Graphics/rating,
    /// see its PROVENANCE.md), in Resources. The prompt's plates, panel and focus ring are
    /// マルチ演奏's (MultiArt).
    /// </summary>
    public sealed class RatingArt : ScriptableObject
    {
        public const string ResourceName = "RatingArt";

        [Tooltip("The drum's face for each answer: upvote, no rating, 何意味 (\"what?\").")]
        public Sprite good;
        public Sprite skip, bad;

        static RatingArt loaded;
        public static RatingArt Load() => loaded != null ? loaded : loaded = Skin.Bound(Skin.Load<RatingArt>(ResourceName)
            ?? throw new System.InvalidOperationException("Missing Resources/" + ResourceName + "."));
    }
}

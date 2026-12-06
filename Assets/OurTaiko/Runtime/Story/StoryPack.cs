using System;
using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko.Story
{
    // One story ready to play: its script and its pictures by name. A story is made as a folder
    // (Assets/OurTaiko/Series/EnsoBattle/Stories/<id>: story.json and PNGs) and shipped as that folder's
    // AssetBundle, which the site hands out (StoryService).
    public sealed class StoryPack
    {
        public const string ScriptAsset = "story";

        public readonly StoryScript Script;
        readonly Dictionary<string, Sprite> pictures;
        readonly Dictionary<string, TextAsset> sounds = new();
        AssetBundle bundle;

        public StoryPack(StoryScript script, IEnumerable<Sprite> sprites, AssetBundle bundle = null, IEnumerable<TextAsset> audio = null)
        {
            Script = script ?? throw new ArgumentNullException(nameof(script));
            pictures = new Dictionary<string, Sprite>();
            foreach (var sprite in sprites) if (sprite != null) pictures[sprite.name] = sprite;
            this.bundle = bundle;
            if (audio != null) foreach (var sound in audio) sounds[sound.name] = sound;
        }

        // Null for a picture the pack lacks: the player leaves its place empty.
        public Sprite Picture(string name)
            => !string.IsNullOrEmpty(name) && pictures.TryGetValue(name, out var sprite) ? sprite : null;

        public TextAsset Sound(string name) => sounds.TryGetValue(name, out var sound) ? sound : null;

        public void Unload()
        {
            if (bundle != null) bundle.Unload(true);
            bundle = null;
        }
    }
}

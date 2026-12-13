using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.Battle;
using UnityEngine;

namespace OurTaiko.Story
{
    /// <summary>
    /// One story ready to play: its script and its pictures and sounds by name. A series keeps its
    /// stories among its resources (BattleSeries.ResourceRoot): a script per story in
    /// story/scripts/&lt;id>.json, and the pictures and sounds the scripts name in story/art/&lt;name>.png
    /// and story/sound/&lt;name>.bytes, each kept once for all the stories that show it.
    /// </summary>
    public sealed class StoryPack
    {
        public const string Scripts = "story/scripts", Art = "story/art", Sounds = "story/sound";
        /// <summary>The drum pictures of the stories' hints: a hit on the rim (ka), a hit on the face (don).</summary>
        public const string RimHint = "hint_rim", FaceHint = "hint_face";

        /// <summary>
        /// A hint's drum picture for a screen that is no story (a room's song select): the first
        /// installed series that has it gives it. Null when none does, as when no series' content is
        /// installed; the screen then says it in words alone.
        /// </summary>
        public static Sprite HintPicture(string name)
        {
            foreach (var series in BattleSeriesCatalog.All)
                if (series.Load<Sprite>(Art + "/" + name) is Sprite sprite) return sprite;
            return null;
        }

        public readonly StoryScript Script;
        readonly Dictionary<string, Sprite> pictures = new();
        readonly Dictionary<string, TextAsset> sounds = new();
        /// <summary>What Open loaded, to be let go of again; empty for a pack made of things its maker keeps.</summary>
        readonly List<UnityEngine.Object> loaded = new();

        /// <summary>
        /// A pack of pictures and sounds its maker keeps, found by their names; Open makes the pack of a
        /// series' story.
        /// </summary>
        public StoryPack(StoryScript script, IEnumerable<Sprite> sprites, IEnumerable<TextAsset> audio = null)
        {
            Script = script ?? throw new ArgumentNullException(nameof(script));
            foreach (var sprite in sprites) if (sprite != null) pictures[sprite.name] = sprite;
            if (audio != null) foreach (var sound in audio) if (sound != null) sounds[sound.name] = sound;
        }

        /// <summary>
        /// The series' story `id`, with every picture and sound its script names loaded up front, so
        /// that nothing is read from disk while it plays. Throws FormatException for a story the
        /// series does not have or whose script no player can show.
        /// </summary>
        public static StoryPack Open(BattleSeries series, string id)
        {
            var text = series.Load<TextAsset>(Scripts + "/" + id);
            if (text == null) throw new FormatException(series.Id + " has no story " + id);
            StoryScript script;
            try { script = StoryScript.Parse(text.text); }
            finally { Resources.UnloadAsset(text); }
            if (script.Id != id) throw new FormatException("story " + id + " says its id is " + script.Id);
            var pack = new StoryPack(script, Enumerable.Empty<Sprite>());
            foreach (string name in script.Pictures())
                if (series.Load<Sprite>(Art + "/" + name) is Sprite sprite)
                {
                    pack.pictures[name] = sprite;
                    pack.loaded.Add(sprite); pack.loaded.Add(sprite.texture);
                }
            foreach (string name in script.Presentation?.Sounds ?? Enumerable.Empty<string>())
                if (series.Load<TextAsset>(Sounds + "/" + name) is TextAsset sound)
                {
                    pack.sounds[name] = sound;
                    pack.loaded.Add(sound);
                }
            return pack;
        }

        /// <summary>A picture by name. Null for a picture the series lacks: the player leaves its place empty.</summary>
        public Sprite Picture(string name)
            => !string.IsNullOrEmpty(name) && pictures.TryGetValue(name, out var sprite) ? sprite : null;

        /// <summary>A sound's file by name; null for one the pack does not have.</summary>
        public TextAsset Sound(string name) => !string.IsNullOrEmpty(name) && sounds.TryGetValue(name, out var sound) ? sound : null;

        /// <summary>Lets go of what Open loaded: the next story that shows a picture loads it again.</summary>
        public void Unload()
        {
            pictures.Clear(); sounds.Clear();
            foreach (var asset in loaded.Distinct()) if (asset != null) Resources.UnloadAsset(asset);
            loaded.Clear();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Story
{
    /// <summary>
    /// A script's pages of layers, as StoryPresentationPlayer plays them: the layers shown on every
    /// page, the pages, and the music.
    /// Coordinates and frame numbers are defined on the source skin's 1280x720, 60 Hz stage.
    /// </summary>
    public sealed class StoryPresentation
    {
        public List<StoryLayer> Layers = new();
        public List<StoryPage> Pages = new();
        public string Music = "";

        public IEnumerable<StoryLayer> AllLayers => Layers.Concat(Pages.SelectMany(page => page.Layers));
        /// <summary>Every sound and piece of music the presentation names, each once.</summary>
        public IEnumerable<string> Sounds => Pages.SelectMany(page => page.Sounds.Append(page.Music))
            .Append(Music).Where(name => !string.IsNullOrEmpty(name)).Distinct();

        /// <summary>Reads a script's "layers", "music" and "pages"; FormatException for one without pages.</summary>
        public static StoryPresentation Parse(JObject root)
        {
            var view = new StoryPresentation
            {
                Layers = ReadLayers(root["layers"]),
                Music = (string)root["music"] ?? "",
            };
            if (root["pages"] is not JArray pages || pages.Count == 0) throw new FormatException("a story script has no pages");
            foreach (var page in pages)
            {
                var loop = page["loop"] as JArray;
                view.Pages.Add(new StoryPage
                {
                    Layers = ReadLayers(page["layers"]), Hold = (float?)page["hold"] ?? 0,
                    Auto = (float?)page["auto"] ?? float.PositiveInfinity, SoundAt = (float?)page["soundAt"] ?? 0,
                    Music = (string)page["music"] ?? "",
                    Sounds = (page["sounds"] as JArray ?? new JArray()).Values<string>().ToArray(),
                    LoopFrom = loop?.Count == 2 ? (float)loop[0] : 0,
                    LoopTo = loop?.Count == 2 ? (float)loop[1] : 0,
                });
            }
            return view;
        }

        static List<StoryLayer> ReadLayers(JToken source) => (source as JArray ?? new JArray())
            .Select(item => item.ToObject<StoryLayer>()).ToList();
    }

    /// <summary>
    /// One page: its layers, the frame from which the player may go on (Hold), the frame at which it
    /// turns by itself (Auto), the frame its Sounds play (SoundAt), and the frames it repeats once
    /// played through (LoopFrom to LoopTo; no loop unless LoopTo is the greater).
    /// </summary>
    public sealed class StoryPage
    {
        public List<StoryLayer> Layers;
        public float Hold, Auto, SoundAt, LoopFrom, LoopTo;
        public string Music;
        public string[] Sounds;
    }

    /// <summary>
    /// One thing on a page, with the script's own field names: a picture (Image), a caption (Text, by
    /// language) or a page dot (Dot). It shows from frame At to To; the rest is where it is and how it
    /// comes, moves and fades (StoryPresentationPlayer.Show).
    /// </summary>
    public sealed class StoryLayer
    {
        public string Image;
        public Dictionary<string, string> Text;
        public float X, Y, Size = 30, Gap = 40, Width = 1100;
        public float At, To = float.PositiveInfinity, Fade, Alpha = 1, Scale = 1;
        public float EnterX, EnterY, ExitX, ExitY, Move, Bob, Pulse, Shake;
        public float? Wave, Dim;
        public bool Center, Bottom, Mirror, ShowBefore, Ink, Clip, Dot, Active, Drop;
    }
}

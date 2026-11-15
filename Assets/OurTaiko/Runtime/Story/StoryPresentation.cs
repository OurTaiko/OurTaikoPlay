using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Story
{
    // Coordinates and frame numbers are defined on the source skin's 1280x720, 60 Hz stage.
    public sealed class StoryPresentation
    {
        public List<StoryLayer> Layers = new();
        public List<StoryPage> Pages = new();
        public string Music = "";
        public int Stage, Node, NextBond;
        public string Half = "";
        public bool Epilogue;

        public IEnumerable<StoryLayer> AllLayers => Layers.Concat(Pages.SelectMany(page => page.Layers));
        public IEnumerable<string> Sounds => Pages.SelectMany(page => page.Sounds.Append(page.Music))
            .Append(Music).Where(name => !string.IsNullOrEmpty(name)).Distinct();

        public static StoryPresentation Parse(JObject root)
        {
            var view = new StoryPresentation
            {
                Layers = ReadLayers(root["layers"]),
                Music = (string)root["music"] ?? "",
                Stage = (int?)root["stage"] ?? 1,
                Node = (int?)root["node"] ?? 0,
                NextBond = (int?)root["nextBond"] ?? 0,
                Half = (string)root["half"] ?? "",
                Epilogue = (bool?)root["epilogue"] ?? false,
            };
            if (root["pages"] is not JArray pages || pages.Count == 0) throw new FormatException("story.json has no pages");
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

    public sealed class StoryPage
    {
        public List<StoryLayer> Layers;
        public float Hold, Auto, SoundAt, LoopFrom, LoopTo;
        public string Music;
        public string[] Sounds;
    }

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

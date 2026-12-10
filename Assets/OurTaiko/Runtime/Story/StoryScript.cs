using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Story
{
    /// <summary>
    /// A story as its script (a series' story/scripts/&lt;id>.json, StoryPack) says it: data only.
    /// What a story can do is what the players in this folder (ChatPlayer, and those of the kinds the
    /// game plays: StoryReveal) and its series' own players know how to show; a story carries no code.
    ///
    /// The story mode is a port of the story part of YataiDON's Enso Battle
    /// (https://github.com/Yonokid/YataiDON, GPL-3.0): there a scene is a Lua table with a `kind`
    /// that picks its player; here it is JSON, and the players are C#.
    /// </summary>
    public sealed class StoryScript
    {
        /// <summary>The kind of a story of lines, which ChatPlayer types out itself.</summary>
        public const string ChatKind = "chat";

        public string Id = "", Kind = "";
        /// <summary>The story's title, by language (ja, en, zh).</summary>
        public Dictionary<string, string> Title = new Dictionary<string, string>();
        /// <summary>Names of pictures of the series' stories (StoryPack.Art); empty: none.</summary>
        public string Backdrop = "", Bubble = "";
        /// <summary>The pages of layers of a script with a presentation ("visual"); null for a plain chat.</summary>
        public StoryPresentation Presentation;
        /// <summary>The scene the player of its kind (StoryReveal) plays, as the skin's scene table says it; null without one.</summary>
        public JObject Scene;
        /// <summary>The whole script, for what a scene's own player reads beside its scene.</summary>
        public JObject Raw;
        public List<StoryLine> Lines = new List<StoryLine>();

        /// <summary>
        /// Reads a script: one with a presentation ("visual": "pytaiko-green"), of any kind, with its
        /// scene and pages, or a plain chat with its lines. Throws FormatException for a script no player
        /// can show.
        /// </summary>
        public static StoryScript Parse(string json)
        {
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Exception error) { throw new FormatException("a story script is not JSON: " + error.Message); }
            var script = new StoryScript
            {
                Id = (string)root["id"] ?? "", Kind = (string)root["kind"] ?? "", Title = Texts(root["title"]),
                Backdrop = (string)root["backdrop"] ?? "", Bubble = (string)root["bubble"] ?? "",
            };
            if (script.Id.Length == 0) throw new FormatException("a story script has no id");
            if ((string)root["visual"] == "pytaiko-green")
            {
                // Of any kind: the game plays its kinds, a series may play others (or the game's)
                // with its own (BattleSeries.StoryPlayers), and every other plays as its pages.
                if (script.Kind.Length == 0) throw new FormatException("a story script: a presentation names its kind");
                script.Scene = root["scene"] as JObject;
                script.Raw = root;
                try { script.Presentation = StoryPresentation.Parse(root); }
                catch (Exception error) { throw new FormatException("a story script: invalid presentation", error); }
                return script;
            }
            if (script.Kind != ChatKind) throw new FormatException("a story script: unknown kind \"" + script.Kind + "\"");
            if (root["lines"] is JArray lines)
                foreach (var item in lines)
                {
                    string speaker = (string)item["speaker"] ?? "";
                    if (speaker != "" && speaker != "left" && speaker != "right") throw new FormatException("a story script: speaker must be left or right");
                    script.Lines.Add(new StoryLine
                    {
                        Left = (string)item["left"], Right = (string)item["right"], Speaker = speaker, Text = Texts(item["text"]),
                    });
                }
            if (script.Lines.Count == 0) throw new FormatException("a story script has no lines");
            return script;
        }

        /// <summary>
        /// The title a script gives, by language, read without the rest of it: a list of stories
        /// reads every script. Throws FormatException for one that is not a JSON object.
        /// </summary>
        public static Dictionary<string, string> TitleOf(string json)
        {
            try
            {
                using var reader = new JsonTextReader(new StringReader(json));
                if (!reader.Read() || reader.TokenType != JsonToken.StartObject) throw new FormatException("a story script is not a JSON object");
                while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
                {
                    bool title = (string)reader.Value == "title";
                    if (!reader.Read()) break;
                    if (title) return Texts(JToken.ReadFrom(reader));
                    reader.Skip();
                }
                return new Dictionary<string, string>();
            }
            catch (JsonException error) { throw new FormatException("a story script is not JSON: " + error.Message); }
        }

        /// <summary>A JSON object of texts by language as a dictionary; empty for anything else.</summary>
        static Dictionary<string, string> Texts(JToken token)
        {
            var texts = new Dictionary<string, string>();
            if (token is JObject byLanguage)
                foreach (var pair in byLanguage) texts[pair.Key] = (string)pair.Value ?? "";
            return texts;
        }

        /// <summary>A text in the player's language, else English, else Japanese.</summary>
        public static string Pick(IReadOnlyDictionary<string, string> texts, string language)
        {
            if (texts == null) return "";
            foreach (string wanted in new[] { language, "en", "ja" })
                if (!string.IsNullOrEmpty(wanted) && texts.TryGetValue(wanted, out string text) && !string.IsNullOrEmpty(text)) return text;
            return "";
        }

        /// <summary>Every picture the script names.</summary>
        public IEnumerable<string> Pictures()
        {
            var names = new HashSet<string>();
            if (Presentation != null)
                foreach (var layer in Presentation.AllLayers)
                    if (!string.IsNullOrEmpty(layer.Image)) names.Add(layer.Image);
            if (Backdrop.Length > 0) names.Add(Backdrop);
            if (Bubble.Length > 0) names.Add(Bubble);
            foreach (var line in Lines)
            {
                if (!string.IsNullOrEmpty(line.Left)) names.Add(line.Left);
                if (!string.IsNullOrEmpty(line.Right)) names.Add(line.Right);
            }
            return names;
        }
    }

    /// <summary>
    /// One thing said. Left and Right are the pictures of who stands on each side from this line
    /// on: null keeps who was there, "" clears the side. Speaker ("left", "right" or "") is who
    /// says it: the other side dims.
    /// </summary>
    public sealed class StoryLine
    {
        public string Left, Right, Speaker = "";
        public Dictionary<string, string> Text = new Dictionary<string, string>();
    }
}

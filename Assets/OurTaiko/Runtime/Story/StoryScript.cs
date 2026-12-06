using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Story
{
    // A story as its script (a series' story/scripts/<id>.json, StoryPack) says it: data only.
    // What a story can do is what the players in this folder (ChatPlayer, and those of the kinds the
    // game plays: StoryReveal) and its series' own players know how to show; a story carries no code.
    //
    // The story mode is a port of the story part of YataiDON's Enso Battle
    // (https://github.com/Yonokid/YataiDON, GPL-3.0): there a scene is a Lua table with a `kind`
    // that picks its player; here it is JSON, and the players are C#.
    public sealed class StoryScript
    {
        // The kind of a story of lines, which ChatPlayer types out itself.
        public const string ChatKind = "chat";

        public string Id = "", Kind = "";
        // By language (ja, en, zh).
        public Dictionary<string, string> Title = new Dictionary<string, string>();
        // Names of pictures of the series' stories (StoryPack.Art); empty: none.
        public string Backdrop = "", Bubble = "";
        public StoryPresentation Presentation;
        // The scene the player of its kind (StoryReveal) plays, as the skin's scene table says it; null without one.
        public JObject Scene;
        // The whole script, for what a scene's own player reads beside its scene.
        public JObject Raw;
        public List<StoryLine> Lines = new List<StoryLine>();

        // Throws FormatException for a script no player can show.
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

        // The title a script gives, by language, read without the rest of it: a list of stories
        // reads every script. Throws FormatException for one that is not a JSON object.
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

        static Dictionary<string, string> Texts(JToken token)
        {
            var texts = new Dictionary<string, string>();
            if (token is JObject byLanguage)
                foreach (var pair in byLanguage) texts[pair.Key] = (string)pair.Value ?? "";
            return texts;
        }

        // A text in the player's language, else English, else Japanese.
        public static string Pick(IReadOnlyDictionary<string, string> texts, string language)
        {
            if (texts == null) return "";
            foreach (string wanted in new[] { language, "en", "ja" })
                if (!string.IsNullOrEmpty(wanted) && texts.TryGetValue(wanted, out string text) && !string.IsNullOrEmpty(text)) return text;
            return "";
        }

        // Every picture the script names.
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

    // One thing said. Left and Right are the pictures of who stands on each side from this line
    // on: null keeps who was there, "" clears the side. Speaker ("left", "right" or "") is who
    // says it: the other side dims.
    public sealed class StoryLine
    {
        public string Left, Right, Speaker = "";
        public Dictionary<string, string> Text = new Dictionary<string, string>();
    }
}

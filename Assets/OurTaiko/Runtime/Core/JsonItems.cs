using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OurTaiko
{
    /// <summary>
    /// Reading JSON whose long arrays are not wanted as a tree: a catalog's thousands of charts, a
    /// glb's accessors and animations. The items of such an array are handed over one at a time, each
    /// read as a tree of its own and let go, so the text never stands in memory as one tree of all
    /// of them (several times its size, and every node of it holds the whole through its parent).
    /// </summary>
    public static class JsonItems
    {
        /// <summary>
        /// The value the reader is on (or before, when nothing is read yet), as JToken.ReadFrom reads
        /// it, without the arrays `apart` takes. JsonReaderException for text that is not JSON or
        /// that ends early.
        /// </summary>
        /// <param name="apart">
        /// Asked for each array that is an object's member, by its path ("charts",
        /// "sources[0].catalog.charts"): null to read it into the tree, or what takes its items in
        /// order. An array taken apart is left out of the tree.
        /// </param>
        public static JToken Read(JsonReader reader, Func<string, Action<JToken>> apart)
        {
            if (reader.TokenType == JsonToken.None) Next(reader);
            switch (reader.TokenType)
            {
                case JsonToken.StartObject:
                {
                    var result = new JObject();
                    while (true)
                    {
                        Next(reader);
                        if (reader.TokenType == JsonToken.EndObject) return result;
                        if (reader.TokenType != JsonToken.PropertyName) throw new JsonReaderException("Unexpected " + reader.TokenType + " in an object.");
                        string name = (string)reader.Value;
                        Next(reader);
                        var items = reader.TokenType == JsonToken.StartArray ? apart(reader.Path) : null;
                        if (items == null) { result[name] = Read(reader, apart); continue; }
                        while (true)
                        {
                            Next(reader);
                            if (reader.TokenType == JsonToken.EndArray) break;
                            items(JToken.ReadFrom(reader));
                        }
                    }
                }
                case JsonToken.StartArray:
                {
                    var result = new JArray();
                    while (true)
                    {
                        Next(reader);
                        if (reader.TokenType == JsonToken.EndArray) return result;
                        result.Add(Read(reader, apart));
                    }
                }
                default:
                    return JToken.ReadFrom(reader);
            }
        }

        /// <summary>The next token that is not a comment.</summary>
        static void Next(JsonReader reader)
        {
            do
            {
                if (!reader.Read()) throw new JsonReaderException("Unexpected end of JSON.");
            }
            while (reader.TokenType == JsonToken.Comment);
        }
    }
}

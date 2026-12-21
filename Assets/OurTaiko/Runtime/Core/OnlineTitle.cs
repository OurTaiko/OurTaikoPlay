using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// The name of a server's folder (a category or a playlist): its title and, where the server
    /// sends them ("titleTranslations", as a chart's), the names by GeneralSettings language code.
    /// </summary>
    public sealed class OnlineTitle
    {
        /// <summary>The title as the server gives it to a game of any language.</summary>
        public readonly string Default;
        readonly Dictionary<string, string> translations = new Dictionary<string, string>();

        /// <summary>`translations` is optional: anything but an object is none, and a blank name is left out.</summary>
        public OnlineTitle(string title, JToken translations = null)
        {
            Default = title;
            if (!(translations is JObject names)) return;
            foreach (var pair in names)
                if (pair.Value.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)pair.Value)) this.translations[pair.Key] = (string)pair.Value;
        }

        public bool IsTranslated => translations.Count > 0;
        /// <summary>The translations as the constructor reads them.</summary>
        public JObject Translations => JObject.FromObject(translations);
        /// <summary>The name in a language (en / ja / zh), else Default.</summary>
        public string In(string language) => translations.TryGetValue(language, out string name) ? name : Default;
    }
}

using System.Linq;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// Reading the JSON a server answers with: every value is checked, and a wrong one throws
    /// OnlineException with the API_* code the screens show.
    /// </summary>
    public static class Json
    {
        /// <summary>The text as a JSON object, dates left as written; API_JSON_INVALID when it is not one.</summary>
        public static JObject Parse(string text)
        {
            try
            {
                using var reader = new Newtonsoft.Json.JsonTextReader(new System.IO.StringReader(text))
                    { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
                return JToken.ReadFrom(reader) as JObject ?? throw new OnlineException("API_JSON_INVALID");
            }
            catch (Newtonsoft.Json.JsonException error) { throw new OnlineException("API_JSON_INVALID", error); }
        }

        /// <summary>A string a server may leave out (one older than the field): "" then, and for anything else than a string.</summary>
        public static string Optional(JToken v, string key)
        {
            var value = v is JObject o ? o[key] : null;
            return value != null && value.Type == JTokenType.String ? ((string)value).Trim() : "";
        }

        /// <summary>A string that must be there as one, untrimmed; API_STRING_INVALID otherwise.</summary>
        public static string Str(JToken v, string key)
        {
            var value = v is JObject o ? o[key] : null;
            if (value == null || value.Type != JTokenType.String) throw new OnlineException("API_STRING_INVALID");
            return (string)value;
        }

        /// <summary>A whole number of 0 or more that must be there; API_NUMBER_INVALID otherwise.</summary>
        public static long Number(JToken v, string key)
        {
            var value = v is JObject o ? o[key] : null;
            if (value == null || value.Type != JTokenType.Integer || (long)value < 0) throw new OnlineException("API_NUMBER_INVALID");
            return (long)value;
        }

        public static bool IsNumber(JToken v) => v != null && (v.Type == JTokenType.Integer || v.Type == JTokenType.Float);

        /// <summary>An ID a server gives as a string or as a whole number, as text.</summary>
        public static string Id(JToken v, string key)
        {
            var value = v is JObject o ? o[key] : null;
            if (value?.Type == JTokenType.Integer && (long)value > 0) return ((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Str(v, key);
        }

        /// <summary>Whether `s` is a chart ID. Fanmade charts have 32 hex digits; OurTaiko Database charts are positive whole numbers.</summary>
        public static bool ChartId(string s) => HexId(s, 32)
            || (s.Length > 0 && s.Length <= 18 && s[0] != '0' && s.All(c => c >= '0' && c <= '9'));

        /// <summary>Whether `s` is exactly `length` lower-case hex digits.</summary>
        public static bool HexId(string s, int length) => s.Length == length && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
    }
}

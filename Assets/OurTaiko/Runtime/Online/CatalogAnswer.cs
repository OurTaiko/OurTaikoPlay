using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>
    /// An answer that holds catalogs (GET /game/catalog: the answer is one; GET /game/sources: one
    /// for each source), read without its charts as JSON. A catalog lists every song of a server:
    /// each chart is read into an OnlineChart as the text goes by, and the tree that is kept has
    /// the rest (categories, playlists, 段位 courses, versions).
    /// </summary>
    sealed class CatalogAnswer
    {
        /// <summary>The "charts" of one catalog.</summary>
        public sealed class Charts
        {
            /// <summary>
            /// The charts in the answer's order, up to the first that cannot be read, each with its
            /// "categoryIds": null when that is not an array, and null for an id that is not a string.
            /// Server is not set: the answer does not say which endpoint the catalog is for.
            /// </summary>
            public readonly List<(OnlineChart Chart, string[] Categories)> Read = new List<(OnlineChart, string[])>();
            /// <summary>Why the chart after those could not be read; null when all were.</summary>
            public OnlineException Error;
            /// <summary>How many charts the answer lists, read or not.</summary>
            public long Count;
        }

        /// <summary>The answer without the charts of its catalogs.</summary>
        public JObject Root { get; private set; }
        readonly Dictionary<string, Charts> charts = new Dictionary<string, Charts>();

        /// <summary>The charts of a catalog of Root; null when it has no "charts" array.</summary>
        public Charts ChartsOf(JObject catalog) =>
            charts.TryGetValue(catalog.Path.Length == 0 ? "charts" : catalog.Path + ".charts", out var found) ? found : null;

        /// <summary>Whether an array at this path is a catalog's charts: the answer's own, or a source's catalog's.</summary>
        static bool IsCharts(string path)
        {
            if (path == "charts") return true;
            const string start = "sources[", end = "].catalog.charts";
            if (!path.StartsWith(start, StringComparison.Ordinal) || !path.EndsWith(end, StringComparison.Ordinal)) return false;
            for (int i = start.Length; i < path.Length - end.Length; i++)
                if (path[i] < '0' || path[i] > '9') return false;
            return path.Length > start.Length + end.Length;
        }

        /// <summary>
        /// Reads an answer's bytes (UTF-8), dates left as written; API_JSON_INVALID when they are not
        /// a JSON object. A chart that cannot be read is its catalog's error (Charts.Error), not the
        /// answer's: the other sources of a site still load.
        /// </summary>
        public static CatalogAnswer Parse(byte[] utf8, CancellationToken cancel = default)
        {
            var answer = new CatalogAnswer();
            try
            {
                using var reader = new JsonTextReader(new StreamReader(new MemoryStream(utf8, false), new UTF8Encoding(false), false))
                    { DateParseHandling = DateParseHandling.None };
                answer.Root = JsonItems.Read(reader, path =>
                {
                    if (!IsCharts(path)) return null;
                    var list = answer.charts[path] = new Charts();
                    return item =>
                    {
                        cancel.ThrowIfCancellationRequested();
                        list.Count++;
                        if (list.Error != null) return;
                        try
                        {
                            var chart = OnlineChart.From(item, "");
                            string[] categories = null;
                            if (item["categoryIds"] is JArray memberships)
                            {
                                categories = new string[memberships.Count];
                                for (int i = 0; i < categories.Length; i++)
                                    if (memberships[i].Type == JTokenType.String) categories[i] = (string)memberships[i];
                            }
                            list.Read.Add((chart, categories));
                        }
                        catch (OnlineException error) { list.Error = error; }
                    };
                }) as JObject ?? throw new OnlineException("API_JSON_INVALID");
            }
            catch (JsonException error) { throw new OnlineException("API_JSON_INVALID", error); }
            return answer;
        }

        /// <summary>
        /// Parse on another thread: the built-in site's few thousand charts take a third of a second
        /// even on a desktop, which would otherwise be one frame of the screen that asked for them.
        /// </summary>
        public static Task<CatalogAnswer> ParseAsync(byte[] utf8, CancellationToken cancel) => Task.Run(() => Parse(utf8, cancel), cancel);
    }
}

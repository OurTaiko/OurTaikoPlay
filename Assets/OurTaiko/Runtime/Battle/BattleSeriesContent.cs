using System;
using UnityEngine;

namespace OurTaiko.Battle
{
    /// <summary>
    /// A series' content (everything under its ResourceRoot) may live apart from its code, in a
    /// repository of its own that a build or a fork may not have. Such content carries a manifest,
    /// content.json at the root of the folder: {"series": "&lt;its id>", "version": &lt;n>}. The series'
    /// code names the version it was written for (BattleSeriesCatalog.RegisterWithContent), and is
    /// in the game only while the manifest says that series and that version. A series whose
    /// resources come with its code needs no manifest and registers as it is (Register).
    /// </summary>
    public static class BattleSeriesContent
    {
        /// <summary>The manifest's name under the series' ResourceRoot (a TextAsset, content.json).</summary>
        public const string Manifest = "content";

        /// <summary>
        /// What a look at a series' content finds: its manifest names that series and version, there
        /// is none, or it is unreadable or names another.
        /// </summary>
        public enum State { Installed, Missing, Mismatched }

        [Serializable]
        sealed class Fields
        {
            public string series;
            public int version;
        }

        /// <summary>
        /// Whether `series`' content is there and is the `version` its code was written for. When it
        /// is not, `problem` says why, for the log.
        /// </summary>
        public static State Check(BattleSeries series, int version, out string problem)
        {
            if (series == null) throw new ArgumentNullException(nameof(series));
            var manifest = series.Load<TextAsset>(Manifest);
            string where = series.ResourceRoot + Manifest + ".json";
            if (manifest == null)
            {
                problem = $"Battle series {series.Id} is not installed: its content ({where}) is not in the game";
                return State.Missing;
            }
            Fields fields = null;
            try { fields = JsonUtility.FromJson<Fields>(manifest.text); }
            catch (ArgumentException) { }
            if (fields == null || fields.series != series.Id || fields.version != version)
            {
                string found = fields == null ? "an unreadable manifest" : $"series \"{fields.series}\" version {fields.version}";
                problem = $"Battle series {series.Id} is left out: its code was written for content version {version}, "
                    + $"but {where} says {found}. Bring the content to the version the code names (or the code to the content's)";
                return State.Mismatched;
            }
            problem = null;
            return State.Installed;
        }
    }
}

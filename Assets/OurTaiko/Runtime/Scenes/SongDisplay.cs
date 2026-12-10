using System.Linq;
using TMPro;

namespace OurTaiko
{
    /// <summary>How a song's titles are put on screen: the player's language, and the original title in its own script.</summary>
    public static class SongDisplay
    {
        /// <summary>
        /// A song's titles in the player's language (GeneralSettings.Language), English before the
        /// settings are loaded.
        /// </summary>
        public static SongInfo ReadDisplayInfo(this SongDefinition song)
            => song.ReadDisplayInfo(SettingManager.Instance != null ? SettingManager.Instance.Settings.general.Language : "en");

        /// <summary>
        /// The song's own title (TITLE), to show beside the translation on screen; empty when the title
        /// on screen already is the original or there is none.
        /// </summary>
        public static string OriginTitle(this SongInfo info)
            => info.Titles.TryGetValue("origin", out string origin) && !string.IsNullOrWhiteSpace(origin) && origin != info.Title ? origin : "";

        /// <summary>
        /// What the original title is written in, whatever the player's language. Where its characters
        /// do not say: without ideographs it is Latin; with only ideographs every script shares, a
        /// Japanese title that differs means it is Chinese, then its original subtitle may tell, and
        /// otherwise it is Japanese, as most songs are.
        /// </summary>
        public static TextScript OriginScript(this SongInfo info)
        {
            string origin = Text(info.Titles, "origin");
            var script = TextScripts.Classify(origin);
            if (script != TextScript.Neutral) return script;
            if (!TextScripts.HasIdeograph(origin)) return TextScript.Latin;
            string japanese = Text(info.Titles, "ja");
            if (!string.IsNullOrWhiteSpace(japanese)) return japanese == origin ? TextScript.Japanese : TextScript.SimplifiedChinese;
            script = TextScripts.Classify(Text(info.Subtitles, "origin"));
            return script == TextScript.Neutral ? TextScript.Japanese : script;
        }

        /// <summary>
        /// Who charted the song: MAKER and each course's own credit (NOTESDESIGNER0–4), every name
        /// once in that order, joined by " / "; empty when the chart names nobody.
        /// </summary>
        public static string Charters(this SongInfo info)
            => string.Join(" / ", new[] { info.Maker }.Concat(info.Blocks.Select(block => block.Maker))
                .Select(name => (name ?? "").Trim()).Where(name => name.Length > 0).Distinct());

        static string Text(System.Collections.Generic.Dictionary<string, string> texts, string key)
            => texts.TryGetValue(key, out string text) ? text : null;

        /// <summary>Fills a line for the original title in the face of its own script, narrowed to maxWidth.</summary>
        public static void ShowOrigin(this TMP_Text line, SongInfo info, float maxWidth)
        {
            UiFonts.Attach(line, info.OriginScript());
            line.text = info.OriginTitle();
            line.Squeeze(maxWidth);
        }
    }
}

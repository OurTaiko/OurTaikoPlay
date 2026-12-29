using System.Linq;
using TMPro;

namespace OurTaiko
{
    /// <summary>How a song's titles are put on screen: in the song language, and the second title in its own script.</summary>
    public static class SongDisplay
    {
        /// <summary>A song's titles in the song language (GameLanguages.Song), the original where it has no translation.</summary>
        public static SongInfo ReadDisplayInfo(this SongDefinition song) => song.ReadDisplayInfo(GameLanguages.Song);

        /// <summary>
        /// The small title to show beside the title on screen: the one in `language` (as
        /// GameLanguages.SongSecond has it), or the original (TITLE) where the song has no such
        /// translation. Empty when it would repeat the title on screen, there is none, or none is wanted.
        /// </summary>
        public static string SecondTitle(this SongInfo info, string language)
        {
            if (language == GeneralSettings.NoSecondTitle) return "";
            string second = HasTitle(info, language) ? info.Titles[language] : Text(info.Titles, GeneralSettings.OriginalTitles);
            return string.IsNullOrWhiteSpace(second) || second == info.Title ? "" : second;
        }

        /// <summary>What SecondTitle is written in: a translation in its language's script, the original in its own.</summary>
        public static TextScript SecondScript(this SongInfo info, string language)
            => language != GeneralSettings.OriginalTitles && HasTitle(info, language) ? UiFonts.ScriptOf(language) : info.OriginScript();

        static bool HasTitle(SongInfo info, string language) => !string.IsNullOrWhiteSpace(Text(info.Titles, language));

        /// <summary>
        /// What the original title is written in, whatever the player's language. Where its characters
        /// do not say: without ideographs it is Latin; with only ideographs every script shares, a
        /// Japanese title that differs means it is Chinese, then its original subtitle may tell, and
        /// otherwise it is Japanese, as most songs are.
        /// </summary>
        public static TextScript OriginScript(this SongInfo info)
        {
            string origin = Text(info.Titles, GeneralSettings.OriginalTitles);
            var script = TextScripts.Classify(origin);
            if (script != TextScript.Neutral) return script;
            if (!TextScripts.HasIdeograph(origin)) return TextScript.Latin;
            string japanese = Text(info.Titles, "ja");
            if (!string.IsNullOrWhiteSpace(japanese)) return japanese == origin ? TextScript.Japanese : TextScript.SimplifiedChinese;
            script = TextScripts.Classify(Text(info.Subtitles, GeneralSettings.OriginalTitles));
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

        /// <summary>Fills a line for the second title in the face of its own script, narrowed to maxWidth.</summary>
        public static void ShowSecondTitle(this TMP_Text line, SongInfo info, float maxWidth)
        {
            string language = GameLanguages.SongSecond;
            UiFonts.Attach(line, info.SecondScript(language));
            line.text = info.SecondTitle(language);
            line.Squeeze(maxWidth);
        }
    }
}

using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// One of Play.Double's two lanes darkened with the reason in its middle: its player is somewhere else and nothing
    /// of theirs arrives (remote two-player play, a watched cabinet).
    /// </summary>
    public sealed class LaneNotice
    {
        /// <summary>Where the notes scroll and their text under them, inside the black frame of the upper and the lower lane.</summary>
        static readonly float[] LaneTop = { 288, 552 };
        const float LaneX = 498, LaneWidth = 1422, LaneHeight = 240;
        const float Dark = 0.75f, TextSize = 72;

        readonly Image dark;
        readonly TextMeshProUGUI text;
        string written;

        /// <summary>The words on the darkened lane; empty while it plays.</summary>
        public string Shown => dark.gameObject.activeSelf ? text.text : "";

        /// <param name="parent">The scene's 1920x1080 stage, or a rect over all of it.</param>
        /// <param name="place">The lane: 0 above, 1 below.</param>
        public LaneNotice(Transform parent, int place)
        {
            dark = SkinUi.Image("LaneDark", parent, null, LaneWidth, LaneHeight);
            dark.color = new Color(0, 0, 0, Dark);
            dark.rectTransform.TopLeft(LaneX, LaneTop[place]);
            text = SkinUi.Text("Text", dark.transform, TextSize);
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            text.rectTransform.anchoredPosition = Vector2.zero;
            // Resource Han in every language, as the lyrics.
            text.font = UiFonts.Subtitles.font;
            text.fontSharedMaterial = UiFonts.Subtitles.outline;
            UiFonts.Pin(text);
            dark.gameObject.SetActive(false);
        }

        /// <summary>Darkens the lane with a text of the Play string table, or with null shows it plain again.</summary>
        public void Show(string key)
        {
            if (key == written) return;
            written = key;
            dark.gameObject.SetActive(key != null);
            if (key != null) text.text = L10n.Get("Play", key);
        }
    }
}

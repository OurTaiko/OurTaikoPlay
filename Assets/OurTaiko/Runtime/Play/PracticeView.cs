using TMPro;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Practice's own HUD: the judgement panel in the corner the practice stage leaves empty and the
    /// band under the lane. Saved only in Play.Practice, which is copied from Play.Single by the
    /// Editor migration.
    /// The practice menu itself is the pause drawer's setup rows (PauseMenuView.UsePractice).
    /// </summary>
    public sealed class PracticeView : MonoBehaviour
    {
        [Tooltip("The bottom-left judgement panel (良率, 良 / 可 / 不可 with their shares, 連打数); the lane's HUD feeds it.")]
        public JudgeCounterView judgments;
        [Tooltip("The band under the lane, after YataiDON's practice HUD: 曲テンポ and 小節 values, then the progress bar.")]
        public TMP_Text tempoValue, measureValue;
        [Tooltip("The band's progress bar, after YataiDON's: the furthest any attempt has played since the last restart (gauge_max) and where the play or the cursor is now, each filling its track from the left.")]
        public RectTransform progressMax, progressNow;
        [Tooltip("Hidden template, copied once per GOGO start of the route; its anchor's x is set to the start.")]
        public RectTransform gogoMarker;
        int shownTempo = -1, shownMeasure = -1, shownCount = -1;
        readonly System.Collections.Generic.List<RectTransform> gogos = new System.Collections.Generic.List<RectTransform>();

        /// <summary>The progress bar's fills (this and ProgressMax), as fractions of the song (PracticeProgress.Fraction).</summary>
        public float ProgressNow => progressNow.anchorMax.x;
        public float ProgressMax => progressMax.anchorMax.x;
        public System.Collections.Generic.IReadOnlyList<RectTransform> GogoMarkers => gogos;

        public void ShowProgress(double now, double max)
        {
            Fill(progressNow, now);
            Fill(progressMax, max);
        }

        static void Fill(RectTransform fill, double fraction)
        {
            if (fill == null) return;
            fill.anchorMax = new Vector2((float)fraction, fill.anchorMax.y);
            fill.gameObject.SetActive(fraction > 0);
        }

        /// <summary>
        /// The range over the progress bar, as fractions of the song: where each preset section starts and
        /// ends (empty outside Preset), and the chosen range (null in Free).
        /// </summary>
        public void ShowRange(System.Collections.Generic.IReadOnlyList<(double start, double end)> sections, (double start, double end)? selected) { }
        /// <summary>The completed passes and the last one's counts (null before the first); `shown` is false in Free, which has neither.</summary>
        public void ShowPasses(bool shown, int completed, (int good, int ok, int bad)? last) { }
        /// <summary>The touch button that starts the range over, clear of the lane and the drum; hidden until ShowRetry.</summary>
        public UnityEngine.UI.Button UseRetry(System.Action retry) => null;
        public void ShowRetry(bool shown) { }

        /// <summary>One marker per GOGO start, at its fraction of the song.</summary>
        public void ShowGogos(System.Collections.Generic.IEnumerable<double> fractions)
        {
            if (gogoMarker == null) return;
            foreach (var marker in gogos) Destroy(marker.gameObject);
            gogos.Clear();
            foreach (double fraction in fractions)
            {
                var marker = Instantiate(gogoMarker, gogoMarker.parent);
                marker.name = "Gogo";
                marker.anchorMin = new Vector2((float)fraction, marker.anchorMin.y);
                marker.anchorMax = new Vector2((float)fraction, marker.anchorMax.y);
                marker.gameObject.SetActive(true);
                gogos.Add(marker);
            }
        }

        /// <summary>The band's speed (tenths: 10 is 1.0×) and measure (0-based, of count).</summary>
        public void ShowStrip(int speedTenths, int measure, int count)
        {
            if (tempoValue != null && speedTenths != shownTempo)
            {
                shownTempo = speedTenths;
                tempoValue.text = speedTenths / 10 + "." + speedTenths % 10 + "×";
            }
            if (measureValue != null && (measure != shownMeasure || count != shownCount))
            {
                shownMeasure = measure; shownCount = count;
                measureValue.text = (measure + 1) + " / " + count;
            }
        }
    }
}

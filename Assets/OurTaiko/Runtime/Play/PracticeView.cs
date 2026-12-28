using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using V = OurTaiko.SettingsOverlayView;

namespace OurTaiko
{
    /// <summary>
    /// Practice's own HUD: the judgement panel in the corner the practice stage leaves empty and the
    /// band under the lane. Saved only in Play.Practice, which is copied from Play.Single by the
    /// Editor migration.
    /// The practice menu itself is the pause drawer's setup rows (PauseMenuView.UsePractice).
    /// What a chosen range adds (its sections on the progress bar, the passes beside it and the touch
    /// button that starts it over) is drawn in code, and nothing of it is there without one.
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
        readonly List<RectTransform> gogos = new List<RectTransform>();

        /// <summary>The progress bar's fills (this and ProgressMax), as fractions of the song (PracticeProgress.Fraction).</summary>
        public float ProgressNow => progressNow.anchorMax.x;
        public float ProgressMax => progressMax.anchorMax.x;
        public IReadOnlyList<RectTransform> GogoMarkers => gogos;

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
        /// ends (empty outside Preset), and the chosen range (null in Free). The sections are numbered,
        /// with a line at each end; the chosen range is framed.
        /// </summary>
        public void ShowRange(IReadOnlyList<(double start, double end)> sections, (double start, double end)? selected)
        {
            if (rangeArea == null)
            {
                if (selected == null) return;
                BuildRange();
            }
            rangeArea.gameObject.SetActive(selected.HasValue);
            if (selected == null) return;
            Span(chosenFill, selected.Value, 0);
            Span(chosenFrame, selected.Value, FrameOut);
            for (int i = 0; i < sections.Count; i++)
            {
                if (i == numbers.Count) numbers.Add(NewNumber(i + 1));
                bool chosen = sections[i] == selected.Value;
                Span(numbers[i].rectTransform, sections[i], 0);
                numbers[i].color = chosen ? V.Amber : Color.white;
                Edge(i, sections[i].start);
            }
            if (sections.Count > 0) Edge(sections.Count, sections[sections.Count - 1].end);
            for (int i = 0; i < numbers.Count; i++) numbers[i].gameObject.SetActive(i < sections.Count);
            for (int i = 0; i < edges.Count; i++) edges[i].gameObject.SetActive(sections.Count > 0 && i <= sections.Count);
        }

        /// <summary>How far the chosen range's frame stands out of it on every side; the band leaves 10 above and below the bar.</summary>
        const float FrameOut = 5;
        RectTransform rangeArea, chosenFill, chosenFrame;
        readonly List<TMP_Text> numbers = new List<TMP_Text>();
        readonly List<RectTransform> edges = new List<RectTransform>();

        /// <summary>Over the bar's fills and under its GOGO markers.</summary>
        void BuildRange()
        {
            rangeArea = V.Node("Range", progressNow.parent);
            V.Stretch(rangeArea, 0, 0, 0, 0);
            rangeArea.SetSiblingIndex(Mathf.Max(progressMax.GetSiblingIndex(), progressNow.GetSiblingIndex()) + 1);
            var fill = SkinUi.Image("Chosen", rangeArea, null, 0, 0);
            fill.color = new Color(V.Amber.r, V.Amber.g, V.Amber.b, 0.3f);
            chosenFill = fill.rectTransform;
            chosenFrame = SettingsShapes.Box("Frame", rangeArea, V.Amber, 14, true).rectTransform;
            Layered(rangeArea);
        }

        TMP_Text NewNumber(int number)
        {
            var text = SkinUi.Text("Section" + number, rangeArea, 24);
            text.text = number.ToString();
            Layered(text.transform);
            return text;
        }

        void Edge(int index, double at)
        {
            if (index == edges.Count)
            {
                var line = SkinUi.Image("Edge" + index, rangeArea, null, 0, 0);
                // Under the frame, which the chosen section's edges would cut.
                line.transform.SetAsFirstSibling();
                edges.Add(line.rectTransform);
                Layered(line.transform);
            }
            var rect = edges[index];
            rect.anchorMin = new Vector2((float)at, 0); rect.anchorMax = new Vector2((float)at, 1);
            rect.sizeDelta = new Vector2(3, 0);
            rect.anchoredPosition = Vector2.zero;
        }

        /// <summary>Stretches a rect over a part of the song, `margin` beyond it on every side.</summary>
        static void Span(RectTransform rect, (double start, double end) part, float margin)
        {
            rect.anchorMin = new Vector2((float)part.start, 0); rect.anchorMax = new Vector2((float)part.end, 1);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(-margin, -margin); rect.offsetMax = new Vector2(margin, margin);
        }

        void Layered(Transform made)
        {
            foreach (var child in made.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = gameObject.layer;
        }

        /// <summary>The band's right end, which the passes take from the progress bar, and the space before them.</summary>
        const float PassesWidth = 430, PassesGap = 24, PassesRight = 14;
        TMP_Text passes;
        float barWidth;

        /// <summary>
        /// The completed passes and the last one's counts (null before the first), at the band's right end,
        /// for which the progress bar is shorter; `shown` is false in Free, which has neither.
        /// </summary>
        public void ShowPasses(bool shown, int completed, (int good, int ok, int bad)? last)
        {
            var bar = (RectTransform)progressNow.parent;
            if (passes == null)
            {
                if (!shown) return;
                barWidth = bar.sizeDelta.x;
                passes = SkinUi.Text("Passes", bar.parent, 26);
                passes.transform.SetSiblingIndex(bar.GetSiblingIndex() + 1);
                passes.alignment = TextAlignmentOptions.MidlineRight;
                passes.enableAutoSizing = true;
                passes.fontSizeMin = 16; passes.fontSizeMax = 26;
                // As tall as the band, on the bar's middle, up to the stage's right edge.
                var rect = passes.rectTransform;
                rect.sizeDelta = new Vector2(PassesWidth, 48);
                rect.TopLeft(1920 - PassesRight - PassesWidth, -bar.anchoredPosition.y + bar.sizeDelta.y / 2 - 24);
                Layered(passes.transform);
            }
            passes.gameObject.SetActive(shown);
            bar.sizeDelta = new Vector2(shown ? 1920 - PassesRight - PassesWidth - PassesGap - bar.anchoredPosition.x : barWidth, bar.sizeDelta.y);
            if (!shown) return;
            string text = L10n.Format("Play", "practice.passes", completed);
            if (last is (int good, int ok, int bad))
                text += "   " + L10n.Get("Play", "practice.passes.last")
                    + Count("judge.good", "FFC46B", good) + Count("judge.ok", "FFFFFF", ok) + Count("judge.bad", "8FB8FF", bad);
            passes.text = text;
        }

        static string Count(string judge, string color, int count) => "  <color=#" + color + ">" + L10n.Get("Common", judge) + "</color> " + count;

        /// <summary>The button's place in the stage: between the song's subtitle and the soul gauge, left of the clear mark, above anywhere a drum pad reaches.</summary>
        static readonly Rect RetryPlace = new Rect(1266, 152, 264, 80);
        /// <summary>It takes a tap this far around it too: on a phone the button alone is under a fingertip's size.</summary>
        const float RetryReach = 24;
        Button retryButton;

        /// <summary>
        /// The touch button that starts the range over, clear of the lane, the pause button and the drum
        /// in every layout and size; hidden until ShowRetry. A Button, so the drum pad leaves a tap on it alone.
        /// </summary>
        public Button UseRetry(Action retry)
        {
            if (retryButton != null) return retryButton;
            var hud = transform.parent;
            var root = SkinUi.Rect("Retry", hud, RetryPlace.width, RetryPlace.height);
            root.SetSiblingIndex(transform.GetSiblingIndex());
            root.TopLeft(RetryPlace.x, RetryPlace.y);
            // The round buttons' look (RoundButton) on a pill: a dark rim on a drop shadow, the face white.
            const float rim = 5, drop = 5, sink = 4;
            float radius = RetryPlace.height / 2;
            V.Stretch(SettingsShapes.Box("Shadow", root, RoundButton.DropShadow, radius).rectTransform, 0, drop, 0, -drop);
            var face = V.Node("Face", root);
            V.Stretch(face, 0, 0, 0, 0);
            V.Stretch(SettingsShapes.Box("Rim", face, RoundButton.Ink, radius).rectTransform, 0, 0, 0, 0);
            var fill = SettingsShapes.Box("Fill", face, Color.white, radius - rim);
            V.Stretch(fill.rectTransform, rim, rim, rim, rim);
            const float icon = 46, side = 22, gap = 10;
            var label = V.Label("Label", face, L10n.Get("Play", "practice.retry"), 34, RoundButton.Ink, TextAlignmentOptions.Center);
            // The sign and the word stand together in the middle; a long word is drawn smaller.
            float word = Mathf.Min(label.GetPreferredValues(label.text).x, RetryPlace.width - side * 2 - icon - gap);
            float left = (RetryPlace.width - icon - gap - word) / 2;
            var sign = SkinUi.Image("Icon", face, SettingsShapes.Again, icon, icon);
            sign.color = RoundButton.Ink;
            sign.rectTransform.TopLeft(left, (RetryPlace.height - icon) / 2);
            label.enableAutoSizing = true;
            label.fontSizeMin = 18; label.fontSizeMax = 34;
            V.Stretch(label.rectTransform, left + icon + gap, 0, left, 0);
            var press = PressedFace.On(root, face, fill, RoundButton.PressedFill, sink);
            retryButton = root.gameObject.AddComponent<Button>();
            press.gate = retryButton;
            var hit = root.GetComponent<Image>();
            hit.raycastPadding = Vector4.one * -RetryReach;
            retryButton.targetGraphic = hit;
            retryButton.transition = Selectable.Transition.None;
            // Never uGUI's selection: Enter would press it again.
            retryButton.navigation = new Navigation { mode = Navigation.Mode.None };
            retryButton.onClick.AddListener(() => retry());
            Layered(root);
            ShowRetry(false);
            return retryButton;
        }

        public void ShowRetry(bool shown)
        {
            if (retryButton != null && retryButton.gameObject.activeSelf != shown) retryButton.gameObject.SetActive(shown);
        }

        /// <summary>One marker per GOGO start, at its fraction of the song.</summary>
        public void ShowGogos(IEnumerable<double> fractions)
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

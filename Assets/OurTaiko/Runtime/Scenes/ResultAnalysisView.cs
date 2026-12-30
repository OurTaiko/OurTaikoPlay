using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// One player's two pages of the result screen and the slide between them: the score, and the
    /// details of the play's hit timing (a histogram, the mean and deviations, early and late counts)
    /// with the controls that put the recommended audio or judge offset in the settings.
    /// </summary>
    public sealed class ResultAnalysisView : MonoBehaviour
    {
        public CanvasGroup scorePage, detailPage;
        public TimingHistogramGraphic histogram;
        public TextMeshProUGUI mean, deviation, absolute, counts, sides, empty, actionLabel, meanLegend;
        public TextMeshProUGUI[] yLabels;
        public ResultPointerControl previous, next, scoreTab, detailTab, action, swipeArea;
        [Header("Page switch")]
        [Tooltip("The pages' names on the switch: the score's, then the details'.")]
        public TextMeshProUGUI[] tabLabels;
        [Tooltip("The switch's rounded pill (shadow, dark rim, cream face) and the orange marker under the shown page's name.")]
        public Image pagerShadow, pagerRim, pagerFill, pageHighlight;
        public CanvasGroup offsetControls;
        public ResultPointerControl adjustAudio, adjustJudge;
        public TextMeshProUGUI audioRecommendation, judgeRecommendation, calibrationStatus;
        [Tooltip("Where the pages rest: 960 for 1P's, 1916 for 2P's on the right half.")]
        public float pageX = 960;
        static readonly Color Ink = new Color32(44, 37, 31, 255), Marked = Color.white;
        PlayResult boundResult;
        string calibrationError;
        /// <summary>Whether the details page is the one shown.</summary>
        public bool Details { get; private set; }
        double changedAt = double.NegativeInfinity;
        int direction = 1;
        const double TransitionDuration = .16;
        public bool IsTransitioning => GameTimeline.FrameTime - changedAt < TransitionDuration;
        /// <summary>
        /// Fills the details page from a result's timing (an オート play has none to show) and goes back to
        /// the score page.
        /// </summary>
        public void Bind(PlayResult result)
        {
            boundResult = result;
            calibrationError = null;
            var data = result.AutoPlay ? null : result.Timing;
            histogram.Show(data);
            string Number(double? value) => value.HasValue ? value.Value.ToString("0.0", CultureInfo.InvariantCulture) + " ms" : "—";
            mean.text = data?.MeanMs is double m ? m.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + " ms" : "—";
            deviation.text = Number(data?.StandardDeviationMs);
            absolute.text = Number(data?.MeanAbsoluteMs);
            counts.text = L10n.Format("Result", "analysis.counts", data?.Count ?? 0, data?.Misses ?? 0)
                + (result.CustomJudge ? "    " + L10n.Get("Result", "analysis.customJudge") : "");
            sides.text = L10n.Format("Result", "analysis.sides", data?.Early ?? 0, data?.Late ?? 0)
                + (data?.Exact > 0 ? "    " + L10n.Format("Result", "analysis.exact", data.Exact) : "");
            empty.text = result.AutoPlay ? L10n.Get("Result", "analysis.autoPlay") : data == null || data.Count == 0 ? L10n.Get("Result", "analysis.noHits") : "";
            meanLegend.text = data?.MeanMs is double average
                ? L10n.Get("Result", "analysis.meanLegend") + " · " + L10n.Get("Result", average < 0 ? "analysis.leanEarly" : average > 0 ? "analysis.leanLate" : "analysis.centered")
                : L10n.Get("Result", "analysis.meanLegend");
            for (int i = 0; i < yLabels.Length; i++) yLabels[i].text = (histogram.AxisMaximum * i / 4).ToString();
            Details = false; changedAt = double.NegativeInfinity;
            DrawTabs();
            DrawPages();
        }
        /// <summary>
        /// Puts the play's recommended audio offset (true) or judge offset (false) in the settings. Only on
        /// the details page at rest, for a play that was not オート.
        /// </summary>
        /// <returns>False when nothing was applied, or the settings could not be saved.</returns>
        public bool ApplyOffset(bool audio)
        {
            if (!Details || IsTransitioning || boundResult == null || boundResult.AutoPlay) return false;
            var manager = SettingManager.EnsureInstance();
            try
            {
                calibrationError = null;
                bool applied = boundResult.Calibration?.TryApply(manager.Settings, audio, manager.Set) == true;
                DrawCalibration();
                return applied;
            }
            catch (Exception error)
            {
                calibrationError = L10n.Get("Result", "calibration.saveFailed");
                Log.Warn("Result", "Could not save timing adjustment: " + error.Message);
                DrawCalibration();
                return false;
            }
        }
        static string Milliseconds(int value) => value.ToString("+0;-0;0", CultureInfo.InvariantCulture) + " ms";
        /// <summary>
        /// The offset controls: each offset as it is and as recommended (or as adjusted), dimmed when it
        /// cannot be applied, and the status line under them.
        /// </summary>
        void DrawCalibration()
        {
            if (offsetControls == null) return;
            var calibration = boundResult?.AutoPlay == false ? boundResult.Calibration : null;
            var current = SettingManager.Instance != null ? SettingManager.Instance.Settings.play : new PlaySettings();
            bool canAudio = calibration?.CanApply(current, true) == true;
            bool canJudge = calibration?.CanApply(current, false) == true;
            string Recommendation(int value, int? target) => target.HasValue ? Milliseconds(value) + " → " + Milliseconds(target.Value) : "—";
            audioRecommendation.text = calibration == null ? "—" : calibration.AudioApplied ? L10n.Format("Result", "calibration.adjusted", Milliseconds(calibration.RecommendedAudioMs.Value)) : Recommendation(calibration.AudioOffsetMs, calibration.RecommendedAudioMs);
            judgeRecommendation.text = calibration == null ? "—" : calibration.JudgeApplied ? L10n.Format("Result", "calibration.adjusted", Milliseconds(calibration.RecommendedJudgeMs.Value)) : Recommendation(calibration.JudgeOffsetMs, calibration.RecommendedJudgeMs);
            adjustAudio.GetComponent<CanvasGroup>().alpha = canAudio ? 1 : .45f;
            adjustJudge.GetComponent<CanvasGroup>().alpha = canJudge ? 1 : .45f;
            if (calibrationError != null) calibrationStatus.text = calibrationError;
            else if (boundResult?.AutoPlay == true) calibrationStatus.text = L10n.Get("Result", "calibration.autoPlay");
            else if (boundResult?.Timing == null || boundResult.Timing.Count == 0) calibrationStatus.text = L10n.Get("Result", "calibration.noHits");
            else if (calibration == null) calibrationStatus.text = L10n.Get("Result", "calibration.notRecorded");
            else if (!calibration.Matches(current)) calibrationStatus.text = L10n.Get("Result", "calibration.changed");
            else if (calibration.AudioApplied || calibration.JudgeApplied)
                calibrationStatus.text = L10n.Format("Result", "calibration.saved", calibration.AudioApplied && calibration.JudgeApplied ? "A / B" : calibration.AudioApplied ? "A" : "B");
            else if (calibration.CorrectionMs == 0) calibrationStatus.text = L10n.Get("Result", "calibration.belowOne");
            else calibrationStatus.text = L10n.Get("Result", "calibration.hint");
        }
        /// <summary>Goes to the other page, which slides in from the left (-1) or from the right (1).</summary>
        public void SetPage(bool details, int moveDirection)
        {
            if (Details == details) return;
            Details = details; direction = moveDirection < 0 ? -1 : 1; changedAt = GameTimeline.FrameTime;
            DrawTabs();
            DrawPages();
        }
        public void SetReady(bool complete) => actionLabel.text = L10n.Get("Result", complete ? "page.backToSelect" : "page.skip");
        void Awake()
        {
            // The details page, the offset controls and the switch are the game's own, not the arcade's.
            foreach (var part in new Component[] { detailPage, offsetControls, previous, next })
                if (part != null)
                    foreach (var text in part.GetComponentsInChildren<TMP_Text>(true))
                        UiFonts.UseCommon(text, UiFonts.IsOutlined(text));
            // The pill's sprites are drawn at runtime (SettingsShapes), so the scene saves only the boxes.
            float radius = pagerRim.rectTransform.sizeDelta.y / 2;
            SettingsShapes.Shape(pagerShadow, pagerShadow.color, radius);
            SettingsShapes.Shape(pagerRim, pagerRim.color, radius);
            SettingsShapes.Shape(pagerFill, pagerFill.color, pagerFill.rectTransform.sizeDelta.y / 2);
            SettingsShapes.Shape(pageHighlight, pageHighlight.color, pageHighlight.rectTransform.sizeDelta.y / 2);
            tabLabels[0].text = L10n.Get("Result", "page.score");
            tabLabels[1].text = L10n.Get("Result", "page.details");
            DrawTabs();
        }
        /// <summary>The shown page's name in white on the marker, the other's in ink on the pill.</summary>
        void DrawTabs()
        {
            for (int i = 0; i < tabLabels.Length; i++)
            {
                var label = tabLabels[i];
                label.color = i == (Details ? 1 : 0) ? Marked : Ink;
                label.UseCommonFont();
                label.Squeeze(pageHighlight.rectTransform.sizeDelta.x - 16);
            }
        }
        void Update() => DrawPages();
        void DrawPages()
        {
            float t = (float)SkinUi.CubicOut((GameTimeline.FrameTime - changedAt) / TransitionDuration);
            void Page(CanvasGroup group, bool entering)
            {
                group.alpha = entering ? t : 1 - t;
                group.blocksRaycasts = group.interactable = false;
                ((RectTransform)group.transform).anchoredPosition = new Vector2(pageX + direction * (entering ? 1 - t : -t) * 65, -540);
                // Hiding the whole root also hides crowns, rank animation and nested canvases.
                group.gameObject.SetActive(entering || t < 1);
            }
            Page(scorePage, !Details); Page(detailPage, Details);
            if (offsetControls != null)
            {
                offsetControls.alpha = detailPage.alpha;
                offsetControls.gameObject.SetActive(Details || t < 1);
                offsetControls.blocksRaycasts = offsetControls.interactable = Details && t >= 1;
                ((RectTransform)offsetControls.transform).anchoredPosition = ((RectTransform)detailPage.transform).anchoredPosition;
                DrawCalibration();
            }
            // The marker slides under the shown page's name along with the pages.
            float from = tabLabels[Details ? 0 : 1].rectTransform.anchoredPosition.x, to = tabLabels[Details ? 1 : 0].rectTransform.anchoredPosition.x;
            var marker = pageHighlight.rectTransform;
            marker.anchoredPosition = new Vector2(Mathf.Lerp(from, to, t), marker.anchoredPosition.y);
        }
    }
}
